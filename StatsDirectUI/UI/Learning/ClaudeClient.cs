using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI.Learning;

/// <summary>A model from the list, with the effort levels it accepts (in the order of <see cref="ClaudeClient.Levels"/>)
/// and its own largest response limit, when the list gives them.</summary>
internal sealed record ClaudeModel(string Id, string Name, IReadOnlyList<string> Efforts = null, int? MaxTokens = null);

internal sealed class ClaudeAuthenticationException() : InvalidOperationException(
    "Claude did not accept the API key. Check the key in AI Options.");

internal sealed class ClaudeConnectionException(string message) : InvalidOperationException(message);

/// <summary>First-party Claude API with a workspace developer key. Each request has its own credentials and context.</summary>
internal sealed class ClaudeClient : IDisposable
{
    // The models think before they answer, and that thinking counts towards the same limit as the answer.
    internal const int MaxTokens = 16_000;
    // At the two highest levels a model may think for much longer, so a chosen xhigh or max has more room,
    // never more than the model's own limit. Anthropic suggests starting there at 64,000.
    internal const int LargeMaxTokens = 64_000;
    // The effort levels StatsDirect knows, lowest first. A level the list adds later is not offered until it is named here.
    internal static readonly string[] Levels = ["low", "medium", "high", "xhigh", "max"];

    internal static int TokenLimit(string effort, int? modelMaximum) => effort is "xhigh" or "max"
        ? Math.Min(LargeMaxTokens, modelMaximum ?? LargeMaxTokens) : MaxTokens;
    private const string Unusable = "Claude did not return a usable response.";
    private const string ModelUnavailable = "This Claude model is unavailable. Choose another model in AI Options.";
    private const string Balance = "Check the Claude API credit balance and spending limit in the Claude Console.";
    private const string TooLong = "Claude took too long to respond. Try again later.";
    private const string Busy = "Claude is busy. Try again later.";
    private const string RateLimit = "Claude reached a rate or usage limit. Try again later or check the spending limit in the Claude Console.";
    private const string NoPermission = "This API key does not have permission to use Claude or the selected model. Check workspace access in the Claude Console.";
    private const string NotAccepted = "Claude could not accept the request. Check the model and size of the question. " + Balance;
    private const string Failed = "Claude could not complete the request. Try again later.";
    private const string Interrupted = "The connection to Claude was lost before the reply was complete. Try again.";
    private const string ResponseLimit = "Claude reached its response limit. Ask for a shorter answer or share less material.";
    private const string Declined = "Claude declined this request.";
    // The whole of one answer, from sending the question to its last word.
    internal TimeSpan ReplyLimit { private get; init; } = TimeSpan.FromMinutes(10);
    private readonly HttpClient http;

    internal static HttpClientHandler CreateHandler() => new() { AllowAutoRedirect = false, UseCookies = false };

    internal ClaudeClient(HttpMessageHandler handler = null)
    {
        http = new HttpClient(handler ?? CreateHandler())
        {
            BaseAddress = new Uri("https://api.anthropic.com/v1/"),
            Timeout = TimeSpan.FromMinutes(10),
            MaxResponseContentBufferSize = 2_097_152
        };
    }

    public void Dispose() => http.Dispose();

    internal static string ValidateKey(string key)
    {
        key = key?.Trim() ?? "";
        foreach (string prefix in new[] { "export ANTHROPIC_API_KEY=", "ANTHROPIC_API_KEY=", "setx ANTHROPIC_API_KEY ", "Bearer ", "x-api-key:" })
        {
            if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            key = key[prefix.Length..].Trim();
            break;
        }
        if (key.Length > 1 && key[0] == key[^1] && key[0] is '\'' or '"') key = key[1..^1].Trim();
        if (key.StartsWith("sk-ant-admin", StringComparison.OrdinalIgnoreCase) || key.StartsWith("sk-ant-oat", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("sk-ant-api01-", StringComparison.OrdinalIgnoreCase)) // A Compliance Access Key.
            throw new InvalidOperationException("Use a workspace developer API key, not an admin, compliance or sign-in key.");
        if (key.Contains("...") || key.IndexOfAny(['…', '•', '*']) >= 0)
            throw new InvalidOperationException("That looks like a hidden or shortened key. Create a new key and copy it in full when it first appears.");
        // The service defines developer-key subtypes. Check for an Anthropic secret and a single
        // header-safe token, then let the models endpoint establish whether the key works.
        if (key.Length < 20 || !key.StartsWith("sk-ant-", StringComparison.Ordinal))
            throw new InvalidOperationException("Paste the full key beginning with sk-ant- from Claude Console. A key name or ID cannot be used.");
        if (key.Length > 512 || key.TrimEnd('=').Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.' or '~' or '+' or '/')))
            throw new InvalidOperationException("Copy just the Claude API key in one line, without spaces or additional text.");
        return key;
    }

    private static bool ModelId(string id) => id is { Length: > 7 and <= 128 }
        && id.StartsWith("claude-", StringComparison.Ordinal)
        && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    // The capabilities and the limit are read loosely: an unexpected shape there means no choice of level, never a failed list.
    private sealed record Model(string type, string id, string display_name, string line, string lifecycle, DateTimeOffset? created_at,
        JsonNode max_tokens, JsonNode capabilities);
    private sealed record Page(Model[] data, bool has_more, string last_id);

    private static string[] EffortLevels(JsonNode capabilities)
    {
        static bool Supported(JsonNode node) => node is JsonObject item && item["supported"] is JsonValue flag
            && flag.GetValueKind() == JsonValueKind.True;
        if (capabilities is not JsonObject all || all["effort"] is not JsonObject effort || !Supported(effort)) return [];
        return Levels.Where(level => Supported(effort[level])).ToArray();
    }

    private static int? Limit(JsonNode value) => value is JsonValue number && number.GetValueKind() == JsonValueKind.Number
        && number.TryGetValue(out int tokens) && tokens > 0 ? tokens : null;

    internal async Task<ClaudeModel[]> ModelsAsync(string key, CancellationToken token, Action checkBeforeSend)
    {
        key = ValidateKey(key);
        var models = new List<(ClaudeModel Model, int Priority, DateTimeOffset? Released)>();
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        string cursor = "";
        while (true)
        {
            var page = await SendAsync<Page>(key, "models?limit=100" + cursor, null, token, checkBeforeSend, null);
            if (page.data == null || page.data.Length > 100) throw new InvalidOperationException(Unusable);
            foreach (var row in page.data)
            {
                if (row?.type != "model" || !ModelId(row.id) || row.id.Contains(key, StringComparison.Ordinal)
                    || row.lifecycle is not (null or "active" or "deprecated")) continue;
                string name = AIAccount.Line(row.display_name) ?? row.id;
                if (name.Contains(key, StringComparison.Ordinal)) continue;
                // Use the advertised family. Older catalogues can describe the family only in the display name.
                string family = row.line ?? name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .FirstOrDefault(word => word.ToLowerInvariant() is "sonnet" or "haiku" or "opus" or "fable" or "mythos")?.ToLowerInvariant();
                int priority = family switch { "sonnet" => 0, "haiku" => 1, "opus" => 2, "fable" => 3, "mythos" => 4, _ => -1 };
                if (priority < 0 || !ids.Add(row.id)) continue;
                if (row.lifecycle == "deprecated") priority += 5;
                models.Add((new ClaudeModel(row.id, name, EffortLevels(row.capabilities), Limit(row.max_tokens)), priority, row.created_at));
            }
            if (!page.has_more) break;
            if (page.data.Length == 0 || string.IsNullOrWhiteSpace(page.last_id) || page.last_id.Length > 256
                || page.last_id.Contains(key, StringComparison.Ordinal) || !cursors.Add(page.last_id) || cursors.Count >= 20)
                throw new InvalidOperationException(Unusable);
            cursor = "&after_id=" + Uri.EscapeDataString(page.last_id);
        }
        if (models.Count == 0) throw new InvalidOperationException("No supported Claude text models are available for this API key.");
        return models.OrderBy(m => m.Priority).ThenByDescending(m => m.Released).Select(m => m.Model).ToArray();
    }

    private sealed record StreamMessage(string type, string role);
    private sealed record StreamBlock(string type, string text);
    private sealed record StreamDelta(string type, string text, string stop_reason);
    private sealed record StreamEvent(string type, int? index, StreamMessage message, StreamBlock content_block,
        StreamDelta delta, Error error);

    /// <summary>The message that a stream has described so far. Only the text of its text blocks is ever given out.</summary>
    private sealed class StreamedAnswer(string key)
    {
        private sealed class Part(string type)
        {
            internal readonly string Type = type;
            internal readonly StringBuilder Text = new();
            internal bool Open = true;
        }

        private readonly SortedDictionary<int, Part> parts = new();
        private bool started;
        private string stopReason;

        internal bool Refused => stopReason == "refusal";

        /// <summary>Takes one event. Returns true once Claude has said that the message is complete.</summary>
        internal bool Accept(ServerSentEvent item)
        {
            StreamEvent data;
            try { data = JsonSerializer.Deserialize<StreamEvent>(item.Data); }
            catch (JsonException) { throw new InvalidOperationException(Unusable); }
            switch (data?.type)
            {
                case "ping":
                    return false;
                case "error":
                    throw StreamFailure(data.error);
                case "message_start":
                    if (started || data.message is not { type: "message", role: "assistant" }) throw new InvalidOperationException(Unusable);
                    started = true;
                    return false;
                case "content_block_start":
                    if (!started || data.index is not int at || at < 0 || parts.Count >= 256 || parts.ContainsKey(at)
                        || data.content_block?.type is not ("text" or "thinking" or "redacted_thinking"))
                        throw new InvalidOperationException(Unusable);
                    var part = new Part(data.content_block.type);
                    if (part.Type == "text") part.Text.Append(data.content_block.text);
                    parts.Add(at, part);
                    return false;
                case "content_block_delta":
                    var open = OpenPart(data.index);
                    // Thinking, its signature and any kind of delta added later are never text to show.
                    if (data.delta?.type != "text_delta") return false;
                    if (open.Type != "text" || data.delta.text == null || open.Text.Length + data.delta.text.Length > 1_000_000)
                        throw new InvalidOperationException(Unusable);
                    open.Text.Append(data.delta.text);
                    return false;
                case "content_block_stop":
                    OpenPart(data.index).Open = false;
                    return false;
                case "message_delta":
                    if (!started) throw new InvalidOperationException(Unusable);
                    if (data.delta?.stop_reason != null) stopReason = data.delta.stop_reason;
                    return false;
                case "message_stop":
                    if (!started) throw new InvalidOperationException(Unusable);
                    return true;
                default:
                    // The service may add event types. Nothing unknown is shown or counted.
                    return false;
            }
        }

        private Part OpenPart(int? index) => index is int at && parts.TryGetValue(at, out var part) && part.Open
            ? part : throw new InvalidOperationException(Unusable);

        /// <summary>The answer text so far, for display only.</summary>
        internal string Text
        {
            get
            {
                string text = string.Join("\n\n", parts.Values.Where(p => p.Type == "text" && p.Text.Length > 0).Select(p => p.Text.ToString()));
                if (text.Contains(key, StringComparison.Ordinal)) throw new InvalidOperationException(Unusable);
                // A key that the service is echoing is not shown in part either. A tail that could be its beginning,
                // beyond the seven characters that every key starts with, waits for what follows it.
                for (int length = Math.Min(key.Length - 1, text.Length); length > 7; length--)
                {
                    if (!text.AsSpan(text.Length - length).SequenceEqual(key.AsSpan(0, length))) continue;
                    text = text[..^length];
                    break;
                }
                return string.IsNullOrWhiteSpace(text) ? "" : text;
            }
        }

        /// <summary>The complete answer, once the message has stopped. Anything else is a failure.</summary>
        internal string Complete()
        {
            // Partial output must never be offered as a completed answer or runnable R code.
            if (stopReason is "max_tokens" or "model_context_window_exceeded") throw new InvalidOperationException(ResponseLimit);
            if (stopReason == "refusal") throw new InvalidOperationException(Declined);
            if (stopReason is not ("end_turn" or "stop_sequence") || parts.Values.Any(p => p.Open))
                throw new InvalidOperationException(Unusable);
            var texts = parts.Values.Where(p => p.Type == "text").Select(p => p.Text.ToString()).ToArray();
            if (texts.Any(string.IsNullOrEmpty)) throw new InvalidOperationException(Unusable);
            string answer = string.Join("\n\n", texts);
            if (string.IsNullOrWhiteSpace(answer) || answer.Contains(key, StringComparison.Ordinal))
                throw new InvalidOperationException(Unusable);
            return answer;
        }
    }

    /// <summary>
    /// Asks one question and reads the answer as Claude writes it. After each read that added to it, progress is given
    /// the whole answer text so far, and never Claude's thinking. Only the text returned is a complete answer: a stream that
    /// stops early, fails or is cut off ends in an exception, whatever was shown.
    /// </summary>
    /// <param name="effort">A level the model's list offered, or null to leave the model at its own default.</param>
    /// <param name="modelMaximum">The model's largest response limit from its list, if given.</param>
    internal async Task<string> AskAsync(string key, string model, string instructions, string payload,
        CancellationToken token, Action checkBeforeSend, Action sent, Action<string> progress = null,
        string effort = null, int? modelMaximum = null)
    {
        token.ThrowIfCancellationRequested();
        key = ValidateKey(key);
        if (!ModelId(model) || model.Contains(key, StringComparison.Ordinal)) throw new InvalidOperationException(ModelUnavailable);
        if (effort != null && !Levels.Contains(effort)) throw new InvalidOperationException(NotAccepted);
        if (string.IsNullOrWhiteSpace(instructions) || string.IsNullOrWhiteSpace(payload))
            throw new InvalidOperationException("Enter a question.");
        if (instructions.Contains(key, StringComparison.Ordinal) || payload.Contains(key, StringComparison.Ordinal))
            throw new InvalidOperationException("Remove the Claude API key from the question or shared material.");
        var fields = new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = TokenLimit(effort, modelMaximum),
            ["stream"] = true,
            ["system"] = instructions,
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = payload })
        };
        // Only a level the user chose is sent. Without one the model uses its own default, which may change.
        if (effort != null) fields["output_config"] = new JsonObject { ["effort"] = effort };
        var body = fields.ToJsonString();
        using var request = NewRequest(key, "messages", body);

        // Stay on the caller's context. Recheck policy and recipient. Do not retry a paid request.
        token.ThrowIfCancellationRequested();
        checkBeforeSend();
        token.ThrowIfCancellationRequested();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(ReplyLimit);
        HttpResponseMessage response;
        try
        {
            var pending = http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            sent?.Invoke();
            response = await pending;
        }
        catch (OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            throw new ClaudeConnectionException(TooLong);
        }
        catch (Exception)
        {
            token.ThrowIfCancellationRequested();
            throw new ClaudeConnectionException("Could not reach Claude. Check your connection and try again.");
        }
        using (response)
        {
            token.ThrowIfCancellationRequested();
            if (response.StatusCode != HttpStatusCode.OK)
                throw Failure(response.StatusCode, await Network(() => FailureBodyAsync(response, limit.Token), token));
            if (response.Content.Headers.ContentType?.MediaType != "text/event-stream") throw new InvalidOperationException(Unusable);
            using var stream = await Network(() => response.Content.ReadAsStreamAsync(limit.Token), token);
            var reader = new ServerSentEventReader(stream, 16_777_216, 1_048_576);
            var answer = new StreamedAnswer(key);
            string shown = "";
            while (true)
            {
                // Only the wait for the network is translated. The caller's own checks, made from progress, pass through.
                var events = await Network(() => reader.ReadAsync(limit.Token), token);
                token.ThrowIfCancellationRequested();
                if (events == null) throw new ClaudeConnectionException(Interrupted);
                if (events.Count == 0) continue;
                foreach (var item in events)
                {
                    if (!answer.Accept(item)) continue;
                    // What a refused message had begun to say is taken back. Any other message shows all that arrived
                    // before it is judged, so that one cut short at a limit keeps its last words.
                    string last = answer.Refused ? "" : answer.Text;
                    if (last != shown) progress?.Invoke(last);
                    return answer.Complete();
                }
                string text = answer.Text;
                if (text == shown) continue;
                shown = text;
                progress?.Invoke(text);
            }
        }
    }

    private static async Task<T> Network<T>(Func<Task<T>> read, CancellationToken token)
    {
        try { return await read(); }
        catch (OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            throw new ClaudeConnectionException(TooLong);
        }
        catch (InvalidDataException) { throw new InvalidOperationException(Unusable); }
        catch (Exception ex) when (ex is IOException or HttpRequestException)
        {
            token.ThrowIfCancellationRequested();
            throw new ClaudeConnectionException(Interrupted);
        }
    }

    // The status decides what went wrong. Its body only refines that, so one that is too large or cut short counts as none.
    private static async Task<byte[]> FailureBodyAsync(HttpResponseMessage response, CancellationToken limit)
    {
        try
        {
            await response.Content.LoadIntoBufferAsync(1_048_576, limit);
            return await response.Content.ReadAsByteArrayAsync(limit);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException) { return []; }
    }

    private static HttpRequestMessage NewRequest(string key, string resource, string body)
    {
        var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, resource);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Headers.Add("anthropic-version", "2026-10-21");
        if (body != null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return request;
    }

    private async Task<T> SendAsync<T>(string key, string resource, string body, CancellationToken token,
        Action checkBeforeSend, Action sent) where T : class
    {
        using var request = NewRequest(key, resource, body);

        // Stay on the caller's context. Recheck policy and recipient even between pages. Do not retry a paid request.
        token.ThrowIfCancellationRequested();
        checkBeforeSend();
        token.ThrowIfCancellationRequested();
        // A list of models is quick. Only an answer may need the client's longer limit.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        if (body == null) limit.CancelAfter(TimeSpan.FromMinutes(1));
        HttpStatusCode status;
        byte[] bytes;
        try
        {
            var pending = http.SendAsync(request, limit.Token);
            sent?.Invoke();
            using var response = await pending;
            status = response.StatusCode;
            bytes = await response.Content.ReadAsByteArrayAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            throw new ClaudeConnectionException(TooLong);
        }
        catch (Exception)
        {
            token.ThrowIfCancellationRequested();
            throw new ClaudeConnectionException("Could not reach Claude. Check your connection and try again.");
        }
        token.ThrowIfCancellationRequested();
        if (status != HttpStatusCode.OK) throw Failure(status, bytes);
        try { return JsonSerializer.Deserialize<T>(bytes) ?? throw new InvalidOperationException(Unusable); }
        catch (JsonException) { throw new InvalidOperationException(Unusable); }
    }

    private sealed record ErrorDetails(string error_code);
    private sealed record Error(string type, ErrorDetails details);
    private sealed record FailureBody(Error error);

    // Never surface a provider's free text. It can include submitted values or credentials.
    private static InvalidOperationException Failure(HttpStatusCode status, byte[] bytes)
    {
        Error error = null;
        try { error = JsonSerializer.Deserialize<FailureBody>(bytes)?.error; }
        catch (JsonException) { }
        if (status == HttpStatusCode.Unauthorized || error?.type == "authentication_error")
            return new ClaudeAuthenticationException();
        if (status == HttpStatusCode.PaymentRequired || error?.type == "billing_error"
            || error?.details?.error_code == "enforced_spend_limit_reached")
            return new InvalidOperationException(Balance);
        string message = (int)status switch
        {
            400 => NotAccepted,
            403 => NoPermission,
            404 => ModelUnavailable,
            413 => "The question and its context are too long for Claude. Share less material.",
            429 => RateLimit,
            504 => TooLong,
            529 => Busy,
            _ => Failed
        };
        // A busy or failing service says nothing about the key: a saved key is offered Retry, not a change of key.
        return (int)status is 429 or >= 500 ? new ClaudeConnectionException(message) : new InvalidOperationException(message);
    }

    // An error that arrives inside a stream, after the 200. The same rule: its type decides, and its text is never shown.
    private static InvalidOperationException StreamFailure(Error error)
    {
        if (error?.details?.error_code == "enforced_spend_limit_reached") return new InvalidOperationException(Balance);
        return error?.type switch
        {
            "authentication_error" => new ClaudeAuthenticationException(),
            "billing_error" => new InvalidOperationException(Balance),
            "invalid_request_error" => new InvalidOperationException(NotAccepted),
            "permission_error" => new InvalidOperationException(NoPermission),
            "not_found_error" => new InvalidOperationException(ModelUnavailable),
            "request_too_large" => new InvalidOperationException("The question and its context are too long for Claude. Share less material."),
            "rate_limit_error" => new ClaudeConnectionException(RateLimit),
            "timeout_error" => new ClaudeConnectionException(TooLong),
            "overloaded_error" => new ClaudeConnectionException(Busy),
            _ => new ClaudeConnectionException(Failed)
        };
    }
}

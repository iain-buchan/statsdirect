using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI.Learning;

internal sealed record ClaudeModel(string Id, string Name);

internal sealed class ClaudeAuthenticationException() : InvalidOperationException(
    "Claude did not accept the API key. Check the key in AI Options.");

internal sealed class ClaudeConnectionException(string message) : InvalidOperationException(message);

/// <summary>First-party Claude API with a workspace developer key. Each request has its own credentials and context.</summary>
internal sealed class ClaudeClient : IDisposable
{
    // The models think before they answer, and that thinking counts towards the same limit as the answer.
    internal const int MaxTokens = 16_000;
    private const string Unusable = "Claude did not return a usable response.";
    private const string ModelUnavailable = "This Claude model is unavailable. Choose another model in AI Options.";
    private const string Balance = "Check the Claude API credit balance and spending limit in the Claude Console.";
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

    private sealed record Model(string type, string id, string display_name, string line, string lifecycle, DateTimeOffset? created_at);
    private sealed record Page(Model[] data, bool has_more, string last_id);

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
                models.Add((new ClaudeModel(row.id, name), priority, row.created_at));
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

    private sealed record Block(string type, string text);
    private sealed record Message(string type, string role, string stop_reason, Block[] content);

    internal async Task<string> AskAsync(string key, string model, string instructions, string payload,
        CancellationToken token, Action checkBeforeSend, Action sent)
    {
        token.ThrowIfCancellationRequested();
        key = ValidateKey(key);
        if (!ModelId(model) || model.Contains(key, StringComparison.Ordinal)) throw new InvalidOperationException(ModelUnavailable);
        if (string.IsNullOrWhiteSpace(instructions) || string.IsNullOrWhiteSpace(payload))
            throw new InvalidOperationException("Enter a question.");
        if (instructions.Contains(key, StringComparison.Ordinal) || payload.Contains(key, StringComparison.Ordinal))
            throw new InvalidOperationException("Remove the Claude API key from the question or shared material.");
        var body = JsonSerializer.Serialize(new
        {
            model,
            max_tokens = MaxTokens,
            system = instructions,
            messages = new[] { new { role = "user", content = payload } }
        });
        var message = await SendAsync<Message>(key, "messages", body, token, checkBeforeSend, sent);
        // Partial output must never be offered as a completed answer or runnable R code.
        if (message.stop_reason is "max_tokens" or "model_context_window_exceeded")
            throw new InvalidOperationException("Claude reached its response limit. Ask for a shorter answer or share less material.");
        if (message.stop_reason == "refusal") throw new InvalidOperationException("Claude declined this request.");
        if (message.type != "message" || message.role != "assistant" || message.stop_reason is not ("end_turn" or "stop_sequence")
            || message.content == null || message.content.Any(b => b?.type is not ("text" or "thinking" or "redacted_thinking")))
            throw new InvalidOperationException(Unusable);
        var texts = message.content.Where(b => b.type == "text").Select(b => b.text).ToArray();
        if (texts.Any(string.IsNullOrEmpty)) throw new InvalidOperationException(Unusable);
        string answer = string.Join("\n", texts);
        if (string.IsNullOrWhiteSpace(answer) || answer.Contains(key, StringComparison.Ordinal))
            throw new InvalidOperationException(Unusable);
        return answer;
    }

    private async Task<T> SendAsync<T>(string key, string resource, string body, CancellationToken token,
        Action checkBeforeSend, Action sent) where T : class
    {
        using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, resource);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Headers.Add("anthropic-version", "2026-10-21");
        if (body != null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");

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
            throw new ClaudeConnectionException("Claude took too long to respond. Try again later.");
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
            400 => "Claude could not accept the request. Check the model and size of the question. " + Balance,
            403 => "This API key does not have permission to use Claude or the selected model. Check workspace access in the Claude Console.",
            404 => ModelUnavailable,
            413 => "The question and its context are too long for Claude. Share less material.",
            429 => "Claude reached a rate or usage limit. Try again later or check the spending limit in the Claude Console.",
            504 => "Claude took too long to respond. Try again later.",
            529 => "Claude is busy. Try again later.",
            _ => "Claude could not complete the request. Try again later."
        };
        // A busy or failing service says nothing about the key: a saved key is offered Retry, not a change of key.
        return (int)status is 429 or >= 500 ? new ClaudeConnectionException(message) : new InvalidOperationException(message);
    }
}

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI.Learning;

internal sealed partial class CopilotClient
{
    private const string Conversations = "https://workiq.svc.cloud.microsoft/rest/conversations";
    private const string InvalidReply = "Microsoft Copilot did not return a usable reply.";
    private const string TooLong = "Microsoft Copilot took too long to respond. Try again later.";
    private const string Unreachable = "Could not reach Microsoft Copilot. Check your connection and try again.";
    private const string Interrupted = "The connection to Microsoft Copilot was lost before the reply was complete. Try again.";
    // The whole of one answer, from sending the question to its last word.
    internal TimeSpan ReplyLimit { private get; init; } = TimeSpan.FromMinutes(3);

    private sealed record Message(string text);
    private sealed record Conversation(string id, int? turnCount, Message[] messages);

    private async Task<(string Answer, Continuation Next)> ChatAsync(string prompt, string bearer, CancellationToken token,
        Action checkBeforeSend, Action sent, Action<string> progress, string recipient, CopilotScope scope, Continuation previous)
    {
        var projection = Projection.Read(prompt, scope);
        string followUp = projection?.FollowUp(scope, recipient, previous);
        string id;
        if (followUp == null)
        {
            previous = null;
            if (projection != null) prompt = projection.FirstPrompt(prompt);
            var created = await PostAsync(Conversations, "{}", bearer, token, checkBeforeSend);
            id = created?.id;
            if (string.IsNullOrWhiteSpace(id) || id is "." or ".." || id.Length > 512 ||
                created.turnCount is not (null or 0) || created.messages is { Length: > 0 })
                throw new InvalidOperationException(InvalidReply);
        }
        else
        {
            id = previous.Id;
            prompt = followUp;
        }

        var zone = TimeZoneInfo.Local;
        string timeZone = zone.HasIanaId ? zone.Id :
            TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : "Etc/UTC";
        string json = JsonSerializer.Serialize(new
        {
            message = new { text = prompt },
            locationHint = new { timeZone },
            contextualResources = new { webContext = new { isWebEnabled = false } }
        });
        string answer = await StreamAsync(id, prompt, json, bearer, token, checkBeforeSend, sent, progress,
            projection != null, previous);
        return (answer, projection?.Complete(scope, recipient, id, previous, prompt, answer));
    }

    /// <summary>
    /// Sends the question and reads the answer as Copilot writes it. Each event of the stream is the whole conversation so
    /// far: an update counts no turn and holds the answer's text up to that moment, and the event that ends the turn counts
    /// one and holds the question and then the complete answer. So progress is given the newest text whole, never a piece
    /// to append, and never the question. Only the text returned is a complete answer.
    /// </summary>
    private async Task<string> StreamAsync(string id, string prompt, string json, string bearer, CancellationToken token,
        Action checkBeforeSend, Action sent, Action<string> progress, bool scoped, Continuation previous)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Conversations + "/" + Uri.EscapeDataString(id) + "/chatOverStream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");

        // Keep the caller's UI context for both callbacks. Only a dispatched chat contains user data.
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
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new InvalidOperationException(TooLong); }
        catch (HttpRequestException) { throw new InvalidOperationException(Unreachable); }
        using (response)
        {
            token.ThrowIfCancellationRequested();
            await CheckStatusAsync(response, created: false, token, limit.Token);
            if (response.Content.Headers.ContentType?.MediaType != "text/event-stream") throw new InvalidOperationException(InvalidReply);
            using var stream = await Network(() => response.Content.ReadAsStreamAsync(limit.Token), token);
            // Every update repeats the text so far, so a stream is far larger than its answer: about 500 times, for an
            // answer of 2,600 characters. The time limit, not this size, is what ends a long answer.
            var reader = new ServerSentEventReader(stream, 1_073_741_824, 4_194_304);
            Conversation newest = null;
            int prior = previous?.Turns ?? 0;
            string shown = "";
            while (true)
            {
                // Only the wait for the network is translated. The caller's own checks, made from progress, pass through.
                var events = await Network(() => reader.ReadAsync(limit.Token), token);
                token.ThrowIfCancellationRequested();
                if (events == null) break;
                if (events.Count == 0) continue;
                foreach (var item in events)
                {
                    try { newest = JsonSerializer.Deserialize<Conversation>(item.Data); }
                    catch (JsonException) { throw new InvalidOperationException(InvalidReply); }
                    // An update counts no turn. The service sends 0 with it, in a continued conversation too, as recorded
                    // on 21 December 2026. Only the event that ends the turn counts one more than before.
                    if (newest?.id != id || newest.turnCount is int count && count != 0 && count != prior && count != prior + 1)
                        throw new InvalidOperationException(InvalidReply);
                }
                if (scoped && (previous != null || newest.turnCount == 1) && !CurrentTurn(newest, prompt, previous)
                    && !AnswerSoFar(newest, previous)) continue;
                string text = Answer(newest, prompt, complete: false);
                if (text == null || text == shown) continue;
                shown = text;
                progress?.Invoke(text);
            }
            // The stream has no closing event. A turn is complete when the stream ends after the event that counts the turn,
            // which holds the question and then the answer. One that ends on an update was cut short: what it showed is
            // not an answer.
            if (newest?.turnCount != prior + 1) throw new InvalidOperationException(Interrupted);
            if (newest.messages is not { Length: >= 2 } || scoped && !CurrentTurn(newest, prompt, previous))
                throw new InvalidOperationException(InvalidReply);
            return Answer(newest, prompt, complete: true) ?? throw new InvalidOperationException(InvalidReply);
        }
    }

    // On a continuation an update containing only the previous answer (or just the previous
    // conversation) can arrive first. Wait for the current question and its own answer together.
    private static bool CurrentTurn(Conversation conversation, string prompt, Continuation previous)
    {
        var messages = conversation.messages;
        if (messages is not { Length: >= 2 } ||
            messages[^2]?.text?.ReplaceLineEndings("\n") != prompt.ReplaceLineEndings("\n") ||
            messages[^1]?.text is not string answer) return false;
        int prefix = messages.Length - 2;
        if (previous == null) return prefix == 0;
        if (prefix != previous.Messages.Length && !(prefix == 0 && conversation.turnCount == previous.Turns + 1))
            return false;
        // While the answer arrives, text that an earlier answer had is not shown as the new one. In the event that counts
        // the turn, the text after this question is its answer, even when an earlier answer said the same.
        if (conversation.turnCount != previous.Turns + 1)
        {
            byte[] fingerprint = WireFingerprint(answer);
            for (int i = 1; i < previous.Messages.Length; i += 2)
                if (previous.Messages[i].AsSpan().SequenceEqual(fingerprint)) return false;
        }
        for (int i = 0; i < prefix; i++)
            if (messages[i]?.text is not string text || !previous.Messages[i].AsSpan().SequenceEqual(WireFingerprint(text)))
                throw new InvalidOperationException(InvalidReply);
        return true;
    }

    // As recorded on 21 December 2026, an update of a continued conversation holds one message: the new answer's text so
    // far. The whole text of an earlier question or answer is never taken for that.
    private static bool AnswerSoFar(Conversation conversation, Continuation previous)
    {
        if (previous == null || conversation.turnCount == previous.Turns + 1
            || conversation.messages is not { Length: 1 } messages || messages[0]?.text is not string text) return false;
        byte[] fingerprint = WireFingerprint(text);
        foreach (byte[] earlier in previous.Messages)
            if (earlier.AsSpan().SequenceEqual(fingerprint)) return false;
        return true;
    }

    // Work IQ can label both the echoed question and the answer as a response message. The answer is the last message.
    // The question is never an answer: not whole, not as the service may have reworded its line ends, and, while the
    // answer is still arriving, not a beginning of it either.
    private static string Answer(Conversation conversation, string prompt, bool complete)
    {
        string text = conversation.messages is { Length: > 0 } messages ? messages[^1]?.text : null;
        if (string.IsNullOrWhiteSpace(text) || text == prompt) return null;
        if (text.StartsWith(prompt.Length > 64 ? prompt[..64] : prompt, StringComparison.Ordinal)) return null;
        return !complete && prompt.StartsWith(text, StringComparison.Ordinal) ? null : text;
    }

    // A 403 can have several causes. Only the exact Work IQ code identifies an
    // exhausted quota. Never display or retain a diagnostic from the response.
    // Work IQ sends a message beside the code, as recorded on 21 December 2026:
    // {"error":"QuotaExhausted","message":"..."}. Only the code is read. A repeated code is not trusted.
    private static async Task<bool> QuotaExhaustedAsync(HttpContent content, CancellationToken deadline)
    {
        const int maximum = 1024;
        if (content.Headers.ContentLength > maximum) return false;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(deadline);
        limit.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            using var stream = await content.ReadAsStreamAsync(limit.Token);
            var bytes = new byte[maximum + 1];
            int length = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken: limit.Token);
            if (length > maximum) return false;
            using var json = JsonDocument.Parse(bytes.AsMemory(0, length), new JsonDocumentOptions { MaxDepth = 8 });
            if (json.RootElement.ValueKind != JsonValueKind.Object) return false;
            int codes = 0;
            bool exhausted = false;
            foreach (var field in json.RootElement.EnumerateObject())
            {
                if (!field.NameEquals("error")) continue;
                codes++;
                exhausted = field.Value.ValueKind == JsonValueKind.String && field.Value.ValueEquals("QuotaExhausted");
            }
            return exhausted && codes == 1;
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException or JsonException)
        {
            return false;
        }
    }

    private static async Task CheckStatusAsync(HttpResponseMessage response, bool created, CancellationToken token, CancellationToken deadline)
    {
        var status = response.StatusCode;
        if (status == HttpStatusCode.Unauthorized) throw new GrantRefusedException();
        if (status == HttpStatusCode.Forbidden)
        {
            bool exhausted = await QuotaExhaustedAsync(response.Content, deadline);
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException(exhausted
                ? "Microsoft Copilot reports that the Work IQ quota is exhausted. Ask your administrator to check the spending limit and when the quota resets."
                : "Microsoft Copilot denied access. Ask your administrator to check the spending limit and Work IQ access for this account.");
        }
        if (status != HttpStatusCode.OK && !(created && status == HttpStatusCode.Created))
            throw new InvalidOperationException(status switch
            {
                HttpStatusCode.TooManyRequests => "Microsoft Copilot is busy. Try again later.",
                HttpStatusCode.RequestEntityTooLarge => "The question and its context are too long for Microsoft Copilot.",
                _ => "Microsoft Copilot could not complete this request. Try again later."
            });
    }

    private static async Task<T> Network<T>(Func<Task<T>> read, CancellationToken token)
    {
        try { return await read(); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new InvalidOperationException(TooLong); }
        catch (InvalidDataException) { throw new InvalidOperationException(InvalidReply); }
        catch (Exception ex) when (ex is IOException or HttpRequestException)
        {
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException(Interrupted);
        }
    }

    // Opens the conversation. It carries no user data.
    private async Task<Conversation> PostAsync(string url, string body, string bearer, CancellationToken token, Action checkBeforeSend)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        token.ThrowIfCancellationRequested();
        checkBeforeSend();
        token.ThrowIfCancellationRequested();
        try
        {
            // Avoid buffering a denial before checking its status. Retain the existing
            // HttpClient timeout and buffer size for a successful conversation.
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(http.Timeout);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            token.ThrowIfCancellationRequested();
            await CheckStatusAsync(response, created: true, token, limit.Token);
            await response.Content.LoadIntoBufferAsync(http.MaxResponseContentBufferSize, limit.Token);
            return JsonSerializer.Deserialize<Conversation>(await response.Content.ReadAsByteArrayAsync(limit.Token));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new InvalidOperationException(TooLong); }
        catch (HttpRequestException) { throw new InvalidOperationException(Unreachable); }
        catch (JsonException) { throw new InvalidOperationException(InvalidReply); }
    }
}

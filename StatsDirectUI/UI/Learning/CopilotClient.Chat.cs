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

    private async Task<string> ChatAsync(string prompt, string bearer, CancellationToken token, Action checkBeforeSend, Action sent,
        Action<string> progress)
    {
        // Only the caller knows which history and documents are still permitted. Never carry a remote
        // conversation forward, even for a follow-up in the same pane.
        var created = await PostAsync(Conversations, "{}", bearer, token, checkBeforeSend);
        string id = created?.id;
        if (string.IsNullOrWhiteSpace(id) || id is "." or ".." || id.Length > 512 || created.turnCount is not (null or 0))
            throw new InvalidOperationException(InvalidReply);

        var zone = TimeZoneInfo.Local;
        string timeZone = zone.HasIanaId ? zone.Id :
            TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : "Etc/UTC";
        string json = JsonSerializer.Serialize(new
        {
            message = new { text = prompt },
            locationHint = new { timeZone },
            contextualResources = new { webContext = new { isWebEnabled = false } }
        });
        return await StreamAsync(id, prompt, json, bearer, token, checkBeforeSend, sent, progress);
    }

    /// <summary>
    /// Sends the question and reads the answer as Copilot writes it. Each event of the stream is the whole conversation so
    /// far: an update counts no turn and holds the answer's text up to that moment, and the event that ends the turn counts
    /// one and holds the question and then the complete answer. So progress is given the newest text whole, never a piece
    /// to append, and never the question. Only the text returned is a complete answer.
    /// </summary>
    private async Task<string> StreamAsync(string id, string prompt, string json, string bearer, CancellationToken token,
        Action checkBeforeSend, Action sent, Action<string> progress)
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
            CheckStatus(response.StatusCode, created: false);
            if (response.Content.Headers.ContentType?.MediaType != "text/event-stream") throw new InvalidOperationException(InvalidReply);
            using var stream = await Network(() => response.Content.ReadAsStreamAsync(limit.Token), token);
            // Every update repeats the text so far, so a stream is far larger than its answer: about 500 times, for an
            // answer of 2,600 characters. The time limit, not this size, is what ends a long answer.
            var reader = new ServerSentEventReader(stream, 1_073_741_824, 4_194_304);
            Conversation newest = null;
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
                    if (newest?.id != id || newest.turnCount is not (null or 0 or 1)) throw new InvalidOperationException(InvalidReply);
                }
                string text = Answer(newest, prompt, complete: false);
                if (text == null || text == shown) continue;
                shown = text;
                progress?.Invoke(text);
            }
            // The stream has no closing event. A turn is complete when the stream ends after the event that counts the turn,
            // which holds the question and then the answer. One that ends on an update was cut short: what it showed is
            // not an answer.
            if (newest?.turnCount != 1) throw new InvalidOperationException(Interrupted);
            if (newest.messages is not { Length: >= 2 }) throw new InvalidOperationException(InvalidReply);
            return Answer(newest, prompt, complete: true) ?? throw new InvalidOperationException(InvalidReply);
        }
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

    private static void CheckStatus(HttpStatusCode status, bool created)
    {
        if (status == HttpStatusCode.Unauthorized) throw new GrantRefusedException();
        if (status != HttpStatusCode.OK && !(created && status == HttpStatusCode.Created))
            throw new InvalidOperationException(status switch
            {
                HttpStatusCode.Forbidden => "Microsoft Copilot denied access. Ask your administrator to check Work IQ access for this account.",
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
            using var response = await http.SendAsync(request, token);
            token.ThrowIfCancellationRequested();
            CheckStatus(response.StatusCode, created: true);
            return JsonSerializer.Deserialize<Conversation>(await response.Content.ReadAsByteArrayAsync(token));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new InvalidOperationException(TooLong); }
        catch (HttpRequestException) { throw new InvalidOperationException(Unreachable); }
        catch (JsonException) { throw new InvalidOperationException(InvalidReply); }
    }
}

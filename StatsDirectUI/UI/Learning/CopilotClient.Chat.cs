using System;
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

    private sealed record Message(string text);
    private sealed record Conversation(string id, int? turnCount, Message[] messages);

    private async Task<string> ChatAsync(string prompt, string bearer, CancellationToken token, Action checkBeforeSend, Action sent)
    {
        // Only the caller knows which history and documents are still permitted. Never carry a remote
        // conversation forward, even for a follow-up in the same pane.
        var created = await PostAsync(Conversations, "{}", bearer, token, checkBeforeSend, null);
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
        var reply = await PostAsync(Conversations + "/" + Uri.EscapeDataString(id) + "/chat", json, bearer, token, checkBeforeSend, sent);
        // Work IQ can label both the echoed question and the answer as a response message.
        string text = reply?.messages is { Length: > 0 } messages ? messages[^1]?.text : null;
        if (reply?.id != id || reply.turnCount is not (null or 1) || string.IsNullOrWhiteSpace(text) || text == prompt)
            throw new InvalidOperationException(InvalidReply);
        return text;
    }

    private async Task<Conversation> PostAsync(string url, string body, string bearer, CancellationToken token,
        Action checkBeforeSend, Action sent)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        // Keep the caller's UI context for both callbacks. Only a dispatched chat contains user data.
        token.ThrowIfCancellationRequested();
        checkBeforeSend();
        token.ThrowIfCancellationRequested();
        try
        {
            var pending = http.SendAsync(request, token);
            sent?.Invoke();
            using var response = await pending;
            token.ThrowIfCancellationRequested();
            if (response.StatusCode == HttpStatusCode.Unauthorized) throw new GrantRefusedException();
            if (response.StatusCode != HttpStatusCode.OK && !(url == Conversations && response.StatusCode == HttpStatusCode.Created))
                throw new InvalidOperationException(response.StatusCode switch
                {
                    HttpStatusCode.Forbidden => "Microsoft Copilot denied access. Ask your administrator to check Work IQ access for this account.",
                    HttpStatusCode.TooManyRequests => "Microsoft Copilot is busy. Try again later.",
                    HttpStatusCode.RequestEntityTooLarge => "The question and its context are too long for Microsoft Copilot.",
                    _ => "Microsoft Copilot could not complete this request. Try again later."
                });
            return JsonSerializer.Deserialize<Conversation>(await response.Content.ReadAsByteArrayAsync(token));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new InvalidOperationException("Microsoft Copilot took too long to respond. Try again later.");
        }
        catch (HttpRequestException)
        {
            throw new InvalidOperationException("Could not reach Microsoft Copilot. Check your connection and try again.");
        }
        catch (JsonException) { throw new InvalidOperationException(InvalidReply); }
    }
}

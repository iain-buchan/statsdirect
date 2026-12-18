using StatsDirect.UI.Learning;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class Program
{
    /// <summary>
    /// A response body that arrives in the given pieces. Before each piece the test can hold the stream back, so that
    /// what the program shows part-way through an answer is checked without depending on timing. After the last piece the
    /// stream ends, or fails if the test gave it a failure.
    /// </summary>
    private sealed class PacedStream(IReadOnlyList<byte[]> pieces, Func<int, CancellationToken, Task> before = null, Exception failure = null) : Stream
    {
        private int next, offset;
        internal int Delivered => next;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            while (next < pieces.Count && pieces[next].Length == 0) next++;
            // The hook decides whether a stopped reader still gets the piece: a real network can deliver one late.
            if (offset == 0 && before != null) await before(next, token);
            else token.ThrowIfCancellationRequested();
            if (next >= pieces.Count) return failure != null ? throw failure : 0;
            var piece = pieces[next];
            int count = Math.Min(buffer.Length, piece.Length - offset);
            piece.AsMemory(offset, count).CopyTo(buffer);
            offset += count;
            if (offset == piece.Length) { next++; offset = 0; }
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int at, int count, CancellationToken token) => ReadAsync(buffer.AsMemory(at, count), token).AsTask();
        public override int Read(byte[] buffer, int at, int count) => ReadAsync(buffer.AsMemory(at, count)).AsTask().GetAwaiter().GetResult();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long at, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int at, int count) => throw new NotSupportedException();
    }

    /// <summary>A 200 text/event-stream response with the given body.</summary>
    private static HttpResponseMessage EventStream(Stream body)
    {
        var content = new StreamContent(body, 4096);
        content.Headers.ContentType = new MediaTypeHeaderValue("text/event-stream");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    /// <summary>The same, with each event as one piece and no waiting.</summary>
    private static HttpResponseMessage EventStream(IEnumerable<string> events) =>
        EventStream(new PacedStream([.. events.Select(Encoding.UTF8.GetBytes)]));

    /// <summary>The bytes of a stream cut every so many bytes, wherever that falls: inside a character, a line or an event.</summary>
    private static List<byte[]> Cut(IEnumerable<string> events, int every)
    {
        byte[] all = Encoding.UTF8.GetBytes(string.Concat(events));
        var pieces = new List<byte[]>();
        for (int at = 0; at < all.Length; at += every) pieces.Add(all[at..Math.Min(all.Length, at + every)]);
        return pieces;
    }

    // Claude sends its text as it is, not escaped, so a read can end inside a character.
    private static readonly JsonSerializerOptions Unescaped = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static string ClaudeEvent(string type, object data) =>
        $"event: {type}\ndata: {JsonSerializer.Serialize(data, Unescaped)}\n\n";

    /// <summary>
    /// The events of an Anthropic Messages stream for a message written as its non-streamed JSON: type, role, stop_reason and
    /// content blocks of type and text. Text arrives a few characters at a time, never half a character. A thinking block's
    /// text arrives as thinking, with a signature, as the service sends it.
    /// </summary>
    private static List<string> ClaudeEvents(JsonNode message, int characters = 5)
    {
        var events = new List<string>
        {
            ClaudeEvent("message_start", new
            {
                type = "message_start",
                message = new { id = "msg_synthetic", type = message.S("type"), role = message.S("role"), content = Array.Empty<object>(), model = "claude-synthetic", stop_reason = (string)null }
            })
        };
        int index = 0;
        foreach (var block in message.A("content"))
        {
            string kind = block.S("type"), text = block.S("text") ?? "";
            object start = kind switch
            {
                "text" => new { type = kind, text = "" },
                "thinking" => new { type = kind, thinking = "", signature = "" },
                "redacted_thinking" => new { type = kind, data = "c3ludGhldGlj" },
                _ => new { type = kind, id = "toolu_synthetic", name = "synthetic", input = new { } }
            };
            events.Add(ClaudeEvent("content_block_start", new { type = "content_block_start", index, content_block = start }));
            if (index == 0) events.Add(ClaudeEvent("ping", new { type = "ping" }));
            var runes = text.EnumerateRunes().Select(rune => rune.ToString()).ToArray();
            for (int at = 0; at < runes.Length; at += characters)
            {
                string piece = string.Concat(runes.Skip(at).Take(characters));
                object delta = kind switch
                {
                    "text" => new { type = "text_delta", text = piece },
                    "thinking" => new { type = "thinking_delta", thinking = piece },
                    _ => new { type = "input_json_delta", partial_json = piece }
                };
                events.Add(ClaudeEvent("content_block_delta", new { type = "content_block_delta", index, delta }));
            }
            if (kind == "thinking")
                events.Add(ClaudeEvent("content_block_delta", new { type = "content_block_delta", index, delta = new { type = "signature_delta", signature = "c2lnbmF0dXJl" } }));
            events.Add(ClaudeEvent("content_block_stop", new { type = "content_block_stop", index }));
            index++;
        }
        events.Add(ClaudeEvent("message_delta", new { type = "message_delta", delta = new { stop_reason = message.S("stop_reason"), stop_sequence = (string)null }, usage = new { output_tokens = 15 } }));
        events.Add(ClaudeEvent("message_stop", new { type = "message_stop" }));
        return events;
    }

    /// <summary>The same, for an answer that is one block of text.</summary>
    private static List<string> ClaudeEvents(string text, string stop = "end_turn", int characters = 5) => ClaudeEvents(new JsonObject
    {
        ["type"] = "message", ["role"] = "assistant", ["stop_reason"] = stop,
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text })
    }, characters);

    private static string CopilotEvent(int number, string id, int turnCount, string title, params (string Id, string Text)[] messages) =>
        "data: " + JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["id"] = id, ["agentId"] = null, ["createdDateTime"] = "2026-12-18T12:00:00.0000000Z", ["displayName"] = title,
            ["state"] = "active", ["turnCount"] = turnCount,
            ["messages"] = messages.Select(message => new Dictionary<string, object>
            {
                ["@odata.type"] = "#microsoft.graph.copilotConversationResponseMessage", ["id"] = message.Id, ["text"] = message.Text,
                ["createdDateTime"] = "2026-12-18T12:00:00.0000000Z", ["adaptiveCards"] = Array.Empty<object>(), ["attributions"] = Array.Empty<object>()
            }).ToArray()
        }) + $"\nid:{number}\n\n";

    /// <summary>One event as the service sent them on 18 December 2026: a data line alone, CRLF, no title on an update.</summary>
    private static string CopilotUpdate(string id, int turnCount, string title, params (string Id, string Text)[] messages)
    {
        string documented = CopilotEvent(0, id, turnCount, title, messages);
        return documented[..documented.LastIndexOf("\nid:", StringComparison.Ordinal)] + "\r\n\r\n";
    }

    /// <summary>
    /// The events of a Work IQ chatOverStream reply. Each update holds the answer's whole text so far, a few characters
    /// longer each time, under the title "Intermediate Conversation Update" and with no turn counted. One update has no
    /// message at all. The last event counts the turn and holds the question and then the complete answer.
    /// </summary>
    private static List<string> CopilotEvents(string id, string prompt, string answer, int characters = 5, bool complete = true)
    {
        const string update = "Intermediate Conversation Update";
        var events = new List<string>();
        int number = 0;
        var runes = answer.EnumerateRunes().Select(rune => rune.ToString()).ToArray();
        for (int end = Math.Min(characters, runes.Length); ; end = Math.Min(end + characters, runes.Length))
        {
            events.Add(CopilotEvent(++number, id, 0, update, ("answer", string.Concat(runes.Take(end)))));
            if (number == 1) events.Add(CopilotEvent(++number, id, 0, update));
            if (end >= runes.Length) break;
        }
        if (complete) events.Add(CopilotEvent(++number, id, 1, prompt, ("question", prompt), ("answer", answer)));
        return events;
    }
}

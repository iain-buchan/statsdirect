using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// Replies from Claude and Microsoft Copilot as they are written. Nothing here reaches a service: the streams are synthetic,
// and a check holds each one back so that it looks at the program between two pieces, not at a moment that timing chose.
internal static partial class Program
{
    private const string ClaudeInterrupted = "The connection to Claude was lost before the reply was complete. Try again.";
    private const string ClaudeLimit = "Claude reached its response limit. Ask for a shorter answer or share less material.";
    private const string ClaudeDeclined = "Claude declined this request.";
    private const string ClaudeBusy = "Claude is busy. Try again later.";
    private const string ClaudeUnusable = "Claude did not return a usable response.";
    private const string ClaudeTooLong = "Claude took too long to respond. Try again later.";
    private const string CopilotInterrupted = "The connection to Microsoft Copilot was lost before the reply was complete. Try again.";
    private const string CopilotUnusable = "Microsoft Copilot did not return a usable reply.";
    private const string CopilotTooLong = "Microsoft Copilot took too long to respond. Try again later.";
    private const string StoppedLine = "[Reply stopped before completion.]";
    // Events before the first answer text: Claude's thinking, and the question that Copilot may repeat.
    private const int ClaudeLead = 7, CopilotLead = 1;
    // Words of a stream, of the question or of Claude's thinking. None is ever part of an answer.
    private static readonly string[] NotAnswerText =
        ["STREAM_QUESTION", "THINKING_NOT_SHOWN", "Answer the last question", "content_block", "text_delta", "message_start", "turnCount", "@odata", "data:", "event:"];

    /// <summary>Lets a paced reply through a piece at a time.</summary>
    private sealed class Pace
    {
        private int allowed;
        private TaskCompletionSource moved = New();
        private static TaskCompletionSource New() => new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>False for a network that goes on delivering to a reader that has stopped listening.</summary>
        internal bool HonoursStop = true;
        /// <summary>The piece that the reader is waiting for, or -1 while it is not waiting.</summary>
        internal int Waiting { get; private set; } = -1;

        internal Pace(bool held) => allowed = held ? 0 : int.MaxValue;

        internal void Allow(int pieces)
        {
            allowed = pieces;
            var old = moved;
            moved = New();
            old.SetResult();
        }
        internal void AllowAll() => Allow(int.MaxValue);

        internal async Task Before(int piece, CancellationToken token)
        {
            while (piece >= allowed)
            {
                Waiting = piece;
                var wait = moved.Task;
                if (HonoursStop) await wait.WaitAsync(token);
                else await wait;
            }
            Waiting = -1;
            if (HonoursStop) token.ThrowIfCancellationRequested();
        }
    }

    /// <summary>One synthetic answer and how its stream is served.</summary>
    private sealed class Streamed(bool held = true)
    {
        internal readonly Pace Pace = new(held);
        /// <summary>The events, given the conversation and the question as the service received them.</summary>
        internal Func<string, string, List<string>> Events;
        /// <summary>Bytes in each piece, wherever that cuts. Zero serves each event as one piece.</summary>
        internal int Every;
        /// <summary>How the stream fails after its last piece, instead of ending.</summary>
        internal Exception Failure;
        internal int Pieces { get; private set; }
        internal bool Served { get; private set; }

        internal HttpResponseMessage Serve(string conversation, string question)
        {
            var events = Events(conversation, question);
            List<byte[]> pieces = Every > 0 ? Cut(events, Every) : [.. events.Select(Encoding.UTF8.GetBytes)];
            Pieces = pieces.Count;
            Served = true;
            return EventStream(new PacedStream(pieces, Pace.Before, Failure));
        }
    }

    /// <summary>
    /// Claude's events for an answer that grows through the given texts, each a continuation of the one before: thinking
    /// first, then one event for each text. Without its end, the stream stops after the last text.
    /// </summary>
    private static List<string> ClaudeSteps(IReadOnlyList<string> texts, bool complete = true, string stop = "end_turn")
    {
        static object Delta(int index, object delta) => new { type = "content_block_delta", index, delta };
        var events = new List<string>
        {
            ClaudeEvent("message_start", new { type = "message_start", message = new { id = "msg_synthetic", type = "message", role = "assistant", content = Array.Empty<object>(), model = "claude-synthetic", stop_reason = (string)null } }),
            ClaudeEvent("content_block_start", new { type = "content_block_start", index = 0, content_block = new { type = "thinking", thinking = "", signature = "" } }),
            ClaudeEvent("ping", new { type = "ping" }),
            ClaudeEvent("content_block_delta", Delta(0, new { type = "thinking_delta", thinking = "THINKING_NOT_SHOWN the user asks about a difference" })),
            ClaudeEvent("content_block_delta", Delta(0, new { type = "signature_delta", signature = "c2lnbmF0dXJl" })),
            ClaudeEvent("content_block_stop", new { type = "content_block_stop", index = 0 }),
            ClaudeEvent("content_block_start", new { type = "content_block_start", index = 1, content_block = new { type = "text", text = "" } })
        };
        string previous = "";
        foreach (string text in texts)
        {
            events.Add(ClaudeEvent("content_block_delta", Delta(1, new { type = "text_delta", text = text[previous.Length..] })));
            previous = text;
        }
        if (!complete) return events;
        events.Add(ClaudeEvent("content_block_stop", new { type = "content_block_stop", index = 1 }));
        events.Add(ClaudeEvent("message_delta", new { type = "message_delta", delta = new { stop_reason = stop, stop_sequence = (string)null }, usage = new { output_tokens = 15 } }));
        events.Add(ClaudeEvent("message_stop", new { type = "message_stop" }));
        return events;
    }

    /// <summary>
    /// Copilot's events for an answer that is shown through the given texts: first the question alone, then one update for
    /// each text, whole each time, and at the end the event that counts the turn, with the question and the answer.
    /// </summary>
    private static List<string> CopilotSteps(string conversation, string question, IReadOnlyList<string> texts, bool complete = true)
    {
        var events = new List<string> { CopilotUpdate(conversation, 0, "", ("question", question)) };
        foreach (string text in texts) events.Add(CopilotUpdate(conversation, 0, "", ("answer", text)));
        if (complete) events.Add(CopilotUpdate(conversation, 1, question[..Math.Min(40, question.Length)], ("question", question), ("answer", texts[^1])));
        return events;
    }

    /// <summary>The real Copilot connection over an in-memory Work IQ: a sign-in that grants Ada, and replies that a check paces.</summary>
    private sealed class CopilotWire
    {
        internal readonly List<string> Prompts = [];
        internal Streamed Next;
        private int created;

        internal CopilotClient Connect(string tenant, string client, string storage, TimeSpan? replyLimit = null) =>
            new(tenant, client, storage, new CopilotHttp(Respond), (_, _, token) =>
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult(new CopilotClient.Grant(tenant, Ada.UserId, Ada.Email, [CopilotClient.Scope], "SYNTHETIC_TOKEN", "SYNTHETIC_CACHE"u8.ToArray()));
            })
            { ReplyLimit = replyLimit ?? TimeSpan.FromMinutes(3) };

        private async Task<HttpResponseMessage> Respond(HttpRequestMessage request, CancellationToken token)
        {
            await Task.Yield();
            const string endpoint = "https://workiq.svc.cloud.microsoft/rest/conversations";
            string url = request.RequestUri!.AbsoluteUri, body = await request.Content.ReadAsStringAsync(token);
            if (request.Method != HttpMethod.Post || request.Headers.Authorization?.ToString() != "Bearer SYNTHETIC_TOKEN") throw new Exception("Unexpected Work IQ request.");
            if (url == endpoint)
                return new(HttpStatusCode.Created) { Content = new StringContent(JsonSerializer.Serialize(new { id = $"wire-{++created}", turnCount = 0 })) };
            if (url != $"{endpoint}/wire-{created}/chatOverStream") throw new Exception("Unexpected Work IQ address.");
            string question = JsonNode.Parse(body)["message"].S("text");
            Prompts.Add(question);
            if (Next is { } next)
            {
                Next = null;
                return next.Serve($"wire-{created}", question);
            }
            return EventStream(CopilotSteps($"wire-{created}", question, ["Synthetic", "Synthetic Copilot reply."]));
        }
    }

    private static int Count(string text, string word)
    {
        int count = 0;
        for (int at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + word.Length, StringComparison.Ordinal)) count++;
        return count;
    }

    private static async Task Until(Func<Task<bool>> yes, string label, int ms = 15000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        bool met = await yes();
        while (!met && DateTime.UtcNow < until)
        {
            await Task.Delay(30);
            met = await yes();
        }
        Check(met, label);
    }

    private static async Task TestStreaming(frmMain main)
    {
        await TestEventReader();
        await TestStreamFixtures();
        await TestClaudeStreamTransport();
        await TestCopilotStreamTransport();
        try
        {
            await TestStreamedAssistants(main, claude: true);
            await TestStreamedAssistants(main, claude: false);
        }
        finally { typeof(frmMain).GetField("learning", Members)!.SetValue(main, null); }
    }

    private static async Task TestEventReader()
    {
        static async Task<List<(string, string)>> Read(byte[] bytes, int every, long streamLimit = 1_000_000, int eventLimit = 100_000)
        {
            var pieces = new List<byte[]>();
            for (int at = 0; at < bytes.Length; at += every) pieces.Add(bytes[at..Math.Min(bytes.Length, at + every)]);
            var reader = new ServerSentEventReader(new PacedStream(pieces), streamLimit, eventLimit);
            var all = new List<(string, string)>();
            while (await reader.ReadAsync(CancellationToken.None) is { } events) all.AddRange(events.Select(item => (item.Name, item.Data)));
            return all;
        }
        static async Task<bool> Refused(byte[] bytes, long streamLimit = 1_000_000, int eventLimit = 100_000)
        {
            try { await Read(bytes, 5, streamLimit, eventLimit); }
            catch (InvalidDataException) { return true; }
            return false;
        }

        byte[] stream = Encoding.UTF8.GetBytes(
            "\uFEFF: a comment\nevent: first\ndata: {\"a\":\"é😀\"}\n\ndata: one\ndata:two\r\n\r\nretry: 5\nevent:third\rdata: x\r\r\n\n\ndata: unfinished");
        var expected = new[] { ("first", "{\"a\":\"é😀\"}"), ("", "one\ntwo"), ("third", "x") };
        bool same = true;
        for (int every = 1; every <= 40; every++) same &= (await Read(stream, every)).SequenceEqual(expected);
        Check(same, "events are read alike however the bytes arrive: inside a character, a line end or an event, with LF, CRLF or CR");
        Check((await Read(stream, 1)).All(item => item.Item2 != "unfinished"), "an event without its blank line is not an event when the stream ends");
        Check(await Refused([.. "data: "u8, 0xC3, 0x28, .. "\n\n"u8]), "text that is not UTF-8 is refused, not guessed");
        Check(await Refused(Encoding.UTF8.GetBytes("data: " + new string('x', 200) + "\n\n"), eventLimit: 100)
            && await Refused(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("data: x\n\n", 30))), streamLimit: 100), "an event or a stream beyond its limit is refused");
    }

    // The shared fixtures: every case through the real connection code, with the bytes arriving in pieces of nine sizes.
    private static async Task TestStreamFixtures()
    {
        var document = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Streams", "streams.json")));
        string prompt = document.S("prompt"), conversation = document.S("conversation");
        byte[] body = null;
        int every = 0;
        HttpResponseMessage Stream() => EventStream(new PacedStream(Cut([Encoding.UTF8.GetString(body)], every)));
        using var claude = new ClaudeClient(new ClaudeHttp(async (_, _) => { await Task.Yield(); return Stream(); }));
        string tenant = Guid.NewGuid().ToString();
        using var copilot = new CopilotClient(tenant, Guid.NewGuid().ToString(), Path.Combine(root, "Stream fixtures"), new CopilotHttp(async (request, _) =>
        {
            await Task.Yield();
            return request.RequestUri!.AbsolutePath.EndsWith("/chatOverStream", StringComparison.Ordinal) ? Stream()
                : new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent(JsonSerializer.Serialize(new { id = conversation, turnCount = 0 })) };
        }), (_, _, _) => Task.FromResult(new CopilotClient.Grant(tenant, "synthetic-account", "worker@example.org", [CopilotClient.Scope], "SYNTHETIC_TOKEN", "SYNTHETIC_CACHE"u8.ToArray())));
        Check(await copilot.SignInAsync(true, false, CancellationToken.None), "the synthetic Copilot account signs in for the fixtures");

        var cases = document.A("cases");
        Check(cases.Count(item => item.S("provider") == "claude") >= 12 && cases.Count(item => item.S("provider") == "copilot") >= 12, "the fixtures hold cases for both services");
        foreach (var item in cases)
        {
            string name = item.S("name"), result = item.S("result"), text = item.S("text"), received = item.S("received");
            bool isClaude = item.S("provider") == "claude";
            var never = item.A("never").Select(word => word.GetValue<string>()).Concat(["SYNTHETIC_QUESTION", "\"type\"", "turnCount"]).ToArray();
            var states = item["states"] is JsonArray list ? list.Select(state => state.GetValue<string>()).ToArray() : null;
            string expected = result switch
            {
                "complete" => null,
                "interrupted" => isClaude ? ClaudeInterrupted : CopilotInterrupted,
                "limit" => ClaudeLimit,
                "declined" => ClaudeDeclined,
                "busy" => ClaudeBusy,
                "unusable" => isClaude ? ClaudeUnusable : CopilotUnusable,
                _ => throw new Exception("Unknown result in the fixtures: " + result)
            };
            body = Encoding.UTF8.GetBytes(item.S("stream"));
            bool early = false;
            foreach (int size in new[] { 1, 2, 3, 5, 7, 13, 64, 1000, int.MaxValue })
            {
                every = size;
                var shown = new List<string>();
                string answer = null, failure = null;
                try
                {
                    answer = isClaude
                        ? await claude.AskAsync(ClaudeFixture.Key, "claude-synthetic-1", "Synthetic instructions.", prompt, CancellationToken.None, () => { }, null, shown.Add)
                        : await copilot.AskAsync(prompt, CancellationToken.None, () => { }, null, shown.Add);
                }
                catch (InvalidOperationException ex) { failure = ex.Message; }
                string at = $"{name}, {(size == int.MaxValue ? "all at once" : size + " bytes at a time")}: ";
                if (failure != expected) throw new Exception(at + "ended as \"" + (failure ?? "a complete reply") + "\".");
                if (expected == null && answer != text) throw new Exception(at + "the complete reply is not the text of the stream.");
                if (shown.Any(state => never.Any(state.Contains))) throw new Exception(at + "words that are not answer text were shown.");
                if (Enumerable.Range(1, Math.Max(0, shown.Count - 1)).Any(i => shown[i] == shown[i - 1])) throw new Exception(at + "the same text was given twice.");
                var visible = shown;
                if (item.B("withdrawn") && shown.Count > 0)
                {
                    if (shown[^1].Length != 0) throw new Exception(at + "what was shown of a refused reply was not taken back.");
                    visible = shown[..^1];
                }
                if (states != null ? visible.Any(state => !states.Contains(state)) : visible.Any(state => state.Length == 0 || !(expected == null ? text : received).StartsWith(state, StringComparison.Ordinal)))
                    throw new Exception(at + "a text was shown that the stream did not hold.");
                if (expected == null && (shown.Count == 0 || shown[^1] != text)) throw new Exception(at + "the last text shown is not the complete reply.");
                if (result == "limit" && (shown.Count == 0 || shown[^1] != received)) throw new Exception(at + "the words before the limit were not all shown.");
                early |= size == 1 && visible.Count > 1;
            }
            Check(early || received.Length == 0 && expected != null, "fixture " + name + ": " + (expected == null ? "complete" : result)
                + " at every read size, with text shown before the end and never words from outside the answer");
        }
    }

    private static async Task TestClaudeStreamTransport()
    {
        const string model = "claude-sonnet-y", instructions = "Synthetic instructions.", question = "STREAM_QUESTION synthetic?";
        string key = ClaudeFixture.Key;
        Streamed next = null;
        ClaudeClient Connect(TimeSpan limit) => new(new ClaudeHttp(async (_, _) => { await Task.Yield(); return next.Serve(null, question); })) { ReplyLimit = limit };
        using var client = Connect(TimeSpan.FromMinutes(10));
        var shown = new List<string>();
        Task<string> Ask(ClaudeClient with, CancellationToken token = default, Action<string> progress = null) =>
            with.AskAsync(key, model, instructions, question, token, () => { }, null, progress ?? shown.Add);
        string[] steps = ["STREAM_ONE The first", "STREAM_ONE The first words. STREAM_TWO More", "STREAM_ONE The first words. STREAM_TWO More words – α 😀."];
        Streamed Held() => next = new Streamed { Events = (_, _) => ClaudeSteps(steps) };

        var reply = Held();
        var asking = Ask(client);
        await Wait(() => reply.Served, "the question reaches the synthetic Claude");
        reply.Pace.Allow(ClaudeLead);
        await Wait(() => reply.Pace.Waiting == ClaudeLead, "Claude's thinking has arrived");
        Check(shown.Count == 0 && !asking.IsCompleted, "Claude's thinking is not given out as answer text");
        reply.Pace.Allow(ClaudeLead + 1);
        await Wait(() => shown.Count == 1, "Claude's first words are given out");
        Check(shown[0] == steps[0] && !asking.IsCompleted && reply.Pace.Waiting == ClaudeLead + 1, "they are given out while the stream is still open, before any more has arrived");
        reply.Pace.Allow(ClaudeLead + 2);
        await Wait(() => shown.Count == 2, "Claude's next words are given out");
        Check(shown[1] == steps[1], "each addition is given as the whole text so far, with nothing repeated");
        reply.Pace.Allow(reply.Pieces - 1);
        await Wait(() => reply.Pace.Waiting == reply.Pieces - 1, "everything but Claude's last event has arrived");
        Check(shown[^1] == steps[2] && !asking.IsCompleted, "with every word received the reply is not complete until Claude ends it");
        reply.Pace.AllowAll();
        Check(await asking == steps[2] && shown.SequenceEqual(steps), "the complete reply is the text of the stream, each state given once");

        shown.Clear();
        reply = Held();
        using (var stop = new CancellationTokenSource())
        {
            asking = Ask(client, stop.Token);
            await Wait(() => reply.Served, "a second question reaches the synthetic Claude");
            reply.Pace.Allow(ClaudeLead + 1);
            await Wait(() => shown.Count == 1, "words arrive before Stop");
            var clock = Stopwatch.StartNew();
            stop.Cancel();
            bool cancelled = false;
            try { await asking; }
            catch (OperationCanceledException) { cancelled = true; }
            long took = clock.ElapsedMilliseconds;
            reply.Pace.AllowAll();
            await Task.Delay(100);
            Check(cancelled && took < 1000 && shown.Count == 1, "Stop ends Claude's reply at once and nothing more is given out");
        }

        shown.Clear();
        reply = Held();
        reply.Pace.HonoursStop = false;
        using (var stop = new CancellationTokenSource())
        {
            asking = Ask(client, stop.Token);
            await Wait(() => reply.Served, "a third question reaches the synthetic Claude");
            reply.Pace.Allow(ClaudeLead + 1);
            await Wait(() => shown.Count == 1, "words arrive before Stop on a slow network");
            stop.Cancel();
            await Task.Delay(100);
            reply.Pace.AllowAll();
            bool cancelled = false;
            try { await asking; }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && shown.Count == 1, "words that the network delivers after Stop are not given out");
        }

        next = new Streamed(held: false) { Events = (_, _) => ClaudeSteps(steps) };
        Exception thrown = null;
        try { await Ask(client, progress: _ => throw new InvalidOperationException("Policy changed.")); }
        catch (Exception ex) { thrown = ex; }
        Check(thrown is InvalidOperationException { Message: "Policy changed." } and not ClaudeConnectionException,
            "a check that refuses an addition ends the reply with its own message, not as a lost connection");

        shown.Clear();
        next = new Streamed(held: false) { Events = (_, _) => ClaudeSteps(steps[..2], complete: false), Failure = new IOException("PRIVATE_NETWORK_DETAIL") };
        string message = null;
        try { await Ask(client); }
        catch (ClaudeConnectionException ex) { message = ex.Message; }
        Check(message == ClaudeInterrupted && shown.SequenceEqual(steps[..2]), "a connection lost part-way is reported as lost, after what arrived was given out");

        using (var quick = Connect(TimeSpan.FromMilliseconds(1500)))
        {
            shown.Clear();
            reply = Held();
            var late = Ask(quick);
            await Wait(() => reply.Served, "a question reaches a Claude that will be too slow");
            reply.Pace.Allow(ClaudeLead + 1);
            message = null;
            try { await late; }
            catch (ClaudeConnectionException ex) { message = ex.Message; }
            Check(message == ClaudeTooLong && shown.Count <= 1, "a reply that outlasts the time limit ends as too slow, not as stopped by the user");
        }

        string longText = string.Join("\n", Enumerable.Range(1, 3000).Select(i => $"Line {i}: α β γ – café 😀 \"quoted\" \\ backslash"));
        foreach (int every in new[] { 7, 4093 })
        {
            int states = 0;
            bool continued = true;
            string previous = "";
            next = new Streamed(held: false) { Events = (_, _) => ClaudeEvents(longText, characters: 14), Every = every };
            string answer = await Ask(client, progress: text =>
            {
                continued &= text.Length > previous.Length && text.StartsWith(previous, StringComparison.Ordinal);
                previous = text;
                states++;
            });
            Check(answer == longText && previous == longText && continued && states > 100,
                $"a long Claude reply read {every} bytes at a time is whole, and each of its {states} states continued the one before");
        }

        shown.Clear();
        next = new Streamed(held: false) { Events = (_, _) => ClaudeSteps(["Your key is " + key[..20], "Your key is " + key[..40], "Your key is " + key + " and more"]) };
        message = null;
        try { await Ask(client); }
        catch (InvalidOperationException ex) { message = ex.Message; }
        Check(message == ClaudeUnusable && shown.Count > 0 && shown.All(text => !text.Contains(key[..12])), "a key that Claude repeats is not given out, whole or in part");
    }

    private static async Task TestCopilotStreamTransport()
    {
        const string question = "STREAM_QUESTION synthetic?";
        var wire = new CopilotWire();
        string tenant = Guid.NewGuid().ToString(), registration = Guid.NewGuid().ToString(), folder = Path.Combine(root, "Copilot stream client");
        using var client = wire.Connect(tenant, registration, folder);
        Check(await client.SignInAsync(true, false, CancellationToken.None), "the synthetic Copilot account signs in");
        var shown = new List<string>();
        Task<string> Ask(CopilotClient with, CancellationToken token = default, Action<string> progress = null) =>
            with.AskAsync(question, token, () => { }, null, progress ?? shown.Add);
        string[] steps = ["STREAM_ONE The first", "STREAM_ONE The first words. STREAM_TWO More", "STREAM_ONE The first words. STREAM_TWO More words – α 😀."];
        Streamed Held() => wire.Next = new Streamed { Events = (id, prompt) => CopilotSteps(id, prompt, steps) };

        var reply = Held();
        var asking = Ask(client);
        await Wait(() => reply.Served, "the question reaches the synthetic Copilot");
        reply.Pace.Allow(CopilotLead);
        await Wait(() => reply.Pace.Waiting == CopilotLead, "Copilot's copy of the question has arrived");
        Check(shown.Count == 0 && !asking.IsCompleted, "the question that Copilot repeats is not given out as answer text");
        reply.Pace.Allow(CopilotLead + 1);
        await Wait(() => shown.Count == 1, "Copilot's first words are given out");
        Check(shown[0] == steps[0] && !asking.IsCompleted && reply.Pace.Waiting == CopilotLead + 1, "they are given out while the stream is still open, before any more has arrived");
        reply.Pace.Allow(CopilotLead + 2);
        await Wait(() => shown.Count == 2, "Copilot's next update is given out");
        Check(shown[1] == steps[1], "an update replaces the text so far: nothing is added to it twice");
        reply.Pace.Allow(reply.Pieces);
        await Wait(() => reply.Pace.Waiting == reply.Pieces, "Copilot's closing event has arrived and the stream is still open");
        Check(shown[^1] == steps[2] && !asking.IsCompleted, "with the closing event received the reply is not complete until the stream ends");
        reply.Pace.AllowAll();
        Check(await asking == steps[2] && shown.SequenceEqual(steps), "the complete reply is the closing event's answer, each state given once");

        shown.Clear();
        reply = Held();
        using (var stop = new CancellationTokenSource())
        {
            asking = Ask(client, stop.Token);
            await Wait(() => reply.Served, "a second question reaches the synthetic Copilot");
            reply.Pace.Allow(CopilotLead + 1);
            await Wait(() => shown.Count == 1, "words arrive before Stop");
            var clock = Stopwatch.StartNew();
            stop.Cancel();
            bool cancelled = false;
            try { await asking; }
            catch (OperationCanceledException) { cancelled = true; }
            long took = clock.ElapsedMilliseconds;
            reply.Pace.AllowAll();
            await Task.Delay(100);
            Check(cancelled && took < 1000 && shown.Count == 1, "Stop ends Copilot's reply at once and nothing more is given out");
        }

        shown.Clear();
        reply = Held();
        reply.Pace.HonoursStop = false;
        using (var stop = new CancellationTokenSource())
        {
            asking = Ask(client, stop.Token);
            await Wait(() => reply.Served, "a third question reaches the synthetic Copilot");
            reply.Pace.Allow(CopilotLead + 1);
            await Wait(() => shown.Count == 1, "words arrive before Stop on a slow network");
            stop.Cancel();
            await Task.Delay(100);
            reply.Pace.AllowAll();
            bool cancelled = false;
            try { await asking; }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && shown.Count == 1, "updates that the network delivers after Stop are not given out");
        }

        wire.Next = new Streamed(held: false) { Events = (id, prompt) => CopilotSteps(id, prompt, steps) };
        Exception thrown = null;
        try { await Ask(client, progress: _ => throw new InvalidOperationException("Policy changed.")); }
        catch (Exception ex) { thrown = ex; }
        Check(thrown is InvalidOperationException { Message: "Policy changed." }, "a check that refuses an update ends the reply with its own message, not as a lost connection");

        shown.Clear();
        wire.Next = new Streamed(held: false) { Events = (id, prompt) => CopilotSteps(id, prompt, steps[..2], complete: false), Failure = new IOException("PRIVATE_NETWORK_DETAIL") };
        string message = null;
        try { await Ask(client); }
        catch (InvalidOperationException ex) { message = ex.Message; }
        Check(message == CopilotInterrupted && shown.SequenceEqual(steps[..2]), "a connection lost part-way is reported as lost, after what arrived was given out");

        using (var quick = wire.Connect(tenant, registration, folder, TimeSpan.FromMilliseconds(1500)))
        {
            Check(await quick.SignInAsync(false, false, CancellationToken.None), "the saved synthetic sign-in is restored");
            shown.Clear();
            reply = Held();
            var late = Ask(quick);
            await Wait(() => reply.Served, "a question reaches a Copilot that will be too slow");
            reply.Pace.Allow(CopilotLead + 1);
            message = null;
            try { await late; }
            catch (InvalidOperationException ex) { message = ex.Message; }
            Check(message == CopilotTooLong && shown.Count <= 1, "a reply that outlasts the time limit ends as too slow, not as stopped by the user");
        }

        string longText = string.Join("\n", Enumerable.Range(1, 150).Select(i => $"Line {i}: α β γ – café 😀 <b> \"quoted\" \\ backslash"));
        foreach (int every in new[] { 7, 4089 })
        {
            int states = 0;
            bool continued = true;
            string previous = "";
            wire.Next = new Streamed(held: false) { Events = (id, prompt) => CopilotEvents(id, prompt, longText, characters: 20), Every = every };
            string answer = await Ask(client, progress: text =>
            {
                continued &= text.Length > previous.Length && text.StartsWith(previous, StringComparison.Ordinal);
                previous = text;
                states++;
            });
            Check(answer == longText && previous == longText && continued && states > 100,
                $"a long Copilot reply, every update repeating the text so far, read {every} bytes at a time is whole and never doubled ({states} states)");
        }
    }

    /// <summary>What one assistant kept of a reply.</summary>
    private sealed record Kept(string Text, bool Incomplete);

    /// <summary>One of the four places where an answer is shown.</summary>
    private abstract class StreamSurface(string name)
    {
        internal readonly string Name = name;
        /// <summary>True where R code is folded under Suggested R code and a stopped reply is marked incomplete.</summary>
        internal abstract bool Folds { get; }
        /// <summary>The text kept of a reply that stopped after this much: the line saying so is a paragraph of its own.</summary>
        internal string StoppedText(string partial) => partial + "\n\n" + StoppedLine;
        internal abstract Task Open();
        internal abstract Task Send(string question);
        internal abstract Task Stop();
        internal abstract Task Finished();
        internal abstract Task<bool> Busy();
        /// <summary>The reply in progress as the page shows it: text (what is in view), all (with what is folded), buttons, enabled, folds, open, loose. Null without one.</summary>
        internal abstract Task<JsonNode> Partial();
        /// <summary>The page: partial, all (the conversation's text), and of the last reply buttons, enabled, run, folds, open,
        /// stoppedShown (the line that says the reply stopped is a paragraph of its own, in view) and stoppedInCode (it is inside code).</summary>
        internal abstract Task<JsonNode> Page();
        internal abstract Kept Last(string marker);
        internal abstract Task<string> Status();
    }

    private sealed class PaneSurface(string name, Func<Task<ScriptAIPane>> open) : StreamSurface(name)
    {
        private Task sending = Task.CompletedTask;
        internal ScriptAIPane Pane { get; private set; }
        internal override bool Folds => true;
        internal override async Task Open() => Pane = await open();
        internal override Task Send(string question)
        {
            Pane.Composer.Text = question;
            sending = Pane.SendAsync();
            return Task.CompletedTask;
        }
        internal override Task Stop()
        {
            var stop = (Button)Field(Pane, "stop");
            if (!stop.CanSelect) throw new Exception("Stop is not offered in " + Name + ".");
            stop.PerformClick();
            return Task.CompletedTask;
        }
        internal override async Task Finished()
        {
            await sending.WaitAsync(TimeSpan.FromSeconds(30));
            await Pane.Transcript.SettledAsync();
        }
        internal override Task<bool> Busy() => Task.FromResult((Button)Field(Pane, "stop") is { Visible: true, Enabled: true }
            && ((Control)Field(Pane, "replyActivity")).Visible && !Pane.Send.Visible);
        private async Task<JsonNode> Script(string code) => JsonNode.Parse(await Pane.Transcript.Browser.CoreWebView2.ExecuteScriptAsync(code));
        internal override Task<JsonNode> Partial() => Script("""
            (() => {
                const reply = document.querySelector('.message.assistant.partial');
                if (!reply) return null;
                const body = reply.querySelector('.body'), buttons = [...reply.querySelectorAll('[data-code]')], folds = [...reply.querySelectorAll('details.r-code-disclosure')];
                return { text: body.innerText, all: body.textContent, buttons: buttons.length, enabled: buttons.filter(button => !button.disabled).length,
                    folds: folds.length, open: folds.filter(fold => fold.open).length,
                    loose: [...reply.querySelectorAll('.code-block')].filter(block => !block.closest('details.r-code-disclosure')).length };
            })()
            """);
        internal override Task<JsonNode> Page() => Script("""
            (() => {
                const replies = [...document.querySelectorAll('.message.assistant:not(.partial)')], last = replies.at(-1);
                const buttons = last ? [...last.querySelectorAll('[data-code]')] : [], folds = last ? [...last.querySelectorAll('details.r-code-disclosure')] : [];
                return { partial: !!document.querySelector('.message.assistant.partial'),
                    all: [...document.querySelectorAll('.message')].map(message => message.textContent).join('\n'),
                    buttons: buttons.length, enabled: buttons.filter(button => !button.disabled).length,
                    run: buttons.filter(button => !button.disabled && (button.dataset.code === 'run' || button.dataset.code === 'run-all')).length,
                    copy: buttons.filter(button => !button.disabled && button.dataset.code === 'copy').length,
                    folds: folds.length, open: folds.filter(fold => fold.open).length,
                    stoppedShown: !!last && [...last.querySelectorAll('p')].some(p => p.textContent.trim() === '[Reply stopped before completion.]' && !p.closest('details')),
                    stoppedInCode: !!last && [...last.querySelectorAll('pre')].some(pre => pre.textContent.includes('Reply stopped before completion')) };
            })()
            """);
        internal override Kept Last(string marker)
        {
            var kept = ((JsonArray)Field(Field(Pane, "chat"), "Messages")).LastOrDefault(row => row.S("role") == "assistant" && row.S("text").Contains(marker));
            return kept == null ? null : new Kept(kept.S("text"), kept.B("incomplete"));
        }
        internal override Task<string> Status() => Task.FromResult(((Label)Field(Pane, "status")).Text);
    }

    private sealed class LearningSurface(LearningService service) : StreamSurface("Learning")
    {
        internal LearningView View { get; private set; }
        internal override bool Folds => false;
        internal override async Task Open()
        {
            service.Show(false);
            View = service.View;
            await View.Ready.Task.WaitAsync(TimeSpan.FromSeconds(40));
            await JS(View, "document.querySelector('[data-lesson=precision]').click()");
            View.SourceId = "__none__";
        }
        internal override async Task Send(string question) =>
            await JS(View, "document.getElementById('question').value=" + JsonSerializer.Serialize(question) + ";document.getElementById('send').click()");
        internal override async Task Stop() => await JS(View, "document.getElementById('stop').click()");
        internal override async Task Finished()
        {
            var until = DateTime.UtcNow.AddSeconds(30);
            while (Field(service, "requestId") != null && DateTime.UtcNow < until) await Task.Delay(30);
            if (Field(service, "requestId") != null) throw new Exception("Learning did not finish the reply.");
            await Task.Delay(150);
        }
        internal override async Task<bool> Busy() =>
            (await JS(View, "!!document.getElementById('stop')&&!!document.getElementById('streamedReply')")).GetValue<bool>();
        internal override Task<JsonNode> Partial() => JS(View, """
            (() => {
                const reply = document.getElementById('streamedReply');
                if (!reply) return null;
                const body = reply.querySelector('.message-body'), buttons = [...reply.querySelectorAll('button[data-code]')];
                return { text: body.innerText, all: body.textContent, buttons: buttons.length, enabled: buttons.filter(button => !button.disabled).length,
                    folds: 0, open: 0, loose: reply.querySelectorAll('.code-block').length };
            })()
            """);
        internal override Task<JsonNode> Page() => JS(View, """
            (() => {
                const last = [...document.querySelectorAll('#messages article.message:not(.user):not(#streamedReply)')].at(-1);
                return { partial: !!document.getElementById('streamedReply'), all: document.getElementById('messages')?.textContent ?? '', run: 0,
                    stoppedShown: !!last && [...last.querySelectorAll('.message-body p')].some(p => p.textContent.trim() === '[Reply stopped before completion.]'),
                    stoppedInCode: !!last && [...last.querySelectorAll('pre')].some(pre => pre.textContent.includes('Reply stopped before completion')) };
            })()
            """);
        internal override Kept Last(string marker)
        {
            var kept = service.State.A("conversation").LastOrDefault(row => row.S("role") == "assistant" && row.S("text").Contains(marker));
            return kept == null ? null : new Kept(kept.S("text"), false);
        }
        internal override async Task<string> Status() => (await JS(View, "document.getElementById('notice').textContent")).GetValue<string>();
    }

    /// <summary>One service, as the checks of a place need it.</summary>
    private sealed class StreamedService
    {
        internal string Name, Interrupted;
        internal int Lead;
        internal Action<Streamed> Next;
        /// <summary>The events of an answer shown through the given texts, with or without the end of the reply.</summary>
        internal Func<IReadOnlyList<string>, bool, Func<string, string, List<string>>> Steps;
        /// <summary>The pieces that hold everything but the end of the reply.</summary>
        internal Func<Streamed, int> BeforeEnd;
        internal int After(int step) => Lead + step + 1;
    }

    private static async Task TestStreamedAssistants(frmMain main, bool claude)
    {
        var anthropic = claude ? new ClaudeFixture("claude-streams") : null;
        var microsoft = claude ? null : new CopilotFixture("copilot-streams");
        var wire = new CopilotWire();
        if (microsoft != null) microsoft.Connection = (tenant, client, storage) => wire.Connect(tenant, client, storage);
        var provider = new StreamedService
        {
            Name = claude ? "Claude" : "Microsoft Copilot",
            Interrupted = claude ? ClaudeInterrupted : CopilotInterrupted,
            Lead = claude ? ClaudeLead : CopilotLead,
            Next = reply => { if (claude) anthropic.Next = reply; else wire.Next = reply; },
            Steps = (texts, complete) =>
            {
                Func<string, string, List<string>> events = claude ? (_, _) => ClaudeSteps(texts, complete) : (id, prompt) => CopilotSteps(id, prompt, texts, complete);
                return events;
            },
            BeforeEnd = reply => claude ? reply.Pieces - 1 : reply.Pieces
        };
        void SetLevel(AISecurityLevel level) { if (claude) anthropic.Level = level; else microsoft.Level = level; }
        using var service = UseService(main, provider.Name + " streams Learning", anthropic?.Start() ?? microsoft.Start(), anthropic?.Pages ?? microsoft.Pages);
        var tutor = service.Tutor;
        frmSpreadsheetGear grid = null;
        frmScript script = null;
        frmReportWebView report = null;
        try
        {
            await service.ChangeProviderAsync(claude ? AIProvider.Claude : AIProvider.MicrosoftCopilot);
            if (claude) await tutor.ConnectClaudeAsync(ClaudeFixture.Key, CancellationToken.None);
            else await service.SignInAsync(main);
            Check(tutor.Connected && tutor.Provider == (claude ? AIProvider.Claude : AIProvider.MicrosoftCopilot), "the synthetic " + provider.Name + " account is connected for streamed replies");

            grid = (frmSpreadsheetGear)main.CreateGrid("Streaming workbook");
            grid.LoadLearningExample(new JsonArray(new JsonObject { ["title"] = "Before", ["values"] = new JsonArray(312, 242, 340, 388) }));
            var workbook = (WorkbookView)Field(grid, "workbookView");
            void Select(string address) => WithWorksheet(workbook, sheet => { workbook.RangeSelection = sheet.Cells[address]; return true; });
            Select("A2:A3");
            script = service.OpenScript("stream_values <- c(1, 2, 3)\n", "Streaming script", false);
            report = (frmReportWebView)main.CreateReport();
            await report.LearningReport.Ready.WaitAsync(TimeSpan.FromSeconds(40));
            await report.LearningReport.AppendAsync("<p>Synthetic result 4.2</p>", "Synthetic result", "TUnpaired", 0);

            ScriptAIPane Current() => (ScriptAIPane)Field(service, "ai");
            var worksheet = new PaneSurface("Worksheet AI Assist", async () =>
            {
                var pane = Current() is { IsOpen: true, WorksheetMode: true } open && main.ActiveMdiChild == grid ? open : await OpenWorksheetAssistant(main, service, grid);
                Select("A2:A3");
                pane.ShareWorkbook.Checked = true;
                pane.Acknowledge.Checked = true;
                return pane;
            });
            async Task<ScriptAIPane> Beside(StatsDirectForm document, Action show)
            {
                document.Activate();
                show();
                var pane = Current();
                await pane.Transcript.SettledAsync().WaitAsync(TimeSpan.FromSeconds(40));
                pane.ShareScript.Checked = true;
                pane.ShareWorkbook.Checked = false;
                pane.Acknowledge.Checked = true;
                return pane;
            }
            var scriptAI = new PaneSurface("Script AI", () => Beside(script, () => service.ShowScriptAI(script)));
            var reportAI = new PaneSurface("Report AI", () => Beside(report, () => service.ShowReportAI(report)));
            var learning = new LearningSurface(service);

            await CheckStreamedSurface(provider, worksheet, 1);
            await CheckStreamedChanges(provider, worksheet, tutor, Select, SetLevel, async () =>
            {
                // Another key for Claude. For Copilot the account signs out, and then in again for the checks that follow.
                if (claude) await tutor.ConnectClaudeAsync(ClaudeFixture.Second, CancellationToken.None);
                else await tutor.SignOutAsync();
            }, async () => { if (!claude) await service.SignInAsync(main); });
            if (claude) await CheckClaudeEndings(provider, worksheet);
            else await CheckCopilotRewrite(provider, worksheet);
            await CheckLongStreamedReply(provider, worksheet);
            if (claude) await CheckStreamScrolling(provider, worksheet);

            // The worksheet assistant reads a report only after its own question is answered Yes. A result added to that
            // report while the answer arrives ends the reply: the report is no longer the one that was approved.
            string inWorksheet = provider.Name + " in Worksheet AI Assist: ";
            await worksheet.Open();
            report.Activate();
            await Wait(() => main.ActiveMdiChild == report && worksheet.Pane.WorksheetMode && service.Sharing.Accepts([grid.Id()]),
                inWorksheet + "a report is in front while the workbook stays shared");
            await AskAboutReport(worksheet.Pane, "Please interpret the report results for STREAM_REPORT_QUESTION.", report.Text,
                inWorksheet + "the assistant asks before it reads the report");
            var changed = new Streamed { Events = provider.Steps(["STREAM_REPORT The first sentence.", "STREAM_REPORT The first sentence. STREAM_LATE_REPORT must never be shown."], true) };
            provider.Next(changed);
            await ClickWorksheetAction(worksheet.Pane, "yes");
            await Wait(() => changed.Served, inWorksheet + "after Yes the question about the report reaches the synthetic service");
            changed.Pace.Allow(provider.After(0));
            await Until(async () => (await worksheet.Partial())?.S("all").Contains("STREAM_REPORT") == true, inWorksheet + "words about the report are shown");
            await report.LearningReport.AppendAsync("<p>Another synthetic result</p>", "Added while the answer arrives", "TUnpaired", 0);
            changed.Pace.Allow(provider.After(1));
            await Wait(() => Field(worksheet.Pane, "pending") == null, inWorksheet + "the reply ends when the report has changed");
            changed.Pace.AllowAll();
            await Task.Delay(250);
            await worksheet.Pane.Transcript.SettledAsync();
            var afterReport = await worksheet.Page();
            Check(!afterReport.B("partial") && !afterReport.S("all").Contains("STREAM_LATE_REPORT") && worksheet.Last("STREAM_REPORT") is null or { Incomplete: true }
                && (await worksheet.Status()).StartsWith("The report or its sharing changed.", StringComparison.Ordinal),
                inWorksheet + "a report that changed stops the reply before another word is shown, and says that the report changed");

            await CheckStreamedSurface(provider, scriptAI, 2);
            await CheckStreamedSurface(provider, reportAI, 3);
            // The assistant moves to another document while the answer about the report arrives, and the network goes on delivering.
            await reportAI.Open();
            var left = new Streamed { Events = provider.Steps(["STREAM_DOC The first sentence.", "STREAM_DOC The first sentence. STREAM_LATE_DOC must never be shown."], true) };
            left.Pace.HonoursStop = false;
            provider.Next(left);
            await reportAI.Send("STREAM_QUESTION about a report that is left?");
            await Wait(() => left.Served, provider.Name + " in Report AI: the question about a report that is left reaches the synthetic service");
            left.Pace.Allow(provider.After(0));
            await Until(async () => (await reportAI.Partial())?.S("all").Contains("STREAM_DOC") == true, provider.Name + " in Report AI: words are shown before the assistant moves to another document");
            await scriptAI.Open();
            await Task.Delay(150);
            left.Pace.AllowAll();
            await reportAI.Finished();
            await Task.Delay(250);
            var elsewhere = await scriptAI.Page();
            Check(!elsewhere.B("partial") && !elsewhere.S("all").Contains("STREAM_DOC") && !elsewhere.S("all").Contains("STREAM_LATE_DOC") && !await scriptAI.Busy(),
                provider.Name + " in Script AI: an answer that was arriving for another document is stopped when the assistant moves, and none of it appears here");
            await reportAI.Open();
            var back = await reportAI.Page();
            Check(!back.B("partial") && !back.S("all").Contains("STREAM_LATE_DOC") && reportAI.Last("STREAM_DOC") is null or { Incomplete: true },
                provider.Name + " in Report AI: back at the report, nothing that arrived after the move is shown and no complete reply is kept");

            await CheckStreamedSurface(provider, learning, 4, async reply =>
            {
                // Learning shows code where the reply has it. While the reply arrives its Copy and Open in R are off, and the
                // program itself still refuses a request to open code from a reply that it does not hold yet.
                var arriving = await learning.Partial();
                int documents = main.MdiChildren.Length;
                await JS(learning.View, "document.querySelectorAll('#streamedReply button[data-code]').forEach(button => button.click())");
                await Task.Delay(300);
                Check(arriving.I("buttons") >= 2 && arriving.I("enabled") == 0 && await learning.Status() != LearningService.ReplyStillArriving && main.MdiChildren.Length == documents,
                    provider.Name + " in Learning: Copy and Open in R are off on a reply that is still arriving");
                await JS(learning.View, "(() => { const button = document.querySelector('#streamedReply button[data-code=r]'); button.disabled = false; button.click(); button.disabled = true; })()");
                await Until(async () => await learning.Status() == LearningService.ReplyStillArriving, provider.Name + " in Learning: asked all the same, the program does not open code from a reply that is still arriving");
                Check(main.MdiChildren.Length == documents, provider.Name + " in Learning: no script is opened from an unfinished reply");
            });
            if (claude) await CheckLearningFollowing(provider, learning);
        }
        finally
        {
            foreach (var document in new StatsDirectForm[] { report, script, grid })
                if (document is { IsDisposed: false }) CloseTestDocument(document);
        }
    }

    // In one place: text is shown before the reply is complete, R code is folded and inactive on the way, the complete reply
    // is exactly what was sent, and a reply that is stopped, cut off or ends early is kept only as incomplete.
    private static async Task CheckStreamedSurface(StreamedService p, StreamSurface s, int n, Func<Streamed, Task> withUnfinishedCode = null)
    {
        string tag = p.Name + " in " + s.Name;
        await s.Open();
        async Task<Streamed> Ask(Streamed reply, string about)
        {
            p.Next(reply);
            await s.Send($"STREAM_QUESTION{n} about {about}?");
            await Wait(() => reply.Served, $"{tag}: the question about {about} reaches the synthetic service");
            return reply;
        }
        async Task<JsonNode> Shows(Streamed reply, int pieces, string words, string label)
        {
            reply.Pace.Allow(pieces);
            await Until(async () => (await s.Partial())?.S("all").Contains(words) == true, $"{tag}: {label}");
            return await s.Partial();
        }

        const string sentence = "The mean difference is −4.2, α = 0.05 😀.";
        string first = $"STREAM_A{n} {sentence}";
        string inside = first + $"\n\n```r\nstream_b{n} <- c(1, 2";
        string closed = first + $"\n\n```r\nstream_b{n} <- c(1, 2, 3)\nmean(stream_b{n})\n```\n\nSTREAM_C{n} Check";
        string whole = closed + " the differences – café.";
        var reply = await Ask(new Streamed { Events = p.Steps([first, inside, closed, whole], true) }, "a paired difference");
        var shown = await Shows(reply, p.After(0), "STREAM_A" + n, "the first words are shown while the reply is still arriving");
        Check(shown.S("text").Contains(sentence) && NotAnswerText.All(word => !shown.S("all").Contains(word)),
            $"{tag}: the words shown are the answer's own, with no question, thinking or stream text");
        Check(reply.Pace.Waiting == p.After(0) && await s.Busy() && s.Last("STREAM_A" + n) == null,
            $"{tag}: the reply is still in progress, Stop is offered and nothing is kept as an answer yet");

        shown = await Shows(reply, p.After(1), $"stream_b{n} <- c(1, 2", "an R block that is still being written has arrived");
        if (s.Folds)
            Check(shown.I("enabled") == 0 && shown.I("folds") == 1 && shown.I("open") == 0 && shown.I("loose") == 0 && !shown.S("text").Contains("stream_b" + n),
                $"{tag}: the unfinished R code is folded under Suggested R code and has no action");
        if (withUnfinishedCode != null) await withUnfinishedCode(reply);

        shown = await Shows(reply, p.After(2), "STREAM_C" + n, "the R block is finished while the reply goes on");
        if (s.Folds)
            Check(shown.I("buttons") >= 2 && shown.I("enabled") == 0 && shown.I("folds") == 1 && shown.I("open") == 0 && shown.I("loose") == 0,
                $"{tag}: a finished R block in an unfinished reply stays folded with every R action off");

        int end = p.BeforeEnd(reply);
        reply.Pace.Allow(end);
        await Wait(() => reply.Pace.Waiting == end, $"{tag}: every word has been received and only the end of the reply is awaited");
        await Until(async () => (await s.Partial())?.S("all").Contains("café.") == true, $"{tag}: every word is shown");
        shown = await s.Partial();
        Check(await s.Busy() && s.Last("STREAM_A" + n) == null && (!s.Folds || shown.I("enabled") == 0),
            $"{tag}: with every word shown the reply is not complete, or its code usable, until the service ends it");
        reply.Pace.AllowAll();
        await s.Finished();
        await Wait(() => s.Last("STREAM_A" + n) != null, $"{tag}: the complete reply is kept");
        var page = await s.Page();
        Check(s.Last("STREAM_A" + n) is { Incomplete: false } complete && complete.Text == whole, $"{tag}: the complete reply is exactly the text that was sent");
        Check(!page.B("partial") && Count(page.S("all"), "STREAM_A" + n) == 1 && Count(page.S("all"), "STREAM_C" + n) == 1 && !await s.Busy(),
            $"{tag}: the complete reply is shown once and the reply in progress is gone");
        if (s.Folds)
            Check(page.I("buttons") >= 2 && page.I("enabled") == page.I("buttons") && page.I("folds") == 1 && page.I("open") == 0,
                $"{tag}: the complete reply's R code is folded, with its actions on");

        string begun = $"STREAM_STOP{n} Use this first.\n\n```r\nstream_stop{n} <- 1\n```\n\nThen";
        reply = await Ask(new Streamed { Events = p.Steps([begun, begun + $" STREAM_LATE{n} must never be shown."], true) }, "stopping");
        await Shows(reply, p.After(0), "STREAM_STOP" + n, "words are shown before Stop");
        var clock = Stopwatch.StartNew();
        await s.Stop();
        await s.Finished();
        long took = clock.ElapsedMilliseconds;
        reply.Pace.AllowAll();
        await Wait(() => s.Last("STREAM_STOP" + n) != null, $"{tag}: what had arrived before Stop is kept");
        await Task.Delay(250);
        page = await s.Page();
        var kept = s.Last("STREAM_STOP" + n);
        Check(took < 3000 && !page.B("partial") && !page.S("all").Contains("STREAM_LATE" + n) && !await s.Busy(),
            $"{tag}: Stop ends the reply promptly and nothing that arrives afterwards is shown");
        Check(kept.Text == s.StoppedText(begun) && kept.Incomplete == s.Folds && page.I("run") == 0,
            $"{tag}: the stopped reply is kept as incomplete, with a line saying so, and its code is not run from here");
        Check(page.B("stoppedShown") && !page.B("stoppedInCode"),
            $"{tag}: a reply stopped in the middle of a paragraph shows the line saying so as a paragraph of its own");

        // Stopped in the middle of a list item: the line is not drawn inside the item.
        string listed = $"STREAM_LIST{n} Steps:\n\n1. Read the data.\n2. Fit the model and";
        reply = await Ask(new Streamed { Events = p.Steps([listed, listed + $" STREAM_LATE_LIST{n} must never be shown."], true) }, "stopping inside a list");
        await Shows(reply, p.After(0), "STREAM_LIST" + n, "a list is shown before Stop");
        await s.Stop();
        await s.Finished();
        reply.Pace.AllowAll();
        await Wait(() => s.Last("STREAM_LIST" + n) != null, $"{tag}: what had arrived before Stop inside a list is kept");
        await Task.Delay(250);
        page = await s.Page();
        kept = s.Last("STREAM_LIST" + n);
        Check(kept.Text == s.StoppedText(listed) && page.B("stoppedShown") && !page.S("all").Contains("STREAM_LATE_LIST" + n),
            $"{tag}: a reply stopped in the middle of a list item shows the line saying so as a paragraph of its own, after the list");

        // Stop inside R code that is still being written. The block is closed before the line that says the reply stopped, so
        // that the line is shown as text after the code, and the program reads the same block as the page shows.
        string cut = $"STREAM_CUT{n} Run this.\n\n```r\nstream_cut{n} <- c(1, 2";
        reply = await Ask(new Streamed { Events = p.Steps([cut, cut + $", 3)\n```\n\nSTREAM_LATE_CUT{n} must never be shown."], true) }, "stopping inside R code");
        await Shows(reply, p.After(0), "stream_cut" + n, "R code that is still being written is shown before Stop");
        await s.Stop();
        await s.Finished();
        reply.Pace.AllowAll();
        await Wait(() => s.Last("STREAM_CUT" + n) != null, $"{tag}: what had arrived before Stop inside R code is kept");
        await Task.Delay(250);
        page = await s.Page();
        kept = s.Last("STREAM_CUT" + n);
        Check(kept.Text == s.StoppedText(cut + "\n```") && kept.Incomplete == s.Folds && page.I("run") == 0 && !page.B("partial") && !page.S("all").Contains("STREAM_LATE_CUT" + n),
            $"{tag}: a reply stopped inside R code is kept with its block closed, as incomplete, and its code is not run from here");
        Check(page.B("stoppedShown") && !page.B("stoppedInCode")
            && StatsDirect.UI.WebReports.CompletedCodeBlocks.Read(kept.Text).SequenceEqual(new[] { $"stream_cut{n} <- c(1, 2" }),
            $"{tag}: the line saying the reply stopped is shown as text after the code, and the program reads the block the page shows");
        if (s.Folds)
            Check(page.I("folds") == 1 && page.I("open") == 0 && page.I("copy") >= 1 && page.I("run") == 0,
                $"{tag}: the block closed after Stop stays folded under Suggested R code, with Copy on and Run off");

        foreach (bool lost in new[] { true, false })
        {
            string mark = (lost ? "STREAM_LOST" : "STREAM_SHORT") + n;
            string part = lost ? mark + " Half an answer" : mark + $" Run this.\n\n```r\nstream_short{n} <- c(1, 2";
            // Each step extends the one before, as the service's text does.
            reply = new Streamed(held: false) { Events = p.Steps([mark + (lost ? " Half" : " Run"), part], false), Failure = lost ? new IOException("PRIVATE_NETWORK_DETAIL") : null };
            await Ask(reply, lost ? "a lost connection" : "a reply that ends early");
            await s.Finished();
            await Wait(() => s.Last(mark) != null, $"{tag}: what arrived before the {(lost ? "connection was lost" : "stream ended early")} is kept");
            await Task.Delay(150);
            kept = s.Last(mark);
            page = await s.Page();
            string status = await s.Status();
            Check(kept.Text == s.StoppedText(part + (lost ? "" : "\n```")) && kept.Incomplete == s.Folds && page.I("run") == 0 && !page.B("partial")
                && status.StartsWith(p.Interrupted, StringComparison.Ordinal) && !page.S("all").Contains("PRIVATE_NETWORK_DETAIL") && !status.Contains("PRIVATE_NETWORK_DETAIL"),
                $"{tag}: a {(lost ? "lost connection" : "stream that ends early")} keeps what arrived as an incomplete reply and says that the connection was lost");
            if (!lost)
                Check(page.B("stoppedShown") && !page.B("stoppedInCode") && (!s.Folds || page.I("folds") == 1 && page.I("open") == 0 && page.I("copy") >= 1),
                    $"{tag}: a stream that ends early inside R code has its block closed{(s.Folds ? ", folded, with Copy on and Run off" : "")}, and the line saying so after it");
        }
    }

    // Where the Learning conversation is while a reply arrives (the shared page, learning-v2.1.1): a question that is sent
    // brings it to its end from anywhere, it stays there when the box under it changes size, a reader who scrolls back keeps
    // the place and the selected text, and coming back to within 80 px of the end starts following again.
    private static async Task CheckLearningFollowing(StreamedService p, LearningSurface s)
    {
        string tag = p.Name + " in Learning: ";
        static double N(JsonNode node, string key) => node[key].GetValue<double>();
        async Task<JsonNode> Box() => await JS(s.View, """
            (() => {
                const box = document.getElementById('messages');
                return { top: box.scrollTop, height: box.clientHeight, gap: box.scrollHeight - box.clientHeight - box.scrollTop,
                    anchor: box.style.overflowAnchor, selected: String(getSelection()) };
            })()
            """);
        async Task<JsonNode> Back(int fromEnd)
        {
            await JS(s.View, $"(() => {{ const box = document.getElementById('messages'); box.scrollTop = box.scrollHeight - box.clientHeight - {fromEnd}; }})()");
            await Task.Delay(250);
            return await Box();
        }

        await s.Open();
        // A window of its own size, so that it can be made shorter and taller while a reply arrives.
        var window = (Form)s.View;
        var state = window.WindowState;
        var bounds = window.Bounds;
        window.WindowState = FormWindowState.Normal;
        window.Size = new Size(940, 720);
        await Task.Delay(400);
        string Part(int k) => string.Join("\n\n", Enumerable.Range(1, 6).Select(i => $"STREAM_F{k} paragraph {i}. " + string.Concat(Enumerable.Repeat("These words fill the line and wrap in a narrow conversation. ", 4)).TrimEnd()));
        string one = Part(1), two = one + "\n\n" + Part(2), three = two + "\n\n" + Part(3), whole = three + "\n\nSTREAM_F_END Done.";
        var reply = new Streamed { Events = p.Steps([one, two, three, whole], true) };
        p.Next(reply);

        var away = await Back(300);
        Check(Math.Abs(N(away, "gap") - 300) < 2 && away.S("anchor") == "", tag + "the reader has scrolled 300 px back from the end of a long conversation");
        await s.Send("STREAM_QUESTION about following a reply?");
        await Wait(() => reply.Served, tag + "the question sent from 300 px above the end reaches the synthetic service");
        var asked = await Box();
        Check(N(asked, "gap") < 1 && asked.S("anchor") == "none", tag + "a question sent from 300 px above the end brings the conversation to its end");

        reply.Pace.Allow(p.After(0));
        await Until(async () => (await s.Partial())?.S("all").Contains("STREAM_F1 paragraph 6") == true, tag + "the first paragraphs are shown");
        var first = await Box();
        Check(N(first, "gap") < 1, tag + "the conversation follows the first paragraphs of the reply");

        // The conversation box changes size with no new text: the window is made shorter, then taller again. On a desktop
        // where the window leaves the box no height to lose (GitHub's runner: about 30 px), the page is given a least height
        // for the box and then loses it, with the window as it was: the box becomes taller, then shorter again.
        // STATSDIRECT_LEARNING_BOX_BY_STYLE=1 takes that second route on any desktop.
        window.Height -= 130;
        await Task.Delay(500);
        var shorter = await Box();
        bool byWindow = Environment.GetEnvironmentVariable("STATSDIRECT_LEARNING_BOX_BY_STYLE") != "1" && N(shorter, "height") <= N(first, "height") - 15;
        JsonNode taller;
        if (byWindow)
        {
            Check(N(shorter, "gap") < 1,
                tag + $"the conversation stays at its end when its box becomes shorter (box {N(first, "height"):0} then {N(shorter, "height"):0} px, {N(shorter, "gap"):0.0} px from the end)");
            window.Height += 130;
            await Task.Delay(500);
            taller = await Box();
            Check(N(taller, "height") > N(shorter, "height") && N(taller, "gap") < 1, tag + "and when the box is taller again");
        }
        else
        {
            window.Height += 130;
            await Task.Delay(500);
            int least = (int)Math.Round(N(first, "height")) + 90;
            await JS(s.View, $"(() => {{ const rule = document.createElement('style'); rule.id = 'testBoxHeight'; rule.textContent = '#messages{{min-height:{least}px !important}}'; document.head.append(rule); }})()");
            await Task.Delay(500);
            taller = await Box();
            Check(N(taller, "height") >= N(first, "height") + 15 && N(taller, "gap") < 1,
                tag + $"the conversation stays at its end when its box becomes taller (box {N(first, "height"):0} then {N(taller, "height"):0} px, {N(taller, "gap"):0.0} px from the end)");
            await JS(s.View, "document.getElementById('testBoxHeight').remove()");
            await Task.Delay(500);
            shorter = await Box();
            Check(N(shorter, "height") <= N(taller, "height") - 15 && N(shorter, "gap") < 1,
                tag + $"and when the box is shorter again (box {N(shorter, "height"):0} px, {N(shorter, "gap"):0.0} px from the end)");
        }

        // A deliberate scroll back, with text selected: the place and the selection are kept while more arrives.
        var reading = await Back(300);
        await JS(s.View, "(() => { const range = document.createRange(); range.selectNodeContents(document.querySelector('#streamedReply .message-body p')); getSelection().removeAllRanges(); getSelection().addRange(range); })()");
        string selected = (await Box()).S("selected");
        reply.Pace.Allow(p.After(1));
        await Until(async () => (await s.Partial())?.S("all").Contains("STREAM_F2 paragraph 6") == true, tag + "more paragraphs arrive while the reader is scrolled back");
        var kept = await Box();
        Check(reading.S("anchor") == "" && Math.Abs(N(kept, "top") - N(reading, "top")) < 1 && N(kept, "gap") > 300 && selected.Contains("STREAM_F1 paragraph 1") && kept.S("selected") == selected,
            tag + "a reader who scrolled back keeps the place and the selected text while more of the reply arrives");

        // Back to within 80 px of the end, with nothing selected: the shared page takes that as the end and follows again.
        await JS(s.View, "getSelection().removeAllRanges()");
        var near = await Back(60);
        reply.Pace.Allow(p.After(2));
        await Until(async () => (await s.Partial())?.S("all").Contains("STREAM_F3 paragraph 6") == true, tag + "the next paragraphs arrive after the reader came back near the end");
        var resumed = await Box();
        Check(Math.Abs(N(near, "gap") - 60) < 2 && N(resumed, "gap") < 1 && resumed.S("anchor") == "none", tag + "60 px from the end the conversation follows the reply again");

        reply.Pace.AllowAll();
        await s.Finished();
        await Wait(() => s.Last("STREAM_F_END") != null, tag + "the complete reply is kept");
        await Task.Delay(250);
        var done = await Box();
        Check(s.Last("STREAM_F_END").Text == whole && N(done, "gap") < 1, tag + "the complete reply is exactly what was sent and the conversation is at its end");
        window.WindowState = state;
        if (state == FormWindowState.Normal) window.Bounds = bounds;
        string sizes = byWindow ? $"{N(shorter, "height"):0} px in the shorter window and {N(taller, "height"):0} px after it"
            : $"{N(taller, "height"):0} px with a least height and {N(shorter, "height"):0} px without it (the window did not change the box)";
        Console.WriteLine($"INFO {tag}the conversation box was {N(first, "height"):0} px, {sizes}; from the end {N(asked, "gap"):0.0}, {N(first, "gap"):0.0}, {N(shorter, "gap"):0.0}, {N(taller, "gap"):0.0}, {N(kept, "gap"):0.0} (scrolled back), {N(resumed, "gap"):0.0}, {N(done, "gap"):0.0} px");
    }

    // Changes while an answer arrives, in the worksheet assistant: a slow network, the account, the shared selection and the policy.
    private static async Task CheckStreamedChanges(StreamedService p, PaneSurface w, ChatGPTTutor tutor, Action<string> select, Action<AISecurityLevel> setLevel,
        Func<Task> changeAccount, Func<Task> restoreAccount)
    {
        string tag = p.Name + " in " + w.Name;
        async Task<Streamed> Begin(string mark, bool honoursStop = true)
        {
            await w.Open();
            string begun = mark + " The first sentence.";
            var reply = new Streamed { Events = p.Steps([begun, begun + " STREAM_LATE_" + mark + " must never be shown."], true) };
            reply.Pace.HonoursStop = honoursStop;
            p.Next(reply);
            await w.Send("STREAM_QUESTION for " + mark + "?");
            await Wait(() => reply.Served, $"{tag}: the question for {mark} reaches the synthetic service");
            reply.Pace.Allow(p.After(0));
            await Until(async () => (await w.Partial())?.S("all").Contains(mark) == true, $"{tag}: words for {mark} are shown");
            return reply;
        }
        async Task<bool> NothingLater(Streamed reply, string mark)
        {
            await w.Finished();
            reply.Pace.AllowAll();
            await Task.Delay(250);
            var page = await w.Page();
            return !page.B("partial") && !page.S("all").Contains("STREAM_LATE_" + mark) && w.Last("STREAM_LATE_" + mark) == null
                && w.Last(mark) is null or { Incomplete: true } && page.I("run") == 0;
        }

        var reply = await Begin("STREAM_DEAF", honoursStop: false);
        await w.Stop();
        await Task.Delay(150);
        reply.Pace.AllowAll();
        Check(await NothingLater(reply, "STREAM_DEAF") && w.Last("STREAM_DEAF")?.Text == w.StoppedText("STREAM_DEAF The first sentence."),
            $"{tag}: words that a slow network delivers after Stop are neither shown nor kept");

        reply = await Begin("STREAM_ACCOUNT");
        string recipient = tutor.Account.Recipient;
        await changeAccount();
        Check(await NothingLater(reply, "STREAM_ACCOUNT") && tutor.Account?.Recipient != recipient,
            $"{tag}: a change of account stops the reply, and nothing that arrives afterwards is shown or kept as complete");
        await restoreAccount();

        reply = await Begin("STREAM_RANGE");
        select("A3:A4");
        reply.Pace.Allow(p.After(1));
        Check(await NothingLater(reply, "STREAM_RANGE"), $"{tag}: a change of the shared selection stops the reply before another word is shown");
        select("A2:A3");

        reply = await Begin("STREAM_POLICY");
        setLevel(AISecurityLevel.DataSharingRestricted);
        reply.Pace.Allow(p.After(1));
        bool stopped = await NothingLater(reply, "STREAM_POLICY");
        setLevel(AISecurityLevel.Unrestricted);
        w.Pane.UpdateConnection();
        Check(stopped, $"{tag}: a policy that ends data sharing stops a reply to shared data before another word is shown");
    }

    private static async Task CheckClaudeEndings(StreamedService p, PaneSurface w)
    {
        string tag = p.Name + " in " + w.Name;
        await w.Open();
        const string begun = "STREAM_REFUSED The first sentence.";
        var reply = new Streamed { Events = (_, _) => ClaudeSteps([begun], stop: "refusal") };
        p.Next(reply);
        await w.Send("STREAM_QUESTION that is refused?");
        await Wait(() => reply.Served, $"{tag}: the question that is refused reaches the synthetic service");
        reply.Pace.Allow(p.After(0));
        await Until(async () => (await w.Partial())?.S("all").Contains("STREAM_REFUSED") == true, $"{tag}: words are shown before the refusal");
        reply.Pace.AllowAll();
        await w.Finished();
        var page = await w.Page();
        Check(!page.B("partial") && !page.S("all").Contains("STREAM_REFUSED") && w.Last("STREAM_REFUSED") == null && await w.Status() == ClaudeDeclined,
            $"{tag}: what a refused reply had begun to say is taken back, and only the refusal is reported");

        const string limited = "STREAM_LIMIT The first sentence. And its last words before the limit";
        reply = new Streamed(held: false) { Events = (_, _) => ClaudeSteps(["STREAM_LIMIT The first sentence.", limited], stop: "max_tokens") };
        p.Next(reply);
        await w.Send("STREAM_QUESTION that reaches the limit?");
        await Wait(() => reply.Served, $"{tag}: the question that reaches the limit reaches the synthetic service");
        await w.Finished();
        Check(w.Last("STREAM_LIMIT") is { Incomplete: true } cut && cut.Text == w.StoppedText(limited) && (await w.Status()).StartsWith(ClaudeLimit, StringComparison.Ordinal),
            $"{tag}: a reply cut off at the output limit keeps all its words as an incomplete reply and says why");

        reply = new Streamed(held: false)
        {
            Events = (_, _) => [.. ClaudeSteps(["STREAM_BUSY Half an answer"], complete: false),
                ClaudeEvent("error", new { type = "error", error = new { type = "overloaded_error", message = "PRIVATE_SERVER_DETAIL" } })]
        };
        p.Next(reply);
        await w.Send("STREAM_QUESTION to a busy service?");
        await Wait(() => reply.Served, $"{tag}: the question to a busy service reaches the synthetic service");
        await w.Finished();
        page = await w.Page();
        string status = await w.Status();
        Check(w.Last("STREAM_BUSY") is { Incomplete: true } && status.StartsWith(ClaudeBusy, StringComparison.Ordinal)
            && !status.Contains("PRIVATE_SERVER_DETAIL") && !page.S("all").Contains("PRIVATE_SERVER_DETAIL"),
            $"{tag}: an error inside the stream keeps what arrived as incomplete and reports a busy service without the service's own words");
    }

    private static async Task CheckCopilotRewrite(StreamedService p, PaneSurface w)
    {
        string tag = p.Name + " in " + w.Name;
        await w.Open();
        const string draft = "STREAM_DRAFT The mean differs by about four.", better = "STREAM_BETTER The mean difference is −4.2.";
        var reply = new Streamed { Events = p.Steps([draft, better, better + " It is unlikely to be chance alone."], true) };
        p.Next(reply);
        await w.Send("STREAM_QUESTION whose answer is reworded?");
        await Wait(() => reply.Served, $"{tag}: the question whose answer is reworded reaches the synthetic service");
        reply.Pace.Allow(p.After(0));
        await Until(async () => (await w.Partial())?.S("all").Contains("STREAM_DRAFT") == true, $"{tag}: Copilot's first wording is shown");
        reply.Pace.Allow(p.After(1));
        await Until(async () => (await w.Partial())?.S("all").Contains("STREAM_BETTER") == true, $"{tag}: Copilot's new wording is shown");
        Check(!(await w.Partial()).S("all").Contains("STREAM_DRAFT"), $"{tag}: an update that rewords the answer replaces what was shown, with nothing left over or doubled");
        reply.Pace.AllowAll();
        await w.Finished();
        var page = await w.Page();
        Check(w.Last("STREAM_BETTER") is { Incomplete: false } kept && kept.Text == better + " It is unlikely to be chance alone." && !page.S("all").Contains("STREAM_DRAFT"),
            $"{tag}: the complete reply is the last wording only");
    }

    private static async Task CheckLongStreamedReply(StreamedService p, PaneSurface w)
    {
        string tag = p.Name + " in " + w.Name;
        await w.Open();
        var lines = Enumerable.Range(1, 600).Select(i => i == 300 ? "```r\nstream_long <- c(1, 2, 3)\n```" : $"Long line {i}: α β γ – café 😀.").ToList();
        string text = "STREAM_LONG begins.\n\n" + string.Join("\n\n", lines) + "\n\nSTREAM_LONG_END";
        var steps = new List<string>();
        for (int end = 400; end < text.Length; end += 400) steps.Add(text[..(char.IsLowSurrogate(text[end]) ? end + 1 : end)]);
        steps.Add(text);
        var reply = new Streamed(held: false) { Events = p.Steps(steps, true), Every = 4093 };
        p.Next(reply);
        await w.Send("STREAM_QUESTION with a long answer?");
        await Wait(() => reply.Served, $"{tag}: the question with a long answer reaches the synthetic service");
        await w.Finished();
        var page = await w.Page();
        Check(w.Last("STREAM_LONG") is { Incomplete: false } kept && kept.Text == text && Count(page.S("all"), "STREAM_LONG_END") == 1
            && Count(page.S("all"), "Long line 599:") == 1 && page.I("folds") == 1 && !page.B("partial"),
            $"{tag}: a reply of {text.Length:N0} characters in {steps.Count} steps, its bytes cut inside characters and events, is kept whole and shown once");
    }

    // The worksheet, script and report assistants follow a reply only for a reader at the bottom: within 4 CSS pixels of it,
    // or where the last followed reply left them. StatsDirect for Mac's assistants take this as their reference.
    private static async Task CheckStreamScrolling(StreamedService p, PaneSurface w)
    {
        string tag = p.Name + " in " + w.Name;
        await w.Open();
        var pane = w.Pane;
        var page = pane.Transcript;
        string Lines(int last) => "STREAM_SCROLL begins.\n\n" + string.Join("\n\n", Enumerable.Range(1, last).Select(i => $"Scroll line {i}: a streamed explanation."));
        var steps = Enumerable.Range(0, 9).Select(i => Lines(70 + 3 * i)).ToList();
        var reply = new Streamed { Events = p.Steps(steps, true) };
        p.Next(reply);
        await w.Send("STREAM_QUESTION with an answer to scroll?");
        await Wait(() => reply.Served, $"{tag}: the question with an answer to scroll reaches the synthetic service");

        async Task<(double Top, double Gap, double Height)> Where()
        {
            var state = await page.StateAsync();
            double top = state.GetProperty("scrollTop").GetDouble(), height = state.GetProperty("clientHeight").GetDouble();
            return (top, state.GetProperty("scrollHeight").GetDouble() - height - top, height);
        }
        async Task<(double Top, double Gap, double Height)> Deliver(int step)
        {
            reply.Pace.Allow(p.After(step));
            await Until(async () => (await w.Partial())?.S("all").Contains($"Scroll line {70 + 3 * step}:") == true, $"{tag}: step {step + 1} of the scrolled answer is shown");
            await page.SettledAsync();
            return await Where();
        }
        // The reader's place, as near to so many pixels above the bottom as this display allows on the wanted side of 4.
        async Task<(double Top, double Gap, double Height)> Leave(double pixels, bool within)
        {
            var at = await Where();
            double bottom = at.Top + at.Gap;
            for (int tries = 0; tries < 12; tries++)
            {
                await page.Browser.CoreWebView2.ExecuteScriptAsync($"conversation.scrollTo({(bottom - pixels).ToString(System.Globalization.CultureInfo.InvariantCulture)})");
                at = await Where();
                if (within ? at.Gap <= 4 : at.Gap > 4) break;
                pixels += within ? -0.25 : 0.25;
            }
            return at;
        }

        var now = await Deliver(0);
        Check(now.Gap <= 4, $"{tag}: a new question and the reply to it are followed at the bottom");

        var left = await Leave(4, within: true);
        now = await Deliver(1);
        Check(left.Gap is > 3 and <= 4 && now.Gap <= 4 && now.Top > left.Top, $"{tag}: a reader {left.Gap:0.##} pixels above the bottom is at the bottom, and the reply is followed");

        left = await Leave(5, within: false);
        now = await Deliver(2);
        Check(left.Gap is > 4 and < 6 && now.Top == left.Top && now.Gap > 4, $"{tag}: a reader {left.Gap:0.##} pixels above the bottom is reading, and the reply does not move the page");

        Check(await page.ScrollToEndAsync(), $"{tag}: the reader returns to the bottom");
        left = await Where();
        now = await Deliver(3);
        Check(now.Gap <= 4 && now.Top > left.Top, $"{tag}: back at the bottom, the reply is followed again");

        left = await Leave(60, within: false);
        now = await Deliver(4);
        Check(left.Gap is > 55 and < 65 && now.Top == left.Top, $"{tag}: a short scroll back of {left.Gap:0} pixels is a reading position too: the assistants do not use the Learning tab's 80 pixels");

        Check(await page.ScrollToTextAsync("Scroll line 20:") && await page.SelectAsync("Scroll line 21: a streamed"), $"{tag}: the reader scrolls back and selects words");
        left = await Where();
        now = await Deliver(5);
        Check(now.Top == left.Top && await page.SelectionAsync() == "Scroll line 21: a streamed", $"{tag}: the reading position and the selected words stay while the reply grows");

        await page.Browser.CoreWebView2.ExecuteScriptAsync("getSelection().removeAllRanges()");
        Check(await page.ScrollToEndAsync(), $"{tag}: the reader lets go of the selection and returns to the bottom");
        left = await Where();
        now = await Deliver(6);
        Check(now.Gap <= 4 && now.Top > left.Top, $"{tag}: following resumes at the bottom");

        // A notice under the conversation shortens it. The reader has not moved, so the reply is still followed.
        var status = (Label)Field(pane, "status");
        string before = status.Text;
        var outer = (Panel)Field(pane, "viewport");
        async Task<string> Width() => await page.Browser.CoreWebView2.ExecuteScriptAsync("document.documentElement.clientWidth");
        string widthBefore = await Width();
        bool scrolledBefore = outer.VerticalScroll.Visible;
        status.Text = string.Join(" ", Enumerable.Repeat("A synthetic notice that takes room under the conversation.", 6));
        await Task.Delay(400);
        left = await Where();
        // In a short pane the notice brings the pane's own scroll bar, the conversation narrows and its lines wrap again.
        Console.WriteLine($"INFO {tag}: the notice took the conversation's height from {now.Height:0.##} to {left.Height:0.##} and its width from {widthBefore} to {await Width()}"
            + $" (pane scroll bar {scrolledBefore} then {outer.VerticalScroll.Visible}); top {now.Top:0.##} then {left.Top:0.##}, gap {now.Gap:0.##} then {left.Gap:0.##}");
        // How much room the notice takes depends on the size of the window. Whatever it takes, it must not move the reader.
        Check(left.Top >= now.Top && (left.Height < now.Height || outer.VerticalScroll.Visible), $"{tag}: a notice takes room under the conversation ({now.Height - left.Height:0} pixels of it) while the reader stays put");
        double beforeNotice = now.Top;
        now = await Deliver(7);
        Check(now.Gap <= 4 && now.Top > beforeNotice + 20, $"{tag}: the reply is still followed after the notice took room, because the reader had not moved");
        status.Text = before;

        reply.Pace.AllowAll();
        await w.Finished();
        Check(w.Last("STREAM_SCROLL") is { Incomplete: false } kept && kept.Text == steps[^1] && await page.EndInViewAsync(), $"{tag}: the scrolled reply completes whole, in view at the bottom");
    }
}

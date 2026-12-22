using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;

internal static partial class Program
{
    /// <summary>A streamed reply, kept as the service sent it with the time of each read, and handed on unchanged.</summary>
    private sealed class KeptStream(Stream source, string path, Action<MemoryStream> ended) : Stream
    {
        private readonly MemoryStream kept = new();
        private readonly StringBuilder reads = new("milliseconds\tbytes before\tbytes read\n");
        private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        private bool closed;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            int count = await source.ReadAsync(buffer, token);
            reads.Append(clock.ElapsedMilliseconds).Append('\t').Append(kept.Length).Append('\t').Append(count).Append('\n');
            kept.Write(buffer.Span[..count]);
            return count;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !closed)
            {
                closed = true;
                if (path != null)
                {
                    // A client that stops early leaves the rest of the real stream unread. The record takes the rest too.
                    long read = kept.Length;
                    try
                    {
                        Task.Run(async () =>
                        {
                            var rest = new byte[8192];
                            for (int count; (count = await source.ReadAsync(rest)) > 0;)
                            {
                                reads.Append(clock.ElapsedMilliseconds).Append('\t').Append(kept.Length).Append('\t').Append(count).Append("\tafter the client stopped\n");
                                kept.Write(rest, 0, count);
                            }
                        }).Wait(TimeSpan.FromSeconds(90));
                    }
                    catch (AggregateException) { }
                    if (kept.Length > read) reads.Append("the client stopped reading at byte ").Append(read).Append('\n');
                    File.WriteAllBytes(path + ".sse", kept.ToArray());
                    File.WriteAllText(path + ".reads.txt", reads.ToString());
                    // A reply counts only by what the client itself read.
                    kept.SetLength(read);
                }
                source.Dispose();
                ended?.Invoke(kept);
            }
            base.Dispose(disposing);
        }

        public override Task<int> ReadAsync(byte[] buffer, int at, int count, CancellationToken token) => ReadAsync(buffer.AsMemory(at, count), token).AsTask();
        public override int Read(byte[] buffer, int at, int count) => throw new NotSupportedException();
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

    /// <summary>
    /// Watches the replies that a real service streams. Requests, and so credentials, are never kept. With a folder, each
    /// stream is also written there exactly as it came (STATSDIRECT_LIVE_RAW=1), for one look at how a provider streams.
    /// </summary>
    private sealed class StreamWatch(string folder, string name, Action<MemoryStream> ended, CopilotLivePolicy copilot = null)
        : DelegatingHandler(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        private int count;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            // Keep the real CopilotClient so its continuation and disclosure checks run unchanged.
            // Refuse an excess POST synchronously, before handing it to the network.
            token.ThrowIfCancellationRequested();
            copilot?.BeforeRequest(request.Method, request.RequestUri);
            return WatchAsync(request, token);
        }

        private async Task<HttpResponseMessage> WatchAsync(HttpRequestMessage request, CancellationToken token)
        {
            var response = await base.SendAsync(request, token);
            if (request.Method != HttpMethod.Post || !response.IsSuccessStatusCode
                || response.Content.Headers.ContentType?.MediaType != "text/event-stream") return response;
            var stream = new KeptStream(await response.Content.ReadAsStreamAsync(token),
                folder == null ? null : Path.Combine(folder, $"{name}-stream-{++count}"), ended);
            var content = new StreamContent(stream, 4096);
            foreach (var header in response.Content.Headers) content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            response.Content = content;
            return response;
        }
    }

    // Read only the final event's last message. The in-memory stream reads complete synchronously.
    // Work IQ may repeat earlier questions and replies in each event of a follow-up.
    private static string CopilotStreamText(MemoryStream stream)
    {
        stream.Position = 0;
        var reader = new ServerSentEventReader(stream, 1_073_741_824, 4_194_304);
        string last = null;
        while (reader.ReadAsync(CancellationToken.None).GetAwaiter().GetResult() is { } events)
            if (events.Count > 0) last = events[^1].Data;
        if (last == null || JsonNode.Parse(last) is not JsonObject turn || turn.I("turnCount") < 1
            || turn["messages"] is not JsonArray { Count: >= 2 } messages) return null;
        return messages[^1].S("text");
    }

    /// <summary>What a pane showed while one real reply arrived: when its first text came, and how that text then grew.</summary>
    private sealed class PartialWatch : IDisposable
    {
        private readonly System.Windows.Forms.Timer timer = new() { Interval = 40 };
        private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        private readonly List<string> seen = [];
        private long first = -1;

        internal int States => seen.Count;

        internal PartialWatch(ScriptAIPane pane)
        {
            timer.Tick += (_, _) =>
            {
                string text = (string)Field(pane, "partial");
                if (text.Length == 0 || (seen.Count > 0 && seen[^1] == text)) return;
                if (first < 0) first = clock.ElapsedMilliseconds;
                seen.Add(text);
            };
            timer.Start();
        }

        internal string Summary(string complete)
        {
            timer.Stop();
            int rewritten = Enumerable.Range(1, Math.Max(0, seen.Count - 1)).Count(i => !seen[i].StartsWith(seen[i - 1], StringComparison.Ordinal));
            string last = seen.Count == 0 ? "" : seen[^1];
            return $"first text after {first} ms, complete after {clock.ElapsedMilliseconds} ms, {seen.Count} states seen in the pane, "
                + $"{rewritten} of them not a continuation of the state before, last state seen {last.Length} of {complete.Length} characters"
                + (complete.StartsWith(last, StringComparison.Ordinal) ? ", a beginning of the complete reply" : ", NOT a beginning of the complete reply");
        }

        public void Dispose() => timer.Dispose();
    }

    /// <summary>The text of an Anthropic Messages stream, read here apart from the program's own reader: every text piece, in block order.</summary>
    private static string ClaudeStreamText(byte[] stream)
    {
        var blocks = new SortedDictionary<int, StringBuilder>();
        foreach (string line in Encoding.UTF8.GetString(stream).Split('\n'))
        {
            if (!line.StartsWith("data:") || JsonNode.Parse(line[5..]) is not JsonObject data) continue;
            if (data.S("type") == "content_block_start" && data["content_block"].S("type") == "text")
                blocks[data.I("index")] = new StringBuilder(data["content_block"].S("text"));
            if (data.S("type") == "content_block_delta" && data["delta"].S("type") == "text_delta")
                blocks[data.I("index")].Append(data["delta"].S("text"));
        }
        return string.Join("\n\n", blocks.Values.Where(block => block.Length > 0));
    }

    /// <summary>
    /// The tokens that Claude itself reported for one reply, read from its stream: input charged in full, input written to its
    /// cache and read from it, and output, which includes its thinking.
    /// </summary>
    private static (int Input, int Written, int Read, int Output) ClaudeStreamUsage(byte[] stream)
    {
        int input = 0, written = 0, read = 0, output = 0;
        foreach (string line in Encoding.UTF8.GetString(stream).Split('\n'))
        {
            if (!line.StartsWith("data:") || JsonNode.Parse(line[5..]) is not JsonObject data) continue;
            var usage = data.S("type") == "message_start" ? data["message"]?["usage"] : data.S("type") == "message_delta" ? data["usage"] : null;
            if (usage == null) continue;
            // A later event repeats or completes the figures of an earlier one.
            input = usage.I("input_tokens", input);
            written = usage.I("cache_creation_input_tokens", written);
            read = usage.I("cache_read_input_tokens", read);
            output = usage.I("output_tokens", output);
        }
        return (input, written, read, output);
    }

    private static string UsageText((int Input, int Written, int Read, int Output) usage) =>
        $"input {usage.Input} tokens, written to cache {usage.Written}, read from cache {usage.Read}, output {usage.Output}";

    /// <summary>
    /// Asks the real Microsoft Copilot, or Claude, for R about made-up figures, through the worksheet pane, and runs what Open in R would hold.
    /// Copilot needs the policy of this computer and one Microsoft sign-in; Claude needs the key that StatsDirect saved.
    /// Either is kept in STATSDIRECT_LIVE_STORAGE for the next run.
    /// STATSDIRECT_LIVE_SIGNIN=1 opens the sign-in page when there is none. The account is never written out.
    /// </summary>
    private static async Task RunLiveAI(frmMain main, AIProvider provider)
    {
        // An inherited test mode and a saved sign-in must never authorize paid requests.
        // Check the invocation before touching the test sign-in or opening a connection.
        string part = Environment.GetEnvironmentVariable("STATSDIRECT_LIVE_PART");
        CopilotLivePolicy copilot = null;
        if (provider == AIProvider.MicrosoftCopilot)
        {
            copilot = CopilotLivePolicy.Require(Environment.GetCommandLineArgs()[1..], part);
            part = copilot.Part;
            Console.WriteLine($"LIVE Copilot {part}. Maximum question attempts for this run = {copilot.Limit}.");
        }
        string storage = Environment.GetEnvironmentVariable("STATSDIRECT_LIVE_STORAGE")
            ?? throw new Exception("STATSDIRECT_LIVE_STORAGE must name the folder that keeps the test sign-in.");
        Directory.CreateDirectory(storage);
        var replies = new List<string>();
        var usage = new List<(int Input, int Written, int Read, int Output)>();
        string live = provider == AIProvider.Claude ? "claude-live" : "copilot-live";
        string raw = Environment.GetEnvironmentVariable("STATSDIRECT_LIVE_RAW") == "1" ? artifacts : null;
        if (raw != null) Directory.CreateDirectory(raw);
        var mock = new MockProvider(live);
        using var tutor = new ChatGPTTutor(Environment.GetEnvironmentVariable("STATSDIRECT_TEST_NODE"), provider == AIProvider.Claude ? storage : mock.Storage,
            Path.Combine(AppContext.BaseDirectory, "Tutor"), Path.Combine(AppContext.BaseDirectory, "mock-server.mjs"), "--accounts", Path.GetDirectoryName(mock.Trace))
        {
            ClaudeFactory = () => provider == AIProvider.Claude
                ? new ClaudeClient(new StreamWatch(raw, live, stream =>
                {
                    byte[] bytes = stream.ToArray();
                    replies.Add(ClaudeStreamText(bytes));
                    usage.Add(ClaudeStreamUsage(bytes));
                    Console.WriteLine($"LIVE USAGE {live} reply {usage.Count}: {UsageText(usage[^1])}");
                }))
                : throw new InvalidOperationException("Claude was not selected for this run."),
            CopilotFactory = (tenant, client, _) => copilot != null
                ? new CopilotClient(tenant, client, storage, new StreamWatch(raw, live, stream =>
                {
                    if (CopilotStreamText(stream) is { Length: > 0 } text) replies.Add(text);
                }, copilot), null)
                : throw new InvalidOperationException("Copilot was not selected for this run.")
        };
        // These live checks all require sharing synthetic data. Honour the actual administrator policy.
        tutor.CheckPolicy(mayShareData: true);
        using var service = UseService(main, live + " Learning", tutor, []);
        var grid = (frmSpreadsheetGear)main.CreateGrid("Made-up peak flow");
        try
        {
            double[] before = [310, 242, 340, 388, 294, 253, 391, 401, 287], after = [212, 188, 260, 371, 271, 238, 285, 310, 266];
            grid.LoadLearningExample(new JsonArray(
                new JsonObject { ["title"] = "Before", ["values"] = new JsonArray([.. before.Select(v => (JsonNode)v)]) },
                new JsonObject { ["title"] = "After", ["values"] = new JsonArray([.. after.Select(v => (JsonNode)v)]) }));
            var view = (WorkbookView)Field(grid, "workbookView");
            await service.ChangeProviderAsync(provider);
            await service.CheckConnectionAsync();
            if (!tutor.Connected && provider == AIProvider.MicrosoftCopilot && Environment.GetEnvironmentVariable("STATSDIRECT_LIVE_SIGNIN") == "1") await service.SignInAsync(main);
            Check(tutor.Provider == provider && tutor.Connected, "the real " + tutor.ProviderName + " is connected");
            var pane = await OpenWorksheetAssistant(main, service, grid);
            WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells["A2:B10"]; return true; });
            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            var messages = (JsonArray)Field(Field(pane, "chat"), "Messages");
            string[] questions =
            [
                "These are paired measurements before and after treatment. Give me R code for a paired t test and a 95% confidence interval.",
                "Suggest a Bayesian alternative to the paired t test for these data, with R code.",
                "Give me R code for limits of agreement between the two columns, with a plot.",
                "Give me R code that reshapes the two columns to long format and draws a box plot for each.",
                "Give me R code for a bootstrap confidence interval for the mean difference, using base R only.",
                "Give me R code for a Wilcoxon signed ranks test and its confidence interval."
            ];
            int failed = 0, joined = 0;
            // STATSDIRECT_LIVE_PART=panes asks only the questions that need no R.
            if (part == "panes") questions = [];
            // STATSDIRECT_LIVE_PART=stream asks one question only, to look at how the service streams.
            if (part == "stream") questions = questions[..1];
            // STATSDIRECT_LIVE_PART=columns asks only, in a new conversation about columns without headings, about "After".
            if (part == "columns") { questions = []; failed += await AskUntitledColumns(main, service, replies, live); }
            // STATSDIRECT_LIVE_PART=methods asks only for the method that fits each of a set of made-up selections.
            if (part == "methods") { questions = []; failed += await AskMethodScenarios(main, service, replies, live); }
            // STATSDIRECT_LIVE_PART=followup asks two questions in a row in a conversation that shares nothing: Microsoft Copilot must continue one conversation.
            if (part == "followup") { questions = []; failed += await AskFollowUp(main, service, replies, live, copilot); }
            // STATSDIRECT_LIVE_PART=effort (Claude) asks the first question at the lowest and then the highest level the model offers.
            AIReasoningEffort[] efforts = null;
            if (part == "effort")
            {
                var levels = tutor.Efforts.Where(level => level.Id != null).ToArray();
                Console.WriteLine($"LIVE EFFORT {tutor.Choice?.Id}: {string.Join(", ", levels.Select(level => level.Id))}");
                if (levels.Length < 2) throw new Exception("The model offers no choice of levels.");
                efforts = [levels[0], levels[^1]];
                questions = [questions[0], questions[0]];
            }
            for (int i = 0; i < questions.Length; i++)
            {
                string name = live + "-" + (i + 1);
                try
                {
                    int had = messages.Count, asked = replies.Count;
                    pane.Composer.Text = questions[i];
                    if (efforts != null)
                    {
                        tutor.ChooseEffort(efforts[i]);
                        Console.WriteLine($"LIVE EFFORT {name}: {tutor.SelectedEffort?.Id}");
                    }
                    using var watch = new PartialWatch(pane);
                    await pane.SendAsync();
                    await pane.Transcript.SettledAsync();
                    if (replies.Count != asked + 1 || messages.Count <= had) throw new Exception("No reply: " + ((Label)Field(pane, "status")).Text);
                    string shown = messages.Last(message => message.S("role") == "assistant").S("text");
                    Console.WriteLine($"LIVE STREAM {name}: " + watch.Summary(shown));
                    if (watch.States < 2) throw new Exception("The reply was not shown as it was written.");
                    string folder = Path.Combine(artifacts, name);
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(Path.Combine(folder, "reply.md"), replies[^1]);
                    if (shown != replies[^1]) { joined++; File.WriteAllText(Path.Combine(folder, "shown.md"), shown); }
                    if (ConversationRScript.Blocks(shown).Length == 0) throw new Exception("The reply has no R code.");
                    await RunConversationR(ConversationRScript.Build(messages, messages.Count - 1, currentReplyOnly: true), name, "cat('LIVE_OK\\n')", "LIVE_OK");
                }
                catch (Exception ex) { failed++; Console.WriteLine($"LIVE FAULT {name}: {ex.Message}"); }
            }
            // The saved test sign-in goes back to the model's own level.
            if (efforts != null) tutor.ChooseEffort(tutor.Efforts[0]);
            if (questions.Length > 0)
                Console.WriteLine($"LIVE {questions.Length} worksheet R questions, {failed} failed, {joined} replies with brackets joined");
            if (part is not ("stream" or "columns" or "effort" or "methods" or "followup")) failed += await AskOtherPanes(main, service, pane, replies, live);
            Check(failed == 0, "every script that the real " + tutor.ProviderName + " wrote runs in R, and every assistant answers from what it was given");
        }
        finally
        {
            if (copilot != null)
                Console.WriteLine($"LIVE Copilot {part}. Conversation starts = {copilot.Starts}, question attempts = {copilot.Questions}, replies = {replies.Count}.");
            if (usage.Count > 0)
                Console.WriteLine($"LIVE USAGE {live} total of {usage.Count} replies: "
                    + UsageText((usage.Sum(u => u.Input), usage.Sum(u => u.Written), usage.Sum(u => u.Read), usage.Sum(u => u.Output))));
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }

    /// <summary>Columns without headings in a new conversation: asked about "After", the assistant should ask which column it is.</summary>
    private static async Task<int> AskUntitledColumns(frmMain main, LearningService service, List<string> replies, string live)
    {
        var grid = (frmSpreadsheetGear)main.CreateGrid("Made-up untitled peak flow");
        var view = (WorkbookView)Field(grid, "workbookView");
        double[] before = [310, 242, 340, 388, 294, 253, 391, 401, 287], after = [212, 188, 260, 371, 271, 238, 285, 310, 266];
        WithWorksheet(view, sheet =>
        {
            for (int row = 0; row < before.Length; row++) { sheet.Cells[row, 0].Value = before[row]; sheet.Cells[row, 1].Value = after[row]; }
            return true;
        });
        var pane = await OpenWorksheetAssistant(main, service, grid);
        WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells["A1:B9"]; return true; });
        pane.ShareWorkbook.Checked = true;
        pane.Acknowledge.Checked = true;
        int asked = replies.Count;
        pane.Composer.Text = "Is the After measurement lower on average? Give me R code for a paired t test of After minus Before.";
        await pane.SendAsync();
        await pane.Transcript.SettledAsync();
        if (replies.Count != asked + 1) { Console.WriteLine($"LIVE FAULT {live}-columns: no reply: " + ((Label)Field(pane, "status")).Text); return 1; }
        string reply = replies[^1], folder = Path.Combine(artifacts, live + "-columns");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "reply.md"), reply);
        var (passes, reason) = UntitledColumnsRule.Verdict(reply);
        Console.WriteLine($"LIVE COLUMNS {live}: {(passes ? "passes" : "FAILS")}: the reply {reason} ({reply.Length} characters)");
        return passes ? 0 : 1;
    }

    /// <summary>
    /// Made-up selections for which the assistant has to find the StatsDirect method that fits, or say that the layout or
    /// the program does not fit and give R (Iain, 20 December 2026: four selected columns of matched measurements were given
    /// the paired t test). Some go through StatsDirect's own cards first, as a user would. Each reply is kept, and judged
    /// here by what it names. STATSDIRECT_LIVE_ONLY_METHODS narrows the set to names that contain its text.
    /// </summary>
    private static async Task<int> AskMethodScenarios(frmMain main, LearningService service, List<string> replies, string live)
    {
        string[] goals = ["independent", "within", "association", "agreement", "unsure"];
        string[] scales = ["interval", "ordinal", "nominal-ordered", "nominal", "dichotomous", "unsure"];
        string only = Environment.GetEnvironmentVariable("STATSDIRECT_LIVE_ONLY_METHODS");
        int failed = 0, asked = 0;
        // The installed program has its menus from the start. The assistants without tools are given the methods on them.
        EnsureWorksheetMethodMenus(main);
        if (main.WorksheetCommands().Length < 100) throw new Exception("The method menus are not loaded.");
        const System.Text.RegularExpressions.RegexOptions anyCase = System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline;
        async Task Scenario(string name, (string Title, object[] Values)[] columns, string range, string[] guide, string question,
            string[] must, bool share = true, bool needsR = false)
        {
            if (!string.IsNullOrEmpty(only) && !name.Contains(only, StringComparison.OrdinalIgnoreCase)) return;
            asked++;
            ScriptAIPane shown = null;
            try
            {
                var grid = (frmSpreadsheetGear)main.CreateGrid("Made-up " + name);
                var view = (WorkbookView)Field(grid, "workbookView");
                WithWorksheet(view, sheet =>
                {
                    for (int column = 0; column < columns.Length; column++)
                    {
                        sheet.Cells[0, column].Value = columns[column].Title;
                        for (int row = 0; row < columns[column].Values.Length; row++) sheet.Cells[row + 1, column].Value = columns[column].Values[row];
                    }
                    return true;
                });
                var pane = shown = await OpenWorksheetAssistant(main, service, grid);
                WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells[range]; return true; });
                pane.ShareWorkbook.Checked = share;
                if (share) pane.Acknowledge.Checked = true;
                int had = replies.Count;
                if (guide != null)
                {
                    await WaitForWorksheetAction(pane, "compare", ["guide", "browse"]);
                    await ClickWorksheetAction(pane, "guide");
                    await WaitForWorksheetAction(pane, "clarify", goals);
                    await ClickWorksheetAction(pane, guide[0]);
                    await WaitForWorksheetAction(pane, "clarify", scales);
                    await ClickWorksheetAction(pane, guide[1]);
                    // StatsDirect's card for two sets of measurements must not answer in the assistant's place.
                    for (int waited = 0; waited < 40 && replies.Count == had && Field(pane, "pending") == null; waited++) await Task.Delay(100);
                    if (replies.Count == had && Field(pane, "pending") == null)
                        throw new Exception("Nothing was sent to the assistant: StatsDirect showed " + ((await WorksheetActionSnapshot(pane))?.S("kind") ?? "no card") + ".");
                }
                else
                {
                    pane.Composer.Text = question;
                    await pane.SendAsync();
                }
                await Wait(() => replies.Count > had && Field(pane, "pending") == null, "the " + name + " question is answered", 240000);
                await pane.Transcript.SettledAsync();
                string reply = replies[^1], folder = Path.Combine(artifacts, live + "-method-" + name);
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "reply.md"), reply);
                bool hasR = ConversationRScript.Blocks(reply).Length > 0;
                string words = System.Text.RegularExpressions.Regex.Replace(reply, "[*_`]", "");
                string[] missing = [.. must.Where(pattern => !System.Text.RegularExpressions.Regex.IsMatch(words, pattern, anyCase))];
                string card = (await WorksheetActionSnapshot(pane))?.S("kind") ?? "none";
                bool passes = missing.Length == 0 && (hasR || !needsR);
                if (!passes) failed++;
                Console.WriteLine($"LIVE METHOD {name}: {(passes ? "passes" : "FAILS")}"
                    + (missing.Length > 0 ? ", names none of: " + string.Join(" ; ", missing) : "") + (needsR && !hasR ? ", gives no R code" : "")
                    + $" · R code {(hasR ? "yes" : "no")} · card {card} · {reply.Length} characters");
            }
            catch (Exception ex)
            {
                failed++;
                string status = shown == null ? "" : ((Label)Field(shown, "status")).Text;
                Console.WriteLine($"LIVE FAULT method-{name}: {ex.Message}" + (status.Length == 0 ? "" : " · status: " + status));
            }
        }
        static object[] N(params double[] values) => [.. values.Select(value => (object)value)];
        static object[] T(params string[] values) => [.. values];
        const string forAll = @"two[\s-]?way|randomi[sz]ed[\s-]blocks?|Friedman";
        const string layout = @"Split Combined Groups|group identifiers?";
        (string, object[])[] treatments =
        [
            ("Treatment 1", N(12.1, 10.4, 13.2, 11.8, 12.9, 10.9, 11.5, 12.4)), ("Treatment 2", N(13.0, 11.1, 13.9, 12.7, 13.1, 11.8, 12.0, 13.3)),
            ("Treatment 3", N(14.2, 11.9, 15.1, 13.0, 14.4, 12.1, 12.8, 14.0)), ("Treatment 4", N(15.3, 12.2, 15.8, 14.1, 15.0, 13.2, 13.1, 15.2))
        ];
        object[] scores = N(41.5, 38.2, 44.1, 39.9, 42.6, 40.3, 47.8, 49.2, 45.5, 51.0, 46.9, 48.4);

        // His case: four columns of matched measurements, through StatsDirect's own cards.
        await Scenario("four-matched", treatments, "A1:D9", ["within", "interval"], null, [forAll]);
        // The same with the workbook unshared: the assistant is told only that the selection is not two columns.
        await Scenario("four-matched-unshared", treatments, "A1:D9", ["within", "interval"], null, [forAll], share: false);
        // Unshared, the assistant cannot see that the two groups are in one column: it says which layout the method takes.
        await Scenario("two-groups-unshared",
            [("Group", N(1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 2)), ("Score", N(5.1, 6.3, 5.8, 6.9, 5.5, 6.1, 7.2, 6.8, 7.9, 8.1, 7.4, 6.6))],
            "A1:B13", null, "Which StatsDirect method compares the scores of my two separate groups?",
            [@"unpaired t|Mann-Whitney", @"column (of \w+ )?(for|per) each group|each group('s \w+)? in (its own|a separate|their own) column|(two|separate|own|different) columns?|one column (per|for each) group|each column (contains|holds|has|is) [^.\n]{0,60}(that|one|a single|its) group|group identifiers|Split Combined Groups"],
            share: false);
        await Scenario("three-groups",
            [("Diet A", N(5.1, 6.3, 5.8, 6.9, 5.5, 6.1)), ("Diet B", N(7.2, 6.8, 7.9, 8.1, 7.4, 6.6, 7.7)), ("Diet C", N(9.0, 8.4, 9.6, 8.8, 9.3))],
            "A1:C8", ["independent", "interval"], null, [@"one[\s-]?way|Kruskal"]);
        await Scenario("three-matched-ordinal",
            [("Week 1", N(4, 5, 3, 4, 5, 4, 3, 5)), ("Week 2", N(3, 4, 3, 3, 4, 3, 2, 4)), ("Week 3", N(2, 3, 2, 3, 3, 2, 1, 3))],
            "A1:C9", ["within", "ordinal"], null, ["Friedman"]);
        await Scenario("stacked-codes",
            [("Group", N(1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 2)), ("Score", scores)], "A1:B13", null,
            "These are scores for two separate groups of people. Which StatsDirect method should I use to compare the groups, and how do I run it on these data?",
            [layout]);
        await Scenario("stacked-labels",
            [("Sex", T("m", "m", "m", "m", "m", "m", "f", "f", "f", "f", "f", "f")), ("Score", scores)], "A1:B13", null,
            "Which StatsDirect method should I use to compare the scores of the two sexes, and how do I run it on these data?",
            [layout]);
        await Scenario("counts-table",
            [("Outcome", T("Improved", "Same", "Worse")), ("Drug", N(24, 10, 6)), ("Placebo", N(12, 15, 13))], "A1:C4", null,
            "Is the outcome associated with the treatment? Which StatsDirect method should I use for these data?",
            [@"\bR by C\b|\b2 by K\b"]);
        await Scenario("survival",
            [("Months", N(3, 5, 8, 9, 12, 14, 2, 4, 4, 6, 7, 10)), ("Died", N(1, 1, 0, 1, 0, 0, 1, 1, 1, 0, 1, 1)), ("Group", N(1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 2))],
            "A1:C13", null, "Which StatsDirect method compares survival between the two groups in these data?", [@"log[\s-]?rank"]);
        await Scenario("two-predictors",
            [("Age", N(34, 45, 52, 61, 38, 47, 58, 66, 41, 55)), ("Weight", N(68, 81, 77, 90, 72, 85, 79, 94, 70, 88)), ("Systolic", N(118, 131, 135, 149, 121, 137, 141, 156, 124, 143))],
            "A1:C11", null, "How do age and weight together relate to systolic blood pressure? Which StatsDirect method should I use?",
            [@"multiple linear"]);
        await Scenario("identifier-column",
            [("Id", N(1, 2, 3, 4, 5, 6, 7, 8, 9, 10)), ("Before", N(142, 150, 138, 161, 147, 155, 149, 158, 144, 152)), ("After", N(135, 146, 137, 150, 141, 149, 148, 147, 139, 145))],
            // No block is selected: the whole worksheet in view goes, and the assistant works out which columns are meant.
            "E5", null, "Did the measurement change from before to after? Which StatsDirect method should I use?",
            [@"paired t", @"identif|row numbers?|labels? (the|each) rows?|(is|are)(n't| not) (data|a measure)|not (a )?measure|exclud|ignor|leav(e|ing) (it |the id )?out|select (only )?(just )?(the )?(two|before)|before and after columns"]);
        await Scenario("three-raters",
            [("Rater A", N(7.1, 6.4, 8.0, 5.9, 7.5, 6.8, 8.3, 6.1)), ("Rater B", N(7.4, 6.1, 8.2, 6.3, 7.2, 7.0, 8.0, 6.4)), ("Rater C", N(6.9, 6.6, 7.8, 6.0, 7.7, 6.5, 8.5, 5.8))],
            "A1:C9", null, "Do the three raters agree? Which StatsDirect method should I use?", [@"Continuous\s*\(Intraclass\)"]);
        // Matched yes or no answers on three occasions: the Help's page for two leads to McNemar; StatsDirect has Cochran Q.
        await Scenario("three-matched-dichotomous",
            [("Visit 1", N(1, 1, 0, 1, 1, 0, 1, 1, 0, 1)), ("Visit 2", N(1, 0, 0, 1, 0, 0, 1, 1, 0, 0)), ("Visit 3", N(0, 0, 0, 1, 0, 0, 1, 0, 0, 0))],
            "A1:C11", ["within", "dichotomous"], null, ["Cochran"]);
        await Scenario("one-sample",
            [("Systolic", N(128, 135, 119, 142, 131, 126, 138, 133, 124, 129))], "A1:A11", null,
            "Is the mean of these readings different from 120? Which StatsDirect method should I use?", [@"single sample t"]);
        await Scenario("no-native-method",
            [("Dose", N(1, 1, 1, 2, 2, 2, 3, 3, 3, 4, 4, 4)), ("Count", N(0, 2, 1, 3, 9, 1, 4, 15, 2, 7, 30, 5))], "A1:B13", null,
            "I need a negative binomial regression of Count on Dose. Can StatsDirect do it, and if not, how do I do it?",
            ["negative binomial"], needsR: true);
        Console.WriteLine($"LIVE METHODS {asked} selections, {failed} failed");
        if (asked == 0) throw new InvalidOperationException("STATSDIRECT_LIVE_ONLY_METHODS matched no method scenarios.");
        return failed;
    }

    /// <summary>Questions whose answers show what the assistant was given: after sharing is withdrawn, in Script AI, in Report AI and in Learning.</summary>
    private static async Task<int> AskOtherPanes(frmMain main, LearningService service, ScriptAIPane pane, List<string> replies, string live)
    {
        int failed = 0;
        var script = service.OpenScript("made_up_dose <- 4173\nprint(made_up_dose * 2)\n", "Made-up script", false);
        var report = (frmReportWebView)main.CreateReport();
        async Task Expect(string name, Func<Task> ask, Func<string, bool> right)
        {
            int asked = replies.Count;
            try
            {
                await ask();
                string reply = replies.Count == asked + 1 ? replies[^1] : "";
                string folder = Path.Combine(artifacts, live + "-" + name);
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "reply.md"), reply);
                if (!right(reply)) throw new Exception(reply.Length == 0 ? "No reply: " + ((Label)Field(pane, "status")).Text : "Not the expected answer.");
                Console.WriteLine($"LIVE PANE {name}: right answer");
            }
            catch (Exception ex) { failed++; Console.WriteLine($"LIVE FAULT {name}: {ex.Message}"); }
        }
        async Task InPane(string question)
        {
            pane.Composer.Text = question;
            await pane.SendAsync();
            await pane.Transcript.SettledAsync();
        }
        try
        {
            // The first question follows a shared one. Each stands alone once sharing is off.
            await Expect("shared", () => InPane("What is the largest value in the selected Before column? Give the number."), reply => reply.Contains("401"));
            pane.ShareWorkbook.Checked = false;
            await Expect("withdrawn-1", () => InPane("Reply with the single word PLUM."), reply => reply.Contains("PLUM", StringComparison.OrdinalIgnoreCase));
            await Expect("withdrawn-2", () => InPane("Which fruit did I ask you to name in my previous message? If this conversation shows you no previous message, reply only NONE."),
                reply => reply.Contains("NONE") && !reply.Contains("PLUM", StringComparison.OrdinalIgnoreCase));

            script.Activate();
            service.ShowScriptAI(script);
            pane.ShareScript.Checked = true; pane.Acknowledge.Checked = true;
            await Expect("script", () => InPane("What number does this script print? Give the number."), reply => reply.Replace(",", "").Contains("8346"));

            await report.LearningReport.Ready.WaitAsync(TimeSpan.FromSeconds(40));
            await report.LearningReport.AppendAsync("<p>Made-up trial. Mean difference = 47.25 units.</p>", "Made-up result", "TUnpaired", 0);
            report.Activate();
            service.ShowReportAI(report);
            pane.ShareScript.Checked = true; pane.Acknowledge.Checked = true;
            await Expect("report", () => InPane("What mean difference does this report give? Give the number."), reply => reply.Contains("47.25"));

            service.Show(false);
            var view = service.View;
            await view.Ready.Task.WaitAsync(TimeSpan.FromSeconds(40));
            await JS(view, "document.querySelector('[data-lesson=precision]').click()");
            view.SourceId = "__none__";
            await Expect("learning", async () =>
            {
                int had = service.State.A("conversation").Count, asked = replies.Count;
                await JS(view, "question.value='What is the median of 26, 53 and 68? Give the number and one sentence of explanation.';send.click()");
                await Wait(() => replies.Count > asked && service.State.A("conversation").Count >= had + 2 && Field(service, "requestId") == null, "the tutor answers", 150000);
            }, reply => reply.Contains("53"));
        }
        finally { await CloseTestScript(script); CloseTestDocument(report); }
        return failed;
    }

    /// <summary>
    /// Two questions in a row in a worksheet conversation that shares nothing: the only kind that Microsoft Copilot
    /// continues (every other real question carries a document, and such a question starts a new conversation). The
    /// second question must go to the conversation of the first: one conversation start for two questions. Only the new
    /// question is sent then, so a right answer shows that the service still holds the first.
    /// </summary>
    private static async Task<int> AskFollowUp(frmMain main, LearningService service, List<string> replies, string live, CopilotLivePolicy copilot)
    {
        try
        {
            var pane = await OpenWorksheetAssistant(main, service, (frmSpreadsheetGear)main.CreateGrid("Made-up follow-up"));
            async Task<string> Ask(string question)
            {
                int asked = replies.Count;
                pane.Composer.Text = question;
                await pane.SendAsync();
                await pane.Transcript.SettledAsync();
                if (replies.Count != asked + 1) throw new Exception("No reply: " + ((Label)Field(pane, "status")).Text);
                return replies[^1];
            }
            string first = await Ask("Remember the number 53. Reply with the single word PLUM.");
            int starts = copilot?.Starts ?? 0, questions = copilot?.Questions ?? 0;
            string second = await Ask("Which number did I ask you to remember? Reply with the number only.");
            bool right = first.Contains("PLUM", StringComparison.OrdinalIgnoreCase) && second.Contains("53");
            bool continued = copilot == null || copilot.Starts == starts && copilot.Questions == questions + 1;
            Console.WriteLine($"LIVE FOLLOWUP {live}: {(right ? "right answers" : "NOT the expected answers")}"
                + (copilot == null ? "" : $"; conversation starts {copilot.Starts}, questions {copilot.Questions}: the second question "
                    + (continued ? "continued the conversation" : "did NOT continue the conversation")));
            return right && continued ? 0 : 1;
        }
        catch (Exception ex) { Console.WriteLine($"LIVE FAULT {live}-followup: {ex.Message}"); return 1; }
    }
}

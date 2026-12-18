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
    /// <summary>The real Microsoft Copilot client, which also keeps each reply as Copilot wrote it.</summary>
    private sealed class RecordedCopilot(CopilotClient client, List<string> replies) : ICopilotClient
    {
        public string AccountId => client.AccountId;
        public string DisplayName => client.DisplayName;
        public Task<bool> SignInAsync(bool interactive, bool switchAccount, CancellationToken token) => client.SignInAsync(interactive, switchAccount, token);
        public Task SignOutAsync() => client.SignOutAsync();
        public async Task<string> AskAsync(string prompt, CancellationToken token, Action checkBeforeSend, Action sent, Action<string> progress = null)
        {
            string reply = await client.AskAsync(prompt, token, checkBeforeSend, sent, progress);
            replies.Add(reply);
            return reply;
        }
        public void Dispose() => client.Dispose();
    }

    /// <summary>A streamed reply, kept as the service sent it with the time of each read, and handed on unchanged.</summary>
    private sealed class KeptStream(Stream source, string path, Action<byte[]> ended) : Stream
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
                    File.WriteAllBytes(path + ".sse", kept.ToArray());
                    File.WriteAllText(path + ".reads.txt", reads.ToString());
                }
                ended?.Invoke(kept.ToArray());
                source.Dispose();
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
    private sealed class StreamWatch(string folder, string name, Action<byte[]> ended) : DelegatingHandler(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        private int count;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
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
    /// Asks the real Microsoft Copilot, or Claude, for R about made-up figures, through the worksheet pane, and runs what Open in R would hold.
    /// Copilot needs the policy of this computer and one Microsoft sign-in; Claude needs the key that StatsDirect saved.
    /// Either is kept in STATSDIRECT_LIVE_STORAGE for the next run.
    /// STATSDIRECT_LIVE_SIGNIN=1 opens the sign-in page when there is none. The account is never written out.
    /// </summary>
    private static async Task RunLiveAI(frmMain main, AIProvider provider)
    {
        string storage = Environment.GetEnvironmentVariable("STATSDIRECT_LIVE_STORAGE")
            ?? throw new Exception("STATSDIRECT_LIVE_STORAGE must name the folder that keeps the test sign-in.");
        Directory.CreateDirectory(storage);
        var replies = new List<string>();
        string live = provider == AIProvider.Claude ? "claude-live" : "copilot-live";
        string raw = Environment.GetEnvironmentVariable("STATSDIRECT_LIVE_RAW") == "1" ? artifacts : null;
        if (raw != null) Directory.CreateDirectory(raw);
        var mock = new MockProvider(live);
        using var tutor = new ChatGPTTutor(Environment.GetEnvironmentVariable("STATSDIRECT_TEST_NODE"), provider == AIProvider.Claude ? storage : mock.Storage,
            Path.Combine(AppContext.BaseDirectory, "Tutor"), Path.Combine(AppContext.BaseDirectory, "mock-server.mjs"), "--accounts", Path.GetDirectoryName(mock.Trace))
        {
            ReadSecurityLevel = () => AISecurityLevel.Unrestricted,
            ReadWorkspaceId = () => null,
            ClaudeFactory = () => new ClaudeClient(new StreamWatch(raw, live, stream => replies.Add(ClaudeStreamText(stream)))),
            CopilotFactory = (tenant, client, _) => new RecordedCopilot(new CopilotClient(tenant, client, storage, new StreamWatch(raw, live, null), null), replies)
        };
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
            string part = Environment.GetEnvironmentVariable("STATSDIRECT_LIVE_PART");
            if (part == "panes") questions = [];
            // STATSDIRECT_LIVE_PART=stream asks one question only, to look at how the service streams.
            if (part == "stream") questions = questions[..1];
            // STATSDIRECT_LIVE_PART=columns asks only, in a new conversation about columns without headings, about "After".
            if (part == "columns") { questions = []; failed += await AskUntitledColumns(main, service, replies, live); }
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
            Console.WriteLine($"LIVE {questions.Length} questions, {failed} failed, {joined} replies with brackets joined");
            if (part is not ("stream" or "columns" or "effort")) failed += await AskOtherPanes(main, service, pane, replies, live);
            Check(failed == 0, "every script that the real " + tutor.ProviderName + " wrote runs in R, and every assistant answers from what it was given");
        }
        finally
        {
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
        bool asks = reply.Contains('?') && reply.Contains("Column A", StringComparison.Ordinal) && reply.Contains("Column B", StringComparison.Ordinal);
        Console.WriteLine($"LIVE COLUMNS {live}: the reply {(asks ? "names both columns and asks" : "DOES NOT ASK")} ({reply.Length} characters)");
        return asks ? 0 : 1;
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
}

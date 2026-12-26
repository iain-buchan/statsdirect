using StatsDirect.R;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Diagnostics;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private static async Task RunScriptAIConversationFixture(frmMain main)
    {
        using var tutor = WorksheetMockTutor(Path.Combine(root, "script-ai-account"), () => AISecurityLevel.Unrestricted);
        using var service = new LearningService(main, Path.Combine(root, "script-ai-learning"), tutor);
        typeof(frmMain).GetField("learning", Members)!.SetValue(main, service);
        try
        {
            var grid = (frmSpreadsheetGear)main.CreateGrid("Script AI test workbook");
            await tutor.SignInAsync();
            await Wait(() => tutor.Email == "mock@example.invalid", "Script AI connects to the local mock account");
            await TestConversationR(main, service, grid);
        }
        finally { typeof(frmMain).GetField("learning", Members)!.SetValue(main, null); }
    }

    static async Task TestConversationR(frmMain main, LearningService service, frmSpreadsheetGear grid)
    {
        const string source = "before <- c(312,242,340,388,296,254,391,402,290)\nafter <- c(300,201,232,312,220,256,328,330,231)\n";
        var original = service.OpenScript(source, "PEFR source", false);
        var console = original.InteractiveConsole;
        await console.Ready.WaitAsync(TimeSpan.FromSeconds(40));
        int CompletedCommands() => console.History.Count(entry =>
            entry.GetProperty("type").GetString() == "commandFinished" && entry.GetProperty("status").GetString() == "ok");
        async Task RunAndWait(Func<Task> run, string description)
        {
            int completed = CompletedCommands();
            await run();
            await Wait(() => CompletedCommands() > completed && console.NativeState == "ready", description, 30000);
        }
        await RunAndWait(() => console.SubmitAsync(source + "session_only <- 123\n", "script"), "the original R session loads data and a session-only object");
        Check(console.Session?.PersistentWorkspace == true, "the Script AI session test uses the persistent R worker");

        service.ShowScriptAI(original);
        var pane = (ScriptAIPane)Field(service, "ai");
        var paneView = (Control)Field(pane, "view");
        IEnumerable<Control> Controls(Control c) => c.Controls.Cast<Control>().SelectMany(x => new[] { x }.Concat(Controls(x)));
        // No assistant has a row of R code buttons under the conversation: every R action is in the reply's section.
        bool NoCodeRow() => !Controls(paneView).OfType<Button>().Any(b => b.Text is "Run in this R session" or "Open R code" or "Copy R code")
            && !Controls(paneView).Any(c => c.Name == "replyRCodeActions");
        Check(NoCodeRow(), "Script AI has no permanent row of R code buttons under the conversation");
        // The R page puts its own cursor somewhere when it loads or changes tab. The keyboard stays in the question box.
        pane.Composer.Focus();
        await Wait(() => pane.Composer.Focused, "the question box has the keyboard");
        foreach (string mode in new[] { "script", "console" })
        {
            await console.SetModeAsync(mode);
            await Task.Delay(300);
            Check(pane.Composer.Focused, "the question box keeps the keyboard when the R page shows its " + mode + " tab");
        }
        var opening = service.OpenScript("x <- 1\n", "Opening while typing", false);
        service.ShowScriptAI(opening);
        pane.Composer.Focus();
        bool typing = pane.Composer.Focused && !opening.InteractiveConsole.Ready.IsCompleted;
        await opening.InteractiveConsole.Ready.WaitAsync(TimeSpan.FromSeconds(40));
        await Task.Delay(500);
        Check(typing && pane.Composer.Focused, "the question box keeps the keyboard while a new R page finishes loading");
        CloseTestDocument(opening);
        original.Activate();
        service.ShowScriptAI(original);
        // The page's browser exists once the conversation has been shown, so it is fetched at each use.
        Microsoft.Web.WebView2.Core.CoreWebView2 Web() => pane.Transcript.Browser.CoreWebView2;
        // The last reply's Suggested R code section: whether it is open, the buttons above its blocks and on each block.
        async Task<JsonNode> Section() => JsonNode.Parse(JsonNode.Parse(await Web().ExecuteScriptAsync("""
            (() => { try {
              const reply = [...document.querySelectorAll('.message.assistant')].at(-1);
              const sections = [...reply.querySelectorAll('details.r-code-disclosure')], only = sections[0];
              return JSON.stringify({
                sections: sections.length, open: only?.open ?? null, summary: only?.querySelector('summary').innerText ?? '',
                last: !!only && reply.querySelector('.body').lastElementChild === only,
                all: [...(only?.querySelectorAll(':scope > .r-code-all > button') ?? [])].map(b => b.textContent + (b.disabled ? ' (disabled)' : '')).join('|'),
                blocks: [...(only?.querySelectorAll(':scope > .code-block') ?? [])].map(block =>
                  [...block.querySelectorAll('.code-actions button')].map(b => b.textContent + (b.disabled ? ' (disabled)' : '')).join('+')).join('|'),
                outside: reply.querySelectorAll('.body .code-block').length - (only?.querySelectorAll('.code-block').length ?? 0)
              });
            } catch (e) { return JSON.stringify({ error: String(e) }); } })()
            """))!.GetValue<string>())!;
        // A click on a button of the last reply's section: "all:0" is the first button above the blocks, "1:1" the second
        // button of the second block.
        Task Click(string button) => Web().ExecuteScriptAsync("""
            (() => {
              const [where, index] = BUTTON.split(':');
              const only = [...document.querySelectorAll('.message.assistant')].at(-1).querySelector('details.r-code-disclosure');
              const buttons = where === 'all' ? only.querySelectorAll(':scope > .r-code-all > button')
                : only.querySelectorAll(':scope > .code-block')[Number(where)].querySelectorAll('.code-actions button');
              buttons[Number(index)].click();
            })()
            """.Replace("BUTTON", System.Text.Json.JsonSerializer.Serialize(button)));
        pane.ShareScript.Checked = true;
        pane.Acknowledge.Checked = true;
        pane.Composer.Text = "PEFR_CONTEXT_SESSION";
        await pane.SendAsync();
        await pane.Transcript.SettledAsync();
        var messages = (JsonArray)Field(Field(pane, "chat"), "Messages");
        var section = await Section();
        Check(ConversationRScript.Blocks(messages.Last().S("text")).Length == 2 && NoCodeRow()
            && section.I("sections") == 1 && !section.B("open") && section.S("summary") == "Suggested R code" && section.B("last")
            && section.S("all") == "Copy all R code|Run all blocks" && section.S("blocks") == "Copy+Run this block|Copy+Run this block"
            && section.I("outside") == 0,
            "a reply with two R blocks shows its explanation, then one closed Suggested R code section: Copy all R code and Run all blocks, and Copy and Run this block on each: " + section.ToJsonString());
        string exported = ConversationRScript.Build(messages, 1);
        const string edited = "before <- after <- 999.5\n";   // not 999, which a random identifier can contain
        await console.ExecuteAsync("window.StatsDirectRHost.setScript(" + System.Text.Json.JsonSerializer.Serialize(edited) + ")");
        string editorBeforeRun = await console.GetScriptAsync();
        Check(editorBeforeRun.Contains("999.5", StringComparison.Ordinal), "the R editor has unrun changes before the AI action");
        Check(exported.Contains(source) && !exported.Contains("999.5"), "the reviewable export retains the original shared snapshot after the source script is edited");
        await RunConversationR(exported, "ai-pefr-open", "stopifnot(length(before)==9, length(after)==9, abs(unname(t.test(before, after, paired=TRUE)$statistic)-4.9257744860354)<1e-11, identical(d, before-after))\ncat('PEFR_CONTEXT_OK\\n')", "PEFR_CONTEXT_OK");

        int count = service.Documents.OfType<frmScript>().Count();
        // Run all blocks: the second block needs the first block's d, so it succeeds only when the blocks run in the reply's order.
        await RunAndWait(() => console.SubmitAsync("if (exists('d')) rm(d)", "script"), "the session has no d before the reply's code runs");
        int beforeAll = CompletedCommands();
        try
        {
            await RunAndWait(() => Click("all:1"), "Run all blocks runs the reply in the original console");
        }
        catch
        {
            var status = (Label)Field(pane, "status");
            Console.WriteLine($"Script AI action: section={(await Section()).ToJsonString()}; pane open={pane.IsOpen}; console state={console.NativeState}; status={status.Text}");
            Console.WriteLine(string.Join("\n", console.History.TakeLast(6)));
            throw;
        }
        await Task.Delay(500);
        Check(CompletedCommands() == beforeAll + 1, "Run all blocks is one submission to the R session");
        Check(service.Documents.OfType<frmScript>().Count() == count && ReferenceEquals(original.InteractiveConsole, console),
            "running an AI reply keeps the original R console and creates no window");
        Check(await console.GetScriptAsync() == editorBeforeRun, "running an AI reply preserves the editor's unrun changes");
        await RunAndWait(() => console.SubmitAsync("stopifnot(identical(session_only,123),identical(d,before-after),length(before)==9)", "script"),
            "Run all blocks ran the two blocks in the reply's order, saw the existing R variables and kept the session's objects");

        await RunAndWait(() => console.SubmitAsync("d <- seq_len(9)", "script"), "the user changes an object in the current R workspace");
        await RunAndWait(() => Click("1:1"), "Run this block on the second block runs in the original R console");
        await RunAndWait(() => console.SubmitAsync("stopifnot(identical(d,seq_len(9)),identical(session_only,123))", "script"),
            "running a particular block does not rerun its preceding setup or the editor contents");
        await RunAndWait(() => Click("0:1"), "Run this block on the first block runs in the original R console");
        await RunAndWait(() => console.SubmitAsync("stopifnot(identical(d,before-after))", "script"),
            "each block runs by itself: the first block alone sets d again");
        Check(service.Documents.OfType<frmScript>().Count() == count, "per-block execution creates no other script window");

        // The clipboard, when it may be used: text that was on it is put back.
        string bothBlocks = string.Join("\n\n", ConversationRScript.Blocks(messages[1].S("text")));
        if (Environment.GetEnvironmentVariable("STATSDIRECT_SKIP_CLIPBOARD") == "1" || !ClipboardHoldsOnlyText())
            Console.WriteLine("SKIP Copy all R code and Copy reach the Windows clipboard (preserving the user's clipboard)");
        else
        {
            string kept = Clipboard.ContainsText() ? Clipboard.GetText() : null;
            try
            {
                Clipboard.SetText("not the R code");
                await Click("all:0");
                await Wait(() => Clipboard.GetText().Replace("\r\n", "\n") == bothBlocks, "Copy all R code puts the reply's two R blocks on the Windows clipboard, in order");
                await Click("1:0");
                await Wait(() => Clipboard.GetText().Replace("\r\n", "\n") == ConversationRScript.Blocks(messages[1].S("text"))[1],
                    "Copy on a block puts that block alone on the Windows clipboard");
            }
            finally { if (kept == null) Clipboard.Clear(); else Clipboard.SetText(kept); }
        }
        // Code that reads worksheet values is copied with the values it reads, as the pane holds them for this conversation.
        var replyWithData = (JsonObject)messages[1];
        replyWithData["rData"] = ConversationRScript.Dataset(new JsonObject
        {
            ["datasetId"] = "0123456789abcdef0123456789abcdef", ["documentId"] = "StatsDirectForm:1", ["workbook"] = "Workbook", ["sheet"] = "Sheet",
            ["range"] = "A2:A3", ["columns"] = new JsonArray(new JsonObject { ["index"] = 0, ["values"] = new JsonArray(7, 8) })
        });
        var realCopy = pane.CopyToClipboard;
        try
        {
            const string reads = "x <- .statsdirect_data[[\"0123456789abcdef0123456789abcdef\"]]$column_0";
            string onClipboard = null;
            pane.CopyToClipboard = text => onClipboard = text;
            pane.RequestCode("copy", reads, 1, 0);
            Check(onClipboard == ConversationRScript.ForClipboard(messages, 1, reads) && onClipboard.Contains("c(7, 8)") && onClipboard.EndsWith("\n\n" + reads),
                "Copy on code that reads worksheet values puts those values before the code");
            pane.RequestCode("copyAll", "y <- 1", 1, -1);
            Check(onClipboard == "y <- 1", "Copy on code that reads no worksheet values gives the code alone");
        }
        finally { pane.CopyToClipboard = realCopy; replyWithData.Remove("rData"); }
        Check(bothBlocks == "d <- before - after\n\nprint(t.test(before, after, paired = TRUE))\nprint(t.test(d, mu = 0))",
            "the code that Copy all R code gives is the reply's R blocks in order");
        string exportedBlock = ConversationRScript.Build(messages, 1, 1);
        Check(exportedBlock.Contains(source) && exportedBlock.IndexOf("d <- before - after", StringComparison.Ordinal) < exportedBlock.IndexOf("t.test(before", StringComparison.Ordinal),
            "the separate-script export still includes preceding definitions in order");

        pane.ShareScript.Checked = false;
        pane.Composer.Text = "PEFR_FOLLOWUP";
        await pane.SendAsync();
        await pane.Transcript.SettledAsync();
        string followup = ConversationRScript.Build(messages, 3);
        Check(followup.Contains(source) && !followup.Contains("999.5"), "a question-only follow-up retains the earlier approved snapshot without reading unshared edits");
        await RunConversationR(followup, "ai-pefr-followup", "cat('FOLLOWUP_CONTEXT_OK\\n')", "FOLLOWUP_CONTEXT_OK");
        Check(!ConversationRScript.Build(messages, 1, 0).Contains("stopifnot(length(d)"), "an older reply's export excludes later replies");
        string runFollowup = ConversationRScript.BuildForCurrentSession(messages, 3);
        Check(!runFollowup.Contains(source) && !runFollowup.Contains("d <- before - after"),
            "a follow-up runs without replaying the shared editor snapshot or past suggestions");
        section = await Section();
        Check(section.I("sections") == 1 && !section.B("open") && section.S("all") == "" && section.S("blocks") == "Copy+Run in this R session"
            && section.I("outside") == 0 && NoCodeRow(),
            "a reply with one R block offers Copy and Run in this R session in its closed section, and nothing for all the code: " + section.ToJsonString());
        await RunAndWait(() => Click("0:1"), "a follow-up runs in the same R workspace");
        Check(service.Documents.OfType<frmScript>().Count() == count && ReferenceEquals(original.InteractiveConsole, console),
            "the follow-up's code ran in the existing R session");

        // A reply stopped before it was complete: its completed code can be copied, and is not run from the conversation.
        pane.Composer.Text = "SCRIPT_AI_STOP_AFTER_CODE";
        var stopping = pane.SendAsync();
        bool arrived = false;
        for (int i = 0; i < 300 && !arrived; i++)
        {
            arrived = (await pane.Transcript.TextAsync()).Contains("And then", StringComparison.Ordinal);
            if (!arrived) await Task.Delay(50);
        }
        Check(arrived && Field(pane, "pending") != null, "a reply is arriving, with one completed R block, when the user stops it");
        pane.Stop();
        await stopping;
        await pane.Transcript.SettledAsync();
        section = await Section();
        Check(messages.Last().B("incomplete") && section.I("sections") == 1
            && section.S("blocks") == "Copy+Run in this R session (disabled)" && section.S("all") == "",
            "a stopped reply keeps Copy for its completed code, and its Run is disabled: " + section.ToJsonString());
        int beforeStopped = CompletedCommands();
        await Web().ExecuteScriptAsync("""
            [...document.querySelectorAll('.message.assistant')].at(-1).querySelectorAll('[data-code=run]').forEach(b => { b.disabled = false; b.click(); })
            """);
        await Task.Delay(800);
        Check(CompletedCommands() == beforeStopped && console.NativeState == "ready", "a stopped reply's code is not run even when its Run is forced");
        await RunAndWait(() => console.SubmitAsync("stopifnot(!exists('stopped_reply_ran'))", "script"), "the R session holds nothing from the stopped reply");

        pane.NewConversation();
        pane.Composer.Text = "A new unrelated example";
        await pane.SendAsync();
        await pane.Transcript.SettledAsync();
        var newMessages = (JsonArray)Field(Field(pane, "chat"), "Messages");
        Check(!ConversationRScript.BuildForCurrentSession(newMessages, 1).Contains("before <-"),
            "a new conversation does not replay old or unshared data");

        var language = (ComboBox)Field(original, "cboLanguage");
        language.SelectedIndex = 0;
        await pane.Transcript.SettledAsync();
        section = await Section();
        Check(section.I("sections") == 1 && !section.B("open") && section.S("blocks") == "Copy+Open in R" && section.S("all") == "" && NoCodeRow(),
            "switching the same script window to C# gives the reviewable Open in R in the section: " + section.ToJsonString());
        // Several blocks where the code does not run in an R session: Open all in R opens them as one script for review.
        pane.Composer.Text = "PEFR_CONTEXT_SESSION";
        await pane.SendAsync();
        await pane.Transcript.SettledAsync();
        section = await Section();
        Check(section.S("blocks") == "Copy+Open in R|Copy+Open in R" && section.S("all") == "Copy all R code|Open all in R" && NoCodeRow(),
            "a reply with two R blocks in a C# script window has Open in R on each, then Copy all R code and Open all in R: " + section.ToJsonString());
        int beforeOpenAll = CompletedCommands();
        await Click("all:1");
        await Wait(() => service.Documents.OfType<frmScript>().Count() == count + 1, "Open all in R opens one new script");
        var opened = (frmScript)main.ActiveMdiChild;
        string openedCode = opened.LearningScript;
        Check(openedCode.IndexOf("d <- before - after", StringComparison.Ordinal) is >= 0 and var first
            && openedCode.IndexOf("print(t.test(d, mu = 0))", StringComparison.Ordinal) > first
            && !opened.LearningRunning && opened.LearningOutput.Length == 0 && CompletedCommands() == beforeOpenAll,
            "the script holds the reply's two R blocks in order, and nothing has run");
        Check(opened.Text.Contains("AI suggestion", StringComparison.Ordinal) && !opened.Text.Contains("review before running", StringComparison.Ordinal),
            "the suggestion's window is named AI suggestion and no longer, so its tab and the file names offered for it stay short: " + opened.Text);
        CloseTestDocument(opened);
        // The pane goes with the script window in front, so it is shown for the original window again.
        original.Activate();
        service.ShowScriptAI(original);
        await pane.Transcript.SettledAsync();
        language.SelectedIndex = 1;
        await pane.Transcript.SettledAsync();
        section = await Section();
        Check(section.I("sections") == 1 && !section.B("open") && section.S("blocks") == "Copy+Run this block|Copy+Run this block"
            && section.S("all") == "Copy all R code|Run all blocks" && NoCodeRow(),
            "switching the same script window to R restores the Run actions: " + section.ToJsonString());

        // The report pane has no R workspace. Its replies are laid out as the other assistants': the explanation, then one
        // closed Suggested R code section with Copy and the review-before-run Open in R on each block, and for several
        // blocks Copy all R code and Open all in R after them. It has no row of R buttons under the conversation.
        var report = (frmReportWebView)main.CreateReport();
        service.ShowReportAI(report);
        pane.Composer.Text = "PEFR_CONTEXT_SESSION";
        await pane.SendAsync();
        await pane.Transcript.SettledAsync();
        section = await Section();
        Check(section.I("sections") == 1 && !section.B("open") && section.S("summary") == "Suggested R code" && section.B("last")
            && section.S("all") == "Copy all R code|Open all in R" && section.S("blocks") == "Copy+Open in R|Copy+Open in R"
            && section.I("outside") == 0 && NoCodeRow(),
            "a Report AI reply with two R blocks shows its explanation, then one closed section: Copy and Open in R on each block, then Copy all R code and Open all in R: " + section.ToJsonString());
        await Click("all:1");
        await Wait(() => service.Documents.OfType<frmScript>().Count() == count + 1, "Report AI's Open all in R opens one new script");
        var reportAll = (frmScript)main.ActiveMdiChild;
        string reportAllCode = reportAll.LearningScript;
        Check(reportAllCode.IndexOf("d <- before - after", StringComparison.Ordinal) is >= 0 and var firstBlock
            && reportAllCode.IndexOf("print(t.test(d, mu = 0))", StringComparison.Ordinal) > firstBlock
            && !reportAll.LearningRunning && reportAll.LearningOutput.Length == 0,
            "the script holds the reply's two R blocks in order for review, and nothing has run");
        CloseTestDocument(reportAll);
        report.Activate();
        service.ShowReportAI(report);
        await pane.Transcript.SettledAsync();
        pane.Composer.Text = "Give me an R example";
        await pane.SendAsync();
        await pane.Transcript.SettledAsync();
        section = await Section();
        Check(section.I("sections") == 1 && !section.B("open") && section.S("all") == "" && section.S("blocks") == "Copy+Open in R"
            && section.I("outside") == 0 && NoCodeRow(),
            "a Report AI reply with one R block has Copy and Open in R in its closed section, and no row under the conversation: " + section.ToJsonString());
        await Click("0:1");
        await Wait(() => service.Documents.OfType<frmScript>().Count() == count + 1, "Report AI opens a new, reviewable script");
        var review = (frmScript)main.ActiveMdiChild;
        Check(review.LearningScript.Contains("mean(x)") && !review.LearningRunning && review.LearningOutput.Length == 0,
            "Report AI leaves the suggestion for the user to review before running");
        pane.Hide();
        CloseTestDocument(review);
        CloseTestDocument(report);
        CloseTestDocument(original);

        grid.LoadLearningExample(JsonNode.Parse("""[{"title":"Before","values":[312,242,340]},{"title":"After","values":[300,201,232]}]""")!.AsArray());
        var context=new QuestionContext([grid],true,CancellationToken.None);
        var data=await context.CallAsync("statsdirect_read_data",new JsonObject{["documentId"]=grid.Id(),["firstRow"]=2,["lastRow"]=4,["columns"]=new JsonArray(0,1)});
        string datasetId=RScriptWriter.Quote(data.S("datasetId"));
        string aliases=$"before <- .statsdirect_data[[{datasetId}]][['column_0']]\nafter <- .statsdirect_data[[{datasetId}]][['column_1']]\n";
        var snapshotMessages=new JsonArray(new JsonObject{["role"]="assistant",["rData"]=context.RData,["text"]="```r\n"+aliases+"d <- before - after\n```"});
        grid.LoadLearningExample(JsonNode.Parse("""[{"title":"Replaced","values":[999]}]""")!.AsArray());
        Check(data.S("rCode")==context.RData,"worksheet tools expose the same R bindings used by the local export");
        await RunConversationR(ConversationRScript.Build(snapshotMessages,0),"ai-workbook-snapshot","stopifnot(identical(before,c(312,242,340)),identical(after,c(300,201,232)))\ncat('WORKBOOK_CONTEXT_OK\\n')","WORKBOOK_CONTEXT_OK");
        snapshotMessages.Add(new JsonObject { ["role"] = "assistant", ["text"] = "```r\ncat(mean(.statsdirect_data[[" + datasetId + "]][['column_0']]))\n```" });
        string currentSession = ConversationRScript.BuildForCurrentSession(snapshotMessages, 1, 0);
        Check(currentSession.Contains(context.RData) && !currentSession.Contains("d <- before - after"),
            "the current-session action includes an earlier fixed workbook snapshot without re-executing the earlier reply");
        await RunConversationR(currentSession, "ai-session-workbook-snapshot", "cat('SESSION_WORKBOOK_CONTEXT_OK\\n')", "SESSION_WORKBOOK_CONTEXT_OK");
        // Copy: code that reads worksheet values takes the fixed values with it, so that it runs wherever it is pasted.
        string readsValues = ConversationRScript.Blocks(snapshotMessages[1].S("text"))[0];
        string copiedCode = ConversationRScript.ForClipboard(snapshotMessages, 1, readsValues);
        Check(copiedCode == "# Worksheet values read for this code (fixed snapshot)\n" + context.RData + "\n" + readsValues,
            "Copy puts the fixed worksheet values that the code reads before the code");
        await RunConversationR(copiedCode, "ai-copied-workbook-snapshot", "cat('COPIED_WORKBOOK_CONTEXT_OK\\n')", "COPIED_WORKBOOK_CONTEXT_OK");
        Check(ConversationRScript.ForClipboard(snapshotMessages, 1, "d <- before - after") == "d <- before - after",
            "Copy leaves code that reads no worksheet values as it is");
        string otherData = ConversationRScript.Dataset(new JsonObject
        {
            ["datasetId"] = "0123456789abcdef0123456789abcdef", ["documentId"] = "StatsDirectForm:1", ["workbook"] = "Workbook", ["sheet"] = "Sheet",
            ["range"] = "A2:A3", ["columns"] = new JsonArray(new JsonObject { ["index"] = 0, ["values"] = new JsonArray(7, 8) })
        });
        var twoSnapshots = new JsonArray(
            new JsonObject { ["role"] = "assistant", ["rData"] = context.RData, ["text"] = "```r\n1\n```" },
            new JsonObject { ["role"] = "assistant", ["rData"] = otherData + "\n" + context.RData, ["text"] = "```r\n2\n```" });
        string named = ConversationRScript.ForClipboard(twoSnapshots, 1, "x <- .statsdirect_data[[\"0123456789abcdef0123456789abcdef\"]]$column_0");
        Check(named.Contains(otherData) && !named.Contains(data.S("datasetId")), "Copy takes only the worksheet values that the code names");
        string whole = ConversationRScript.ForClipboard(twoSnapshots, 1, "x <- .statsdirect_data[[1]]");
        Check(whole.Contains(otherData) && whole.Split(context.RData.TrimEnd('\n')).Length == 2,
            "code that reads the list another way takes every snapshot of the conversation, each once");
        var literal=new JsonObject{["datasetId"]="escaped",["columns"]=new JsonArray(new JsonObject{["index"]=3,["values"]=new JsonArray("quoted\"\\\ntext",null,"plain")},new JsonObject{["index"]=7,["values"]=new JsonArray(2,null,4)})};
        await RunConversationR(ConversationRScript.Dataset(literal),"ai-literal-data","stopifnot(identical(.statsdirect_data[['escaped']][['column_3']],c(\"quoted\\\"\\\\\\ntext\",NA,\"plain\")),identical(.statsdirect_data[['escaped']][['column_7']],c(2,NA,4)))\ncat('LITERAL_CONTEXT_OK\\n')","LITERAL_CONTEXT_OK");
        await TestSnapshotMetadata();
        await TestMiscopiedDataKey(grid);
        Check(ConversationRScript.Blocks("```python\nno_r()\n```\n~~~RSCRIPT\nx <- 1\n~~~\n```r\nincomplete <-").SequenceEqual(new[]{"x <- 1"}),"R extraction accepts Rscript and tilde fences but excludes other languages and unfinished blocks");
        Check(ConversationRScript.Build(new JsonArray(new JsonObject{["role"]="user",["rSource"]=source,["text"]="```r\nmean(before)\n```"}),0,0).Contains(source),"R blocks in the user's own question still open with their source context");
    }
    /// <summary>True when the Windows clipboard holds text alone, or nothing: a check may then use it and put the text back.</summary>
    static bool ClipboardHoldsOnlyText()
    {
        var data = Clipboard.GetDataObject();
        return data == null || data.GetFormats(false).All(format => format is "UnicodeText" or "Text" or "OEMText" or "Locale" or "System.String");
    }
    static async Task TestSnapshotMetadata()
    {
        // A real random UUID can contain 999. Metadata and another approved column
        // must not be mistaken for the replacement value in the edited column.
        const string id = "99900000000040008000000000000001";
        var data = new JsonObject {
            ["datasetId"] = id, ["documentId"] = "StatsDirectForm:999",
            ["workbook"] = "Workbook 999", ["sheet"] = "Sheet 999", ["range"] = "A2:B3",
            ["columns"] = new JsonArray(
                new JsonObject { ["index"] = 0, ["values"] = new JsonArray(101, 102) },
                new JsonObject { ["index"] = 1, ["values"] = new JsonArray(999, 201) })
        };
        string frozen = ConversationRScript.Dataset(data);
        data["columns"][0]["values"][0] = 999;
        string exported = ConversationRScript.Build(new JsonArray(new JsonObject {
            ["role"] = "assistant", ["rData"] = frozen, ["text"] = "```r\ninvisible(.statsdirect_data)\n```"
        }), 0);
        Check(exported.Contains(frozen), "Open in R keeps the frozen snapshot when IDs, labels and other data contain the edited value");
        await RunConversationR(exported, "ai-snapshot-metadata",
            $"x <- .statsdirect_data[[{RScriptWriter.Quote(id)}]]\n" +
            "stopifnot(length(.statsdirect_data)==1,identical(x$column_0,c(101,102)),identical(x$column_1,c(999,201))," +
            "identical(attr(x,'statsdirect'),list(documentId='StatsDirectForm:999',workbook='Workbook 999',sheet='Sheet 999',range='A2:B3')))\ncat('SNAPSHOT_METADATA_OK\\n')",
            "SNAPSHOT_METADATA_OK");
    }
    // 22 December 2026: the real Microsoft Copilot wrote the lookup of the selected values with the last character of its key
    // missing, and its paired t test stopped in complete.cases() with "no input has determined the number of cases". The code
    // below is that reply's, with the made-up values it was given.
    static async Task TestMiscopiedDataKey(frmSpreadsheetGear grid)
    {
        const string key = "df1203ddc74249d0adf8e88353479fcf", other = "0123456789abcdef0123456789abcdef";
        const string note = ConversationRScript.CorrectedKeyNote;
        static string Data(string id) => ConversationRScript.Dataset(new JsonObject
        {
            ["datasetId"] = id, ["documentId"] = "StatsDirectForm:1", ["workbook"] = "Made-up peak flow", ["sheet"] = "Fictional data", ["range"] = "$A$2:$B$10",
            ["columns"] = new JsonArray(
                new JsonObject { ["index"] = 0, ["values"] = new JsonArray(310, 242, 340, 388, 294, 253, 391, 401, 287) },
                new JsonObject { ["index"] = 1, ["values"] = new JsonArray(212, 188, 260, 371, 271, 238, 285, 310, 266) })
        });
        static string Code(string written, string quote = "\"") => "# Selected worksheet data\nd <- .statsdirect_data[[" + quote + written + quote + "]]\n\nbefore <- d$column_0\nafter <- d$column_1\n\n"
            + "complete <- complete.cases(before, after)\nbefore <- before[complete]\nafter <- after[complete]\n\nresult <- t.test(\n  before,\n  after,\n  paired = TRUE,\n  conf.level = 0.95\n)\n\nprint(result)";
        static JsonArray Reply(string code, string rData) => new(new JsonObject { ["role"] = "assistant", ["rData"] = rData, ["text"] = "```r\n" + code + "\n```" });
        string Opened(string written, string rData = null) => ConversationRScript.Build(Reply(Code(written), rData ?? Data(key)), 0, currentReplyOnly: true);

        string miscopied = key[..^1];
        string script = Opened(miscopied);
        Check(script.Contains(note + "\n" + Code(key) + "\n", StringComparison.Ordinal) && !script.Contains(miscopied + "\"", StringComparison.Ordinal),
            "Open in R corrects a worksheet lookup whose key the assistant miscopied by one character, and says so above the code");
        await RunConversationR(script, "ai-miscopied-data-key",
            "stopifnot(identical(before, c(310, 242, 340, 388, 294, 253, 391, 401, 287)), abs(unname(result$estimate) - 505 / 9) < 1e-9)\ncat('MISCOPIED_KEY_OK\\n')", "MISCOPIED_KEY_OK");
        string dashed = key[..8] + "-" + key[8..12] + "-" + key[12..16] + "-" + key[16..20] + "-" + key[20..];
        foreach (var (written, how) in new[]
        {
            (key.ToUpperInvariant(), "in capitals"), (dashed, "with a GUID's dashes"), ("{" + dashed.ToUpperInvariant() + "}", "as a GUID in braces"),
            (key[..8], "cut to its first eight characters"), (key[..20], "cut to its first twenty characters"),
            (key[..10] + "0" + key[11..], "with one character changed"), (key[..5] + key[4..], "with one character doubled"),
            (key[1..9] + key[10..20] + key[21..], "with three characters dropped"), (key[..12] + "xyz" + key[12..], "with three characters added")
        })
            Check(Opened(written).Contains(note + "\n" + Code(key) + "\n", StringComparison.Ordinal), "a worksheet lookup whose key is written " + how + " is corrected");
        Check(ConversationRScript.CorrectKeys(Code(miscopied, "'"), new HashSet<string> { key }) == note + "\n" + Code(key, "'"),
            "a miscopied key between single quotes is corrected, and the quotes stay");
        Check(Opened(key) == "# AI suggestion — review before running. Nothing has run automatically.\n# Includes the fixed worksheet values read for this reply.\n"
            + "\n# Worksheet values read for this reply (fixed snapshot)\n" + Data(key) + "\n\n# Selected reply — R block 1\n" + Code(key) + "\n",
            "code that names its worksheet values correctly opens exactly as before, with no note");
        foreach (var (written, why) in new[]
        {
            (key[..7], "a beginning of seven characters"), (key[4..], "a key with four characters dropped"), ("paired_data", "another name"),
            ("<datasetId>", "the placeholder"), (other, "the key of values that were not read")
        })
            Check(Opened(written).Contains("\n" + Code(written) + "\n", StringComparison.Ordinal) && !Opened(written).Contains(note, StringComparison.Ordinal),
                "a worksheet lookup by " + why + " is left as the assistant wrote it");
        string twin = key[..^1] + "0";
        Check(!Opened(miscopied, Data(key) + "\n" + Data(twin)).Contains(note, StringComparison.Ordinal),
            "a miscopied key that could mean either of two snapshots is left as the assistant wrote it");
        string positional = "x <- .statsdirect_data[[1]]$column_0\ny <- get(\".statsdirect_data\")";
        Check(ConversationRScript.CorrectKeys(positional, new HashSet<string> { key }) == positional
            && ConversationRScript.CorrectKeys(Code(miscopied), new HashSet<string>()) == Code(miscopied),
            "a lookup by position, an indirect lookup and code in a conversation without snapshots are left as they are");

        var conversation = new JsonArray(
            new JsonObject { ["role"] = "assistant", ["rData"] = Data(other), ["text"] = "```r\nfirst <- .statsdirect_data[[\"" + other[..^2] + "\"]]$column_0\n```" },
            new JsonObject { ["role"] = "assistant", ["rData"] = Data(key), ["text"] = "```r\n" + Code(miscopied) + "\n```" });
        string whole = ConversationRScript.Build(conversation, 1);
        Check(whole.Contains(note + "\nfirst <- .statsdirect_data[[\"" + other + "\"]]$column_0\n", StringComparison.Ordinal)
            && whole.Contains(note + "\n" + Code(key) + "\n", StringComparison.Ordinal),
            "a script of the whole conversation corrects the miscopied key of an earlier reply's code and of the selected reply's code");
        string session = ConversationRScript.BuildForCurrentSession(conversation, 1, 0);
        Check(session.Contains(note + "\n" + Code(key) + "\n", StringComparison.Ordinal) && session.Contains(Data(other), StringComparison.Ordinal),
            "Run in this R session corrects a miscopied key");
        string copied = ConversationRScript.ForClipboard(conversation, 1, Code(miscopied));
        Check(copied == "# Worksheet values read for this code (fixed snapshot)\n" + Data(key) + "\n" + note + "\n" + Code(key),
            "Copy corrects a miscopied key and takes only the worksheet values that the code means");
        await RunConversationR(copied, "ai-copied-miscopied-data-key", "stopifnot(length(.statsdirect_data) == 1, abs(unname(result$estimate) - 505 / 9) < 1e-9)\ncat('COPIED_MISCOPIED_KEY_OK\\n')", "COPIED_MISCOPIED_KEY_OK");

        // One question, two reads, and code that names one read correctly and miscopies the key of the other.
        grid.LoadLearningExample(JsonNode.Parse("""[{"title":"Before","values":[312,242,340]},{"title":"After","values":[300,201,232]}]""")!.AsArray());
        var context = new QuestionContext([grid], true, CancellationToken.None);
        async Task<string> Read(int column) => (await context.CallAsync("statsdirect_read_data",
            new JsonObject { ["documentId"] = grid.Id(), ["firstRow"] = 2, ["lastRow"] = 4, ["columns"] = new JsonArray(column) })).S("datasetId");
        string first = await Read(0), second = await Read(1);
        var both = new JsonObject { ["role"] = "assistant", ["text"] = "```r\nbefore <- .statsdirect_data[[\"" + first + "\"]]$column_0\nafter <- .statsdirect_data[[\"" + second[..^1] + "\"]]$column_1\n```" };
        context.AttachWorksheetReads(both);
        Check(first != second && both.S("rData").Contains(first, StringComparison.Ordinal) && both.S("rData").Contains(second, StringComparison.Ordinal),
            "a reply whose code names one read correctly and miscopies the key of another keeps both snapshots");
        await RunConversationR(ConversationRScript.Build(new JsonArray(both), 0, currentReplyOnly: true), "ai-two-reads-one-miscopied",
            "stopifnot(identical(before, c(312, 242, 340)), identical(after, c(300, 201, 232)))\ncat('TWO_READS_ONE_MISCOPIED_OK\\n')", "TWO_READS_ONE_MISCOPIED_OK");
        var one = new JsonObject { ["role"] = "assistant", ["text"] = "```r\nafter <- .statsdirect_data[[\"" + second[..^1] + "\"]]$column_1\n```" };
        context.AttachWorksheetReads(one);
        Check(one.S("rData").Contains(second, StringComparison.Ordinal) && !one.S("rData").Contains(first, StringComparison.Ordinal),
            "a reply whose code miscopies the key of one read keeps only the snapshot that the code means");
        grid.LoadLearningExample(JsonNode.Parse("""[{"title":"Replaced","values":[999]}]""")!.AsArray());
    }

    static async Task RunConversationR(string code,string name,string assertions,string marker)
    {
        string folder=Path.Combine(artifacts,name);Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,"check.R");File.WriteAllText(path,code+"\n"+assertions);
        string executable=Environment.GetEnvironmentVariable("STATSDIRECT_RSCRIPT")??Path.Combine(StatsDirect.R.RController.PreferredRVersion()?.BinPath??@"C:\Program Files\R\R-none\bin\x64","Rscript.exe");
        var start=new ProcessStartInfo(executable){WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        start.ArgumentList.Add("--vanilla");start.ArgumentList.Add(path);
        using var process=Process.Start(start)!;
        Task<string> stdout=process.StandardOutput.ReadToEndAsync(),stderr=process.StandardError.ReadToEndAsync();
        try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(45));}catch{process.Kill(true);throw;}
        string output=await stdout+await stderr;File.WriteAllText(Path.Combine(folder,"output.txt"),output);
        // An error of R begins its line. "Std. Error" is a column of an ordinary summary.
        Check(process.ExitCode==0&&output.Contains(marker)&&!System.Text.RegularExpressions.Regex.IsMatch(output,@"(?m)^\s*Error\b"),name+": real R executes the exported script and validates the original data ("+output.Trim().TakeLast(100).Aggregate("",(s,c)=>s+c)+")");
    }
}

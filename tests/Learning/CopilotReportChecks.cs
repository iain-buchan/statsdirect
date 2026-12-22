using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    // Neither snapshot provider can call a local tool. StatsDirect asks for permission before sending the report question.
    private static async Task TestSnapshotReports(frmMain main, AIProvider provider)
    {
        const string title = "PRIVATE_REPORT_NAME", result = "PRIVATE_REPORT_RESULT_672319";
        const string note = "PRIVATE_REPORT_FREE_TEXT", record = "PRIVATE_REPORT_RUN_RECORD", foreign = "PRIVATE_OTHER_RESULT";
        const string general = "Why use the median for skewed data?", interpret = "Please interpret the report results";
        const string declined = interpret + " for DECLINED_81327.";
        const string retry = "Please interpret the report results for GRANTED_71430 in plain language.";
        const string followUp = "Please explain the report results again for GRANTED_71430.";
        const string draft = "UNSENT_REPORT_DRAFT";
        var claude = provider == AIProvider.Claude ? new ClaudeFixture("claude-reports") : null;
        var microsoft = claude == null ? new CopilotFixture("copilot-reports") { Saved = true } : null;
        var prompts = claude?.Prompts ?? microsoft.Prompts;
        var chatGPT = claude?.ChatGPT ?? microsoft.ChatGPT;
        using var service = UseService(main, provider + " reports Learning", claude?.Start() ?? microsoft.Start(), []);
        frmSpreadsheetGear grid = null;
        frmReportWebView report = null, other = null;
        try
        {
            await service.ChangeProviderAsync(provider);
            if (claude != null) await service.Tutor.ConnectClaudeAsync(ClaudeFixture.Key, CancellationToken.None);
            Check(service.Tutor.Provider == provider && service.Tutor.Connected, "the report test starts with the fake " + provider + " account");
            grid = (frmSpreadsheetGear)main.CreateGrid("Shared workbook");
            grid.LoadLearningExample(new JsonArray(new JsonObject { ["title"] = "Response", ["values"] = new JsonArray(15, 31, 22) }));
            report = (frmReportWebView)main.CreateReport();
            other = (frmReportWebView)main.CreateReport();
            await Task.WhenAll(report.LearningReport.Ready, other.LearningReport.Ready).WaitAsync(TimeSpan.FromSeconds(40));
            await report.LearningReport.AppendAsync("<p>" + result + "</p>", "Synthetic analysis", "TUnpaired", 0,
                new JsonObject { ["privateSource"] = record }.ToJsonString());
            await report.LearningReport.AppendAsync("<p>" + note + "</p>", "Personal notes", "", 0);
            await other.LearningReport.AppendAsync("<p>" + foreign + "</p>", "Another analysis", "TUnpaired", 0);
            report.Text = title;

            var pane = await OpenWorksheetAssistant(main, service, grid);
            var messages = (JsonArray)Field(Field(pane, "chat"), "Messages");
            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            report.Activate();
            await Wait(() => main.ActiveMdiChild == report && pane.WorksheetMode && service.Sharing.Accepts([grid.Id()]),
                "a real report is in front while the confirmed workbook remains bound to Worksheet AI");

            JsonNode Payload(int index)
            {
                string prompt = prompts[index];
                return JsonNode.Parse(prompt[(prompt.LastIndexOf('\n') + 1)..]);
            }
            bool OnlyApprovedResult(JsonNode payload)
            {
                var rows = payload["approvedReportResults"].A("results");
                return rows.Count == 1 && rows[0].S("operation") == "TUnpaired" && rows[0].S("text").Contains(result);
            }

            async Task Decline()
            {
                int before = prompts.Count;
                await AskAboutReport(pane, declined, report.Text, "a request to interpret results names the report on a Yes or No card");
                Check(prompts.Count == before, "the report question waits locally for permission");
                await ClickWorksheetAction(pane, "no");
                await Wait(() => messages.Last().S("text") == ReportNotReadReply && Field(pane, "pending") == null,
                    "No receives the local acknowledgement");
                Check(await WorksheetActionSnapshot(pane) == null && prompts.Count == before,
                    "No retires the card without sending a message to the provider");
            }
            string[] localOnly = [title, note, record, foreign, draft, "DECLINED_81327",
                "No, do not read the report.", ReportNotReadReply, "Yes, read the report."];
            bool ExcludesLocalText(string prompt) => localOnly.All(marker => !prompt.Contains(marker));

            // No previous shared turn can mask the first declined question. Test both a change of scope
            // and a neutral follow-up while the workbook stays shared.
            await Decline();
            pane.ShareWorkbook.Checked = false;
            pane.Composer.Text = "What is the mode?";
            await pane.SendAsync();
            Check(prompts.Count == 1 && Payload(0).A("conversation").Last().S("text") == "What is the mode?"
                && ExcludesLocalText(prompts[0]) && !prompts[0].Contains(result) && Payload(0)["selectedData"] == null,
                "turning sharing off after an initial No leaves the declined question and report local");
            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            await Decline();
            pane.Composer.Text = general;
            await pane.SendAsync();
            Check(await WorksheetActionSnapshot(pane) == null && prompts.Count == 2
                && Payload(1).A("conversation").Last().S("text") == general && Payload(1)["approvedReportResults"] == null,
                "a general question is answered without a report request or permission card");
            Check(ExcludesLocalText(prompts[1]) && !prompts[1].Contains(result),
                "the next shared question sends no declined text, permission exchange or report contents");

            // In this conversation the only provider replies quote approved results. This makes the
            // Copilot fake's fixed reply an unambiguous marker when the workbook is shared again.
            pane.NewConversation();
            messages = (JsonArray)Field(Field(pane, "chat"), "Messages");
            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            await Decline();
            await AskAboutReport(pane, retry, report.Text, "after No the next request asks again about this report");
            Check(prompts.Count == 2, "the fresh report request still waits locally for Yes");
            string replyMarker = claude == null ? "COPILOT_ONLY synthetic reply" : "The report shows " + result + ".";
            if (claude != null) claude.ReplyText = replyMarker;
            pane.Composer.Text = draft;
            await ClickWorksheetAction(pane, "yes");
            await Wait(() => prompts.Count == 3 && messages.Last().S("role") == "assistant" && Field(pane, "pending") == null,
                "Yes resumes the paused question exactly once");
            var resumed = Payload(2);
            var turns = resumed.A("conversation");
            Check(turns.Last().S("role") == "user" && turns.Last().S("text") == retry
                && turns.Count(turn => turn.S("text") == retry) == 1 && ExcludesLocalText(prompts[2])
                && pane.Composer.Text == draft && OnlyApprovedResult(resumed),
                "the original request accompanies the visible analysis, leaving the permission answer and unsent draft local");

            pane.Composer.Text = followUp;
            await pane.SendAsync();
            Check(await WorksheetActionSnapshot(pane) == null && prompts.Count == 4
                && Payload(3).A("conversation").Last().S("text") == followUp && OnlyApprovedResult(Payload(3)),
                "the same report can be interpreted again without a second permission card");
            var continued = Payload(3).A("conversation");
            Check(continued.Count >= 3 && continued[^3].S("text") == retry && continued[^2].S("role") == "assistant"
                && continued[^2].S("text") == replyMarker,
                "an ordinary follow-up retains the approved request and answer while the scope stays the same");

            other.Activate();
            await Wait(() => main.ActiveMdiChild == other, "a different report comes to the front");
            await AskAboutReport(pane, interpret, other.Text, "permission for the first report does not extend to a different one");
            Check(prompts.Count == 4, "the second report awaits its own decision before contacting the provider");

            pane.ShareWorkbook.Checked = false;
            report.Activate();
            await Wait(() => main.ActiveMdiChild == report, "the original report is back in front");
            var view = (SpreadsheetGear.Windows.Forms.WorkbookView)Field(grid, "workbookView");
            WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells["A2:A3"]; return true; });
            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            pane.Composer.Text = "How is a range calculated?";
            await pane.SendAsync();
            Check(prompts.Count == 5 && Payload(4)["selectedData"].I("firstRow") == 2 && Payload(4)["selectedData"].I("lastRow") == 3
                && Payload(4)["approvedReportResults"] == null
                && !prompts[4].Contains("GRANTED_71430") && !prompts[4].Contains(replyMarker) && !prompts[4].Contains(result),
                "sharing the workbook again cannot replay a report question or answer from the earlier grant");
            Check(prompts.All(ExcludesLocalText) && chatGPT.Questions == 0,
                "the declined question, permission exchanges, report name, free text, run record, other report and unsent draft stay local");
        }
        finally
        {
            if (other != null) CloseTestDocument(other);
            if (report != null) CloseTestDocument(report);
            if (grid != null) CloseTestDocument(grid);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }
}

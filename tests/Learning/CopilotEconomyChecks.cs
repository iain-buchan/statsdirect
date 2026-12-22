using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private static async Task TestCopilotEconomy(frmMain main)
    {
        var fixture = new CopilotFixture("copilot-economy") { Saved = true };
        using var service = UseService(main, "Copilot economy", fixture.Start(), []);
        var grid = (frmSpreadsheetGear)main.CreateGrid("Private workbook");
        frmReportWebView report = null;
        try
        {
            await service.ChangeProviderAsync(AIProvider.MicrosoftCopilot);
            grid.LoadLearningExample(new JsonArray(new JsonObject { ["title"] = "PRIVATE_LABEL", ["values"] = new JsonArray(10, 20, 30, 999666) }));
            var view = (WorkbookView)Field(grid, "workbookView");
            WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells["A2:A4"]; return true; });
            var pane = await OpenWorksheetAssistant(main, service, grid);
            var messages = (JsonArray)Field(Field(pane, "chat"), "Messages");
            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            async Task Ask(string question)
            {
                pane.Composer.Text = question;
                await pane.SendAsync();
            }
            var menu = ((Control)Field(pane, "view")).Controls.OfType<ToolStrip>().Single()
                .Items.OfType<ToolStripDropDownButton>().Single().DropDownItems;
            var quick = (ToolStripMenuItem)menu["copilotQuick"];
            quick.DropDownItems.OfType<ToolStripMenuItem>().Single(x => x.Text == "Standard deviation").PerformClick();
            Check(pane.Composer.Text == "What is a standard deviation?" && fixture.Prompts.Count == 0,
                "choosing a local example prepares an editable draft without sending");
            pane.Composer.Text += " How should I handle clustering?";
            await pane.SendAsync();
            Check(fixture.Prompts.Count == 0 && pane.Composer.Text.EndsWith("clustering?")
                && ((Label)Field(pane, "status")).Text.Contains("draft has changed"),
                "an edited local draft cannot silently become an online request");
            await Ask("What is a standard deviation?");
            Check(fixture.Prompts.Count == 0 && messages.Last().S("text").Contains("StatsDirect"),
                "a definition costs no Copilot request and names its local source");
            await Ask("Summarise my selection.");
            string summary = messages.Last().S("text");
            Check(fixture.Prompts.Count == 0 && summary.Contains("mean = 20") && !summary.Contains("999666")
                && !summary.Contains("PRIVATE_LABEL"), "only the approved numeric selection is summarised locally");
            pane.ShareWorkbook.Checked = false;
            await Ask("Summarise my selection.");
            Check(fixture.Prompts.Count == 0 && !messages.Last().S("text").Contains("mean = 20"),
                "no summary is recovered from an earlier selection after withdrawal");
            await Ask("Help me choose a statistical method.");
            var guide = await WaitForWorksheetAction(pane, "clarify");
            Check(fixture.Prompts.Count == 0 && guide.A("choices").Count > 1, "the built-in question opens the local method guide");
            pane.NewConversation();
            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            messages = (JsonArray)Field(Field(pane, "chat"), "Messages");

            report = (frmReportWebView)main.CreateReport();
            await report.LearningReport.Ready.WaitAsync(TimeSpan.FromSeconds(40));
            const string result = """
                <p>Paired t test<br>For differences between PRIVATE_BEFORE and PRIVATE_AFTER:<br>
                Mean of differences = 56.111111 (n = 9)<br>Standard deviation = 34.173983<br>Standard error = 11.391328<br>
                95% CI = 29.842662 to 82.37956<br>df = 8<br>t = 4.925774<br>One sided P = 0.0006<br>Two sided P = 0.0012</p>
                """;
            string pairedId = await report.LearningReport.AppendAsync(result, "Paired t test", "TPaired", 0);
            report.Text = "PRIVATE_PAIRED_REPORT";
            report.Activate();
            await Wait(() => main.ActiveMdiChild == report && pane.WorksheetMode, "a paired result is in front of the workbook");
            await AskAboutReport(pane, "help me interpret", report.Text, "local interpretation needs explicit report permission");
            await ClickWorksheetAction(pane, "no");
            await Wait(() => messages.Last().S("text") == ReportNotReadReply, "declining the local read is respected");
            await AskAboutReport(pane, "Explain the paired t test result.", report.Text, "a new local request after No asks again");
            pane.Composer.Text = "UNSENT_DRAFT";
            await ClickWorksheetAction(pane, "yes");
            await Wait(() => Field(pane, "pending") == null && messages.Last().S("role") == "assistant", "the local explanation completes");
            string explanation = messages.Last().S("text");
            Check(fixture.Prompts.Count == 0 && explanation.Contains("56.111111") && explanation.Contains("0.0012")
                && !explanation.Contains("PRIVATE_") && pane.Composer.Text == "UNSENT_DRAFT",
                "a local Yes explains just the paired result and preserves an unrelated draft");
            await AskAboutReport(pane, "Interpret the results.", report.Text, "a local Yes grants no ongoing report permission");
            await report.LearningReport.AppendAsync("<p>REPLACEMENT</p>", "Other", "TUnpaired", 0);
            await report.LearningReport.SettledAsync();
            await ClickWorksheetAction(pane, "yes");
            await Wait(() => Field(pane, "pending") == null && messages.Last().S("role") == "user"
                && ((Label)Field(pane, "status")).Text == ReportPermissionChanged,
                "a stale Yes does not answer from the replacement");
            Check(fixture.Prompts.Count == 0 && !messages.ToJsonString().Contains("REPLACEMENT")
                && ((Label)Field(pane, "status")).Text.Contains("changed"), "an edited report invalidates the permission card");
            await Ask("Ask Copilot: What is a median?");
            Check(fixture.Prompts.Count == 1 && fixture.Prompts[0].Contains("What is a median?")
                && new[] { "56.111111", "PRIVATE_BEFORE", "PRIVATE_PAIRED_REPORT", "help me interpret", "Explain the paired",
                    "Interpret the results", "REPLACEMENT", "UNSENT_DRAFT", "999666" }.All(m => !fixture.Prompts[0].Contains(m)),
                "explicit online question keeps previous local exchanges, report, drafts and neighbouring cells out of its history");
            service.ShowReportAI(report, pairedId);
            await Wait(() => Field(pane, "script") == report, "the report pane focuses the original result");
            messages = (JsonArray)Field(Field(pane, "chat"), "Messages");
            pane.ShareWorkbook.Checked = false;
            pane.ShareScript.Checked = true;
            pane.Acknowledge.Checked = true;
            await Ask("Interpret this.");
            Check(fixture.Prompts.Count == 1 && messages.Last().S("text").Contains("56.111111"),
                "the report pane explains the focused result even when there is a newer entry");
            await Ask("Explain the latest result.");
            Check(fixture.Prompts.Count == 1 && !messages.Last().S("text").Contains("56.111111")
                && messages.Last().S("text").Contains("complete paired t test"),
                "an unsupported latest result stays local and cannot fall back to an older paired test");
            pane = await OpenWorksheetAssistant(main, service, grid);
            messages = (JsonArray)Field(Field(pane, "chat"), "Messages");
            fixture.Level = AISecurityLevel.DataSharingRestricted;
            pane.UpdateConnection();
            await Ask("Summarise my selection.");
            Check(fixture.Prompts.Count == 1 && messages.Last().S("text").Contains("restricts document access"),
                "restricted sharing blocks even the local summary");
            fixture.Level = AISecurityLevel.AIRestricted;
            pane.UpdateConnection();
            int old = messages.Count;
            await Ask("What is a median?");
            Check(fixture.Prompts.Count == 1 && messages.Count == old, "AI disabled also prevents Copilot shortcuts");
        }
        finally
        {
            if (report != null) CloseTestDocument(report);
            CloseTestDocument(grid);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }
}

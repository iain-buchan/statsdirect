using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private static async Task TestCopilotPairedWorkflow(frmMain main)
    {
        int attempts = 0;
        var fixture = new CopilotFixture("copilot-paired-workflow") { Saved = true, BeforeSend = () => attempts++ };
        using var service = UseService(main, "Copilot paired workflow", fixture.Start(), fixture.Pages);
        Check(!main.MdiChildren.OfType<frmReportWebView>().Any(), "the paired workflow starts with no report open");
        var grid = PairedWorksheet(main, PrivateWorksheet, privateFixture: true);
        var prefs = SdApplication.SoleInstance.Preferences;
        bool originalDefault = prefs.CanDefaultConfidenceInterval, originalGrouping = prefs.SelectGroupsByIdentifier;
        double originalLevel = prefs.DefaultConfidenceInterval;
        ScriptAIPane pane = null;
        try
        {
            EnsureWorksheetMethodMenus(main);
            prefs.CanDefaultConfidenceInterval = true;
            prefs.DefaultConfidenceInterval = .95;
            prefs.SelectGroupsByIdentifier = false;
            await service.ChangeProviderAsync(AIProvider.MicrosoftCopilot);
            pane = await OpenWorksheetAssistant(main, service, grid);
            await Wait(() => service.Tutor.IsCopilot && service.Tutor.Connected, "the simulated Copilot account is ready");
            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            var messages = (JsonArray)Field(Field(pane, "chat"), "Messages");

            await WaitForWorksheetAction(pane, "compare", ["guide", "browse"]);
            await ClickWorksheetAction(pane, "guide");
            await WaitForWorksheetEvidence(pane, "clarify", "What sort of investigation are you tackling?");
            await ClickWorksheetAction(pane, "within");
            await WaitForWorksheetEvidence(pane, "clarify", "Interval or ratio");
            await ClickWorksheetAction(pane, "interval");
            await CheckPairedDifferenceCard(pane, 5, expectShapiroWilk: true);
            await CheckPairedRecommendation(pane, 5, "normal", "No evidence against a normal distribution of the differences.");
            await ClickWorksheetAction(pane, "normal");
            const string method = "Paired Student t test";
            await CheckWorksheetConfirmation(pane, method, PairedSelection, "A new report");
            Check(!main.InOperation && attempts == 0, "the recommendation waits for confirmation and uses no Copilot request");

            // Exercise the actual native Run button and renderer. The run record is checked
            // independently against the five-pair reference before answering the report card.
            await ContinueWorksheetAnalysis(main, pane, method);
            await Wait(() => main.ActiveMdiChild is frmReportWebView && pane.WorksheetMode,
                "the generated paired report is in front of the worksheet conversation");
            var report = (frmReportWebView)main.ActiveMdiChild;
            await CheckWorksheetPairedResult(report, 1);
            var offer = await WaitForWorksheetAction(pane, "clarify", ["yes", "no"]);
            Check(OneLine(offer.S("text")).Contains($"May I read the report “{report.Text}” and interpret the results?")
                && !messages.ToJsonString().Contains("two-sided P") && attempts == 0,
                "the native result awaits a separate Yes before interpretation");
            int beforeYes = messages.Count;
            await ClickWorksheetAction(pane, "yes");
            await Wait(() => Field(pane, "pending") == null && messages.Count > beforeYes
                && messages.Last().S("role") == "assistant", "the generated result has a completed reply");
            string answer = messages.Last().S("text").Replace(',', '.');
            Check(messages.Last().B("statsDirectOnly") && answer.Contains("5 complete pairs")
                && answer.Contains("was 2.4") && answer.Contains("first measurement was higher")
                && answer.Contains("95% confidence interval") && answer.Contains("two-sided P = 0.009")
                && !answer.Contains(PrivateCell) && !answer.Contains(PrivateWorksheet),
                "StatsDirect explains the native paired mean, direction, confidence interval and P value locally");
            Check(attempts == 0 && fixture.Prompts.Count == 0 && fixture.Pages.Count == 0,
                "method choice, native paired analysis and interpretation require zero Copilot dispatches or sign-in pages");
        }
        finally
        {
            prefs.CanDefaultConfidenceInterval = originalDefault;
            prefs.DefaultConfidenceInterval = originalLevel;
            prefs.SelectGroupsByIdentifier = originalGrouping;
            pane?.Hide();
            foreach (var report in main.MdiChildren.OfType<frmReportWebView>().ToArray()) CloseTestDocument(report);
            CloseTestDocument(grid);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }
}

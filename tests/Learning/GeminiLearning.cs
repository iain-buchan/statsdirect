using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private static async Task TestGeminiOptionsAndLearning(frmMain main)
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STATSDIRECT_USER_DATA_ROOT")))
        {
            using var isolated = new LearningService(main);
            Check(isolated.Storage == Path.Combine(StatsDirect.Configuration.SDConfiguration.MyStatsDirectFolder, "Learning"),
                "An isolated user profile also isolates the saved AI provider and Learning records");
        }
        var f = new GeminiFixture();
        frmScript script = null;
        using var service = UseService(main, "Gemini Learning", f.Start(), []);
        var tutor = service.Tutor;
        try
        {
            var options = InAIOptions(async form =>
            {
                var combo = Part<ComboBox>(form, "aiProvider");
                var primary = Part<Button>(form, "aiPrimary");
                await Wait(() => primary.Enabled && primary.Text.Contains("Google"), "Gemini offers Google sign-in");
                Check(!combo.Enabled && combo.Text == "Google Gemini (via Antigravity)" && f.Starts == 0,
                    "Managed Gemini is clearly labelled without automatic browser sign-in");
                primary.PerformClick();
                await Wait(() => tutor.Connected && primary.Text.Contains("Disconnect"), "Gemini offers Disconnect after sign-in");
                Check(!Part<Button>(form, "aiModel").Visible && !Part<Button>(form, "aiEffort").Visible,
                    "Gemini offers no fallback model or effort");
            });
            service.ShowAIOptions(main);
            await options;
            Check(service.Settings()["provider"].S("id") == "gemini" &&
                service.Settings()["sharingRestriction"] == null, "Unrestricted Learning offers consented Gemini documents");
            script = service.OpenScript("PRIVATE_SCRIPT <- 37106", "PRIVATE_STUDY", false);
            service.Show(false);
            var view = service.View;
            await view.Ready.Task.WaitAsync(TimeSpan.FromSeconds(40));
            await JS(view, "document.querySelector('[data-lesson=precision]').click()");
            int decisions = 0;
            var decision = LearningService.SharingDecision.LessonsOnly;
            service.ConfirmSharing = selected =>
            {
                decisions++;
                Check(selected.Length == 1 && selected[0] == script, "Only the chosen script needs confirmation");
                return decision;
            };
            view.SourceId = script.Id();
            service.RefreshWorkspace();
            await LearningAsk(service, view, "What is statistical precision?");
            Check(decisions == 1 && f.Questions.Single() == "What is statistical precision?" && view.SourceId == "__none__",
                "Declining a document sends only the typed question");
            Check((await JS(view, "document.getElementById('workspaceChoice')!==null")).GetValue<bool>(),
                "Level 1 offers an explicit workspace selector");

            decision = LearningService.SharingDecision.Share;
            view.SourceId = script.Id();
            service.RefreshWorkspace();
            await LearningAsk(service, view, "Explain this script.");
            Check(decisions == 2 && f.Questions.Last().Contains("PRIVATE_SCRIPT") && f.Questions.Last().Contains("37106")
                && !f.Questions.Last().Contains("What is statistical precision?") && !f.Questions.Last().Contains("Synthetic answer.")
                && service.Sharing.Accepts([script.Id()]), "Only the approved script is in Learning's current question");

            f.Level = AISecurityLevel.DataSharingRestricted;
            view.SourceId = script.Id();
            service.RefreshWorkspace();
            await LearningAsk(service, view, "Define variability.");
            var result = service.State.A("conversation").Last();
            Check(f.Questions.Last() == "Define variability." && decisions == 2 && result.A("workspaceSources").Count == 0
                && result.A("courseSources").Count == 0 && view.SourceId == "__none__" && !service.Sharing.Accepts([script.Id()]),
                "Level 2 withdraws grants and excludes prior answers, course and workspace");
            Check((await JS(view, "document.getElementById('workspaceChoice')===null")).GetValue<bool>() &&
                service.Settings().S("sharingRestriction") == AIConnectionText.GeminiSharing, "Level 2 hides document choices");

            f.Level = AISecurityLevel.AIRestricted;
            service.RefreshWorkspace();
            await JS(view, "question.value='PRIVATE_RESTRICTED';send.click()");
            await Task.Delay(200);
            Check(f.Questions.Count == 3 && tutor.Disabled, "Level 3 prevents a Learning page send");
        }
        finally
        {
            service.View?.Close();
            if (script != null) CloseTestDocument(script);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }
}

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
        // Google's command-line program is not there, and nothing can get it (a check's stand-in only). A user had
        // installed the Antigravity app, as "Install Google Antigravity" led him to (22 December 2026): the words name
        // the CLI, and Google's page is one click away.
        var none = new GeminiFixture { ProgramAbsent = true };
        var asked = new List<Uri>();
        using (var lacking = UseService(main, "Gemini without the CLI", none.Start(), asked))
        {
            var absent = InAIOptions(async form =>
            {
                Button primary = Part<Button>(form, "aiPrimary"), secondary = Part<Button>(form, "aiSecondary");
                Label said = Part<Label>(form, "aiMessage"), guidance = Part<Label>(form, "aiGuidance");
                await Wait(() => primary.Enabled && primary.Text.Contains("Google"), "Gemini offers Google sign-in before the CLI is there");
                Check(!secondary.Visible && guidance.Text.Contains("Google Gemini works through the Antigravity CLI, a program from Google.")
                    && guidance.Text.Contains("Continue with Google first downloads it from Google, over 300 MB, and installs it."),
                    "AI Options names the Antigravity CLI and says beforehand that Continue with Google gets it");
                primary.PerformClick();
                await Wait(() => secondary.Visible && secondary.Enabled && primary.Enabled, "Without the CLI, AI Options offers Google's page");
                Check(said.Visible && said.Text == AntigravityProcess.Missing && secondary.Text == frmAIOptions.GetCli && secondary.Text == "&Get Antigravity CLI…"
                    && primary.Text.Contains("Continue with Google") && asked.Count == 0 && none.Starts == 1 && !lacking.Tutor.Connected,
                    "Continue with Google without the CLI says which of Google's programs is missing, and opens no page by itself");
                Check(said.ForeColor == frmAIOptions.FailedAction && guidance.ForeColor != frmAIOptions.FailedAction,
                    "The reason of an action that just failed stands out from the other lines of AI Options");
                secondary.PerformClick();
                await Wait(() => asked.Count == 1 && secondary.Enabled, "Get Antigravity CLI opens a page");
                Check(asked[0].AbsoluteUri == AntigravityProcess.GetStarted && asked[0].Host == "antigravity.google" && asked[0].Scheme == "https"
                    && none.Starts == 1 && secondary.Visible && said.Text == AntigravityProcess.Missing && !lacking.Tutor.Connected,
                    "Get Antigravity CLI opens Google's Get started page in the browser and starts nothing");
                none.ProgramAbsent = false;
                primary.PerformClick();
                await Wait(() => lacking.Tutor.Connected && primary.Text.Contains("Disconnect"), "With the CLI installed, Continue with Google connects");
                Check(!secondary.Visible && !said.Visible && asked.Count == 1 && none.Starts == 2,
                    "Once connected, the offer of Google's page and the message are gone");
            });
            lacking.ShowAIOptions(main);
            await absent;
        }
        // As in StatsDirect itself: Continue with Google gets the program from Google first. Here the download stalls and
        // the user cancels, then a download does not match Google's checksum, then Retry brings the right one.
        var stalling = new AntigravitySetupFixture();
        stalling.ProgramAnswer = _ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StreamContent(new StallingStream(stalling.Bytes[..5000])) };
        var given = new GeminiFixture { Setup = stalling.Start() };
        var opened = new List<Uri>();
        using (var givenUp = UseService(main, "Gemini set-up given up", given.Start(), opened))
        {
            var options = InAIOptions(async form =>
            {
                Button primary = Part<Button>(form, "aiPrimary"), secondary = Part<Button>(form, "aiSecondary");
                Label said = Part<Label>(form, "aiMessage");
                await Wait(() => primary.Enabled && primary.Text.Contains("Google"), "Gemini offers Google sign-in while the CLI is missing");
                var window = InDialog<frmInstallTutor>(async setup =>
                {
                    Button stop = Part<Button>(setup, "installCancel"), retry = Part<Button>(setup, "installRetry");
                    Label status = Part<Label>(setup, "installStatus");
                    await Wait(() => status.Text.StartsWith("Downloading the Antigravity CLI from Google", StringComparison.Ordinal), "The set-up window shows the download from Google");
                    Check(setup.Text == "Set up Google Gemini" && Part<Label>(setup, "installIntro").Text == frmInstallTutor.GeminiIntro
                        && frmInstallTutor.GeminiIntro.Contains("downloads Google's Antigravity CLI, over 300 MB, from Google and installs it for your Windows account")
                        && stop.Text == "Cancel" && !retry.Visible && given.Starts == 0 && opened.Count == 0,
                        "Continue with Google without the CLI opens a set-up window that says what it downloads, before any sign-in");
                    stop.PerformClick();
                    await Wait(() => setup.IsDisposed || !setup.Visible, "Cancel stops the download and closes the set-up window");
                });
                primary.PerformClick();
                await window;
                await Wait(() => secondary.Visible && secondary.Enabled && primary.Enabled, "After a cancelled set-up, AI Options offers Google's page");
                Check(said.Text == AntigravityProcess.Missing && said.Text.Contains("Choose Continue with Google again to let StatsDirect install it")
                    && secondary.Text == frmAIOptions.GetCli && primary.Text.Contains("Continue with Google") && given.Starts == 0 && opened.Count == 0
                    && stalling.Clean && !givenUp.Tutor.Connected,
                    "A cancelled set-up installs and starts nothing, and AI Options says both ways to go on");

                stalling.ProgramAnswer = _ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[4000]) };
                window = InDialog<frmInstallTutor>(async setup =>
                {
                    Button stop = Part<Button>(setup, "installCancel"), retry = Part<Button>(setup, "installRetry");
                    Label status = Part<Label>(setup, "installStatus");
                    await Wait(() => retry.Visible && stop.Text == "Not now", "A set-up that could not finish offers Retry and Not now");
                    Check(status.Text == "Google Gemini setup could not finish: " + AntigravityInstallation.WrongChecksum && stalling.Clean && given.Starts == 0,
                        "A download that does not match Google's checksum is not installed, and the set-up window says so");
                    stalling.ProgramAnswer = null;
                    retry.PerformClick();
                    await Wait(() => setup.IsDisposed || !setup.Visible, "Retry installs the program and closes the set-up window");
                });
                primary.PerformClick();
                await window;
                await Wait(() => givenUp.Tutor.Connected && primary.Text.Contains("Disconnect"), "After Retry, the set-up goes on to the sign-in");
                Check(File.ReadAllBytes(stalling.Program).SequenceEqual(stalling.Bytes) && given.Starts == 1 && !secondary.Visible && !said.Visible,
                    "Retry installs Google's Antigravity CLI and connects, and the message and the offer of Google's page are gone");
            });
            givenUp.ShowAIOptions(main);
            await options;
        }
        // The same with a download that arrives: one click installs the program and goes on to the sign-in.
        var google = new AntigravitySetupFixture();
        var arriving = new GeminiFixture { Setup = google.Start() };
        using (var installed = UseService(main, "Gemini set-up", arriving.Start(), []))
        {
            var options = InAIOptions(async form =>
            {
                Button primary = Part<Button>(form, "aiPrimary"), secondary = Part<Button>(form, "aiSecondary");
                await Wait(() => primary.Enabled && primary.Text.Contains("Google"), "Gemini offers Google sign-in while the CLI is missing");
                Check(!google.Start().IsInstalled && arriving.Starts == 0, "Looking at AI Options downloads nothing");
                // The set-up window closes by itself when the program is installed.
                primary.PerformClick();
                await Wait(() => installed.Tutor.Connected && primary.Text.Contains("Disconnect"), "After the set-up, Continue with Google goes straight on to the sign-in");
                Check(File.ReadAllBytes(google.Program).SequenceEqual(google.Bytes) && google.Google.Asked.Count == 2 && arriving.Starts == 1
                    && !secondary.Visible && !Part<Label>(form, "aiMessage").Visible && !Application.OpenForms.OfType<frmInstallTutor>().Any(),
                    "One click on Continue with Google installs Google's Antigravity CLI and connects");
            });
            installed.ShowAIOptions(main);
            await options;
        }
        // "Sign in again" asks for a new sign-in, not the saved one. It gets the missing program first all the same.
        var afresh = new AntigravitySetupFixture();
        var asking = new GeminiFixture { Setup = afresh.Start() };
        using (var again = UseService(main, "Gemini set-up before a new sign-in", asking.Start(), []))
        {
            await again.SignInAsync(main, useSaved: false);
            await Wait(() => again.Tutor.Connected, "A new sign-in without the CLI installs it and connects");
            Check(File.ReadAllBytes(afresh.Program).SequenceEqual(afresh.Bytes) && asking.Starts == 1 && !again.Tutor.GeminiProgramMissing,
                "A new sign-in gets Google's Antigravity CLI first, as Continue with Google does");
        }
        var f = new GeminiFixture { StartTimeout = TimeSpan.FromSeconds(60), QuietAfter = TimeSpan.FromSeconds(1), FirstPause = TimeSpan.FromSeconds(2) };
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

            // A question that Google begins to answer late. The page's own words come back with the first sign of the answer.
            await JS(view, "window.said=[];new MutationObserver(()=>{const now=document.getElementById('chatStatus')?.textContent??'';"
                + "if(said.at(-1)!==now)said.push(now);}).observe(document.body,{childList:true,characterData:true,subtree:true});true");
            f.Fault = "slow-start";
            await LearningAsk(service, view, "What is statistical precision?");
            f.Fault = null;
            var said = (await JS(view, "said")).AsArray().Select(words => words.GetValue<string>()).ToArray();
            Check(said.SequenceEqual(["The tutor is thinking…", AIReplyActivity.GeminiQuiet, "The tutor is thinking…", ""]) && f.Questions.Count == 2,
                "Learning says that Google may be busy, until the first sign of an answer: " + string.Join(" / ", said));
            f.Questions.RemoveAt(1);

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

using StatsDirect.UI;
using StatsDirect.UI.Learning;

internal static partial class Program
{
    private static async Task TestLearningDisclosureBoundaries(frmMain main)
    {
        const string folder = "Learning disclosure boundaries";
        var provider = new MockProvider("learning-disclosure") { Saved = Ada };
        frmScript script = null;
        try
        {
            using (var tutor = provider.Start())
            using (var service = UseService(main, folder, tutor, []))
            {
                // The existing SCRIPT_AI_STOP_AFTER_CODE mock streams this script fragment, then waits.
                script = service.OpenScript("stopped_reply_ran <- TRUE\n", "Fictional study", false);
                await service.CheckConnectionAsync();
                service.Show(false);
                var view = service.View;
                await view.Ready.Task.WaitAsync(TimeSpan.FromSeconds(40));
                await JS(view, "document.querySelector('[data-lesson=precision]').click()");
                await LearningAsk(service, view, "LESSON_BEFORE_CANCEL");

                bool cancelled = false;
                service.ConfirmSharing = _ => { cancelled = true; return LearningService.SharingDecision.Cancel; };
                view.SourceId = script.Id();
                service.RefreshWorkspace();
                await JS(view, "question.value='CANCELLED_LOCAL_QUESTION';send.click()");
                await Wait(() => cancelled && Field(service, "requestId") == null &&
                    service.State["diagnostics"].S("lastError") == "Tutor reply stopped or failed",
                    "the Learning page recorded the cancelled request");
                Check(provider.Questions == 1, "cancelling sharing sends no question");

                view.SourceId = "__none__";
                service.RefreshWorkspace();
                await LearningAsk(service, view, "LESSON_AFTER_CANCEL");
                string next = LastWorksheetRequest(provider.Trace).ToJsonString();
                Check(next.Contains("LESSON_AFTER_CANCEL") && next.Contains("LESSON_BEFORE_CANCEL")
                    && !next.Contains("CANCELLED_LOCAL_QUESTION"),
                    "the next request contains answered lesson exchanges but not the unsent question");

                service.ConfirmSharing = _ => LearningService.SharingDecision.Share;
                view.SourceId = script.Id();
                service.RefreshWorkspace();
                await JS(view, "question.value='SCRIPT_AI_STOP_AFTER_CODE';send.click()");
                await Wait(() => view.ReplyEvent.S("partial").Contains("stopped_reply_ran"),
                    "the Learning mock streamed the approved script fragment");
                string id = (string)Field(service, "requestId");
                Check(LastWorksheetRequest(provider.Trace).S("referenceContext").Contains("stopped_reply_ran")
                    && service.State.A("sharingConsents").Any(c => c.S("requestID") == id),
                    "the interrupted request has a sharing receipt for the real mock input");
                await JS(view, "document.getElementById('stop').click()");
                await Wait(() => Field(service, "requestId") == null &&
                    service.State.A("conversation").Any(c => c.S("id") == id && c.S("text").Contains("stopped_reply_ran")),
                    "Stop saves the partial answer in the portfolio");
                view.Close();
                await Task.Delay(100);
            }

            using (var tutor = provider.Start())
            using (var service = UseService(main, folder, tutor, []))
            {
                service.Show(false);
                var view = service.View;
                await view.Ready.Task.WaitAsync(TimeSpan.FromSeconds(40));
                await Wait(() => tutor.Connected && service.State?.A("conversation").Any(c =>
                    c.S("text").Contains("stopped_reply_ran")) == true,
                    "restarting as the same account preserves the partial answer locally");
                Check(view.SourceId == "__none__", "the new session starts in Lessons only");
                await LearningAsk(service, view, "LESSON_AFTER_RESTART");
                string next = LastWorksheetRequest(provider.Trace).ToJsonString();
                Check(next.Contains("LESSON_AFTER_RESTART") && !next.Contains("stopped_reply_ran")
                    && !next.Contains("SCRIPT_AI_STOP_AFTER_CODE") && !next.Contains("CANCELLED_LOCAL_QUESTION"),
                    "Lessons only after restart excludes the stopped document exchange");
                await LearningAsk(service, view, "LESSON_FOLLOWUP");
                string followUp = LastWorksheetRequest(provider.Trace).ToJsonString();
                Check(followUp.Contains("LESSON_AFTER_RESTART") && followUp.Contains("LESSON_FOLLOWUP")
                    && !followUp.Contains("stopped_reply_ran"), "new lesson-only exchanges can continue safely");
                view.Close();
            }
        }
        finally
        {
            if (script != null) await CloseTestScript(script);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }
}

using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private static async Task TestExampleAccountSwitch(frmMain main)
    {
        var provider = new MockProvider("example-switch") { Saved = Ada };
        using var tutor = provider.Start();
        using var service = UseService(main, "Example switch Learning", tutor, new List<Uri>());
        var blank = (frmSpreadsheetGear)main.CreateGrid("Other workbook");
        frmSpreadsheetGear example = null;
        try
        {
            await service.CheckConnectionAsync();
            main.OpenExampleWorkbook();
            await Wait(() => main.ActiveMdiChild is frmSpreadsheetGear { IsDistributedExample: true },
                "the distributed Example workbook opens for the account switch");
            example = (frmSpreadsheetGear)main.ActiveMdiChild;
            var pane = await OpenWorksheetAssistant(main, service, example);
            await Wait(() => pane.ShareWorkbook.Checked && pane.Acknowledge.Checked
                && pane.SharingOptions.Text == "Sharing the public Example workbook", "the Example starts shared");
            var before = await WorksheetReply(pane, "WORKSHEET_AI_EXAMPLE_BEFORE_SWITCH");
            Check(tutor.Account?.Email == Ada.Email && before.B("read") && !service.Sharing.Accepts([example.Id()]),
                "Ada reads the unchanged Example under automatic sharing alone");

            provider.Saved = Ben;
            provider.Notify();
            await Wait(() => tutor.Account?.Email == Ben.Email, "the provider confirms the switch to Ben");
            bool Off() => !pane.ShareWorkbook.Checked && !pane.Acknowledge.Checked
                && pane.SharingOptions.Text.StartsWith("Workbook not shared", StringComparison.Ordinal)
                && !service.Sharing.Accepts([example.Id()]);
            Check(Off(), "switching to Ben ends the Example's automatic sharing");

            // Rebinding to an unchanged Example must not offer the original grant a second time.
            await OpenWorksheetAssistant(main, service, blank);
            pane = await OpenWorksheetAssistant(main, service, example);
            var after = await WorksheetReply(pane, "WORKSHEET_AI_EXAMPLE_AFTER_SWITCH");
            Check(example.IsDistributedExample && Off() && !after.B("read") && after.A("ids").Count == 0,
                "returning to the Example and sending as Ben neither restarts sharing nor allows a read");
        }
        finally
        {
            if (example != null) CloseTestDocument(example);
            CloseTestDocument(blank);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }

    /// <summary>
    /// Signing out during a Learning reply stops it and gives the question back. Nobody is connected then, so the page must
    /// not say that someone signed in again. Before the component has acknowledged the question there is no turn to
    /// interrupt, so the component is stopped: the sign-out then met a stopped component, failed with "ChatGPT is
    /// disconnected" and left the saved sign-in in place (seen in CI on a slow machine, 21 December 2026). Both moments are
    /// checked: after the acknowledgement, and with the acknowledgement withheld.
    /// </summary>
    private static async Task TestSignOutDuringReply(frmMain main, bool acknowledged)
    {
        string moment = acknowledged ? "after the component acknowledged the question" : "before the component acknowledged the question";
        var provider = new MockProvider(acknowledged ? "sign-out-reply" : "sign-out-unacknowledged") { Saved = Ada };
        if (!acknowledged) provider.Set("stall", "turn");
        using var tutor = provider.Start();
        using var service = UseService(main, "Sign-out Learning", tutor, new List<Uri>());
        try
        {
            await service.CheckConnectionAsync();
            service.Show(false);
            var view = service.View;
            await view.Ready.Task.WaitAsync(TimeSpan.FromSeconds(40));
            await JS(view, "document.querySelector('[data-lesson=precision]').click()");
            const string asked = "WORKSHEET_AI_FOCUS_GATED_SIGN_OUT";
            await JS(view, "question.value=" + JsonSerializer.Serialize(asked) + ";send.click()");
            await Wait(() => provider.Questions == 1 && (Field(tutor, "reply") is { } session && Field(session, "Turn") != null) == acknowledged,
                "a Learning reply is under way as Ada, " + moment);
            if (!acknowledged) await Task.Delay(150);
            Check((Field(tutor, "reply") is { } waiting && Field(waiting, "Turn") != null) == acknowledged && provider.Launches == 1,
                "the sign-out comes " + moment);
            await tutor.SignOutAsync();
            await Wait(() => tutor.State == AIConnectionState.SignedOut && Field(service, "requestId") == null, "Ada signs out during the reply, " + moment);
            // With the acknowledgement withheld the first component may or may not have taken the request before it was stopped.
            Check(!File.Exists(Path.Combine(Path.GetDirectoryName(provider.Trace)!, "saved.json"))
                && (acknowledged ? provider.Requests("account/logout") == 1 : provider.Requests("account/logout") >= 1 && provider.Launches >= 2),
                acknowledged ? "the component that was answering forgets the saved sign-in"
                    : "the component that could not be interrupted is stopped, and a fresh one forgets the saved sign-in");
            await Task.Delay(200);
            string notice = (await JS(view, "document.getElementById('notice')?.textContent??''")).GetValue<string>();
            Check((await JS(view, "question.value")).GetValue<string>() == asked
                && notice == "ChatGPT is no longer connected, so the reply was stopped. Your question is back in the question box.",
                "the Learning page takes the question back and says that ChatGPT is no longer connected [" + notice + "]");

            // Learning has no icon of its own. Windows Forms asks for one while the last document closes.
            int errors = unhandled;
            Check(main.MdiChildren.Length == 1, "Learning is the only open document");
            view.Close();
            await Task.Delay(100);
            Check(unhandled == errors && main.MdiChildren.Length == 0, "closing Learning as the last document shows no error");
        }
        finally { typeof(frmMain).GetField("learning", Members)!.SetValue(main, null); }
    }

    /// <summary>
    /// Another account takes over: before Send without a word from the provider, during a reply, in the same person's other
    /// workspace and after a restart. Everything said, shared and allowed as Ada carries ADA_ONLY, in documents that are not in
    /// front and in the saved Learning record as well, so that the complete requests can be searched for it afterwards.
    /// </summary>
    private static async Task TestAccountSwitch(frmMain main)
    {
        const string probe = "TRE_GUIDANCE_PROBE ", interpret = "TRE_WORKSHEET_REPORT_INTERPRET", folder = "AI Switch Learning";
        var provider = new MockProvider("ai-switch") { Saved = Ada };
        var pages = new List<Uri>();
        frmSpreadsheetGear grid = null, inactive = null;
        frmScript script = null;
        frmReportWebView report = null, other = null;
        string LastQuestion(JsonNode request)
        {
            string text = request["params"].A("input")[0].S("text");
            string last = JsonNode.Parse(text[(text.IndexOf('\n') + 1)..]).A("conversation").Last().S("text");
            return last.StartsWith("[Lesson context:", StringComparison.Ordinal) ? last[(last.IndexOf('\n') + 1)..] : last;
        }
        async Task Reply(ScriptAIPane pane, string question)
        {
            pane.Composer.Text = question;
            await pane.SendAsync();
            var messages = (JsonArray)Field(Field(pane, "chat"), "Messages");
            Check(messages.Count >= 2 && messages[^1].S("role") == "assistant" && messages[^2].S("text") == question, "the assistant answers: " + question);
        }
        static async Task<string> Shown(LearningView view, string element) => (await JS(view, "document.getElementById('" + element + "')?.textContent??''")).GetValue<string>();
        try
        {
            using (var tutor = provider.Start())
            using (var service = UseService(main, folder, tutor, pages))
            {
                grid = (frmSpreadsheetGear)main.CreateGrid("ADA_ONLY workbook");
                inactive = (frmSpreadsheetGear)main.CreateGrid("ADA_ONLY inactive workbook");
                foreach (var workbook in new[] { grid, inactive })
                    workbook.LoadLearningExample(new JsonArray(new JsonObject { ["title"] = "ADA_ONLY column", ["values"] = new JsonArray(271828, 314159) }));
                script = service.OpenScript("label <- 'ADA_ONLY script'\n", "ADA_ONLY script", false);
                report = (frmReportWebView)main.CreateReport();
                other = (frmReportWebView)main.CreateReport();
                foreach (var document in new[] { report, other })
                {
                    await document.LearningReport.Ready.WaitAsync(TimeSpan.FromSeconds(40));
                    await document.LearningReport.AppendAsync("<p>ADA_ONLY result</p>", "ADA_ONLY analysis", "TUnpaired", 0);
                }
                await service.CheckConnectionAsync();
                Check(tutor.Connected, "Ada's saved sign-in connects");

                service.Show(false);
                var view = service.View;
                await view.Ready.Task.WaitAsync(TimeSpan.FromSeconds(40));
                await JS(view, "document.querySelector('[data-lesson=precision]').click()");
                service.ConfirmSharing = _ => LearningService.SharingDecision.Share;
                view.SourceId = inactive.Id();
                await LearningAsk(service, view, probe + "ADA_ONLY learning question");
                Check(JsonNode.Parse(service.State.A("conversation").Last().S("text")).I("value") == 271828 || service.State.A("conversation").Last().S("text").Contains("ADA_ONLY"), "Learning answers Ada from the workbook she shared");

                service.ShowScriptAI(script);
                var pane = (ScriptAIPane)Field(service, "ai");
                JsonArray Messages() => (JsonArray)Field(Field(pane, "chat"), "Messages");
                string Status() => ((Label)Field(pane, "status")).Text;
                pane.ShareScript.Checked = true; pane.ShareWorkbook.Checked = false; pane.Acknowledge.Checked = true;
                await Reply(pane, probe + "ADA_ONLY script question");
                await pane.Transcript.SettledAsync();
                Check((await pane.Transcript.TextAsync()).Contains("StatsDirect AI · mock-no-network"), "Script AI shows the model that answered");
                service.ShowReportAI(report);
                pane.ShareScript.Checked = true; pane.Acknowledge.Checked = true;
                await Reply(pane, probe + "ADA_ONLY report question");
                await pane.Transcript.SettledAsync();
                Check((await pane.Transcript.TextAsync()).Contains("StatsDirect AI · mock-no-network"), "Report AI shows the model that answered");
                pane = await OpenWorksheetAssistant(main, service, grid);
                pane.ShareWorkbook.Checked = true; pane.Acknowledge.Checked = true;
                await Reply(pane, probe + "ADA_ONLY worksheet question");
                report.Activate();
                await AskAboutReport(pane, interpret, report.Text, "Ada is asked before a report is read");
                await AllowReportRead(pane);
                other.Activate();
                await AskAboutReport(pane, interpret, other.Text, "and asked about the next report, which she leaves open");
                string staleCard = (await WorksheetActionSnapshot(pane)).S("token");

                // The same address moves to another workspace, unannounced, before Send.
                int asAda = provider.Lines.Length, questions = provider.Questions;
                Check(provider.Lines.Any(line => line.Contains("ADA_ONLY", StringComparison.Ordinal)), "the markers were sent as Ada");
                provider.Saved = AdaAtHospital;
                const string first = probe + "first at the hospital";
                pane.Composer.Text = first;
                await pane.SendAsync();
                string earlier = "Messages above stay on this computer. They are not sent to ChatGPT as ada@example.invalid (Example Hospital).";
                Check(provider.Questions == questions && pane.Composer.Text == first && Status() == AIConnectionText.RecipientChanged(tutor.Account, sent: false)
                    && Status().StartsWith("ChatGPT is now connected as ada@example.invalid (Example Hospital). Your question was not sent and is back in the question box.", StringComparison.Ordinal),
                    "a question written for the first workspace is not sent to the second: it is back in its box, with the reason");
                Check(Messages().All(message => message.S("text") != first && message.B(ChatGPTTutor.EarlierAccount)) && OneLine(await pane.Transcript.TextAsync()).Contains(earlier, StringComparison.Ordinal),
                    "the conversation keeps what was said, under a line that says it is not sent to the new account");
                Check(await WorksheetActionSnapshot(pane) == null && !pane.ShareWorkbook.Checked && !pane.Acknowledge.Checked && !service.Sharing.Accepts([grid.Id()]) && !service.Sharing.Accepts([script.Id()]),
                    "the waiting permission card, the sharing and its confirmation are withdrawn");
                await PostWorksheetAction(pane, staleCard, "yes");
                await Task.Delay(400);
                Check(provider.Questions == questions && Messages().All(message => message.S("text") != first), "a Yes to the withdrawn card does nothing");
                await pane.SendAsync();
                Check(provider.Questions == questions + 1 && !JsonNode.Parse(Messages().Last().S("text")).B("canReadData"), "Send, chosen again, sends the question once, with no workbook");

                service.ShowScriptAI(script);
                Check(pane.ShareScript.Checked && !pane.Acknowledge.Checked && !pane.Send.Enabled, "the script's sharing has to be confirmed again");
                pane.ShareScript.Checked = false;
                await Reply(pane, probe + "hospital script question");
                service.ShowReportAI(report);
                pane.ShareScript.Checked = false;
                await Reply(pane, probe + "hospital report question");
                service.ConfirmSharing = _ => throw new Exception("No document was chosen for the new account.");
                Check(view.SourceId == "__none__" && (await Shown(view, "earlierMessages")) == earlier, "Learning goes back to lessons only and marks where the account changed");
                await LearningAsk(service, view, probe + "hospital learning question");
                string[] afterAda = provider.Lines.Skip(asAda).ToArray();
                Check(afterAda.Count(line => JsonNode.Parse(line).S("method") == "turn/start") == 4 && afterAda.All(line => !line.Contains("ADA_ONLY", StringComparison.Ordinal)),
                    "the complete requests and tool results since the change hold nothing that was said or shared before it, in any document or in Learning");

                pane = await OpenWorksheetAssistant(main, service, grid);
                pane.ShareWorkbook.Checked = true; pane.Acknowledge.Checked = true;
                report.Activate();
                await AskAboutReport(pane, interpret, report.Text, "the report that Ada allowed is asked about again");
                await ClickWorksheetAction(pane, "no");
                await Wait(() => Messages().Last().S("text") == ReportNotReadReply, "No leaves it unread");

                // Another person takes over during a reply.
                const string gated = "WORKSHEET_AI_FOCUS_GATED_SWITCH";
                questions = provider.Questions;
                pane.Composer.Text = gated;
                var sending = pane.SendAsync();
                await Wait(() => provider.Questions == questions + 1, "a reply is under way");
                provider.Saved = Ben;
                provider.Notify();
                await sending;
                Check(pane.Composer.Text == gated && Status() == AIConnectionText.RecipientChanged(tutor.Account, sent: true)
                    && Status().StartsWith("ChatGPT is now connected as ben@example.invalid (Example University), so the reply was stopped. Your question is back in the question box.", StringComparison.Ordinal),
                    "a change during a reply stops it, and says who is connected now");
                int kept = Messages().Count;
                File.WriteAllText(provider.Trace + "." + gated, "");
                await Task.Delay(500);
                Check(Messages().Count == kept && provider.Questions == questions + 1 && !pane.ShareWorkbook.Checked, "the late reply is ignored, nothing is sent again and the workbook is no longer shared");

                // The same on the Learning page: during a reply, and before Send.
                const string learningGated = "WORKSHEET_AI_FOCUS_GATED_LEARNING";
                view.Activate();
                await JS(view, "question.value=" + JsonSerializer.Serialize(learningGated) + ";send.click()");
                await Wait(() => provider.Questions == questions + 2, "a Learning reply is under way as Ben");
                provider.Saved = Ada;
                provider.Notify();
                await Wait(() => tutor.Account?.Email == Ada.Email && Field(service, "requestId") == null, "Ada is connected again");
                await Task.Delay(200);
                Check((await JS(view, "question.value")).GetValue<string>() == learningGated && (await Shown(view, "notice")) == AIConnectionText.RecipientChanged(tutor.Account, sent: true),
                    "the Learning page takes the question back and says who is connected now");
                provider.Saved = Ben;
                const string unsent = probe + "a learning question for nobody";
                await JS(view, "question.value=" + JsonSerializer.Serialize(unsent) + ";question.dispatchEvent(new Event('input'));send.click()");
                await Wait(() => tutor.Account?.Email == Ben.Email && Field(service, "requestId") == null, "Ben takes over before Send");
                await Task.Delay(300);
                Check(provider.Questions == questions + 2 && (await JS(view, "question.value")).GetValue<string>() == unsent
                    && service.State.A("conversation").All(message => !message.S("text").Contains(unsent, StringComparison.Ordinal)) && (await Shown(view, "notice")) == AIConnectionText.RecipientChanged(tutor.Account, sent: false),
                    "a Learning question that did not leave is not kept as asked: it is back in its box");
                await LearningAsk(service, view, probe + "BEN_ONLY learning question");
                view.Close();
                await Task.Delay(100);
            }

            string portfolio = File.ReadAllText(Path.Combine(root, folder, "portfolio.json"));
            Check(portfolio.Contains("\"recipient\"") && portfolio.Contains("ADA_ONLY") && PersonalWords.All(word => !portfolio.Contains(word, StringComparison.OrdinalIgnoreCase)),
                "the saved Learning record keeps the whole conversation and the keys, and names no account");

            // After a restart.
            int before = provider.Lines.Length;
            using (var tutor = provider.Start())
            using (var service = UseService(main, folder, tutor, pages))
            {
                service.Show(false);
                var view = service.View;
                await view.Ready.Task.WaitAsync(TimeSpan.FromSeconds(40));
                await Wait(() => tutor.Connected, "Ben is connected again after a restart");
                await Task.Delay(200);
                Check((await Shown(view, "earlierMessages")).EndsWith("as ben@example.invalid (Example University).", StringComparison.Ordinal) && (await Shown(view, "messages")).Contains("ADA_ONLY", StringComparison.Ordinal),
                    "the Learning page shows the whole conversation and where Ben's part begins");
                await LearningAsk(service, view, probe + "after the restart");
                string[] sent = provider.Lines.Skip(before).ToArray();
                Check(sent.Any(line => line.Contains("BEN_ONLY", StringComparison.Ordinal)) && sent.All(line => !line.Contains("ADA_ONLY", StringComparison.Ordinal) && !line.Contains("hospital", StringComparison.OrdinalIgnoreCase)),
                    "after a restart Ben's own messages go with his question and nobody else's do");
                view.Close();
                await Task.Delay(100);
            }
            string[] asked = provider.Lines.Select(line => JsonNode.Parse(line)).Where(line => line.S("method") == "turn/start").Select(LastQuestion).Where(text => text != interpret).ToArray();
            Check(asked.Length == asked.Distinct().Count() && provider.SignIns == 0 && pages.Count == 0, "no question was sent twice, and no browser was opened");
        }
        finally
        {
            if (script != null) await CloseTestScript(script);
            foreach (var document in new StatsDirectForm[] { other, report, inactive, grid }) if (document != null) CloseTestDocument(document);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }
}

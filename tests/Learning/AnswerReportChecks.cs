using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class Program
{
    /// <summary>
    /// An AI answer can be reported to StatsDirect at the end of the More menu and in the right-click menu, and only once there is one.
    /// The draft opens in the user's own email program and holds nothing of the conversation, the workbook or the account.
    /// </summary>
    private static async Task TestAnswerReport(frmMain main)
    {
        const string asked = "How do I compare two independent groups?";
        var gemini = new GeminiFixture();
        using var service = UseService(main, "Answer report", gemini.Start(), []);
        var drafts = new List<string>(); bool mail = true;
        service.OpenMailDraft = draft => { if (!mail) throw new System.ComponentModel.Win32Exception(1155); drafts.Add(draft); };
        var grid = (frmSpreadsheetGear)main.CreateGrid("Private workbook");
        try
        {
            await service.Tutor.SignInAsync();
            grid.LoadLearningExample(new JsonArray(new JsonObject { ["title"] = "PRIVATE_LABEL", ["values"] = new JsonArray(10, 20, 30) }));
            var surface = new PaneSurface("Worksheet AI", () => OpenWorksheetAssistant(main, service, grid));
            await surface.Open();
            var pane = surface.Pane; var page = pane.Transcript.Browser;
            await pane.Transcript.Ready.WaitAsync(TimeSpan.FromSeconds(40));
            var status = (Label)Field(pane, "status");
            var more = ((Control)Field(pane, "view")).Controls.OfType<ToolStrip>().Single().Items.OfType<ToolStripDropDownButton>().Single();
            void OpenMore() => typeof(ToolStripDropDownItem).GetMethod("OnDropDownShow", Members)!.Invoke(more, [EventArgs.Empty]);
            var report = more.DropDownItems["reportAnswer"];
            OpenMore();
            Check(!report.Available && !(await RightClick(page, "body")).Contains(AnswerReport.Command),
                "without an answer neither the More menu nor the right-click menu offers a report");
            await surface.Send("What is a standard deviation?"); await surface.Finished();
            OpenMore();
            Check(gemini.Questions.Count == 0 && !report.Available && !(await RightClick(page, ".message.assistant")).Contains(AnswerReport.Command),
                "what StatsDirect answers on this computer is no AI answer to report");

            await surface.Send(asked); await surface.Finished();
            string answer = ((JsonArray)Field(Field(pane, "chat"), "Messages")).Last().S("text");
            OpenMore();
            Check(gemini.Questions.Count == 1 && answer.Length > 0 && report.Available && report.Enabled && report.Text == "Report an AI answer…"
                && more.DropDownItems[^1] == report, "with an answer the report is the last line of the More menu");
            report.PerformClick();
            string version = new MajorMinorPoint(Application.ProductVersion).ToString();
            string body = Uri.UnescapeDataString(drafts.Single()[(drafts[0].IndexOf("&body=", StringComparison.Ordinal) + 6)..]);
            Check(drafts[0].StartsWith("mailto:info@statsdirect.com?subject=AI%20answer%20in%20StatsDirect&body=", StringComparison.Ordinal) && drafts[0].Length < 1000
                && body == $"I would like to report an AI answer in StatsDirect {version} for Windows.\r\nAI provider: Google Gemini\r\n\r\n"
                    + "What is wrong with the answer:\r\n\r\n\r\nThe answer (optional; please leave out anything confidential):\r\n\r\n",
                "the report is an email draft to StatsDirect with the version and the provider: " + body.ReplaceLineEndings(" / "));
            Check(new[] { "Private workbook", "PRIVATE_LABEL", asked, answer, service.Tutor.Account?.Email, service.Tutor.Account?.Recipient }
                    .All(own => string.IsNullOrEmpty(own) || !body.Contains(own, StringComparison.OrdinalIgnoreCase)),
                "nothing of the question, the answer, the workbook or the account is in the draft");

            var menu = await RightClick(page, ".message.assistant:last-of-type", AnswerReport.Command);
            await Wait(() => drafts.Count == 2, "the line of the right-click menu opens a draft");
            Check(menu[^1] == AnswerReport.Command && menu.Length <= 3 && drafts[1] == drafts[0],
                "the right-click menu keeps to copying and the report, and opens the same draft: " + string.Join(", ", menu));
            mail = false; pane.Composer.Text = "My next question";
            report.PerformClick();
            Check(drafts.Count == 2 && status.Text == "Couldn’t open your email app. Please write to info@statsdirect.com." && pane.Composer.Text == "My next question",
                "without an email program the pane gives the address and keeps the next question");
            pane.NewConversation(); OpenMore();
            Check(!report.Available && !(await RightClick(page, "body")).Contains(AnswerReport.Command), "a new conversation has nothing to report");

            // The Learning window: the tutor's conversation only, and not for the study guide that opens a lesson.
            mail = true;
            var tutor = new LearningSurface(service);
            await tutor.Open();
            var learning = tutor.View; await Task.Delay(300);
            Check(!(await RightClick(learning.Browser, "#messages")).Contains(AnswerReport.Command), "a lesson's study guide is no AI answer to report");
            await tutor.Send(asked); await tutor.Finished();
            Check(gemini.Questions.Count == 2 && !(await RightClick(learning.Browser, "#lessons")).Contains(AnswerReport.Command)
                && !(await RightClick(learning.Browser, "main h1")).Contains(AnswerReport.Command),
                "the lessons beside the tutor keep the browser's own menu");
            menu = await RightClick(learning.Browser, "#messages .message:not(.user):last-of-type", AnswerReport.Command);
            await Wait(() => drafts.Count == 3, "the tutor's answer can be reported by a right-click");
            Check(menu[^1] == AnswerReport.Command && drafts[2] == drafts[0], "the report is the last line of the menu, with the same draft");
            mail = false;
            await RightClick(learning.Browser, "#messages .message:not(.user):last-of-type", AnswerReport.Command);
            string notice = "";
            for (int i = 0; i < 100 && notice.Length == 0; i++) { await Task.Delay(30); notice = (await JS(learning, "document.getElementById('notice')?.textContent??''")).GetValue<string>(); }
            Check(drafts.Count == 3 && notice == AnswerReport.NoMail, "without an email program Learning gives the address [" + notice + "]");
            Check(new[] { (AIProvider.ChatGPT, "ChatGPT"), (AIProvider.MicrosoftCopilot, "Microsoft Copilot"), (AIProvider.Claude, "Claude"), (AIProvider.Gemini, "Google Gemini") }
                    .All(x => AnswerReport.Body(x.Item1, "5.4.30").Split("\r\n")[1] == "AI provider: " + x.Item2), "the draft names each provider");
            learning.Close();
        }
        finally
        {
            CloseTestDocument(grid);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }

    /// <summary>The lines of the right-click menu over an element of a page, and the choice of one. No menu opens on the screen.</summary>
    private static async Task<string[]> RightClick(WebView2 browser, string element, string choose = null)
    {
        var core = browser.CoreWebView2;
        var at = JsonNode.Parse(await core.ExecuteScriptAsync("(()=>{const e=document.querySelector(" + JsonSerializer.Serialize(element)
            + ");if(!e)return null;e.scrollIntoView({block:'center'});const r=e.getBoundingClientRect();return [r.left+Math.min(r.width/2,30),r.top+Math.min(r.height/2,12)];})()"))
            ?? throw new Exception("Nothing to click at " + element);
        var lines = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        async void Look(object sender, CoreWebView2ContextMenuRequestedEventArgs e)
        {
            using var menu = e.GetDeferral();
            e.Handled = true;
            for (int i = 0; i < 15 && e.MenuItems.All(x => x.Label != AnswerReport.Command); i++) await Task.Delay(30);
            if (choose != null && e.MenuItems.FirstOrDefault(x => x.Label == choose) is { } item) e.SelectedCommandId = item.CommandId;
            lines.TrySetResult(e.MenuItems.Where(x => x.Kind != CoreWebView2ContextMenuItemKind.Separator).Select(x => x.Label).ToArray());
        }
        core.ContextMenuRequested += Look;
        try
        {
            foreach (string type in new[] { "mouseMoved", "mousePressed", "mouseReleased" })
                await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", JsonSerializer.Serialize(new
                {
                    type, x = at[0].GetValue<double>(), y = at[1].GetValue<double>(), button = type == "mouseMoved" ? "none" : "right",
                    buttons = type == "mousePressed" ? 2 : 0, clickCount = type == "mouseMoved" ? 0 : 1
                }));
            return await lines.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally { core.ContextMenuRequested -= Look; }
    }
}

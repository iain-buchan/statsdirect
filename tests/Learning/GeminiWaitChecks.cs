using StatsDirect.UI;
using StatsDirect.UI.Learning;
using StatsDirect.UI.ToolWindows;
using System.Diagnostics;
using System.Text.Json.Nodes;

internal static partial class Program
{
    /// <summary>
    /// The wait for the first sign of an answer from Gemini (5.4.23). When Google has no capacity, its program asks again by
    /// itself, the second time after more than a minute, and says nothing meanwhile. StatsDirect gave up shortly before that,
    /// and said until then only that a reply was in progress.
    /// </summary>
    private static async Task TestGeminiWait(frmMain main)
    {
        // Not a question that StatsDirect answers on this computer.
        const string question = "How do I compare two independent groups?";
        Task<ChatGPTTutor.Reply> Ask(ChatGPTTutor tutor, Action<string> partial = null) =>
            tutor.ConverseAsync("", new JsonArray(new JsonObject { ["role"] = "user", ["text"] = question }), new JsonArray(), false, partial,
                (_, _) => throw new Exception("Tool invoked"), default, guidanceOnly: true, recipient: tutor.Account?.Recipient);
        static TimeSpan Ms(int time) => TimeSpan.FromMilliseconds(time);
        async Task<(ChatGPTTutor, List<string>)> Connected(GeminiFixture fixture)
        {
            var tutor = fixture.Start();
            await tutor.SignInAsync();
            var order = new List<string>();
            tutor.Quiet += () => order.Add("quiet");
            tutor.Thinking += () => order.Add("thinking");
            return (tutor, order);
        }

        using (var own = new ChatGPTTutor("unused", Path.Combine(root, "gemini-wait"), ""))
            Check(own.GeminiQuietAfter == TimeSpan.FromSeconds(15) && own.GeminiStartTimeout == TimeSpan.FromSeconds(100) && own.GeminiIdleTimeout == TimeSpan.FromSeconds(60),
                "StatsDirect says after 15 seconds that Google may be busy, waits 100 seconds for the first sign of an answer, and 60 from one sign to the next");

        // The first sign comes later than the limit between signs, as with the second attempt of Google's program.
        {
            var f = new GeminiFixture { Fault = "slow-start", QuietAfter = Ms(200), IdleTimeout = Ms(500), StartTimeout = Ms(30000) };
            var (t, order) = await Connected(f);
            using (t)
            {
                var reply = await Ask(t, order.Add).WaitAsync(TimeSpan.FromSeconds(20));
                Check(reply.Text == "Synthetic answer." && t.Connected && f.Questions.Count == 1 && f.WorkersStopped == 0
                    && order.SequenceEqual(["quiet", "thinking", "thinking", "Synthetic ", "Synthetic answer."]),
                    "an answer that begins late is waited for, and the silence is told once: " + string.Join(" / ", order));
            }
        }
        // From the first sign on, the limit between signs applies.
        {
            var f = new GeminiFixture { Fault = "idle-read", QuietAfter = Ms(200), IdleTimeout = Ms(500), StartTimeout = Ms(30000) };
            var (t, order) = await Connected(f);
            using (t)
            {
                string said = null;
                try { await Ask(t, order.Add).WaitAsync(TimeSpan.FromSeconds(15)); }
                catch (GeminiTurnException ex) { said = ex.Message; }
                Check(said == "Gemini stopped responding. Your question is ready to try again." && !order.Contains("quiet"),
                    "an answer that breaks off is given up after the limit between signs (" + said + ")");
            }
        }
        // No sign at all: the wait lasts as long as the first limit, and Google's program is stopped then.
        {
            var f = new GeminiFixture { Fault = "stall", QuietAfter = Ms(200), IdleTimeout = Ms(100), StartTimeout = Ms(1000) };
            var (t, order) = await Connected(f);
            using (t)
            {
                var clock = Stopwatch.StartNew();
                string said = null;
                try { await Ask(t, order.Add).WaitAsync(TimeSpan.FromSeconds(15)); }
                catch (GeminiTurnException ex) { said = ex.Message; }
                Check(said == GeminiAcp.NotBegun && clock.Elapsed > Ms(900) && order.SequenceEqual(["quiet"]) && t.Connected
                    && f.Questions.Count == 1 && f.WorkersStopped == 1, "without any sign the question is given up after the longer limit (" + clock.ElapsedMilliseconds + " ms)");
            }
        }
        // Thoughts for longer than the time to the message, and nothing after the end of the answer.
        {
            var f = new GeminiFixture { Fault = "thinking", ThinkingStep = Ms(100), QuietAfter = Ms(600) };
            var (t, order) = await Connected(f);
            using (t)
            {
                await Ask(t, order.Add).WaitAsync(TimeSpan.FromSeconds(20));
                f.Fault = null;
                await Ask(t, order.Add).WaitAsync(TimeSpan.FromSeconds(20));
                await Task.Delay(Ms(900));
                Check(!order.Contains("quiet") && order.Contains("thinking"), "Gemini that thinks, or has answered, is never called silent");
            }
        }

        var g = new GeminiFixture { Levels = "plain", Fault = "slow-start", QuietAfter = Ms(300), StartTimeout = Ms(60000), Folder = Path.Combine(root, "gemini-wait-window") };
        using var assistant = g.Start();
        using var service = UseService(main, "Gemini wait", assistant, new List<Uri>());
        var grid = (frmSpreadsheetGear)main.CreateGrid("Test workbook");
        try
        {
            await assistant.SignInAsync();
            service.ShowWorksheetAI(grid);
            var pane = (ScriptAIPane)Field(service, "ai");
            var view = (Control)Field(pane, "view");
            var activity = Part<AIReplyActivity>(view, "aiReplyActivity");
            var status = Part<Label>(view, "aiStatus");
            ((ToolPaneSession)Field(pane, "session")).DockHost.Panel.Width = 330 * view.DeviceDpi / 96;
            var words = new List<string>();
            activity.TextChanged += (_, _) => words.Add(activity.Text);
            pane.Composer.Text = question;
            var sending = pane.SendAsync();
            await Wait(() => activity.Text == AIReplyActivity.GeminiQuiet, "the pane says that Google may be busy");
            Check(activity.Visible && activity.Width >= TextRenderer.MeasureText(activity.Text, activity.Font).Width + activity.Padding.Left - 4
                && activity.Parent.ClientRectangle.Contains(activity.Bounds), "the words fit in the pane");
            await sending;
            Check(words.SequenceEqual([AIReplyActivity.GeminiQuiet, AIReplyActivity.GeminiThinking, AIReplyActivity.InProgress]) && !activity.Visible,
                "from the silence through the thinking to the answer: " + string.Join(" / ", words));

            // Stop instead of waiting. The question is back in its box, and Send asks it again at once.
            words.Clear();
            g.Fault = "stall";
            pane.Composer.Text = question;
            int asked = g.Questions.Count;
            sending = pane.SendAsync();
            Check(activity.Text == AIReplyActivity.InProgress, "the next question starts with the usual words");
            await Wait(() => activity.Text == AIReplyActivity.GeminiQuiet, "the pane says it again for the next question");
            var stop = (Button)Field(pane, "stop");
            Check(stop.Visible && stop.Enabled && pane.Composer.Text == "", "Stop is offered during the wait");
            stop.PerformClick();
            await sending.WaitAsync(TimeSpan.FromSeconds(5));
            Check(pane.Composer.Text == question && status.Text == "Reply stopped. Your question is kept here." && pane.Send.Visible && pane.Send.Enabled
                && !activity.Visible && g.Questions.Count == asked + 1 && assistant.Connected, "Stop ends the wait and keeps the question");
            g.Fault = null;
            pane.Send.PerformClick();
            await Wait(() => Field(pane, "pending") == null && g.Questions.Count == asked + 2, "Send asks it again");
            Check(pane.Composer.Text == "" && ((JsonArray)Field(Field(pane, "chat"), "Messages")).Last().S("text") == "Synthetic answer." && g.Logins == 1,
                "and the answer comes, without another sign-in");
        }
        finally
        {
            CloseTestDocument(grid);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }
}

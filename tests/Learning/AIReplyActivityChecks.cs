using StatsDirect.UI;
using StatsDirect.UI.Learning;
using StatsDirect.UI.ToolWindows;
using StatsDirect.UI.WebReports;
using System.Drawing;

internal static partial class Program
{
    private static Bitmap ReplyPicture(Control control, string name)
    {
        var image = new Bitmap(control.Width, control.Height);
        control.DrawToBitmap(image, control.ClientRectangle);
        image.Save(Path.Combine(artifacts, "reply-" + name + ".png"));
        return image;
    }

    private static async Task TestReplyActivity(frmMain main)
    {
        const string words = "Reply in progress…";
        static bool Running(AIReplyActivity label) => ((System.Windows.Forms.Timer)Field(label, "timer")).Enabled;

        // Simulate a preference change without changing the test computer or relying on the runner's motion setting.
        bool motion = true;
        using (var window = new Form { ShowInTaskbar = false, ClientSize = new Size(620, 180) })
        {
            var activity = new AIReplyActivity(() => motion) { Visible = true };
            window.Controls.Add(activity);
            window.Show();
            await Wait(() => Running(activity), "reply animation starts on a visible label");
            int changes = 0;
            activity.TextChanged += (_, _) => ++changes;
            var position = activity.Bounds;
            using var first = ReplyPicture(activity, "first");
            int angle = (int)Field(activity, "angle");
            await Wait(() => (int)Field(activity, "angle") != angle, "a real timer advances the spinner");
            using var next = ReplyPicture(activity, "next");
            Check(first.Size == next.Size && activity.Bounds == position, "the animation never resizes the reply label");
            int moving = 0, changedText = 0;
            for (int y = 0; y < first.Height; y++)
                for (int x = 0; x < first.Width; x++)
                    if (first.GetPixel(x, y) != next.GetPixel(x, y))
                    {
                        if (x < activity.Padding.Left) moving++; else changedText++;
                    }
            Check(moving > 0 && changedText == 0, "only the indicator changes between rendered frames");
            motion = false;
            activity.RefreshHost();
            using var still = ReplyPicture(activity, "motion-off");
            var background = still.GetPixel(0, 0);
            bool empty = true;
            for (int y = 0; y < still.Height; y++)
                for (int x = 0; x < activity.Padding.Left; x++)
                    empty &= still.GetPixel(x, y) == background;
            Check(empty && !Running(activity) && activity.Visible && activity.Text == words && activity.Bounds == position,
                "reduced motion removes the entire spinner and stops the timer without moving the text");
            motion = true;
            activity.RefreshHost();
            Check(Running(activity) && !activity.TabStop && changes == 0 && activity.AccessibilityObject.Name == words,
                "motion resumes without another focus stop or repeated announcements");
            window.Hide();
            Check(!Running(activity), "hiding the host stops the reply timer");
            window.Show();
            await Wait(() => Running(activity), "showing the same busy host resumes animation");
            window.WindowState = FormWindowState.Minimized;
            await Wait(() => !Running(activity), "a minimized host uses no reply timer");
            window.WindowState = FormWindowState.Normal;
            await Wait(() => Running(activity), "restoring the busy host resumes animation");
            activity.Dispose();
            Check(!Running(activity) && Field(activity, "host") == null, "disposal retires the timer and the host subscription");
        }

        var provider = new MockProvider("reply-activity") { Saved = Ada };
        using var tutor = provider.Start();
        using var service = UseService(main, "Reply activity", tutor, new List<Uri>());
        var grid = (frmSpreadsheetGear)main.CreateGrid("Test workbook");
        var script = service.OpenScript("x <- 1:3\n", "Test script", false);
        var report = (frmReportWebView)main.CreateReport();
        try
        {
            await report.LearningReport.Ready.WaitAsync(TimeSpan.FromSeconds(40));
            await service.CheckConnectionAsync();
            service.ShowWorksheetAI(grid);
            var pane = (ScriptAIPane)Field(service, "ai");
            var view = (Control)Field(pane, "view");
            var session = (ToolPaneSession)Field(pane, "session");
            var activity = Part<AIReplyActivity>(view, "aiReplyActivity");
            var stop = (Button)Field(pane, "stop");
            static Rectangle Bounds(Control control) => control.RectangleToScreen(control.ClientRectangle);
            void CheckVisible(string where)
            {
                Check(activity.Visible && activity.Text == words && Running(activity) == AIReplyActivity.WindowsAnimationsEnabled()
                    && ReferenceEquals(Field(activity, "host"), activity.FindForm()), where + " respects the Windows motion setting");
                Check(stop.Visible && stop.Enabled && !pane.Send.Visible && Bounds(view).Contains(Bounds(activity))
                    && !Bounds(activity).IntersectsWith(Bounds(stop)) && !Bounds(activity).IntersectsWith(Bounds(pane.Composer))
                    && activity.Width >= TextRenderer.MeasureText(words, activity.Font).Width + activity.Padding.Left - 4,
                    where + " leaves Stop, the composer and the complete activity text visible");
            }
            foreach (string kind in new[] { "worksheet", "script", "report" })
            {
                if (kind == "script") { script.Activate(); service.ShowScriptAI(script); }
                if (kind == "report") { report.Activate(); service.ShowReportAI(report); }
                pane.ShareWorkbook.Checked = pane.ShareScript.Checked = false;
                Check(!activity.Visible && !Running(activity), kind + " starts with no reply timer");
                session.DockHost.Panel.Width = 330 * view.DeviceDpi / 96;
                string question = "WORKSHEET_AI_FOCUS_GATED_ACTIVITY_" + kind;
                int sent = provider.Questions;
                pane.Composer.Text = question;
                var sending = pane.SendAsync();
                await Wait(() => provider.Questions == sent + 1, kind + " sent one question to the mock");
                CheckVisible(kind);
                using var captured = ReplyPicture((Control)Field(pane, "footer"), kind);
                if (kind == "worksheet")
                {
                    session.Hide();
                    Check(!activity.Visible && !Running(activity), "a hidden dock stops the timer even with a pending reply");
                    session.Show(false);
                    CheckVisible("reopened worksheet");
                    await session.ToggleModeAsync();
                    await Wait(() => session.Window is { Visible: true }, "busy worksheet can pop out");
                    session.Window.Size = session.Window.MinimumSize;
                    CheckVisible("floating worksheet");
                    await session.ToggleModeAsync();
                    CheckVisible("redocked worksheet");
                    File.WriteAllText(provider.Trace + "." + question, "");
                }
                else if (kind == "script")
                {
                    await Wait(() => (string)Field(pane, "partial") == "Part of the reply", "the script received a partial reply");
                    CheckVisible("streaming script");
                    stop.PerformClick();
                }
                else pane.Hide();
                await sending.WaitAsync(TimeSpan.FromSeconds(15));
                Check(!activity.Visible && !Running(activity) && !stop.Visible && provider.Questions == sent + 1,
                    kind + " clears the indicator after completion, Stop or closing the pane");
            }
            service.ShowScriptAI(script);
            pane.Composer.Text = "FORCE_ERROR";
            await pane.SendAsync();
            Check(!activity.Visible && !Running(activity) && !stop.Visible && pane.Composer.Text == "FORCE_ERROR",
                "a failed reply stops animation and returns the question");
            pane.Hide();
        }
        finally
        {
            CloseTestDocument(report); await CloseTestScript(script); CloseTestDocument(grid);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }
}

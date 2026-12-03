using StatsDirect.UI;
using StatsDirect.UI.Learning;
using StatsDirect.UI.ToolWindows;

internal static partial class Program
{
    private static void ClickWorksheetSharingOptions(ScriptAIPane pane)
    {
        typeof(LinkLabel).GetMethod("OnLinkClicked", Members)!.Invoke(pane.SharingOptions,
            [new LinkLabelLinkClickedEventArgs(pane.SharingOptions.Links[0])]);
    }

    private static async Task CheckWorksheetReplyLayout(ScriptAIPane pane, LearningService service,
        frmSpreadsheetGear workbook, string trace, Action<AISecurityLevel> setPolicy)
    {
        var view = (Control)Field(pane, "view");
        var viewport = (Panel)Field(pane, "viewport");
        var details = (Control)Field(pane, "sharing");
        var notice = (Label)Field(pane, "warning");
        var caption = (Label)Field(pane, "questionCaption");
        var selection = (Label)Field(pane, "worksheetSelection");
        var session = (ToolPaneSession)Field(pane, "session");

        static Rectangle BoundsOnScreen(Control control) => control.RectangleToScreen(control.ClientRectangle);

        void CheckFooter(string description)
        {
            var editor = BoundsOnScreen(pane.Composer);
            var send = BoundsOnScreen(pane.Send);
            var sharing = BoundsOnScreen(pane.SharingOptions);
            var paneBounds = BoundsOnScreen(view);
            Check(caption.Visible && caption.Text == "Your reply" && viewport.Contains(pane.Transcript)
                && !viewport.Contains(pane.Composer) && !viewport.Contains(pane.Send) && !viewport.Contains(pane.SharingOptions)
                && BoundsOnScreen(viewport).Bottom <= editor.Top && editor.Bottom <= send.Top
                && paneBounds.Contains(editor) && paneBounds.Contains(send) && paneBounds.Contains(sharing),
                $"{description} (pane {paneBounds}, transcript viewport {BoundsOnScreen(viewport)}, footer {BoundsOnScreen(caption.Parent)}, reply {editor}, send {send}, sharing {sharing})");
        }

        async Task Capture(string name)
        {
            using var paneImage = new Bitmap(view.ClientSize.Width, view.ClientSize.Height);
            view.DrawToBitmap(paneImage, view.ClientRectangle);
            // DrawToBitmap captures the WinForms controls, but WebView2 paints on its own surface.
            var browser = pane.Transcript.Browser;
            var browserBounds = view.RectangleToClient(BoundsOnScreen(browser));
            var clipped = Rectangle.Intersect(browserBounds, view.RectangleToClient(BoundsOnScreen(viewport)));
            if (clipped.Width > 0 && clipped.Height > 0 && browser.CoreWebView2 is { } core)
            {
                try
                {
                    using var image = new MemoryStream();
                    await core.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, image)
                        .WaitAsync(TimeSpan.FromSeconds(5));
                    image.Position = 0;
                    using var browserImage = new Bitmap(image);
                    using var graphics = Graphics.FromImage(paneImage);
                    graphics.SetClip(clipped);
                    graphics.DrawImage(browserImage, browserBounds);
                }
                catch (Exception error) when (error is TimeoutException or InvalidOperationException or System.Runtime.InteropServices.COMException)
                {
                    Console.WriteLine("Worksheet screenshot contains the WinForms controls only: " + error.GetType().Name);
                }
            }
            paneImage.Save(Path.Combine(artifacts, name + ".png"));
        }

        Check(session.IsDocked && session.DockHost.Panel.Dock == DockStyle.Right,
            "worksheet AI opens in the right-hand pane");
        await Capture("worksheet-ai-restricted");
        CheckFooter("the docked conversation scrolls above the labelled reply, Send and sharing state");
        Check(pane.SharingOptions.Visible && !pane.SharingOptions.Enabled && !details.Visible
            && pane.SharingOptions.Text.Contains("disabled by your organisation", StringComparison.Ordinal),
            "the organisation's sharing restriction stays visible with sharing details closed");

        int startingTurns = WorksheetTurns(trace);
        setPolicy(AISecurityLevel.Unrestricted);
        pane.UpdateConnection();
        try
        {
            Check(pane.SharingOptions.Visible && pane.SharingOptions.Enabled && !details.Visible
                && pane.SharingOptions.Text.StartsWith("Workbook not shared", StringComparison.Ordinal),
                "an unshared worksheet starts with a compact sharing control");
            await Capture("worksheet-ai-docked");
            ClickWorksheetSharingOptions(pane);
            Check(details.Visible && pane.ShareWorkbook.Visible && !pane.ShareWorkbook.Checked,
                "the sharing control reveals the named workbook's choices");
            pane.ShareWorkbook.Checked = true;
            Check(details.Visible && notice.Visible
                && notice.Text == "Remove names, IDs and anything else that could identify someone before sharing."
                && pane.Acknowledge.Visible && !pane.Acknowledge.Checked && !pane.Send.Enabled
                && pane.Acknowledge.Text == "This workbook contains no information that identifies people."
                && !service.Sharing.Accepts([workbook.Id()])
                && pane.SharingOptions.Text.StartsWith("Confirm workbook sharing", StringComparison.Ordinal),
                "choosing to share shows the short privacy warning and waits for separate confirmation");
            pane.Acknowledge.Checked = true;
            Check(!details.Visible && !notice.Visible && pane.Send.Enabled && service.Sharing.Accepts([workbook.Id()])
                && pane.SharingOptions.Text.StartsWith("Workbook shared", StringComparison.Ordinal),
                "confirming sharing closes the warning and keeps the sharing state visible");
            ClickWorksheetSharingOptions(pane);
            Check(details.Visible && pane.Acknowledge.Checked, "the sharing control reopens the confirmed choices");
            pane.ShareWorkbook.Checked = false;
            Check(!details.Visible && pane.Send.Enabled
                && pane.SharingOptions.Text.StartsWith("Workbook not shared", StringComparison.Ordinal)
                && WorksheetTurns(trace) == startingTurns,
                "turning sharing off closes the details without sending a question");

            const string draft = "Keep this reply visible after moving the pane.";
            pane.Composer.Text = draft;
            await session.ToggleModeAsync();
            await Wait(() => session.Window is { Visible: true }, "the worksheet reply can still be popped out");
            var window = session.Window;
            window.ClientSize = new Size(360 * window.DeviceDpi / 96, 315 * window.DeviceDpi / 96);
            await Task.Delay(60);
            ClickWorksheetSharingOptions(pane);
            await Task.Delay(30);
            CheckFooter("a narrow floating window keeps the reply and sharing state visible with the details open");
            var replyLocation = BoundsOnScreen(pane.Composer);
            viewport.ScrollControlIntoView(pane.Transcript);
            await Task.Delay(30);
            Check(BoundsOnScreen(pane.Composer) == replyLocation && pane.Composer.Text == draft
                && !viewport.HorizontalScroll.Visible,
                "scrolling the narrow conversation area leaves the reply and draft in place without horizontal scrolling");
            await Capture("worksheet-ai-narrow");

            // Stress the actual workbook title and selection caption at the minimum OS window size.
            var gridView = (SpreadsheetGear.Windows.Forms.WorkbookView)Field(workbook, "workbookView");
            var original = WithWorksheet(gridView, sheet => (SheetName: sheet.Name, Range: gridView.RangeSelection));
            var originalTitle = workbook.Text;
            var originalFont = view.Font;
            using var larger = new Font(originalFont.FontFamily, originalFont.Size * 1.5f, originalFont.Style, originalFont.Unit);
            try
            {
                service.RevokeAISharing();
                view.Font = larger;
                window.Size = window.MinimumSize;
                workbook.Text = "A synthetic workbook with an unusually long name for the worksheet assistant accessibility and resizing checks";
                const string longSheet = "Extended follow-up measurements";
                WithWorksheet(gridView, sheet =>
                {
                    sheet.Name = longSheet;
                    var ranges = sheet.Cells["XFA1048200:XFB1048201"];
                    for (int area = 1; area < 20; area++)
                    {
                        int first = 1048200 + area * 4;
                        ranges = ranges.Union(sheet.Cells[$"XFA{first}:XFB{first + 1}"]);
                    }
                    gridView.RangeSelection = ranges;
                    return true;
                });
                await Wait(() => selection.Text.Contains(longSheet, StringComparison.Ordinal)
                    && selection.Text.Contains("XFB1048277", StringComparison.Ordinal), "the layout stress test displays the real long selection");

                await Capture("worksheet-ai-minimum-large-text");
                CheckFooter("the minimum-size pane keeps the reply, Send and sharing state visible with long labels and larger text");
                Check(viewport.ClientSize.Height >= pane.Composer.Font.Height * 3,
                    $"the long selection leaves room for the conversation at minimum size (body {viewport.ClientSize.Height}px)");

                var heading = view.Controls.OfType<ToolStrip>().Single();
                var more = heading.Items.OfType<ToolStripDropDownButton>().Single(item => item.Text == "More");
                var close = heading.Items.OfType<ToolStripButton>().Single(item => item.Text == "Close");
                Check(more.Visible && close.Visible && heading.ClientRectangle.Contains(more.Bounds)
                    && heading.ClientRectangle.Contains(close.Bounds) && !more.Bounds.IntersectsWith(close.Bounds),
                    "More and Close remain visible and separate at minimum size with larger text");

                ClickWorksheetSharingOptions(pane);
                pane.ShareWorkbook.Checked = true;
                viewport.ScrollControlIntoView(pane.Acknowledge);
                await Task.Delay(30);
                await Capture("worksheet-ai-minimum-confirm");
                CheckFooter("the minimum-size confirmation leaves Send and sharing state in the fixed footer");
                Check(pane.Acknowledge.CanSelect && BoundsOnScreen(viewport).Contains(BoundsOnScreen(pane.Acknowledge))
                    && !pane.Send.Enabled && pane.Composer.Text == draft,
                    "confirmation can be reached in the scroll area at minimum size and retains the draft");
                pane.Acknowledge.Checked = true;
                Check(!details.Visible && pane.Send.Enabled && pane.Composer.Text == draft && WorksheetTurns(trace) == startingTurns,
                    "confirming at minimum size collapses the details and preserves the unsent reply");
            }
            finally
            {
                view.Font = originalFont;
                workbook.Text = originalTitle;
                WithWorksheet(gridView, sheet =>
                {
                    sheet.Name = original.SheetName;
                    gridView.RangeSelection = original.Range;
                    return true;
                });
            }
        }
        finally
        {
            if (session.Window != null) await session.ToggleModeAsync();
            service.RevokeAISharing();
            setPolicy(AISecurityLevel.DataSharingRestricted);
            pane.NewConversation();
            pane.UpdateConnection();
        }
    }
}

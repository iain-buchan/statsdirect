using System.Diagnostics;
using System.Runtime.InteropServices;
using StatsDirect.Templates;
using StatsDirect.UI;

internal static partial class Program
{
    /// <summary>
    /// Counts what is seen as a flash: a window that is emptied without being drawn at once, and a document that is drawn small, with a title bar of
    /// its own, although the documents fill the main window.
    /// </summary>
    sealed class FlashWatch : NativeWindow
    {
        private readonly Form document;
        private bool drawing;
        public int Emptied, Small;
        public FlashWatch(Control watched) { document = watched as Form; AssignHandle(watched.Handle); }
        protected override void WndProc(ref Message m)
        {
            const int WM_PAINT = 0xF, WM_ERASEBKGND = 0x14, WM_NCACTIVATE = 0x86, WM_NCUAHDRAWCAPTION = 0xAE;   // the last two draw a title bar at once
            if (m.Msg == WM_ERASEBKGND && !drawing && IsWindowVisible(Handle)) Emptied++;
            if (m.Msg is WM_NCACTIVATE or WM_NCUAHDRAWCAPTION && document != null && !IsZoomed(Handle) && IsWindowVisible(Handle)) Small++;
            bool before = drawing;
            drawing |= m.Msg == WM_PAINT;
            try { base.WndProc(ref m); }
            finally { drawing = before; }
        }
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
    }

    // Until 5.4.27 a quick analysis showed its progress for a few milliseconds, which moved the document down and up again, the report came forward
    // small before it filled the window, and the row of tabs stood empty until the result had been written.
    static async Task CheckSteadyWindow(frmMain main)
    {
        var childrenBefore = main.MdiChildren.ToList();
        var progress = (Control)Field(main, "pnlProgress"); var tabs = (TabControl)Field(main, "tabWindows"); var toolbar = (Control)Field(main, "toolStrip");
        var documents = main.Controls.OfType<MdiClient>().Single();
        int shown = 0, moved = 0;
        progress.VisibleChanged += (_, _) => { if (progress.Visible) shown++; };
        documents.LocationChanged += (_, _) => moved++;
        try
        {
            var data = (Form)Call(main, "CreateGrid");
            await Task.Delay(300);
            var workbook = (SpreadsheetGear.Windows.Forms.WorkbookView)Field(data, "workbookView");
            workbook.GetLock();
            try
            {
                double[] first = { 14.8, 7.3, 5.6, 6.3, 9, 4.2, 10.6, 12.5, 12.9, 16.1, 11.4, 2.7 }, second = { 12.7, 14.2, 12.6, 2.1, 17.7, 11.8, 16.9, 7.9, 16, 10.6, 5.6, 5.6 };
                var cells = workbook.ActiveWorksheet.Cells;
                cells[0, 0].Value = "First"; cells[0, 1].Value = "Second";
                for (int r = 0; r < first.Length; r++) { cells[r + 1, 0].Value = first[r]; cells[r + 1, 1].Value = second[r]; }
                workbook.RangeSelection = workbook.ActiveWorksheet.Cells["A:B"];
            }
            finally { workbook.ReleaseLock(); }
            var row = new FlashWatch(tabs); var sheet = new FlashWatch(data);
            async Task<Form> Analyse(string label, Form existing)
            {
                var report = existing == null ? null : new FlashWatch(existing);
                row.Emptied = sheet.Small = shown = moved = 0;
                var (completed, failure, _) = await RunAsTheMenuDoes(main, workbook, TemplateFactory.Operations["MannWhitney"], new Queue<string>(new[] { "A:B" }), () => Task.CompletedTask);
                await Task.Delay(300);
                Check(completed && failure == null && main.ActiveMdiChild is IReport, label + ": the analysis runs, and its report is in front " + failure);
                Check(main.ActiveMdiChild.WindowState == FormWindowState.Maximized && tabs.SelectedTab?.Text == main.ActiveMdiChild.Text, label + ": the report fills the window, and its tab is chosen");
                Check(shown == 0, label + ": a quick analysis shows no progress bar, " + shown);
                Check(row.Emptied == 0, label + ": the row of tabs is never emptied without being drawn at once, " + row.Emptied);
                Check(sheet.Small == 0 && (report?.Small ?? 0) == 0, label + $": no document is drawn small, with a title bar of its own, {sheet.Small} {report?.Small}");
                report?.ReleaseHandle();
                return main.ActiveMdiChild;
            }
            var written = await Analyse("first result", null);
            main.ActivateMdiChild(data); await Task.Delay(300);
            Check(main.ActiveMdiChild == data && toolbar.Visible, "the worksheet is in front again, with its toolbar");
            Check(await Analyse("second result", written) == written, "the second result goes into the same report");
            Check(moved == 1, "the document moves once, when the toolbar of the worksheet goes, " + moved);

            // A new document, over one that fills the window
            var over = new FlashWatch(written); row.Emptied = 0;
            var another = (Form)Call(main, "CreateGrid");
            Check(over.Small == 0 && row.Emptied == 0 && another.WindowState == FormWindowState.Maximized && main.ActiveMdiChild == another,
                $"a new worksheet opens over a report that is never drawn small, {over.Small} {row.Emptied}");
            await Task.Delay(300);
            Check(((Control)Field(another, "workbookView")).ContainsFocus, "a new worksheet has the keyboard");
            over.ReleaseHandle(); sheet.ReleaseHandle(); row.ReleaseHandle();

            // The progress of a calculation that lasts
            void Start(string what) => Call(main, "StartProgress", what, true);
            bool Update(double done) => (bool)Call(main, "UpdateProgress", done);
            void Finish() => Call(main, "FinishProgress");
            bool handled = false, stopped = false; shown = 0;
            main.BeginInvoke(() => handled = true);
            Start("Quick");
            for (int i = 0; i < 20; i++) stopped |= Update(i / 20d);
            Check(shown == 0 && !handled && !stopped && tabs.Enabled, "the progress of a quick calculation is not shown, and nothing else is done meanwhile");
            Finish();
            await Task.Delay(150);
            Check(handled && shown == 0 && toolbar.Visible && Field(main, "currentPanelType").ToString() == "Default", "nothing is left of it");

            var clock = Stopwatch.StartNew(); long after = 0;
            Start("Slow");
            while (after == 0 && clock.ElapsedMilliseconds < 5000) { Thread.Sleep(5); Update(0.5); if (progress.Visible) after = clock.ElapsedMilliseconds; }
            Check(after >= 500 && after < 2000 && !tabs.Enabled && !toolbar.Visible && ((Label)Field(main, "lblProgress")).Text == "Slow" && ((ProgressBar)Field(main, "progressBar")).Value > 0,
                $"a calculation that lasts shows its progress after half a second, {after} ms");
            ((Button)Field(main, "cmdCancelProgress")).PerformClick();
            Check(Update(0.6) && !Update(0.7), "and it can be cancelled");
            Start("Next part"); Update(0.1);
            Check(((Label)Field(main, "lblProgress")).Text == "Next part", "its next part shows at once");
            Finish();
            Check(!progress.Visible && tabs.Enabled && toolbar.Visible && Field(main, "currentPanelType").ToString() == "Default", "the toolbar is back afterwards");

            await Task.Delay(150);
            shown = 0; int parts = 0; clock.Restart();
            while (shown == 0 && parts < 60)
            {
                parts++;
                Start("Part " + parts);
                for (int i = 0; i < 4; i++) { Thread.Sleep(20); Update(i / 4d); }
                Finish();
            }
            Check(shown == 1 && clock.ElapsedMilliseconds is >= 500 and < 3000, $"many short parts count together, {parts} parts in {clock.ElapsedMilliseconds} ms");
            Check(!progress.Visible && tabs.Enabled, "and leave no progress bar behind");
        }
        finally { CloseDocuments(main.MdiChildren.Except(childrenBefore)); await Task.Delay(200); }
    }
}

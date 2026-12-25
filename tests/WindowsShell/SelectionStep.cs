using System.Text.Json;
using StatsDirect.Templates;
using StatsDirect.UI;

internal static partial class Program
{
    /// <summary>
    /// A step that asks for worksheet cells (5.4.22). A user had to minimise the report to reach the worksheet: the report stayed in front, and
    /// the tabs were hidden with the toolbar until the step was over. The worksheet comes forward now, the tabs stay, and a column can be
    /// selected in another open workbook that is reached by its tab.
    /// </summary>
    static async Task CheckSelectionStep(frmMain main, object app)
    {
        var tabs = (TabControl)Field(main, "tabWindows");
        var top = (Control)Field(main, "pnlTop"); var toolbar = (Control)Field(main, "toolStrip");
        var ok = (Button)Field(main, "cmdOK"); var cancel = (Button)Field(main, "cmdCancel"); var close = (Button)Field(main, "cmdClose");
        async Task Until(Func<bool> yes) { for (int i = 0; i < 200 && !yes(); i++) await Task.Delay(25); }
        bool Asking() => (bool)Field(main, "selectingData");
        // Windows gives the keyboard only to a window of the active program, which a hidden desktop does not have by itself.
        bool KeyboardIn(Form form)
        {
            var state = new ThreadInput { Size = System.Runtime.InteropServices.Marshal.SizeOf<ThreadInput>() };
            if (!ThreadInputState(ThisThread(), ref state)) return false;
            for (Control at = Control.FromChildHandle(state.Focus); at != null; at = at.Parent) if (at == form) return true;
            return false;
        }
        TabPage Tab(Form child) => (TabPage)Get(child.Tag, "TabPage");
        async Task ClickTab(Form child)
        {
            SendToWindow(tabs.Handle, 0x0114, (IntPtr)(4 | tabs.TabPages.IndexOf(Tab(child)) << 16), IntPtr.Zero);   // a long row of tabs is scrolled to it
            var box = tabs.GetTabRect(tabs.TabPages.IndexOf(Tab(child))); int at = (box.Top + box.Height / 2) << 16 | (box.Left + box.Width / 2);
            SendToWindow(tabs.Handle, 0x201, 1, at); SendToWindow(tabs.Handle, 0x202, 0, at);
            await Until(() => main.ActiveMdiChild == child); await Task.Delay(150);
        }
        var before = main.MdiChildren.ToList();
        Form Worksheet(string outcome, string predictor, double slope)
        {
            var form = (Form)Call(main, "CreateGrid");
            var book = (SpreadsheetGear.Windows.Forms.WorkbookView)Field(form, "workbookView");
            book.GetLock();
            try
            {
                var sheet = book.ActiveWorksheet;
                sheet.Cells["A1"].Value = predictor; sheet.Cells["B1"].Value = outcome;
                for (int r = 1; r <= 10; r++) { sheet.Cells[r, 0].Value = (double)r; sheet.Cells[r, 1].Value = slope * r + (r % 3) / 10.0; }
            }
            finally { book.ReleaseLock(); }
            return form;
        }
        void Select(Form form, string cells)
        {
            var book = (SpreadsheetGear.Windows.Forms.WorkbookView)Field(form, "workbookView");
            book.GetLock(); try { book.RangeSelection = book.ActiveWorksheet.Cells[cells]; } finally { book.ReleaseLock(); }
        }
        Form first = Worksheet("growth", "dose", 2), second = Worksheet("yield", "rain", 5);
        await Task.Delay(100);
        var report = (Form)Call(main, "CreateReport");
        var view = Field(report, "view");
        await ((Task)Get(view, "Ready")).WaitAsync(TimeSpan.FromSeconds(45));
        var browser = (Microsoft.Web.WebView2.WinForms.WebView2)Field(view, "Browser");
        async Task<string> Text() => JsonSerializer.Deserialize<string>(await browser.CoreWebView2.ExecuteScriptAsync("document.getElementById('results').innerText"));
        bool ended = false; Exception fault = null;
        void Start(string name) { ended = false; fault = null; main.BeginInvoke(() => { try { Call(main, "DoOperationOnceOrUntilCancelled", TemplateFactory.Operations[name], null); } catch (Exception ex) { fault = ex; } finally { ended = true; } }); }
        async Task Leave() { for (int i = 0; i < 40 && !ended; i++) { if (Asking()) cancel.PerformClick(); else if ((bool)Field(main, "inputtingData")) close.PerformClick(); await Task.Delay(50); } Call(main, "CloseCurrentOperation"); await Task.Delay(100); }
        try
        {
            SetActiveWindow(main.Handle);
            await ClickTab(first); await ClickTab(report);
            int bar = top.Height; int Row() => top.PointToClient(tabs.PointToScreen(Point.Empty)).Y; int row = Row();
            Start("SimpleLinearRegression"); await Until(Asking); await Task.Delay(150);
            Check(main.ActiveMdiChild == first && TabsInView(main) && tabs.SelectedTab == Tab(first),
                "an analysis started with a report in front asks in the worksheet used last, which comes to the front with its tab");
            Check(Row() == row && !toolbar.Visible && top.Height > bar, "the tabs stay where they are; what is asked takes the place of the toolbar below them");
            Check(KeyboardIn(first), "the worksheet that is asked in has the keyboard, for the arrow keys");
            await ClickTab(report);
            Check(main.ActiveMdiChild == report && Asking() && TabsInView(main), "the report can be looked at by its tab while the question waits");
            ok.PerformClick(); await Until(() => main.ActiveMdiChild == first); await Task.Delay(150);
            Check(main.ActiveMdiChild == first && Asking() && KeyboardIn(first), "OK with nothing selected brings the worksheet back and asks again");

            // The user goes to the other workbook by its tab and selects there: the outcome, and then the predictor, which is asked for there.
            await ClickTab(second); Select(second, "B1:B11"); await Task.Delay(50); ok.PerformClick(); await Task.Delay(100); await Until(Asking); await Task.Delay(150);
            Check(main.ActiveMdiChild == second && Asking(), "a column selected in another workbook is taken from there, and the next one is asked for there");
            Select(second, "A1:A11"); await Task.Delay(50); ok.PerformClick();
            string text = "";
            for (int i = 0; i < 100; i++) { text = await Text(); if (text.Contains("yield", StringComparison.Ordinal)) break; await Task.Delay(100); }
            Check(fault == null && text.Contains("yield", StringComparison.Ordinal) && text.Contains("rain", StringComparison.Ordinal) && !text.Contains("growth", StringComparison.Ordinal),
                "the regression is of the two columns of that workbook" + (fault == null ? "" : ": " + fault.Message));
            Check(TabsInView(main), "the tabs stay in view with the further analyses of the result");
            await Leave();

            await ClickTab(first); await ClickTab(report);
            Check(tabs.SelectedTab == Tab(report) && toolbar.Visible == false && top.Height == bar, "the bar is as it was once the analysis is left");

            // The worksheet that a step asks in is closed by its tab: the step ends, as with Cancel.
            Form third = Worksheet("height", "age", 3); await Task.Delay(100);
            Start("SimpleLinearRegression"); await Until(Asking); await Task.Delay(100);
            bool asked = Asking() && main.ActiveMdiChild == third;
            third.GetType().GetProperty("Dirty", Internal)!.SetValue(third, false);
            third.Close(); await Until(() => ended); await Task.Delay(100);
            Check(asked && ended && fault == null && third.IsDisposed && !Asking() && TabsInView(main), "a step ends with the worksheet that it asks in" + (fault == null ? "" : ": " + fault.Message));
            await Leave();

            // The report is closed while the step asks: the result has a report of its own.
            var other = (Form)Call(main, "CreateReport");
            await ((Task)Get(Field(other, "view"), "Ready")).WaitAsync(TimeSpan.FromSeconds(45));
            Start("SimpleLinearRegression"); await Until(Asking); await Task.Delay(100);
            var askedIn = main.ActiveMdiChild;
            await ClickTab(other); other.GetType().GetProperty("Dirty", Internal)!.SetValue(other, false); other.Close(); await Task.Delay(150);
            bool still = Asking() && other.IsDisposed;
            await ClickTab(first); Select(first, "B1:B11"); await Task.Delay(50); ok.PerformClick(); await Task.Delay(100); await Until(Asking); await Task.Delay(100);
            Select(first, "A1:A11"); await Task.Delay(50); ok.PerformClick();
            await Until(() => main.MdiChildren.Any(f => f.GetType() == report.GetType() && f.Text.Length > 0) && !Asking()); await Task.Delay(300);
            Check(askedIn is not null && still && fault == null, "a report closed while a step asks does not end the step" + (fault == null ? "" : ": " + fault.Message));
            string where = "";
            for (int i = 0; i < 60 && where.Length == 0; i++)
            {
                await Task.Delay(100);
                foreach (var one in main.MdiChildren.Where(f => f.GetType() == report.GetType() && !f.IsDisposed))
                {
                    var page = (Microsoft.Web.WebView2.WinForms.WebView2)Field(Field(one, "view"), "Browser");
                    if (page.CoreWebView2 != null && JsonSerializer.Deserialize<string>(await page.CoreWebView2.ExecuteScriptAsync("(document.getElementById('results')||document.body).innerText")).Contains("growth", StringComparison.Ordinal)) where = one.Text;
                }
            }
            Check(where.Length > 0, "and its result is in a report that is still open");
            await Leave();

            // The worksheet used last is closed: the other one, still open behind the report, is the one in use.
            await ClickTab(second); await ClickTab(report);
            second.GetType().GetProperty("Dirty", Internal)!.SetValue(second, false);
            second.Close(); await Task.Delay(150);
            Check(second.IsDisposed && Get(app, "ActiveGrid") is { } left && Get(left, "Window") == first, "with the worksheet used last closed, the one still open behind the report is in use");
            Start("SimpleLinearRegression"); await Until(Asking); await Task.Delay(150);
            Check(main.ActiveMdiChild == first && Asking(), "and an analysis asks in it");
            await Leave();

            // A message in the bar is to be answered first.
            var waiting = (Func<bool>)(() => (bool)Field(main, "waitingForModalMessage"));
            object answer = null;
            main.BeginInvoke(() => answer = Call(main, "ShowModalMessage", "A question", "StatsDirect", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1, null));
            await Until(waiting); await Task.Delay(100);
            bool held = waiting() && tabs.Visible && !tabs.Enabled;
            ((Button)Field(main, "cmdModalMessage1")).PerformClick(); await Until(() => answer != null);
            Check(held && tabs.Enabled && TabsInView(main), "the tabs wait with the menus while a message is to be answered, and work again after it");
        }
        finally
        {
            await Leave();
            foreach (var child in main.MdiChildren.Except(before).ToList()) child.Dispose();
            await Task.Delay(50);
        }
    }

    /// <summary>The row of tabs can be seen and clicked: nothing hides it, cuts it off or lies over it.</summary>
    static bool TabsInView(frmMain main)
    {
        var tabs = (Control)Field(main, "tabWindows"); var bar = (Control)Field(main, "pnlTop");
        Rectangle row = tabs.RectangleToScreen(tabs.ClientRectangle);
        if (!tabs.Visible || !tabs.Enabled || row.Height < 20 || !bar.RectangleToScreen(bar.ClientRectangle).Contains(row)) return false;
        Point middle = new(row.Left + 20, row.Top + row.Height / 2);
        Control under = main;
        while (under.GetChildAtPoint(under.PointToClient(middle), GetChildAtPointSkip.Invisible) is { } child && under != tabs) under = child;
        return under == tabs;
    }
}

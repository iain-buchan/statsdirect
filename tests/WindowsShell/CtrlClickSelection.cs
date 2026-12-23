using System.Reflection;
using System.Runtime.InteropServices;
using StatsDirect.Templates;
using StatsDirect.UI;

internal static partial class Program
{
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr SendToWindow(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool GetKeyboardState(byte[] keys);
    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] keys);
    [DllImport("kernel32.dll", EntryPoint = "GetCurrentThreadId")] static extern uint ThisThread();
    [DllImport("user32.dll", EntryPoint = "EnumThreadWindows")] static extern bool ThreadWindows(uint thread, ThreadWindowFound found, IntPtr parameter);
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)] static extern int WindowClass(IntPtr window, System.Text.StringBuilder text, int count);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)] static extern int WindowCaption(IntPtr window, System.Text.StringBuilder text, int count);
    [DllImport("user32.dll", EntryPoint = "GetDlgItemTextW", CharSet = CharSet.Unicode)] static extern int DialogItemText(IntPtr dialog, int item, System.Text.StringBuilder text, int count);
    delegate bool ThreadWindowFound(IntPtr window, IntPtr parameter);

    static readonly HashSet<IntPtr> answeredBoxes = new();

    /// <summary>The text of a message box of this program with the given title, which is closed as its OK does; null when none is
    /// open that has not been answered already.</summary>
    static string AnswerMessageBox(string title)
    {
        IntPtr box = IntPtr.Zero;
        ThreadWindows(ThisThread(), (window, _) =>
        {
            var name = new System.Text.StringBuilder(64);
            var caption = new System.Text.StringBuilder(256);
            WindowClass(window, name, name.Capacity);
            WindowCaption(window, caption, caption.Capacity);
            if (name.ToString() != "#32770" || caption.ToString() != title || answeredBoxes.Contains(window)) return true;
            box = window;
            return false;
        }, IntPtr.Zero);
        if (box == IntPtr.Zero) return null;
        var text = new System.Text.StringBuilder(2048);
        DialogItemText(box, 0xFFFF, text, text.Capacity);   // the message's own text
        answeredBoxes.Add(box);
        PostMessage(box, 0x0010, IntPtr.Zero, IntPtr.Zero);   // WM_CLOSE: a box with OK alone closes as its OK does
        return text.ToString();
    }

    // A user's report of 23 December 2026: a logistic regression refused its predictors with "column BT provides 1 data row.  Each
    // predictor column must provide 1620 data rows", BT being the column of the outcome, on some runs and not on others.  Before each
    // request for data the program clears the selection to the cell that holds the cursor, which then lies in the column chosen last.
    // A user who holds Ctrl from the first click, to pick columns that lie apart, adds to that cell: the grid keeps it as an area of
    // the selection, and it was read as a predictor column of one row.  Here the predictors are chosen with real Ctrl+clicks on the
    // column headings of the worksheet, through the main window as a user runs the analysis.
    static async Task CheckCtrlClickSelection(frmMain main)
    {
        var childrenBefore = main.MdiChildren.ToList();
        var mine = (Form)Call(main, "CreateGrid");   // a worksheet of the check's own: a heading row, then 12 rows of invented counts
        await Task.Delay(150);
        var workbook = (SpreadsheetGear.Windows.Forms.WorkbookView)Field(mine, "workbookView");
        string[] titles = { "treated", "recovered", "older", "dose" };
        workbook.GetLock();
        try
        {
            var sheet = workbook.ActiveWorksheet;
            for (int c = 0; c < titles.Length; c++) sheet.Cells[0, c].Value = titles[c];
            for (int r = 0; r < 12; r++)
            {
                double treated = 40 + 5 * r, older = r % 2, dose = r % 3;
                double recovered = Math.Round(treated / (1 + Math.Exp(1.2 - 0.6 * older - 0.3 * dose))) + (r % 4 == 0 ? 1 : 0);
                sheet.Cells[r + 1, 0].Value = treated; sheet.Cells[r + 1, 1].Value = recovered;
                sheet.Cells[r + 1, 2].Value = older; sheet.Cells[r + 1, 3].Value = dose;
            }
        }
        finally { workbook.ReleaseLock(); }
        var report = (Form)Call(main, "CreateReport");   // the run's report, ready before it appends to it
        var view = Field(report, "view");
        await ((Task)Get(view, "Ready")).WaitAsync(TimeSpan.FromSeconds(45));
        var browser = (Microsoft.Web.WebView2.WinForms.WebView2)Field(view, "Browser");
        var finished = new List<string>();
        Action<Operation> note = operation => finished.Add(operation.Name);
        EventInfo completedEvent = typeof(frmMain).GetEvent("AnalysisCompleted", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)!;
        completedEvent.GetAddMethod(true)!.Invoke(main, new object[] { note });
        try
        {
            mine.Activate(); await Task.Delay(150);   // the worksheet in front, as when an analysis is chosen from the menu
            var messages = new List<string>(); var selections = new List<string>();
            (bool completed, Exception failure, int requests) = await RunAsTheMenuDoes(main, workbook, TemplateFactory.Operations["LogisticRegression"],
                new Queue<string>(new[] { "A1:A13", "B1:B13", "ctrl C D" }), () => Task.CompletedTask, null, messages, selections);
            Console.WriteLine($"      logistic regression: {requests} request(s) answered; run {(completed ? "ended" : "did not end")}" + (failure == null ? "" : "; threw " + failure));
            foreach (string s in selections) Console.WriteLine("      selection: " + s);
            foreach (string m in messages) Console.WriteLine("      message: " + m.Replace("\r\n", " "));
            Check(selections.Count == 3 && selections[2].StartsWith("$B$1 -> ", StringComparison.Ordinal),
                  "the request for predictors opens with the selection cleared to the cursor's cell, in the column chosen for the response");
            Check(selections.Count == 3 && selections[2] == "$B$1 -> $B$1,$C:$C,$D:$D",
                  "the grid keeps that cell as an area when two column headings are clicked with Ctrl held from the first click");
            Check(!messages.Any(m => m.Contains("data row", StringComparison.Ordinal)),
                  "the cursor's cell is not read as a predictor column of one row");
            Check(completed && failure == null && finished.Contains("LogisticRegression"),
                  "the logistic regression runs with the two predictors chosen by Ctrl+click from the first click");
            string text = await ReportText(browser, "Logistic regression", 1);
            Console.WriteLine("      report: " + string.Join(" / ", text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(24)));
            Check(text.Contains("older", StringComparison.Ordinal) && text.Contains("dose", StringComparison.Ordinal),
                  "its report names the two predictors, older and dose");
        }
        finally
        {
            completedEvent.GetRemoveMethod(true)!.Invoke(main, new object[] { note });
            Call(main, "CloseCurrentOperation");
            await Task.Delay(50);
            foreach (var child in main.MdiChildren.Except(childrenBefore).ToList()) child.Dispose();   // the check's worksheet and report
            await Task.Delay(50);
        }
    }

    /// <summary>Clicks the headings of the named columns with Ctrl held, as a user does who picks columns that lie apart: real mouse
    /// messages to the worksheet's own window, with the key held in this thread's keyboard state, so that the grid itself decides
    /// what is selected.  Returns where it clicked.</summary>
    static string CtrlClickColumnHeadings(SpreadsheetGear.Windows.Forms.WorkbookView workbook, params string[] columns)
    {
        const int mouseMove = 0x200, leftButton = 1, controlHeld = 8, controlKey = 0x11, leftControlKey = 0xA2;
        var notes = new List<string>();
        var keys = new byte[256];
        GetKeyboardState(keys);
        var held = (byte[])keys.Clone();
        held[controlKey] |= 0x80; held[leftControlKey] |= 0x80;
        // A grid that has been painted knows where its cells lie: one that has not throws on a mouse message.
        using (var picture = new Bitmap(Math.Max(1, workbook.Width), Math.Max(1, workbook.Height)))
            workbook.DrawToBitmap(picture, new Rectangle(Point.Empty, picture.Size));
        foreach (string name in columns)
        {
            int column = name[0] - 'A';
            double x, top, below;
            workbook.GetLock();
            try
            {
                workbook.RangeToLocation(0, column + 0.5, out x, out top);
                workbook.RangeToLocation(1, column + 0.5, out _, out below);
            }
            finally { workbook.ReleaseLock(); }
            var at = new Point((int)Math.Round(x), (int)Math.Round(top - (below - top) / 2));   // the middle of the column's heading
            string there;
            workbook.GetLock();
            try { there = workbook.LocationToRange(at)?.Address ?? "nothing"; }
            finally { workbook.ReleaseLock(); }
            Control target = workbook;
            Point p = at;
            for (Control child = target.GetChildAtPoint(p); child != null; child = target.GetChildAtPoint(p))
            {
                p = child.PointToClient(target.PointToScreen(p));
                target = child;
            }
            IntPtr where = (IntPtr)((p.Y << 16) | (p.X & 0xFFFF));
            SetKeyboardState(held);
            try
            {
                SendToWindow(target.Handle, mouseMove, (IntPtr)controlHeld, where);
                SendToWindow(target.Handle, WM_LBUTTONDOWN, (IntPtr)(leftButton | controlHeld), where);
                SendToWindow(target.Handle, WM_LBUTTONUP, (IntPtr)controlHeld, where);
            }
            finally { SetKeyboardState(keys); }
            notes.Add($"{name} at ({at.X},{at.Y}), where the grid has {there}");
        }
        return string.Join("; ", notes);
    }
}

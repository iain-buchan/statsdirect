using System.Reflection;
using StatsDirect.Templates;
using StatsDirect.UI;

internal static partial class Program
{
    // Columns that hold no data are left out of a selection.  When too few are left for the analysis, the selection is refused with the
    // reason and asked for again: a one way analysis of variance of a column of numbers beside a column with a heading alone ran, or
    // stopped, without a word about it.  Study labels fit numbers that were selected past their last row, as whole columns often are.
    static async Task CheckSelectionWithoutData(frmMain main)
    {
        var childrenBefore = main.MdiChildren.ToList();
        var mine = (Form)Call(main, "CreateGrid");
        await Task.Delay(150);
        var workbook = (SpreadsheetGear.Windows.Forms.WorkbookView)Field(mine, "workbookView");
        double[] first = { 12, 15, 11, 18, 14, 16 }, second = { 21, 19, 25, 22, 20, 24 };
        double[] studied = { 40, 55, 62, 48, 70 }, cases = { 8, 14, 12, 9, 21 };
        workbook.GetLock();
        try
        {
            var sheet = workbook.ActiveWorksheet;
            string[] titles = { "control", "heading alone", "treated", "studied", "cases", "study" };
            for (int c = 0; c < titles.Length; c++) sheet.Cells[0, c].Value = titles[c];
            for (int r = 0; r < first.Length; r++) { sheet.Cells[r + 1, 0].Value = first[r]; sheet.Cells[r + 1, 2].Value = second[r]; }
            for (int r = 0; r < studied.Length; r++)
            {
                sheet.Cells[r + 1, 3].Value = studied[r]; sheet.Cells[r + 1, 4].Value = cases[r]; sheet.Cells[r + 1, 5].Value = "Study " + (char)('P' + r);
            }
        }
        finally { workbook.ReleaseLock(); }
        var report = (Form)Call(main, "CreateReport");
        var view = Field(report, "view");
        await ((Task)Get(view, "Ready")).WaitAsync(TimeSpan.FromSeconds(45));
        var browser = (Microsoft.Web.WebView2.WinForms.WebView2)Field(view, "Browser");
        var finished = new List<string>();
        Action<Operation> note = operation => finished.Add(operation.Name);
        EventInfo completedEvent = typeof(frmMain).GetEvent("AnalysisCompleted", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)!;
        completedEvent.GetAddMethod(true)!.Invoke(main, new object[] { note });
        try
        {
            mine.Activate(); await Task.Delay(150);
            var messages = new List<string>(); var selections = new List<string>();
            (bool completed, Exception failure, int requests) = await RunAsTheMenuDoes(main, workbook, TemplateFactory.Operations["OneWay"],
                new Queue<string>(new[] { "A1:B7", "A1:C7" }), () => Task.CompletedTask, null, messages, selections);
            foreach (string s in selections) Console.WriteLine("      selection: " + s);
            Check(selections.Count == 2 && messages.Any(m => m.Contains("you must select 2 columns or more that have data, but only one of the 2 that you selected has data", StringComparison.Ordinal)),
                  "two columns of which one has a heading alone are refused with the reason, and asked for again");
            Check(completed && failure == null && finished.SequenceEqual(new[] { "OneWay" }),
                  "three columns of which two have data are accepted, and the analysis runs once");
            string text = await ReportText(browser, "One way analysis of variance", 1);
            Check(text.Contains("control", StringComparison.Ordinal) && text.Contains("treated", StringComparison.Ordinal) && !text.Contains("heading alone", StringComparison.Ordinal),
                  "its report names the two columns that have data");

            messages.Clear(); selections.Clear(); finished.Clear();
            (completed, failure, requests) = await RunAsTheMenuDoes(main, workbook, TemplateFactory.Operations["ProportionMeta"],
                new Queue<string>(new[] { "D1:D15", "E1:E15", "F1:F6" }), () => Task.CompletedTask, null, messages, selections);
            foreach (string s in selections) Console.WriteLine("      selection: " + s);
            foreach (string m in messages) Console.WriteLine("      message: " + m.Replace("\r\n", " "));
            Check(completed && failure == null && messages.Count == 0 && selections.Count == 3 && finished.SequenceEqual(new[] { "ProportionMeta" }),
                  "five study labels are accepted for numbers that were selected nine rows past the last study");
            text = await ReportText(browser, "Study T", 1);
            Check(Enumerable.Range(0, 5).All(r => text.Contains("Study " + (char)('P' + r), StringComparison.Ordinal)),
                  "the report of the meta-analysis names the five studies");
        }
        finally
        {
            completedEvent.GetRemoveMethod(true)!.Invoke(main, new object[] { note });
            Call(main, "CloseCurrentOperation");
            await Task.Delay(50);
            foreach (var child in main.MdiChildren.Except(childrenBefore).ToList()) child.Dispose();
            await Task.Delay(50);
        }
    }
}

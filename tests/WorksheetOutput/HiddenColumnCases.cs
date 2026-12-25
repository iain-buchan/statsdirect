using SpreadsheetGear.Windows.Forms;
using StatsDirect.Data;
using StatsDirect.UI;
using StatsDirect.Utilities;

// The columns that an analysis reads (5.4.22): one that is hidden is left out, for categories and labels as for numbers, and does not count
// as one of the columns selected. A command that changes a block of cells still takes the whole of it.
internal static partial class UndoChecks
{
    internal static void RunHiddenColumns(frmMain main, Action<bool, string> check)
    {
        var results = new List<(bool Good, string What)>();
        HiddenColumnCases(main, results);
        foreach (var (good, what) in results) Console.WriteLine((good ? "  OK   " : "  WRONG ") + what);
        foreach (var (good, what) in results) check(good, what);
    }

    static void HiddenColumnCases(frmMain main, List<(bool, string)> results)
    {
        var form = (Form)typeof(frmMain).GetMethod("CreateGrid", Members, Type.EmptyTypes)!.Invoke(main, null)!;
        try
        {
            var view = (WorkbookView)form.GetType().GetField("workbookView", Members)!.GetValue(form)!;
            void Locked(Action action) { view.GetLock(); try { action(); } finally { view.ReleaseLock(); } }
            Locked(() =>
            {
                var cells = view.ActiveWorksheet.Cells;
                string[] headings = { "Before", "ID", "After", "Kind", "Mark", "Place" };
                for (int c = 0; c < headings.Length; c++) cells[0, c].Value = headings[c];
                for (int r = 1; r <= 4; r++)
                {
                    cells[r, 0].Value = r; cells[r, 1].Value = 5000 + r; cells[r, 2].Value = 10 * r;
                    cells[r, 3].Value = r % 2 == 0 ? "a" : "b"; cells[r, 4].Value = r < 3 ? "x" : "y"; cells[r, 5].Value = r < 4 ? "p" : "q";
                }
                cells["B1"].EntireColumn.Hidden = true; cells["E1"].EntireColumn.Hidden = true;
            });
            // The columns read from a selection, or what the box said before the step was cancelled
            string Read(string range, DataAcquisitionMode mode, int minimum, int maximum)
            {
                Locked(() => view.RangeSelection = view.ActiveWorksheet.Cells[range]);
                using var watch = new BoxWatcher(main);
                using var end = new System.Windows.Forms.Timer { Interval = 100 };
                int known = AnsweredBoxes.Count;
                end.Tick += (_, _) => { if (AnsweredBoxes.Count > known && watch.Said != "") main.NoteEndOfSelection(false); };
                end.Start();
                DataFrame frame = ((IGrid)form).GetCellArray(0, mode, minimum, maximum, "Select data", "Cancel", false, false, out bool cancelled, out _, 0, null, null);
                end.Stop();
                if (AnsweredBoxes.Count > known) AnsweredBoxes.RemoveRange(known, AnsweredBoxes.Count - known);
                return cancelled ? "cancelled after: " + watch.Said : frame == null ? "nothing" : string.Join(", ", frame.Variables.Select(variable => variable.Title + " " + variable.Length));
            }
            void Case(string what, string range, DataAcquisitionMode mode, int minimum, int maximum, string expected)
            {
                string found = Read(range, mode, minimum, maximum);
                results.Add((found == expected, $"{what} ({range}, {mode}, {minimum} to {maximum}: {found})"));
            }
            Case("two columns of numbers across a hidden one are the two asked for", "A1:C5", DataAcquisitionMode.NumericSkipMissing, 2, 2, "Before 4, After 4");
            Case("so they are where rows are matched", "A1:C5", DataAcquisitionMode.NumericPreserveRows, 2, 2, "Before 4, After 4");
            Case("and as whole columns", "A:C", DataAcquisitionMode.NumericPreserveRows, 2, 2, "Before 4, After 4");
            Case("a hidden column of categories is left out", "D1:F5", DataAcquisitionMode.CategoryReplaceMissing, 1, 100, "Kind 4, Place 4");
            Case("and does not count", "D1:F5", DataAcquisitionMode.CategoryReplaceMissing, 2, 2, "Kind 4, Place 4");
            Case("a column of labels beside a hidden one is the one asked for", "D1:E5", DataAcquisitionMode.Text, 1, 1, "Kind 4");
            Case("a command that changes a block of cells takes the hidden column too", "D1:F5", DataAcquisitionMode.Text, 1, 256, "Kind 4, Mark 4, Place 4");
            Case("too few columns that show are refused, and the hidden one is named", "A1:C5", DataAcquisitionMode.NumericSkipMissing, 3, 3,
                "cancelled after: Error: you must select 3 columns but you selected 2. A hidden column in your selection was left out.");
            Case("a hidden column alone is refused in the same way", "B1:B5", DataAcquisitionMode.NumericSkipMissing, 1, 1,
                "cancelled after: Error: you must select 1 column but you selected 0. A hidden column in your selection was left out.");
            Case("so are two of them, for one or more columns", "B1:B5,E1:E5", DataAcquisitionMode.CategoryReplaceMissing, 1, 100,
                "cancelled after: Error: you must select 1 column or more but you selected 0. 2 hidden columns in your selection were left out.");
            Case("without a hidden column the words are as before", "D1:D5", DataAcquisitionMode.CategoryReplaceMissing, 2, 100,
                "cancelled after: Error: you must select 2 columns or more but you selected 1.");
            Locked(() => view.ActiveWorksheet.Cells["A3"].EntireRow.Hidden = true);
            Case("a hidden row is left out of an analysis", "A1:C5", DataAcquisitionMode.NumericPreserveRows, 2, 2, "Before 3, After 3");
            Case("and of a block of cells that is exported", "D1:F5", DataAcquisitionMode.Text, 1, 256, "Kind 3, Mark 3, Place 3");
        }
        finally { form.GetType().GetProperty("Dirty", Members)!.SetValue(form, false); form.Close(); }
    }
}

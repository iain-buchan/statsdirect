using SpreadsheetGear;
using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using System.Reflection;

// Data > Sort and its Undo (5.4.22). The sort takes the comments and the links of the cells along; its Undo put the values and the formats
// back, and left the comments and the links on the rows where the sort had put them.
internal static partial class UndoChecks
{
    internal static void RunSort(frmMain main, object app, Action<bool, string> check)
    {
        var results = new List<(bool Good, string What)>();
        SortCases(main, results);
        HiddenSortCases(main, app, results);
        DeleteSheetCase(main, results);
        foreach (var (good, what) in results) Console.WriteLine((good ? "  OK   " : "  WRONG ") + what);
        foreach (var (good, what) in results) check(good, what);
    }

    static void SortCases(frmMain main, List<(bool, string)> results)
    {
        var grid = (Form)typeof(frmMain).GetMethod("CreateGrid", Members, Type.EmptyTypes)!.Invoke(main, null)!;
        try
        {
            var view = (WorkbookView)grid.GetType().GetField("workbookView", Members)!.GetValue(grid)!;
            void Locked(Action action) { view.GetLock(); try { action(); } finally { view.ReleaseLock(); } }
            string[] Rows()
            {
                string[] rows = null!;
                Locked(() =>
                {
                    var sheet = view.ActiveWorksheet;
                    rows = Enumerable.Range(0, 12).Select(r => string.Join(" | ", Enumerable.Range(0, 5).Select(c =>
                    {
                        var cell = sheet.Cells[r, c];
                        var links = Enumerable.Range(0, sheet.Hyperlinks.Count).Select(i => sheet.Hyperlinks[i]).Where(link => link.Range.Row == r && link.Range.Column == c).Select(link => link.Address + "#" + link.TextToDisplay);
                        return $"{cell.Formula} = {cell.Text}; {cell.NumberFormat}; {cell.Font.Bold}; {cell.Interior.Color}; {cell.Borders[BordersIndex.EdgeBottom].LineStyle}; "
                            + $"comment {cell.Comment?.Shape.TextFrame.Characters.Text ?? "none"}; link {string.Join(",", links)}";
                    }))).ToArray();
                });
                return rows;
            }
            double[] keys = { 5, 3, 9, 1, 7, 2, 8, 3, 6, 4 };
            Locked(() =>
            {
                var sheet = view.ActiveWorksheet;
                sheet.Cells["A1"].Value = "key"; sheet.Cells["B1"].Value = "text"; sheet.Cells["C1"].Value = "twice"; sheet.Cells["D1"].Value = "note"; sheet.Cells["E1"].Value = "source";
                for (int i = 0; i < keys.Length; i++)
                {
                    int r = i + 1;
                    sheet.Cells[r, 0].Value = keys[i];
                    sheet.Cells[r, 1].Value = "row " + (r + 1);
                    sheet.Cells[r, 2].Formula = "=A" + (r + 1) + "*2";
                }
                sheet.Cells["A3"].NumberFormat = "0.00"; sheet.Cells["B4"].Font.Bold = true; sheet.Cells["B6"].Interior.Color = Colors.Yellow;
                sheet.Cells["B8"].Borders[BordersIndex.EdgeBottom].LineStyle = LineStyle.Continuous;
                sheet.Cells["A2"].AddComment("on row 2"); sheet.Cells["D5"].AddComment("on row 5"); sheet.Cells["B9"].AddComment("on row 9");
                sheet.Hyperlinks.Add(sheet.Cells["E4"], "https://example.org/four", null, null, "four");
                sheet.Hyperlinks.Add(sheet.Cells["E10"], "https://example.org/ten", null, null, "ten");
                view.RangeSelection = sheet.Cells["A1:E11"];
            });
            string[] before = Rows();
            Locked(() => view.ActiveCommandManager.Execute((SpreadsheetGear.Commands.Command)Activator.CreateInstance(typeof(frmMain).Assembly.GetType("StatsDirect.UI.SortCommand")!,
                view.ActiveWorksheet.Cells["A2:E11"], new[] { new SortKey(0, SpreadsheetGear.SortOrder.Ascending, SortDataOption.Normal) })!));
            string[] sorted = Rows();
            // Where each row went: the sort is stable, so the two rows with the key 3 keep their order.
            int[] order = keys.Select((key, i) => (key, i)).OrderBy(pair => pair.key).Select(pair => pair.i + 1).ToArray();
            // The formula of a row names its own new row, and a border stays where it is, as in Excel.
            string Without(string row) => System.Text.RegularExpressions.Regex.Replace(row, @"=A\d+\*2|(?:None|Continuous); (?=comment)", match => match.Value[0] == '=' ? "=A*2" : "");
            int apart = Array.FindIndex(order.Select((from, to) => Without(sorted[to + 1]) == Without(before[from])).ToArray(), same => !same);
            results.Add((apart < 0 && sorted[0] == before[0], "Data > Sort keeps every row together, with its formula, formats, comment and link"
                + (apart < 0 ? "" : $": row {apart + 2} is [{sorted[apart + 1]}] and came from [{before[order[apart]]}]")));
            void Compare(string[] wanted, string what)
            {
                string[] found = Rows();
                int at = Array.FindIndex(Enumerable.Range(0, wanted.Length).ToArray(), r => wanted[r] != found[r]);
                results.Add((at < 0, what + (at < 0 ? "" : $": row {at + 1} was [{wanted[at]}] and is [{found[at]}]")));
            }
            Locked(() => view.ActiveCommandManager.Undo()); Compare(before, "Undo of a sort puts back the values, formulas, formats, comments and links");
            Locked(() => view.ActiveCommandManager.Redo()); Compare(sorted, "Redo sorts them again");
            Locked(() => view.ActiveCommandManager.Undo()); Compare(before, "and a second Undo puts them all back again");
        }
        finally
        {
            grid.GetType().GetProperty("Dirty", Members)!.SetValue(grid, false);
            grid.Close();
        }
    }

    // Edit > Delete Sheet (5.4.22). A workbook keeps at least one sheet that shows: StatsDirect asked for the confirmation, and then did nothing.
    static void DeleteSheetCase(frmMain main, List<(bool, string)> results)
    {
        var grid = (Form)typeof(frmMain).GetMethod("CreateGrid", Members, Type.EmptyTypes)!.Invoke(main, null)!;
        try
        {
            var view = (WorkbookView)grid.GetType().GetField("workbookView", Members)!.GetValue(grid)!;
            void Locked(Action action) { view.GetLock(); try { action(); } finally { view.ReleaseLock(); } }
            string Delete()
            {
                int before = AnsweredBoxes.Count, sheets = 0;
                using (new BoxWatcher(main)) grid.GetType().GetMethod("DeleteSheet", Members)!.Invoke(grid, null);
                string said = string.Join(" | ", AnsweredBoxes.Skip(before));
                AnsweredBoxes.RemoveRange(before, AnsweredBoxes.Count - before);
                Locked(() => sheets = view.ActiveWorkbook.Worksheets.Count);
                return sheets + " sheets, " + said;
            }
            Locked(() =>
            {
                var sheets = view.ActiveWorkbook.Worksheets;
                while (sheets.Count < 2) sheets.Add();
                while (sheets.Count > 2) sheets[2].Delete();
                sheets[0].Select(); sheets[1].Visible = SheetVisibility.Hidden;
            });
            string only = Delete();
            Locked(() => view.ActiveWorkbook.Worksheets[1].Visible = SheetVisibility.Visible);
            string two = Delete();
            results.Add((only.StartsWith("2 sheets, ") && only.Contains("This is the only sheet that shows in the workbook, so it cannot be deleted.") && !only.Contains("Are you sure")
                && two.StartsWith("2 sheets, ") && two.Contains("Are you sure you want to delete this sheet?") && !two.Contains("only sheet"),
                $"Delete Sheet says so when the workbook shows no other sheet, and otherwise asks first ({only}; {two})"));
        }
        finally
        {
            grid.GetType().GetProperty("Dirty", Members)!.SetValue(grid, false);
            grid.Close();
        }
    }
}

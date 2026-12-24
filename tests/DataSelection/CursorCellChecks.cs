using StatsDirect.UI;

// Which areas of a worksheet selection are read as data (Range.DataAreas).  A user's report of 23 December 2026: a logistic
// regression refused its predictors with "column BT provides 1 data row", BT being the outcome's column, on some runs only.  A
// request for data clears the selection to the cell that holds the cursor; with Ctrl held from the first click the grid keeps that
// cell as the first area of the selection, and it was read as a column of one row.  The grid's own part is checked with real
// clicks in tests/WindowsShell (CtrlClickSelection.cs); these are the cases of the rule.
internal static class CursorCellChecks
{
    static int checks, failures;

    static void Check(bool ok, string message)
    {
        checks++; if (!ok) failures++;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")}  cursor cell: {message}");
    }

    // An area written as on a worksheet: "B1", "C1:C13", "C:C" (a whole column) or "all" (the whole sheet).
    static Area At(string address)
    {
        const int lastRow = 1048575, lastColumn = 16383;
        if (address == "all") return new Area(null, 0, 0, lastRow, lastColumn);
        string[] ends = address.Split(':');
        (int row, int column) Cell(string cell, int rowIfNone)
        {
            int letters = cell.TakeWhile(char.IsLetter).Count(), column = 0;
            foreach (char c in cell.Substring(0, letters)) column = column * 26 + (c - 'A' + 1);
            return (letters < cell.Length ? int.Parse(cell.Substring(letters)) - 1 : rowIfNone, column - 1);
        }
        var first = Cell(ends[0], 0);
        var last = Cell(ends[^1], ends.Length == 1 ? first.row : lastRow);
        return new Area(null, first.row, first.column, last.row, last.column);
    }

    static string Read(params string[] areas)
    {
        var range = new StatsDirect.UI.Range(areas.Select(At));
        return string.Join(",", range.DataAreas.Select(a => $"{a.Top}.{a.Left}-{a.Bottom}.{a.Right}"));
    }

    static string Plain(params string[] areas) => string.Join(",", areas.Select(At).Select(a => $"{a.Top}.{a.Left}-{a.Bottom}.{a.Right}"));

    internal static int Run()
    {
        Check(Read("B1", "C:C", "D:D") == Plain("C:C", "D:D"),
              "two columns added with Ctrl to the cursor's cell in the column chosen before: the cell is not a column (the user's report)");
        Check(Read("C1", "C1:C13", "D1:D13") == Plain("C1:C13", "D1:D13"),
              "ranges added to a cursor's cell that lies in one of them: the cell is not a second copy of its column");
        Check(Read("B7", "A1:A13") == Plain("A1:A13"), "one range added to the cursor's cell: the range alone");
        Check(Read("B1", "all") == Plain("all"), "the whole sheet added to the cursor's cell: the sheet alone");
        Check(Read("B1") == Plain("B1"), "a single cell alone is as it was");
        Check(Read("B1:B13") == Plain("B1:B13") && Read("B1:B13", "D1:D13") == Plain("B1:B13", "D1:D13"), "ranges without a cursor's cell are as they were");
        Check(Read("B1", "D1") == Plain("B1", "D1") && Read("B1", "D1", "F1") == Plain("B1", "D1", "F1"),
              "single cells chosen one by one are all kept: none of them is a range that the first could be the cursor of");
        Check(Read("C1:C13", "B1") == Plain("C1:C13", "B1"), "a single cell added after a range was clicked with Ctrl held, and stays");
        Check(Read("B1", "B1", "C1:C13") == Plain("B1", "C1:C13"), "the cursor's cell clicked again with Ctrl held is chosen, and stays once");
        Check(Read("A1:B1", "C:C") == Plain("A1:B1", "C:C") && Read("A1:A2", "C:C") == Plain("A1:A2", "C:C"), "a first area of two cells is a range, and stays");
        // The cursor often stands in a title that was merged across the columns
        var title = new Area(null, 0, 1, 0, 4, merged: true);
        string Areas(params Area[] areas) => string.Join(",", new StatsDirect.UI.Range(areas).DataAreas.Select(a => $"{a.Top}.{a.Left}-{a.Bottom}.{a.Right}"));
        Check(Areas(title, At("C:C"), At("D:D")) == Plain("C:C", "D:D"), "cells merged into one are the cursor's cell too when ranges are added to them");
        Check(Areas(title) == Plain("B1:E1") && Areas(title, At("G1")) == Plain("B1:E1", "G1") && Areas(At("C1:C13"), title) == Plain("C1:C13", "B1:E1"),
              "and stay when they are chosen alone, with single cells only, or after a range");
        Console.WriteLine($"cursor cell: {checks - failures} of {checks} checks passed");
        return failures;
    }
}

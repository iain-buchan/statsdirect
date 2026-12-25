using SpreadsheetGear;
using StatsDirect.Utilities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace StatsDirect.UI;

/// <summary>
/// The rows and columns of a worksheet that are hidden, by hand or by a filter, and how a message names them. StatsDirect's analyses
/// leave them out. Rows and columns are counted from 0 here and named as the worksheet shows them. Call these within the workbook's lock.
/// </summary>
internal static class HiddenCells
{
    /// <summary>The hidden rows from top to bottom, as runs in order.</summary>
    internal static List<(int First, int Last)> Rows(IWorksheet sheet, int top, int bottom)
    {
        // Each row is asked by itself, a million of them in milliseconds. The height of a block of rows would tell as much at once, but
        // SpreadsheetGear works out the height of every row for it: nine seconds on a filtered sheet of 300,000 rows.
        var runs = new List<(int First, int Last)>();
        IRange cells = sheet.Cells;
        for (int row = top; row <= bottom; row++)
        {
            if (!cells[row, 0].EntireRow.Hidden) continue;
            if (runs.Count > 0 && runs[^1].Last == row - 1) runs[^1] = (runs[^1].First, row);
            else runs.Add((row, row));
        }
        return runs;
    }

    internal static bool IsHidden(IWorksheet sheet, int column) => sheet.Cells[0, column].EntireColumn.Hidden;

    /// <summary>Whether a filter is at work on the worksheet. A sort then leaves every hidden row where it is.</summary>
    internal static bool FilterAtWork(IWorksheet sheet)
    {
        if (!sheet.AutoFilterMode) return false;
        var filters = sheet.AutoFilter.Filters;
        return Enumerable.Range(0, filters.Count).Any(index => filters[index].On);
    }

    internal static int Count(IEnumerable<(int First, int Last)> runs) => runs.Sum(run => run.Last - run.First + 1);

    /// <summary>"row 4", "rows 4 to 8 and 12", or "rows 2, 4, 6, 8, 10 and 37 more".</summary>
    internal static string RowNames(IReadOnlyList<(int First, int Last)> runs) =>
        Names("row", runs, row => (row + 1).ToString(CultureInfo.InvariantCulture));

    /// <summary>"column C", or "columns C to F and H".</summary>
    internal static string ColumnNames(int[] columns) => Names("column", WorksheetRSource.Runs(columns).ToArray(), Formatting.ToExcelColumnName);

    /// <summary>The hidden rows and columns as the start of a sentence with its verb: "Row 14 is", "Rows 2 to 9 and column C are". Null when there are none.</summary>
    internal static string Subject(IReadOnlyList<(int First, int Last)> rows, int[] columns)
    {
        if (rows.Count == 0 && columns.Length == 0) return null;
        string names = string.Join(" and ", new[] { rows.Count == 0 ? null : RowNames(rows), columns.Length == 0 ? null : ColumnNames(columns) }.Where(name => name != null));
        return char.ToUpperInvariant(names[0]) + names[1..] + (Count(rows) + columns.Length == 1 ? " is" : " are");
    }

    private static string Names(string noun, IReadOnlyList<(int First, int Last)> runs, Func<int, string> name)
    {
        const int most = 5;
        // Two neighbours are named one by one: "4 and 5", not "4 to 5"
        var parts = runs.SelectMany(run => run.Last - run.First == 1 ? new[] { (run.First, Last: run.First), (First: run.Last, run.Last) } : new[] { run }).Take(most + 1).ToArray();
        int total = Count(runs);
        var words = parts.Take(most).Select(part => part.First == part.Last ? name(part.First) : name(part.First) + " to " + name(part.Last)).ToList();
        if (parts.Length > most) words.Add((total - Count(parts.Take(most))).ToString("N0", CultureInfo.InvariantCulture) + " more");
        return noun + (total == 1 ? " " : "s ") + (words.Count == 1 ? words[0] : string.Join(", ", words.SkipLast(1)) + " and " + words[^1]);
    }
}

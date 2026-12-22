using SpreadsheetGear;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace StatsDirect.UI;

// Keep this picker independent of the worksheet analysis, R and AI readers. An
// editor with no requested heading row must work without a single cell value.
internal static class GraphicalHeadings
{
    internal const int MaximumColumns = 256;
    private const int MaximumHeadingLength = 512;

    internal sealed record Context(IWorkbook Book, IWorksheet[] Sheets, string[] Names, string Active,
        string First, string Last, int Version, string Workbook)
    {
        internal bool Matches(Context other) => other != null && Book == other.Book &&
            Version == other.Version && Workbook == other.Workbook && Active == other.Active &&
            Sheets.SequenceEqual(other.Sheets) && Names.SequenceEqual(other.Names);
    }

    internal static Context Describe(frmSpreadsheetGear grid) =>
        grid.workbookView.WithLock(() => DescribeLocked(grid));

    internal static Context DescribeLocked(frmSpreadsheetGear grid)
    {
        var view = grid.workbookView;
        if (view.ActiveWorkbook is not IWorkbook book) return null;
        var sheets = book.Worksheets.Cast<IWorksheet>().Where(s => s.Visible == SheetVisibility.Visible).ToArray();
        if (sheets.Length == 0) return null;
        var sheet = sheets.Contains(view.ActiveWorksheet) ? view.ActiveWorksheet : sheets[0];
        var selected = sheet == view.ActiveWorksheet ? view.RangeSelection : null;
        // Never span the unselected gap between two areas. A single cursor in
        // the sheet suggests its used columns. The user confirms the range.
        var suggested = selected != null && selected.AreaCount > 1 ? selected.Areas[0] :
            selected != null && selected.ColumnCount < sheet.Cells.ColumnCount &&
            (selected.RowCount > 1 || selected.ColumnCount > 1) ? selected : sheet.UsedRange;
        int first = suggested?.Column ?? 0;
        int last = first + Math.Clamp(suggested?.ColumnCount ?? 1, 1, MaximumColumns) - 1;
        var displayName = string.IsNullOrEmpty(grid.Path) ? grid.Text : System.IO.Path.GetFileName(grid.Path);
        return new Context(book, sheets, sheets.Select(s => s.Name).ToArray(), sheet.Name,
            WorksheetRImport.ColumnName(first), WorksheetRImport.ColumnName(last), grid.LearningVersion, displayName);
    }

    // Text headings keep their exact spelling. Pass finite numbers as JSON
    // numbers for locale-independent rendering in the editor.
    internal sealed record Heading(string column, object heading);

    private static int Column(string letters)
    {
        letters = letters?.Trim().ToUpperInvariant();
        if (letters == null || letters.Length is < 1 or > 3 || letters.Any(ch => ch is < 'A' or > 'Z'))
            throw new ArgumentException("Enter column letters such as A or AA.");
        int index = 0;
        foreach (char ch in letters) index = 26 * index + ch - 'A' + 1;
        return index - 1;
    }

    // Read only under the workbook lock, after confirming the context again.
    internal static Heading[] Read(IWorksheet sheet, int row, string from, string to, out int skipped)
    {
        int first = Column(from), last = Column(to);
        var cells = sheet.Cells;
        if (sheet.Visible != SheetVisibility.Visible)
            throw new ArgumentException("Choose a visible worksheet.");
        if (last < first || last >= cells.ColumnCount || last - first >= MaximumColumns)
            throw new ArgumentException("Choose up to 256 consecutive columns, from left to right.");
        if (row < 0 || row > cells.RowCount)
            throw new ArgumentException("Choose a heading row in this worksheet.");
        if (row > 0)
        {
            var headerRow = cells[row - 1, first].EntireRow;
            if (headerRow.Hidden || headerRow.RowHeight <= 0)
                throw new ArgumentException("Choose a visible heading row.");
        }

        var headings = new List<Heading>();
        for (int col = first; col <= last; ++col)
        {
            var cell = cells[Math.Max(0, row - 1), col];
            var column = cell.EntireColumn;
            if (column.Hidden || column.ColumnWidth <= 0) continue;
            object heading = "";
            if (row > 0)
            {
                // A formula, array or merged cell can depend on another row or
                // column. Leave it alone, even in a manually calculated book.
                if (cell.HasFormula || cell.HasArray || cell.MergeCells) continue;
                object value = cell.Value;
                if (value is ValueError) continue;
                if (value is double number)
                {
                    if (!double.IsFinite(number)) continue;
                    heading = number;
                }
                else
                {
                    string text = value is bool flag ? (flag ? "TRUE" : "FALSE") :
                        Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
                    if (text.Length > MaximumHeadingLength ||
                        text.Any(c => c < ' ' && c != '\t' && c != '\n' && c != '\r')) continue;
                    heading = text;
                }
            }
            headings.Add(new Heading(WorksheetRImport.ColumnName(col), heading));
        }
        skipped = last - first + 1 - headings.Count;
        return headings.ToArray();
    }
}

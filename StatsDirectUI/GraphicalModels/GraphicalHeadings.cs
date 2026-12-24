using SpreadsheetGear;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace StatsDirect.UI;

// Keep this picker independent of the worksheet analysis, R and AI readers. An
// editor with no requested heading row must work without a single cell value.
// A heading row is requested by Read headings, or by selecting columns in the
// worksheet and then choosing the Graphical Model Designer command or Refresh.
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
        // The areas are those with data: not the cell where the cursor stood before ranges were added to it with Ctrl.
        var areas = selected == null ? null : SelectedAreas.Of(selected);
        var lead = areas?[0];
        var suggested = lead != null && (areas.Count > 1 || lead.ColumnCount < sheet.Cells.ColumnCount &&
            (lead.RowCount > 1 || lead.ColumnCount > 1)) ? lead : sheet.UsedRange;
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
        return ReadColumns(sheet, row, Enumerable.Range(first, last - first + 1), out skipped);
    }

    /// <summary>What was read for a selection: the heading row, the headings, how many columns gave none, and whether the
    /// selection had more columns than are read at once.</summary>
    internal sealed record Selected(int Row, Heading[] Headings, int Skipped, bool Limited);

    /// <summary>
    /// The headings of the columns that are selected in the worksheet, for the user who selects columns and then asks for the
    /// editor: row 1 of those columns or, when the whole selection lies in one row, that row, which is the selected cells
    /// themselves. No other cell is read. Null when nothing is selected for this: one cell alone, or columns outside the used
    /// part of the sheet. Read only under the workbook lock, as Read is.
    /// </summary>
    internal static Selected ReadSelected(frmSpreadsheetGear grid)
    {
        var view = grid.workbookView;
        if (view.ActiveWorksheet is not IWorksheet sheet || sheet.Visible != SheetVisibility.Visible ||
            view.RangeSelection is not IRange selection || sheet.UsedRange is not IRange used) return null;
        var areas = SelectedAreas.Of(selection);
        if (areas.Count == 1 && areas[0].RowCount == 1 && areas[0].ColumnCount == 1) return null;
        int usedFirst = used.Column, usedLast = used.Column + used.ColumnCount - 1;
        var columns = new SortedSet<int>();
        foreach (var area in areas)
            for (int column = Math.Max(area.Column, usedFirst), end = Math.Min(area.Column + area.ColumnCount - 1, usedLast); column <= end; column++)
                columns.Add(column);
        if (columns.Count == 0) return null;
        int row = areas.All(area => area.RowCount == 1 && area.Row == areas[0].Row) ? areas[0].Row + 1 : 1;
        var headings = ReadColumns(sheet, row, columns.Take(MaximumColumns), out int skipped);
        return new Selected(row, headings, skipped, columns.Count > MaximumColumns);
    }

    // The headings of the given columns in one row, by the rules of Read.
    private static Heading[] ReadColumns(IWorksheet sheet, int row, IEnumerable<int> columns, out int skipped)
    {
        var cells = sheet.Cells;
        if (row < 0 || row > cells.RowCount)
            throw new ArgumentException("Choose a heading row in this worksheet.");
        if (row > 0)
        {
            var headerRow = cells[row - 1, 0].EntireRow;
            if (headerRow.Hidden || headerRow.RowHeight <= 0)
                throw new ArgumentException("Choose a visible heading row.");
        }

        var headings = new List<Heading>();
        int asked = 0;
        foreach (int col in columns)
        {
            asked++;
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
        skipped = asked - headings.Count;
        return headings.ToArray();
    }
}

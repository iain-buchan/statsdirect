using SpreadsheetGear;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace StatsDirect.UI;

// An analysis tab takes one local snapshot, so every column index maps to
// the same worksheet row. No compaction, sampling or implicit row filtering.
internal static class PropensitySheet
{
    internal sealed record Column(string letter, string name, object[] values);
    internal sealed record Snapshot(string type, string sheet, string book, List<Column> columns, bool example);

    // Only an explicit request from the variables step reads the selection.
    // A partial range chooses columns, never observations. Refuse the whole
    // range if a column is missing so no covariate is silently dropped.
    // The cell where the cursor stood before columns were added with Ctrl held
    // is not a choice of its column: the rule of SelectedAreas, as everywhere.
    internal static string[] SelectedColumns(frmSpreadsheetGear grid, IWorksheet source, Snapshot snapshot)
    {
        return grid.workbookView.WithLock(() =>
        {
            if (grid.workbookView.ActiveWorksheet != source)
                throw new InvalidDataException("Select columns on " + snapshot.sheet + " in " + snapshot.book + ", then return to this tab.");
            var selection = grid.workbookView.RangeSelection;
            if (selection == null || selection.AreaCount == 0)
                throw new InvalidDataException("Select a heading or cells in the worksheet columns you want to use.");
            var selected = new HashSet<string>(StringComparer.Ordinal);
            foreach (IRange area in SelectedAreas.Of(selection))
                for (int c = area.Column, end = c + area.ColumnCount; c < end; c++)
                    selected.Add(WorksheetRImport.ColumnName(c));
            var letters = snapshot.columns.Select(c => c.letter).Where(selected.Contains).ToArray();
            if (letters.Length == 0)
                throw new InvalidDataException("Select a visible worksheet column with a heading in row 1.");
            if (letters.Length != selected.Count)
            {
                var missing = selected.Except(letters).First();
                throw new InvalidDataException("Column " + missing + " is hidden or has no heading in row 1. " +
                    "No columns were added. Select only visible columns with headings.");
            }
            return letters;
        });
    }

    internal static Snapshot Read(frmSpreadsheetGear grid, IWorksheet source = null)
    {
        if (grid == null || grid.IsDisposed || grid.Disposing)
            throw new InvalidDataException("Open a workbook and choose a worksheet before starting the analysis.");
        bool example = grid.IsDistributedExample;
        string book = string.IsNullOrEmpty(grid.Path) ? grid.Text : Path.GetFileName(grid.Path);
        return grid.workbookView.WithLock(() =>
        {
            var sheet = source ?? grid.workbookView.ActiveWorksheet;
            if (source != null && !grid.workbookView.ActiveWorkbook.Worksheets.Cast<IWorksheet>().Contains(source))
                throw new InvalidDataException("The source worksheet is no longer in this workbook. Close this analysis and choose the new worksheet.");
            if (sheet == null || sheet.Visible != SheetVisibility.Visible)
                throw new InvalidDataException("The source worksheet must be visible.");
            var used = sheet.UsedRange;
            int rows = used.Row + used.RowCount - 1; // omit heading row
            if (rows > 50_000)
                throw new InvalidDataException("Choose a worksheet with up to 50,000 data rows. No rows were sampled.");
            var cells = sheet.Cells;
            for (int row = 0; row <= rows; row++)
            {
                var line = cells[row, 0].EntireRow;
                if (line.Hidden || line.RowHeight <= 0)
                    throw new InvalidDataException("Row " + (row + 1) + " is hidden. Clear filters and unhide rows or copy the intended cohort to a separate worksheet.");
            }

            var columns = new List<Column>();
            bool manual = sheet.Workbook.WorkbookSet.Calculation != Calculation.Automatic;
            int textLength = 0;
            for (int c = used.Column; c < used.Column + used.ColumnCount; c++)
            {
                var heading = cells[0, c];
                var vertical = heading.EntireColumn;
                if (vertical.Hidden || vertical.ColumnWidth <= 0) continue;
                string letter = WorksheetRImport.ColumnName(c);
                string name = Convert.ToString(ReadCell(heading, letter, 0), CultureInfo.InvariantCulture)?.Trim();
                if (string.IsNullOrEmpty(name)) continue;
                if ((long)rows * (columns.Count + 1) > 500_000)
                    throw new InvalidDataException("Choose a smaller worksheet with up to 500,000 data cells under visible headings. No rows were sampled.");
                var values = new object[rows];
                for (int r = 1; r <= rows; r++)
                    values[r - 1] = ReadCell(cells[r, c], letter, r);
                columns.Add(new Column(letter, name, Templates.RunRecord.Settled(new[] { values })[0]));
            }
            if (columns.Count == 0 || rows == 0)
                throw new InvalidDataException("Use column headings in row 1 with one observation per row below. For a worked example, open Help → Example workbook and choose Regression.");
            return new Snapshot("sheet", sheet.Name, book, columns, example && sheet.Name == "Regression");

            object ReadCell(IRange cell, string letter, int row)
            {
                if (manual && cell.HasFormula)
                    throw new InvalidDataException("This sheet contains formulas with manual calculation. Check the results and copy the values to a separate worksheet.");
                object value = cell.Value;
                if (value == null || value is double number && double.IsFinite(number)) return value;
                if (value is bool flag) return flag ? "TRUE" : "FALSE";
                if (value is string text)
                {
                    textLength += text.Length;
                    if (textLength > 2_000_000)
                        throw new InvalidDataException("Choose a worksheet with less text. No values were truncated.");
                    return text;
                }
                throw new InvalidDataException("Check the value in " + letter + (row + 1) + " before starting the analysis.");
            }
        });
    }
}

using SpreadsheetGear;
using StatsDirect.UI.Learning;
using StatsDirect.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StatsDirect.UI;

internal partial class frmSpreadsheetGear
{
    internal int LearningVersion { get; private set; }
    internal event EventHandler WorkbookContentsChanged;
    internal event EventHandler WorkbookSelectionChanged;

    // Sent with a read whose titles include positions. The Mac sends the same rule in words that name its own checkbox.
    internal const string PositionTitles = "Titles of the form \"Column A\" are column positions, not headings: row 1 of those columns holds no text. "
        + "If the question asks about one column by a name that is not a title here, do not guess which it is: name the columns supplied, "
        + "ask which one is meant, and say that typing a heading in row 1 names the column.";

    internal (string Sheet, string Range, bool SingleCell) WorksheetSelectionInfo() => workbookView.WithLock(() =>
    {
        if (workbookView.ActiveWorksheet is not IWorksheet sheet || workbookView.RangeSelection is not IRange selection)
            return (string.Empty, string.Empty, false);
        return (sheet.Name, selection.Address.Replace("$", string.Empty, StringComparison.Ordinal),
            selection.AreaCount == 1 && selection.RowCount == 1 && selection.ColumnCount == 1);
    });

    internal void CheckSnapshotRange(string provider) => workbookView.WithLock(() =>
    {
        if (workbookView.ActiveWorksheet is not IWorksheet sheet || sheet.Visible != SheetVisibility.Visible
            || workbookView.RangeSelection is not IRange range || range.AreaCount != 1 || range.ColumnCount > 32)
            throw new ArgumentException($"Select a single visible rectangle of up to 32 columns to share with {provider}.");
        int last = range.RowCount == sheet.Cells.RowCount
            ? sheet.UsedRange.Row + sheet.UsedRange.RowCount - 1 : range.Row + range.RowCount - 1;
        if ((long)(last - range.Row + 1) * range.ColumnCount > 4000)
            throw new ArgumentException($"Select at most 4,000 cells to share with {provider}.");
        if (!VisibleRows(sheet.Cells, range.Row, last) || !VisibleRows(sheet.Cells, 0, 0)
            || Enumerable.Range(range.Column, range.ColumnCount).Any(col => sheet.Cells[0, col].EntireColumn.Hidden))
            throw new ArgumentException("The selection or its headings include hidden cells. Select visible data before sending.");
    });

    /// <summary>
    /// The selection that bounds a Worksheet AI question's reads (see SelectionBounds): one bounded multi-cell rectangle, or
    /// whole rows. Null for a lone cell, whole columns, several areas or no selection.
    /// </summary>
    internal SelectionBounds LearningSelectionBounds() => workbookView.WithLock(() =>
    {
        if (workbookView.ActiveWorksheet is not IWorksheet sheet || workbookView.RangeSelection is not IRange selected
            || selected.AreaCount != 1 || selected.RowCount == 1 && selected.ColumnCount == 1
            || selected.RowCount == sheet.Cells.RowCount) return null;
        // Headings that are formulas are current, as in the reads (A3)
        if (workbookView.ActiveWorkbookSet.Calculation != SpreadsheetGear.Calculation.Automatic)
            workbookView.ActiveWorkbookSet.Calculate();
        bool wholeRows = selected.ColumnCount == sheet.Cells.ColumnCount;
        var used = sheet.UsedRange;
        int left = wholeRows ? used.Column : selected.Column, right = wholeRows ? used.Column + used.ColumnCount - 1 : selected.Column + selected.ColumnCount - 1;
        bool headed = selected.Row == 0 && Enumerable.Range(left, right - left + 1)
            .All(column => sheet.Cells[0, column].Value is string heading && !string.IsNullOrWhiteSpace(heading));
        return new SelectionBounds(Id(), sheet.Name, selected.Row + 1, selected.Row + selected.RowCount,
            wholeRows ? null : selected.Column, wholeRows ? null : right, selected.RowCount - (headed ? 1 : 0));
    });

    internal bool HasWorkbookData() => workbookView.WithLock(() =>
    {
        foreach (IWorksheet sheet in workbookView.ActiveWorkbook.Worksheets)
        {
            var used = sheet.UsedRange;
            var last = used[used.RowCount - 1, used.ColumnCount - 1];
            if (used.Find("*", last, FindLookIn.Formulas, LookAt.Part, SearchOrder.ByRows, SearchDirection.Next, false) != null)
                return true;
            // Find skips filtered rows. Count cells when the filter may have hidden every match.
            if (sheet.AutoFilterMode && sheet.EvaluateValue("COUNTA(" + used.Address + ")") is double count && count > 0)
                return true;
        }
        return false;
    });
    internal JsonObject LearningInfo() => workbookView.WithLock(() =>
    {
        var book = workbookView.ActiveWorkbook;
        return new JsonObject { ["documentId"] = Id(), ["workbook"] = Text, ["activeSheet"] = workbookView.ActiveWorksheet.Index,
            ["sheets"] = new JsonArray(book.Worksheets.Cast<SpreadsheetGear.IWorksheet>().Select(s => (JsonNode)new JsonObject { ["index"] = s.Index, ["name"] = s.Name }).ToArray()),
            ["selection"] = workbookView.RangeSelection.Address,
            ["usedRange"] = workbookView.ActiveWorksheet.UsedRange.Address,
            ["version"] = LearningVersion };
    });
    internal bool HasVisibleLearningRows(string sheetName, int firstRow, int lastRow) => workbookView.WithLock(() =>
    {
        var sheet = workbookView.ActiveWorkbook.Worksheets.Cast<IWorksheet>().SingleOrDefault(item => item.Name == sheetName);
        return sheet?.Visible == SheetVisibility.Visible && VisibleRows(sheet.Cells, firstRow - 1, lastRow - 1);
    });

    private static bool VisibleRows(IRange cells, int top, int bottom)
    {
        var rows = cells[top, 0, bottom, 0].EntireRow;
        if (top == bottom) return !rows.Hidden;
        // SpreadsheetGear's effective height is zero for both manually hidden and filtered-out rows. A block with
        // equal heights can be checked at once, even for a whole-column selection. Subdivide only mixed-height blocks.
        if (rows.RowHeightDefined) return rows.RowHeight > 0;
        int middle = top + (bottom - top) / 2;
        return VisibleRows(cells, top, middle) && VisibleRows(cells, middle + 1, bottom);
    }

    internal JsonObject LearningRead(JsonObject options, Action<JsonObject> captureEvidence = null) => workbookView.WithLock(() =>
    {
        // Formula cells send their current results: a workbook that calculates manually can hold results older than the cells they
        // come from, or none, so it is calculated first, as F9 does. It keeps calculating manually.
        if (workbookView.ActiveWorkbookSet.Calculation != SpreadsheetGear.Calculation.Automatic)
            workbookView.ActiveWorkbookSet.Calculate();
        var book = workbookView.ActiveWorkbook;
        int sheetIndex = options.I("sheetIndex", workbookView.ActiveWorksheet.Index);
        if (sheetIndex < 0 || sheetIndex >= book.Worksheets.Count) throw new ArgumentException("Choose an available worksheet.");
        var sheet = book.Worksheets[sheetIndex]; var used = sheet.UsedRange;
        var selected = workbookView.ActiveWorksheet == sheet ? workbookView.RangeSelection : used;
        if (selected.Areas.Count != 1 && options["columns"] == null) throw new ArgumentException("Select a rectangular range, or specify the columns explicitly.");
        int left = selected.Column, width = selected.ColumnCount;
        if (width == 16384) { left = used.Column; width = used.ColumnCount; }
        int[] columns = options["columns"] is JsonArray array ? array.Select(v => v.GetValue<int>()).ToArray() : Enumerable.Range(left, Math.Min(width, 33)).ToArray();
        if (columns.Length is < 1 or > 32 || columns.Distinct().Count() != columns.Length || columns.Any(c => c < 0 || c >= 16384)) throw new ArgumentException("Request 1–32 distinct worksheet columns.");
        int first = options.I("firstRow", selected.Row + 1);
        int last = options.I("lastRow", selected.RowCount == 1048576 ? used.Row + used.RowCount : selected.Row + selected.RowCount);
        // Rows at the end of the request that are blank in every requested column are left out and reported. A selection of
        // whole columns otherwise brings every blank row down to the bottom of the sheet's used range, set by its longest
        // column, and each becomes NA in the R code written from the read.
        int requestedLast = last;
        if (first >= 1 && last <= 1048576 && last >= first)
        {
            bool BlankRow(int row) { foreach (int column in columns) if (sheet.Cells[row, column].Value != null) return false; return true; }
            last = Math.Max(first, Math.Min(last, used.Row + used.RowCount));
            while (last > first && BlankRow(last - 1)) last--;
        }
        int count = last - first + 1;
        if (first < 1 || last > 1048576 || count <= 0 || (long)count * columns.Length > 4000) throw new ArgumentException("Choose a smaller range: at most 4,000 cells per read. No cells have been sampled or cropped.");
        bool errors = false; var data = new JsonArray();
        var headingColumns = captureEvidence != null && first > 1 ? new List<int>() : null;
        bool positions = false;
        foreach (int column in columns)
        {
            var values = new JsonArray(); var texts = new JsonArray();
            for (int row = first - 1; row < last; row++)
            {
                var cell = sheet.Cells[row, column];
                if (cell.ValueType == SpreadsheetGear.ValueType.Error) errors = true;
                object value = cell.Value;
                if (value is double number && !double.IsFinite(number)) { value = null; errors = true; }
                values.Add(value == null ? null : JsonSerializer.SerializeToNode(value));
                texts.Add(cell.Text);
            }
            // Titles are descriptive metadata only: row 1 is not silently discarded from the requested range.
            string heading = sheet.Cells[0, column].Value as string;
            if (heading != null) headingColumns?.Add(column);
            // Without a text heading the title is only the column's position, by its worksheet letter as on the Mac.
            positions |= heading == null;
            string title = heading?.Limit(200) ?? "Column " + Formatting.ToExcelColumnName(column);
            data.Add(new JsonObject { ["index"] = column, ["title"] = title, ["values"] = values, ["text"] = texts });
        }
        JsonObject coverage = null;
        if (captureEvidence != null)
        {
            coverage = WorksheetRowCoverage.Bounds(sheet, columns, first, last);
            var ranges = new JsonArray();
            void AddRanges(int top, int bottom, int[] ordered, string suffix)
            {
                int start = 0;
                for (int i = 0; i < ordered.Length; i++)
                {
                    if (i + 1 < ordered.Length && ordered[i + 1] == ordered[i] + 1) continue;
                    string address = sheet.Cells[top, ordered[start], bottom, ordered[i]].Address;
                    ranges.Add(address.Replace("$", "", StringComparison.Ordinal) + suffix);
                    start = i + 1;
                }
            }
            AddRanges(0, 0, headingColumns?.Order().ToArray() ?? [], " (headings)");
            AddRanges(first - 1, last - 1, columns.Order().ToArray(), "");

            int usedRight = used.Column + used.ColumnCount - 1;
            bool InUsedColumns(int column) => column >= used.Column && column <= usedRight;
            bool coversTop = first <= used.Row + 1 || first == 2 && headingColumns?.Count(InUsedColumns) == used.ColumnCount;
            bool coversUsedRange = coversTop && requestedLast >= used.Row + used.RowCount && columns.Count(InUsedColumns) == used.ColumnCount;
            // A single active cell or the fallback UsedRange on a different sheet is not a choice of data rows.
            bool selectedRows = workbookView.ActiveWorksheet == sheet && selected.AreaCount == 1
                && (selected.RowCount > 1 || selected.ColumnCount > 1)
                && selected.RowCount != sheet.Cells.RowCount && selected.ColumnCount != sheet.Cells.ColumnCount
                && selected.ColumnCount == columns.Length && columns.Min() == selected.Column
                && columns.Max() == selected.Column + selected.ColumnCount - 1
                && (WorksheetRowCoverage.MatchesFirstRow(first, selected.Row + 1, data)
                    || selected.Row == 0 && first == 2 && headingColumns.Count == columns.Length)
                && requestedLast == selected.Row + selected.RowCount;
            captureEvidence(new JsonObject { ["workbook"] = Text, ["sheet"] = sheet.Name, ["ranges"] = ranges,
                ["partial"] = !coversUsedRange, ["selectedRows"] = selectedRows });
        }
        var result = new JsonObject { ["documentId"] = Id(), ["columns"] = data, ["rowCount"] = count, ["firstRow"] = first, ["lastRow"] = last, ["sheetIndex"] = sheetIndex, ["sheet"] = sheet.Name, ["workbook"] = Text, ["range"] = sheet.Cells[first - 1, columns.Min(), last - 1, columns.Max()].Address,
            ["complete"] = true, ["hasErrors"] = errors, ["hasStaleFormulas"] = false /* calculated above */,
            ["headerRow"] = false, ["note"] = "Rows are literal worksheet rows; select firstRow 2 to exclude row-1 headings where appropriate." };
        // A real Copilot guessed which of two such columns was "After" (seen on the Mac).
        if (positions) result["columnTitles"] = PositionTitles;
        if (coverage != null) result["rowCoverage"] = coverage;
        if (requestedLast > last)
            result["blankRowsOmitted"] = $"Rows {last + 1} to {requestedLast} are blank in every requested column and were left out.";
        return result;
    });
    internal void LoadLearningExample(JsonArray columns) => workbookView.WithLock(() =>
    {
        var sheet = workbookView.ActiveWorksheet; sheet.Name = "Fictional data"; int rows = 0;
        for (int c = 0; c < columns.Count; c++)
        {
            sheet.Cells[0, c].Value = columns[c].S("title", "Variable"); var values = columns[c].A("values"); rows = Math.Max(rows, values.Count);
            for (int r = 0; r < values.Count; r++) sheet.Cells[r + 1, c].Value = JsonSerializer.Deserialize<double>(values[r].ToJsonString());
        }
        if (columns.Count > 0) workbookView.RangeSelection = sheet.Cells[0, 0, rows, columns.Count - 1];
        Dirty = false; LearningVersion++;
        WorkbookContentsChanged?.Invoke(this, EventArgs.Empty);
    });
}

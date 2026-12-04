using StatsDirect.R;
using StatsDirect.Utilities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StatsDirect.UI.Learning;

/// <summary>A single rectangular row interval, for the recorded columns of one saved worksheet.</summary>
internal sealed record ReportSourceRange(string WorkbookPath, string Sheet, int[] Columns, int FirstRow, int LastRow)
{
    internal static ReportSourceRange FromRecord(JsonNode record)
    {
        string path = SavedPath((record as JsonObject)?["source"].S("path"));
        if (path == null) return null;

        string sheet = null;
        int first = 0, last = 0;
        var columns = new List<int>();
        foreach (var input in record.A("inputs"))
        {
            string kind = input.S("kind");
            if (kind is "entered" or "frame2d" or "table" or "tables" or "grid") return null;
            if (kind != "frame") continue;
            var recordedColumns = input.A("columns");
            if (recordedColumns.Count == 0 || recordedColumns.Any(column => !column.B("contiguousSource") || column is not JsonObject obj
                || obj["hasTitle"] is not JsonValue title || !title.TryGetValue<bool>(out _))) return null;
            FramePointer frame;
            try { frame = FramePointer.From(JsonSerializer.SerializeToElement(input)); }
            catch (Exception error) when (error is FormatException or InvalidOperationException) { return null; }
            if (frame.Columns.Count == 0 || !string.Equals(path, SavedPath(frame.Path), StringComparison.OrdinalIgnoreCase)) return null;
            foreach (var column in frame.Columns)
            {
                if (column.Column is < 1 or > 16384 || column.FirstRow is < 1 or > 1048576 || column.LastRow > 1048576
                    || string.IsNullOrWhiteSpace(column.Sheet) || column.Sheet.IndexOfAny(['\r', '\n', '\u0085', '\u2028', '\u2029', '“', '”']) >= 0)
                    return null;
                int start = column.FirstRow + (column.HasTitle ? 1 : 0);
                if (start > column.LastRow) return null;
                if (sheet == null) (sheet, first, last) = (column.Sheet, start, column.LastRow);
                else if (sheet != column.Sheet || first != start || last != column.LastRow) return null;
                if (!columns.Contains(column.Column)) columns.Add(column.Column);
                if (columns.Count > 32) return null;
            }
        }
        return sheet == null ? null : new(path, sheet, columns.ToArray(), first, last);
    }

    /// <summary>Path comparison selects an already approved live worksheet. It never opens the recorded file.</summary>
    internal string Note(IEnumerable<frmSpreadsheetGear> approved)
    {
        var matches = approved.Where(grid => !grid.IsDisposed && !grid.Disposing && grid.MdiParent != null
            && string.Equals(WorkbookPath, SavedPath(grid.Path), StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (matches.Length != 1 || !matches[0].HasVisibleLearningRows(Sheet, FirstRow, LastRow)) return null;
        var letters = Columns.Select(column => Formatting.ToExcelColumnName(column - 1)).ToArray();
        string columnText = letters.Length == 1 ? "column " + letters[0]
            : "columns " + string.Join(", ", letters[..^1]) + " and " + letters[^1];
        string first = FirstRow.ToString(CultureInfo.InvariantCulture), last = LastRow.ToString(CultureInfo.InvariantCulture);
        string rowText = FirstRow == LastRow ? "row " + first : $"rows {first} to {last}";
        return $"For this question: the analysis in the report read its data from the worksheet “{Sheet}” of the shared workbook: "
            + $"{columnText}, {rowText}. If the question needs those data, read them from there with statsdirect_read_data, whatever is selected now.";
    }

    private static string SavedPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return null;
        try { return Path.GetFullPath(path); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or IOException) { return null; }
    }
}

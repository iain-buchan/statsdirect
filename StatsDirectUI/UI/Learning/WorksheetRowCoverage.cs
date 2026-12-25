using SpreadsheetGear;
using StatsDirect.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace StatsDirect.UI.Learning;

/// <summary>The rows present in the requested columns, independent of the sheet-wide Data used receipt.</summary>
internal static class WorksheetRowCoverage
{
    // Only for matching a selection or report. The receipt and R snapshot keep the literal first row.
    internal static bool MatchesFirstRow(int first, int intendedFirst, JsonArray columns) =>
        first == intendedFirst || first == 1 && intendedFirst == 2 && columns.All(column =>
            column.A("values")[0] is JsonValue value && value.TryGetValue<string>(out var heading)
            && !string.IsNullOrWhiteSpace(heading));

    internal static JsonObject Bounds(IWorksheet sheet, int[] columns, int first, int last)
    {
        int top = int.MaxValue, bottom = -1;
        var used = sheet.UsedRange;
        int end = used.Row + used.RowCount - 1;
        // Hidden rows are not read (LearningRead), so they are not data that is still to be read.
        var hidden = HiddenCells.Rows(sheet, used.Row, end);
        foreach (int column in columns)
        {
            // LearningRead already supplies row-one text as the title. A numeric first observation still counts.
            int start = Math.Max(used.Row, sheet.Cells[0, column].Value is string ? 1 : 0);
            if (start > end || column < used.Column || column >= used.Column + used.ColumnCount) continue;
            int a, b;
            if (sheet.AutoFilterMode || hidden.Count > 0)
            {
                // Find passes over hidden rows only while a filter is on. Inspect presence only, not the cell contents.
                var cells = (SpreadsheetGear.Advanced.Cells.IValues)sheet;
                a = start;
                for (int run = 0; a <= end;)
                {
                    while (run < hidden.Count && hidden[run].Last < a) run++;
                    if (run < hidden.Count && hidden[run].First <= a) a = hidden[run].Last + 1;
                    else if (cells[a, column] == null) a++;
                    else break;
                }
                if (a > end) continue;
                b = end;
                for (int run = hidden.Count - 1; b > a;)
                {
                    while (run >= 0 && hidden[run].First > b) run--;
                    if (run >= 0 && hidden[run].Last >= b) b = hidden[run].First - 1;
                    else if (cells[b, column] == null) b--;
                    else break;
                }
            }
            else
            {
                var range = sheet.Cells[start, column, end, column];
                IRange Find(int after, SearchDirection direction) => range.Find("*", range[after, 0],
                    FindLookIn.Formulas, LookAt.Part, SearchOrder.ByRows, direction, false);
                var firstCell = Find(range.RowCount - 1, SearchDirection.Next);
                if (firstCell == null) continue;
                a = firstCell.Row;
                b = Find(0, SearchDirection.Previous).Row;
            }
            top = Math.Min(top, a);
            bottom = Math.Max(bottom, b);
        }
        return new JsonObject
        {
            ["firstDataRow"] = bottom < 0 ? null : top + 1, ["lastDataRow"] = bottom < 0 ? null : bottom + 1,
            ["hasEarlierRows"] = bottom >= 0 && top + 1 < first, ["hasLaterRows"] = bottom + 1 > last
        };
    }

    // Numeric row indices and generated column letters only. This text is also written to an R comment.
    internal static string Notice(JsonObject data)
    {
        var rows = data["rowCoverage"];
        if (!rows.B("hasEarlierRows") && !rows.B("hasLaterRows")) return null;
        var columns = data.A("columns").Select(c => c.I("index")).Order().ToArray();
        var addresses = new List<string>();
        for (int i = 0; i < columns.Length; i++)
        {
            string start = Formatting.ToExcelColumnName(columns[i]) + data.I("firstRow");
            while (i + 1 < columns.Length && columns[i + 1] == columns[i] + 1) i++;
            string end = Formatting.ToExcelColumnName(columns[i]) + data.I("lastRow");
            addresses.Add(start == end ? start : start + ":" + end);
        }
        int first = rows.I("firstDataRow"), last = rows.I("lastDataRow");
        string span = first == last ? $"Data in these columns are in row {first}." : $"Data in these columns span rows {first} to {last}.";
        return $"This snapshot covers only {string.Join(", ", addresses)}. {span}";
    }
}

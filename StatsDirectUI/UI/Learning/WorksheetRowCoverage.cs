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
        foreach (int column in columns)
        {
            // LearningRead already supplies row-one text as the title. A numeric first observation still counts.
            int start = Math.Max(used.Row, sheet.Cells[0, column].Value is string ? 1 : 0);
            if (start > end || column < used.Column || column >= used.Column + used.ColumnCount) continue;
            int a, b;
            if (sheet.AutoFilterMode)
            {
                // Find skips filtered rows. Literal reads include them. Inspect presence only, not the cell contents.
                var cells = (SpreadsheetGear.Advanced.Cells.IValues)sheet;
                a = start;
                while (a <= end && cells[a, column] == null) a++;
                if (a > end) continue;
                b = end;
                while (b > a && cells[b, column] == null) b--;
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

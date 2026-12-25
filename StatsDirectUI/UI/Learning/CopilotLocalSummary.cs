using StatsDirect.Numerics;
using StatsDirect.Numerics.SpecialFunctions;
using StatsDirect.Utilities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace StatsDirect.UI.Learning;

internal static class CopilotLocalSummary
{
    // A request must name the selection. Do not take over general questions about
    // statistics, requests for code or questions about a particular named variable.
    private static readonly Regex Request = new(
        @"\A(?:please )?(?:(?:what is|what's|calculate|compute|find|give me|show me|tell me) )?(?:the )?" +
        @"(?<stat>summary|summarise|summarize|mean|average|median|count|sum|minimum|maximum|smallest|largest)" +
        @"(?: value)? (?:(?:of|for|in) )?(?:(?:the|my|this|these) )?" +
        @"(?:(?:current )?selection|selected (?:numeric )?(?:values|cells|numbers|data|range|columns?))" +
        @"(?: please)?[.?!]?\z", RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static string Statistic(string question) => question is { Length: > 0 and <= 256 }
        ? Request.Match(Regex.Replace(question.Trim(), @"\s+", " ")).Groups["stat"].Value.ToLowerInvariant() : "";

    internal static bool Matches(string question) => Statistic(question).Length != 0;

    // SnapshotSelectionAsync has already enforced approval, visibility, workbook revision
    // and the selection bounds. Never look up another cell or use the cached display text.
    internal static string Explain(string question, JsonNode selection)
    {
        const string unavailable = "I need one available selection of numeric cells. You can also use the worksheet’s summary statistics directly.";
        const string invalid = "I could not summarise this selection. Check for text, errors or stale formulas and select only numeric data.";
        string statistic = Statistic(question);
        if (statistic.Length == 0 || selection == null) return unavailable;
        int first = selection.I("firstRow"), rows = selection.I("rowCount");
        var columns = selection.A("columns");
        if (!selection.B("complete") || selection.B("hasErrors") || selection.B("hasStaleFormulas")
            || first < 1 || rows is < 1 or > 4000 || first > 1048577 - rows || selection.I("lastRow") != first + rows - 1
            || columns.Count is < 1 or > 32 || rows * columns.Count > 4000) return invalid;

        bool headings = false, blanks = selection.S("blankRowsOmitted").Length > 0;
        var lines = new List<string>();
        int start = columns[0].I("index", -1);
        if (start < 0 || start + (long)columns.Count > 16384) return invalid;
        foreach (var column in columns)
        {
            int index = column.I("index", -1);
            var cells = column.A("values");
            if (index != start + lines.Count || cells.Count != rows) return invalid;
            var numbers = new List<double>(rows);
            var sum = new AccurateSum();
            for (int i = 0; i < rows; i++)
            {
                if (cells[i] == null) { blanks = true; continue; }
                if (cells[i] is not JsonValue value) return invalid;
                if (value.TryGetValue<string>(out string text))
                {
                    if (string.IsNullOrWhiteSpace(text)) { blanks = true; continue; }
                    // LearningRead limits the title to 200 characters but preserves the original cell.
                    if (i == 0 && first == 1 && text.Limit(200) == column.S("title")) { headings = true; continue; }
                    return invalid;
                }
                if (!value.TryGetValue<double>(out double x))
                {
                    if (!value.TryGetValue<int>(out int integer)) return invalid;
                    x = integer;
                }
                if (!double.IsFinite(x) || x == Constant.MISSING) return invalid;
                sum.Add(x);
                numbers.Add(x);
            }
            if (numbers.Count == 0) return "At least one selected column has no numeric values. Select columns with numeric data.";
            string unit = column.S("unit");
            if (unit is "date1900" or "date1904" && numbers.Exists(v => WorksheetValueFormat.DateText(v, unit == "date1904") == null))
                return $"Column {Formatting.ToExcelColumnName(index)} contains an invalid date for the workbook’s {(unit == "date1904" ? "1904" : "1900")} date system. Check the selected dates and try again.";
            string result = Describe(statistic, numbers, sum.Value, unit);
            if (result == null) return "These numbers exceed the range of this calculation. Check their scale before trying again.";
            lines.Add($"Column {Formatting.ToExcelColumnName(index)} — {result}.");
        }
        if (headings) lines.Add("Text headings in row 1 were excluded.");
        if (blanks) lines.Add("Blank cells were excluded from each column separately.");
        return string.Join("\n\n", lines);
    }

    private static string Describe(string statistic, List<double> values, double sum, string unit)
    {
        static string Numeric(double v) => v.ToString("G15", CultureInfo.CurrentCulture);
        int n = values.Count;
        if (statistic == "count") return $"count = {n}";
        bool date1904 = unit == "date1904";
        bool dates = date1904 || unit == "date1900";
        if (dates && statistic == "sum") return "a sum of calendar dates is not meaningful. Ask for a mean or median instead";
        if (dates && !date1904)
        {
            // Remove the fictitious leap day for arithmetic, then restore the serial
            // numbering only when projecting the result back onto the calendar.
            for (int i = 0; i < n; i++)
                if (values[i] >= 61) { values[i]--; sum--; }
        }
        string Show(double v)
        {
            if (dates) return WorksheetValueFormat.DateText(!date1904 && v >= 60 ? v + 1 : v, date1904);
            if (unit == "percent") return double.IsFinite(v * 100) ? Numeric(v * 100) + "%" : Numeric(v) + " (fraction)";
            return Numeric(v);
        }
        values.Sort();
        if (statistic is "largest" or "maximum") return $"maximum = {Show(values[^1])}";
        if (statistic is "smallest" or "minimum") return $"minimum = {Show(values[0])}";
        double median = values[n / 2];
        if (n % 2 == 0)
        {
            double lower = values[n / 2 - 1], middleSum = lower + median;
            median = double.IsFinite(middleSum) ? middleSum / 2 : lower / 2 + median / 2;
        }
        if (statistic == "median") return $"median = {Show(median)}";
        if (!double.IsFinite(sum)) return null;
        if (statistic == "sum") return $"sum = {Show(sum)}";
        if (statistic is "mean" or "average") return $"mean = {Show(sum / n)}";
        return $"count = {n}, mean = {Show(sum / n)}, median = {Show(median)}, " +
            $"minimum = {Show(values[0])}, maximum = {Show(values[^1])}" + (dates ? "" : $", sum = {Show(sum)}");
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace StatsDirect.UI.Learning;

/// <summary>
/// The worksheet selection at Send that bounds a Worksheet AI question: one bounded multi-cell rectangle, or whole rows.
/// Every read of that workbook in the question, from the first, stays inside it; a read outside it is refused with no
/// values, receipt or R binding. A lone cell, whole columns, several areas or no selection leave reads unrestricted. A
/// row-1 text heading directly above the selection is not counted as a row outside it. The user's own express request
/// for all the rows, or for more pairs than are selected, lifts the bound; so does an exact reproduction of the approved
/// report's recorded range, unless the question asks for the selection itself. StatsDirect for Mac does the same
/// (Codex's rule of 9 December 2026).
/// </summary>
internal sealed record SelectionBounds(string DocumentId, string Sheet, int FirstRow, int LastRow, int? FirstColumn, int? LastColumn, int DataRows)
{
    /// <summary>What the assistant is told, as the tool's failure, when a read goes outside the selection.</summary>
    internal string Refusal => "The selection covers " + (FirstRow == LastRow ? "row " + Number(FirstRow) : $"rows {Number(FirstRow)} to {Number(LastRow)}")
        + ". Use only the selected cells. Pass just documentId to read the selection, or request a smaller range inside it. Do not include other rows from rowCoverage.";

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Whether a statsdirect_read_data result lies inside the selection.</summary>
    internal bool Contains(JsonObject read)
    {
        var columns = read.A("columns");
        int first = read.I("firstRow");
        return read.S("sheet") == Sheet && read.I("lastRow") <= LastRow
            && (first >= FirstRow || WorksheetRowCoverage.MatchesFirstRow(first, FirstRow, columns))
            && (FirstColumn is not int left || columns.All(column => column.I("index") >= left && column.I("index") <= LastColumn));
    }

    private static readonly Regex ExpressAll = new(
        @"\b(?:all|every)\s+(?:of\s+)?(?:the\s+|my\s+|these\s+|those\s+)?(?:(?<count>\d+|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty)\s+)?(?:rows?|data|observations?|values?|cases?|records?|pairs?|subjects?|patients?|participants?)\b"
        + @"|\b(?:whole|entire|full)\s+(?:columns?|data\s*set|dataset|worksheet|sheet)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SelectedQualifier = new(
        @"^\s*(?:(?:that|which)\s+)?(?:(?:i|you)\s+(?:have\s+|had\s+|'ve\s+|’ve\s+)?|i've\s+|i’ve\s+)?(?:selected|highlighted)\b"
        + @"|^\s*(?:in|of|from|within)\s+(?:my|the|this|current)\s+(?:selection|selected|highlighted)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Negation = new(@"\b(?:not|never|without|except)\b|n't\b|n’t\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SelectionWords = new(@"\b(?:selected|selection|highlighted)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Dictionary<string, int> Counts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8, ["nine"] = 9, ["ten"] = 10,
        ["eleven"] = 11, ["twelve"] = 12, ["thirteen"] = 13, ["fourteen"] = 14, ["fifteen"] = 15, ["sixteen"] = 16, ["seventeen"] = 17,
        ["eighteen"] = 18, ["nineteen"] = 19, ["twenty"] = 20,
    };

    /// <summary>
    /// Whether the user's own words expressly ask for more rows than are selected: all the rows or data, or a number of
    /// pairs or rows above the selection's. "All five pairs" of five, "all selected rows" and "not all nine pairs" do not.
    /// </summary>
    internal static bool AsksBeyond(string question, int selectedDataRows)
    {
        foreach (Match match in ExpressAll.Matches(question ?? ""))
        {
            string before = question[..match.Index];
            var words = before.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (Negation.IsMatch(string.Join(' ', words.TakeLast(3)))) continue;
            if (SelectedQualifier.IsMatch(question[(match.Index + match.Length)..])) continue;
            var count = match.Groups["count"];
            if (count.Success && (int.TryParse(count.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : Counts[count.Value]) <= selectedDataRows)
                continue;
            return true;
        }
        return false;
    }

    /// <summary>Whether the question refers to the selection itself, which an approved report's range then does not replace.</summary>
    internal static bool NamesSelection(string question) => SelectionWords.IsMatch(question ?? "");
}

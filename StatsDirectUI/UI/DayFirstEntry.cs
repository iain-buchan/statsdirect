using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using SpreadsheetGear;

namespace StatsDirect.UI;

/// <summary>
/// A day and a month typed, or pasted as text, without a year. SpreadsheetGear reads 5/6 with the month first in every region, although it reads 5/6/2026
/// as the region does. Where the region writes the day first, the entry is given to SpreadsheetGear the other way round, so that it is 5 June, as in Excel.
/// With no such day (5/13) it is a month and a year, May 2013, as in Excel. How SpreadsheetGear reads an entry depends on the format of the cell: in a cell
/// formatted as a number 5/6 is a fraction, and in one formatted as text it is text. So its own reading is looked up, and only a date is turned round.
/// </summary>
internal sealed class DayFirstEntry
{
    private const string Time = @"[0-9]{1,2}:[0-9]{1,2}(?::[0-9]{1,2}(?:[.,][0-9]+)?)?(?:\s*[AaPp][Mm]?)?";
    private static readonly Regex DayAndMonth = new(
        $@"^(?:(?<time>{Time})\s+)?(?<first>[0-9]{{1,2}})\s*(?<mark>[/\-.])\s*(?<second>[0-9]{{1,2}})\k<mark>?(?:\s+(?<time>{Time}))?\s*$", RegexOptions.CultureInvariant);
    private const int Longest = 40;                    // characters: a time, a day, a month and the spaces between them
    private const double Unalike = 1e-6;               // days: a tenth of a second

    private readonly CultureInfo culture;
    private readonly bool dayFirst, points;
    private IRange scratch;                            // a cell of a workbook that is never shown

    internal DayFirstEntry(CultureInfo culture)
    {
        this.culture = culture;
        string order = Regex.Replace(culture.DateTimeFormat.ShortDatePattern, "'[^']*'", "");
        int day = order.IndexOf('d'), month = order.IndexOf('M');
        dayFirst = day >= 0 && day < month;
        points = culture.DateTimeFormat.DateSeparator == ".";
    }

    /// <summary>What SpreadsheetGear has to be given for a cell with this number format, or null where the text can stay as it is.</summary>
    internal string InPlaceOf(string text, string numberFormat) => Turn(text, numberFormat)?.Entry;

    private sealed record Turned(string Entry, bool MonthAndYear, object Now);

    private Turned Turn(string text, string numberFormat)
    {
        if (!dayFirst || text is null || text.Length > Longest || DayAndMonth.Match(text) is not { Success: true } entry) return null;
        if (entry.Groups["mark"].Value == "." && !points || entry.Groups["time"].Captures.Count > 1) return null;
        int first = int.Parse(entry.Groups["first"].Value, CultureInfo.InvariantCulture), second = int.Parse(entry.Groups["second"].Value, CultureInfo.InvariantCulture);
        int year = DateTime.Today.Year; bool noYear = IsDay(year, second, first);
        if (first == second || !(noYear || first is >= 1 and <= 12 && second > 12)) return null;
        DateTime wanted = noYear ? new DateTime(year, second, first) : new DateTime(second + (second < 30 ? 2000 : 1900), first, 1);
        string turned = entry.Groups["time"].Success ? FormattableString.Invariant($"{wanted.Day}/{wanted.Month}/{wanted.Year} {entry.Groups["time"].Value}")
            : FormattableString.Invariant($"{wanted.Month}/{(noYear ? wanted.Day : wanted.Year)}");

        // The time of day of the entry, where SpreadsheetGear finds a date in it: the month first
        double? time = null;
        object now = Reading(text, numberFormat);
        if (now is double number)
        {
            if (!IsDay(year, first, second)) return null;
            time = number - new DateTime(year, first, second).ToOADate();
            if (time is < 0 or >= 2) return null;      // a fraction, or some other number
        }
        else if (now is not string) return null;
        return Reading(turned, numberFormat) is double date && date - wanted.ToOADate() is >= 0 and < 2 and var its && (time is null || Math.Abs(its - time.Value) < Unalike) ? new Turned(turned, !noYear, now) : null;
    }

    /// <summary>After text has been pasted into the cells from the first one of a range on: SpreadsheetGear has read each line and column of it as if it had been typed.</summary>
    internal void Correct(IRange range, string text)
    {
        if (!dayFirst) return;
        IRange cells = range.Worksheet.Cells;
        int from = range.Column, columns = cells.ColumnCount, rows = cells.RowCount;
        double days = range.Worksheet.Workbook.Date1904 ? 1462 : 0;
        var known = new Dictionary<(string, string), Turned>();
        ReadOnlySpan<char> rest = text;
        for (int row = range.Row; row < rows && rest.Length > 0; row++)
        {
            int end = rest.IndexOf('\n');
            ReadOnlySpan<char> line = end < 0 ? rest : rest[..end];
            rest = end < 0 ? default : rest[(end + 1)..];
            if (line.EndsWith("\r")) line = line[..^1];
            for (int column = from; column < columns; column++)
            {
                int tab = line.IndexOf('\t');
                ReadOnlySpan<char> field = tab < 0 ? line : line[..tab];
                if (field.Length is >= 3 and <= Longest && char.IsAsciiDigit(field[0]) && field.IndexOfAny('/', '-', '.') > 0)
                {
                    IRange cell = cells[row, column]; string entry = field.ToString(), format = cell.NumberFormat;
                    if (!known.TryGetValue((entry, format), out Turned one)) known[(entry, format)] = one = Turn(entry, format);
                    // Only where the cell holds what SpreadsheetGear makes of this text
                    if (one is not null && (cell.Value, one.Now) switch { (double there, double read) => Math.Abs(there + days - read) < Unalike, (string there, string read) => there == read, _ => false })
                    {
                        // The format that came with 13 May would hide the year of May 2013
                        if (one.MonthAndYear && format == FormatOf(entry)) cell.NumberFormat = "General";
                        cell.Formula = one.Entry;
                    }
                }
                if (tab < 0) break;
                line = line[(tab + 1)..];
            }
        }
    }

    /// <summary>The text that a paste would read, or null: cells that were copied in a worksheet program come with their dates, and SpreadsheetGear takes those.</summary>
    internal static string TextToPaste()
    {
        IDataObject data = Clipboard.GetDataObject();
        if (data is null || data.GetFormats(false).Any(format => format.StartsWith("Biff", StringComparison.OrdinalIgnoreCase)
            || format.StartsWith("XML Spreadsheet", StringComparison.OrdinalIgnoreCase) || format.StartsWith("SpreadsheetGear", StringComparison.OrdinalIgnoreCase))) return null;
        return data.GetData(DataFormats.UnicodeText) as string;
    }

    private static bool IsDay(int year, int month, int day) => month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month);

    private object Reading(string entry, string numberFormat)
    {
        scratch ??= Factory.GetWorkbook(culture).Worksheets[0].Cells[0, 0];
        scratch.NumberFormat = numberFormat ?? "General";
        scratch.Formula = entry;
        return scratch.Value;
    }

    // The format that SpreadsheetGear gives a cell without one of its own
    private string FormatOf(string entry)
    {
        Reading(entry, "General");
        return scratch.NumberFormat;
    }
}

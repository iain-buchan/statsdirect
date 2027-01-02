using StatsDirect.Numerics;
using StatsDirect.Utilities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace StatsDirect.UI;

internal enum WorksheetNumberIssue
{
    None,
    InvalidGrouping,
    SeparatorText,
    OutOfRange
}

internal static class WorksheetNumber
{
    // Near cancellation a subtraction can leave a few units of the last
    // binary place. Use the same shape as Rounding.Decimal (at most 16
    // times the last set bit) below its clock unit. The shape alone is
    // never a reason to change a value, or to reject a literal reading.
    internal static bool PossibleResidue(double value) =>
        Math.Abs(value) < 1.0 / 65536.0 && double.IsNormal(value)
        && (BitConverter.DoubleToUInt64Bits(value) & ((1UL << 49) - 1)) == 0;

    // A direct power, product or ratio can deliberately have just those
    // bits. Recognise these from numbers or single cells of this sheet.
    // Never evaluate text, follow links to other books or expand a range.
    private const string Factor = @"(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[Ee][+-]?[0-9]+)?|\$?[A-Za-z]{1,3}\$?[1-9][0-9]{0,6}";
    private static readonly Regex Factors = new(
        @"\A=\s*[+-]?\s*(?:\(\s*)*(?:" + Factor + @")(?:\s*[*/^]\s*[+-]?\s*(?:" + Factor + @"))*\s*\)*\s*\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex References = new(
        @"(?<![0-9.])\$?([A-Za-z]{1,3})\$?([1-9][0-9]{0,6})", RegexOptions.CultureInvariant);
    private static readonly Regex Power = new(
        @"\A=\s*[+-]?\s*\(*\s*(?:POWER\(\s*[0-9]+\s*,\s*-\s*[0-9]+\s*\)|[0-9]+(?:\s*\)*\s*[*/^]\s*\(*\s*[+-]?\s*[0-9]+)*)\s*\)*\s*\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    // These wrappers can pass a reading straight through, including an
    // intentionally small one. A single nonzero result cannot be the blank
    // or zero branch. Inspect the expression, never run it here.
    private static readonly Regex Wrapper = new(
        """\A=\s*(?:(?:ABS|SUM|N)\((.+)\)|(?:IFERROR|ROUND)\((.+),\s*\d+\)|IF\((?:TRUE|1=1),(.+),\s*0\)|IF\(\$?[A-Z]{1,3}\$?\d+="","",(.+)\))\s*\z""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex Difference = new(
        @"[0-9)]\s*-\s*[$A-Z0-9.(]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Subtracting two direct measurements cannot produce a non-zero
    // remainder from equal inputs. Subtracting zero also preserves a ratio.
    private static readonly Regex Readings = new(
        @"\A=\s*\(*\s*(?:" + Factor + @")\s*-\s*(?:" + Factor + @")\s*\)*\s*\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex CopyOfReading = new(
        @"\A=\s*[+-]?\s*(?:(?:ABS|N)\(\s*)?\$?([A-Z]{1,3})\$?([1-9][0-9]{0,6})\s*\)?\s*\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static SpreadsheetGear.IRange ReferencedCell(SpreadsheetGear.IRange cells, Match reference, Func<int, int, bool> allowed)
    {
        int column = 0;
        foreach (char c in reference.Groups[1].Value)
            column = column * 26 + char.ToUpperInvariant(c) - 'A' + 1;
        int row = int.Parse(reference.Groups[2].Value, CultureInfo.InvariantCulture);
        return column > cells.ColumnCount || row > cells.RowCount || allowed?.Invoke(row - 1, column - 1) == false
            ? null : cells[row - 1, column - 1];
    }

    private static bool FromReading(SpreadsheetGear.IRange cells, SpreadsheetGear.IRange cell, Func<int, int, bool> allowed)
    {
        for (int depth = 0; depth < 64 && cell != null && !cell.HasArray; depth++)
        {
            if (!cell.HasFormula) return true;
            Match copy = CopyOfReading.Match(cell.Formula);
            if (!copy.Success) return false;
            cell = ReferencedCell(cells, copy, allowed);
        }
        return false;
    }

    internal enum FormulaKind { Reading, Difference, Unknown }

    internal static FormulaKind Classify(SpreadsheetGear.IRange cell, Func<int, int, bool> allowed = null)
    {
        // No recursion, even for long chains of successive halvings.
        var cells = cell.Worksheet.Cells;
        for (int depth = 0; depth < 1024; depth++)
        {
            if (cell.HasArray) return FormulaKind.Unknown;
            if (!cell.HasFormula) return FormulaKind.Reading;
            string formula = cell.Formula;
            // A nested pass-through such as IFERROR(N(C1),99) still
            // depends on C1. Follow it to distinguish a real sign from
            // a subtraction remainder. Each step removes one wrapper.
            for (int layer = 0; layer < 64; layer++)
            {
                Match wrapper = Wrapper.Match(formula);
                if (!wrapper.Success) break;
                for (int i = 1; i < wrapper.Groups.Count; i++)
                    if (wrapper.Groups[i].Success) formula = "=" + wrapper.Groups[i].Value;
            }
            if (Power.IsMatch(formula)) return FormulaKind.Reading;
            if (formula.EndsWith("-0", StringComparison.Ordinal) && Factors.IsMatch(formula[..^2]))
                formula = formula[..^2].TrimEnd();
            bool direct = Readings.IsMatch(formula);
            if (!direct && !Factors.IsMatch(formula))
                return Difference.IsMatch(formula) && formula.IndexOfAny(['"', '!', '[']) < 0 &&
                    !formula.Contains("IF(", StringComparison.OrdinalIgnoreCase) &&
                    new DecimalSource(cells, allowed).ProvesZero(formula) ? FormulaKind.Difference : FormulaKind.Unknown;
            var references = References.Matches(formula);
            SpreadsheetGear.IRange next = null;
            foreach (Match reference in references)
            {
                var source = ReferencedCell(cells, reference, allowed);
                if (source == null) return FormulaKind.Unknown;
                if (!source.HasFormula && !source.HasArray) continue;
                if (direct)
                {
                    if (FromReading(cells, source, allowed)) continue;
                    // A zero in just one operand cannot establish equality.
                    return new DecimalSource(cells, allowed).ProvesZero(formula)
                        ? FormulaKind.Difference : FormulaKind.Unknown;
                }
                // A denominator or an exponent does not transmit a zero
                // from a referenced formula to the result.
                var prefix = formula.AsSpan(0, reference.Index).TrimEnd();
                if (prefix.EndsWith("-") || prefix.EndsWith("+")) prefix = prefix[..^1].TrimEnd();
                if (references.Count != 1 || prefix.EndsWith("/") || prefix.EndsWith("^"))
                    return FormulaKind.Unknown;
                next = source;
            }
            if (next == null) return FormulaKind.Reading;
            cell = next;
        }
        return FormulaKind.Unknown;
    }

    // Evidence for decimal recovery belongs to the individual calculation. A
    // pasted number, a copy of it, or a division by a power of two is not such
    // evidence, even if its last bits look exactly like a subtraction remainder.
    internal static (bool? Cancellation, double? DecimalTarget) Calculation(SpreadsheetGear.IRange cell, double value, Func<int, int, bool> allowed = null)
    {
        if (value == 0 || !double.IsFinite(value)) return default;
        bool? cancellation = null;
        if (PossibleResidue(value))
        {
            var kind = Classify(cell, allowed);
            if (kind != FormulaKind.Reading) cancellation = kind == FormulaKind.Difference;
        }
        double? recovered = null;
        if (cell.HasFormula && new DecimalSource(cell.Worksheet.Cells, allowed).Recognises(cell, out double target) && target != value)
            recovered = target;
        return (cancellation, recovered);
    }

    // Recognise only short decimal readings and the arithmetic used to form
    // differences of readings or means. Never evaluate a formula or follow a
    // name or an external reference. Budgets also bound repeated references.
    private sealed class DecimalSource(SpreadsheetGear.IRange cells, Func<int, int, bool> allowed)
    {
        private int remaining = 1024, characters = 16384;
        private bool calculated;

        // A minus sign alone cannot distinguish a remainder from a
        // deliberate small increment. Multiplication by one keeps a
        // parenthesised difference, including its rounding error.
        internal bool ProvesZero(string formula)
        {
            ReadOnlySpan<char> text = formula.AsSpan();
            if (text.Length > 2048 || !Take(ref text, "=") ||
                !Expression(ref text, 0, out decimal result, out _) || !calculated || result != 0) return false;
            return text.Trim().IsEmpty || Take(ref text, "*") && Take(ref text, "1") && text.Trim().IsEmpty;
        }

        internal bool Recognises(SpreadsheetGear.IRange cell, out double target)
        {
            target = 0;
            if (!Read(cell, 0, out decimal result) || !calculated) return false;
            target = Binary(result);
            return true;
        }

        // A cast from decimal can be a binary step away from the nearest
        // reading. Use the same conversion as the worksheet's decimal text.
        private static double Binary(decimal value) =>
            double.Parse(value.ToString("G29", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

        private static bool Short(double value, out decimal number)
        {
            number = 0;
            return Math.Abs(value) < 1e15 && decimal.TryParse(value.ToString("G15", CultureInfo.InvariantCulture),
                NumberStyles.Float, CultureInfo.InvariantCulture, out number) &&
                decimal.Round(number, 9) == number && Binary(number) == value;
        }

        private bool Read(SpreadsheetGear.IRange cell, int depth, out decimal number)
        {
            number = 0;
            if (depth > 32 || remaining <= 0 || cell.HasArray || cell.Value is not double value) return false;
            if (!cell.HasFormula)
            {
                remaining--;
                return Short(value, out number);
            }
            ReadOnlySpan<char> text = cell.Formula.AsSpan();
            return text.Length <= 2048 && (characters -= text.Length) >= 0 && Take(ref text, "=")
                && Expression(ref text, depth + 1, out number, out _) && text.Trim().IsEmpty;
        }

        private static bool Take(ref ReadOnlySpan<char> text, string token)
        {
            text = text.TrimStart();
            if (!text.StartsWith(token, StringComparison.OrdinalIgnoreCase)) return false;
            text = text[token.Length..];
            return true;
        }

        private static bool Coordinate(ref ReadOnlySpan<char> text, out int row, out int column)
        {
            row = column = 0;
            text = text.TrimStart();
            int i = text.StartsWith("$") ? 1 : 0;
            int start = i;
            while (i < text.Length && char.IsAsciiLetter(text[i]))
            {
                if (i - start >= 3) return false;
                column = column * 26 + char.ToUpperInvariant(text[i++]) - 'A' + 1;
            }
            if (column == 0) return false;
            if (i < text.Length && text[i] == '$') i++;
            start = i;
            while (i < text.Length && char.IsAsciiDigit(text[i]))
            {
                if (i - start >= 7) return false;
                row = row * 10 + text[i++] - '0';
            }
            if (row == 0) return false;
            text = text[i..];
            row--; column--;
            return true;
        }

        private bool Expression(ref ReadOnlySpan<char> text, int depth, out decimal result, out int terms)
        {
            result = 0;
            terms = 0;
            if (depth > 32) return false;
            bool subtract = Take(ref text, "-");
            if (!subtract) Take(ref text, "+");
            do
            {
                if (!Operand(ref text, depth, out decimal value, out int addends)) return false;
                if (Take(ref text, "/"))
                {
                    // Division is supported only for an explicit mean (a+b)/2.
                    if (addends < 2 || !Take(ref text, addends.ToString(CultureInfo.InvariantCulture))) return false;
                    value /= addends;
                    addends = 1;
                }
                result += subtract ? -value : value;
                terms = terms == 0 ? addends : subtract || terms < 0 || addends < 0 ? -1 : terms + addends;
                subtract = Take(ref text, "-");
                if (!subtract && !Take(ref text, "+")) return true;
                calculated = true;
            } while (true);
        }

        private bool Operand(ref ReadOnlySpan<char> text, int depth, out decimal number, out int terms)
        {
            terms = 1;
            number = 0;
            if (Take(ref text, "("))
                return Expression(ref text, depth + 1, out number, out terms) && Take(ref text, ")");
            bool average = Take(ref text, "AVERAGE(");
            if (average || Take(ref text, "SUM("))
            {
                int count = 0;
                do
                {
                    var probe = text;
                    if (Coordinate(ref probe, out int row, out int col) && Take(ref probe, ":"))
                    {
                        if (!Coordinate(ref probe, out int end, out int last) || end < row || last < col ||
                            end >= cells.RowCount || last >= cells.ColumnCount ||
                            (long)(end - row + 1) * (last - col + 1) > remaining) return false;
                        text = probe;
                        for (int r = row; r <= end; r++)
                            for (int c = col; c <= last; c++)
                            {
                                if (allowed?.Invoke(r, c) == false || !Read(cells[r, c], depth + 1, out decimal x)) return false;
                                number += x;
                                count++;
                            }
                    }
                    else
                    {
                        if (!Expression(ref text, depth + 1, out decimal x, out _)) return false;
                        number += x;
                        count++;
                    }
                } while (Take(ref text, ","));
                calculated |= count > 1;
                if (average) number /= count;
                else terms = count;
                return Take(ref text, ")");
            }
            bool absolute = Take(ref text, "ABS(");
            if (absolute || Take(ref text, "N("))
            {
                if (!Expression(ref text, depth + 1, out number, out _) || !Take(ref text, ")")) return false;
                if (absolute) number = Math.Abs(number);
                return true;
            }
            if (Take(ref text, "IFERROR("))
            {
                if (!Expression(ref text, depth + 1, out number, out _) || !Take(ref text, ",")) return false;
                Take(ref text, "-");
                return (Take(ref text, "\"\"") || Literal(ref text, out _)) && Take(ref text, ")");
            }
            if (Take(ref text, "IF("))
            {
                if (Take(ref text, "TRUE") || Take(ref text, "1=1"))
                    return Take(ref text, ",") && Expression(ref text, depth + 1, out number, out _)
                        && Take(ref text, ",") && Take(ref text, "0") && Take(ref text, ")");
                return Coordinate(ref text, out int r, out int c) && r < cells.RowCount && c < cells.ColumnCount
                    && Take(ref text, "=") && Take(ref text, "\"\"") && Take(ref text, ",")
                    && Take(ref text, "\"\"") && Take(ref text, ",")
                    && Expression(ref text, depth + 1, out number, out _) && Take(ref text, ")");
            }
            if (Coordinate(ref text, out int i, out int j))
                return i < cells.RowCount && j < cells.ColumnCount && allowed?.Invoke(i, j) != false
                    && Read(cells[i, j], depth + 1, out number);
            return Literal(ref text, out number);
        }

        private bool Literal(ref ReadOnlySpan<char> text, out decimal number)
        {
            number = 0;
            text = text.TrimStart();
            int n = 0;
            while (n < text.Length && (char.IsAsciiDigit(text[n]) || text[n] == '.')) n++;
            if (n > 0 && n < text.Length && text[n] is 'e' or 'E')
            {
                n++;
                if (n < text.Length && text[n] is '-' or '+') n++;
                while (n < text.Length && char.IsAsciiDigit(text[n])) n++;
            }
            if (n == 0 || n > 24 || --remaining < 0 || !decimal.TryParse(text[..n], NumberStyles.Float,
                CultureInfo.InvariantCulture, out decimal token) || !double.TryParse(text[..n], NumberStyles.Float,
                CultureInfo.InvariantCulture, out double value) || !Short(value, out number) || number != token)
                return false;
            text = text[n..];
            return true;
        }
    }

    private const NumberStyles GroupedNumber = NumberStyles.Float | NumberStyles.AllowThousands;

    internal static double Read(object value, int row, int column, bool validate = true)
    {
        double number = Parse(value, out var issue);
        if (issue != WorksheetNumberIssue.None && validate)
            throw new WorksheetNumberFormatException(row, column, issue);
        return number;
    }

    // The engine reserves double.MinValue and uses negative infinity internally
    // for an explicit missing marker. Never mistake a parsed overflow for one.
    private static double Checked(double value, out WorksheetNumberIssue issue)
    {
        issue = WorksheetNumberIssue.None;
        if (double.IsNaN(value)) return Constant.MISSING * 10D;
        if (double.IsFinite(value) && value != Constant.MISSING) return value;
        issue = WorksheetNumberIssue.OutOfRange;
        return Constant.MISSING;
    }

    internal static double Parse(object value, out WorksheetNumberIssue issue)
    {
        issue = WorksheetNumberIssue.None;
        if (value is double number)
            return Checked(number, out issue);
        if (value is int integer)
            return integer;
        if (value is not string text)
            return Constant.MISSING;

        var format = NumberFormatInfo.CurrentInfo;
        if (double.TryParse(text, NumberStyles.Float, format, out number))
            return Checked(number, out issue);
        if (CellArrayProcessor.IsMissingRowText(text.Trim()))
            return Constant.MISSING * 10D;

        string groupedText = text;
        string separator = format.NumberGroupSeparator;
        if (separator is " " or "\u00a0" or "\u202f")
        {
            // Excel and different versions of Windows use different spaces for the same group separator.
            char space = separator[0];
            groupedText = text.Trim().Replace(' ', space).Replace('\u00a0', space).Replace('\u202f', space);
        }

        // The old reader's permissive parse tells us whether heading and category
        // inference previously saw a number or text here.
        bool wasNumber = double.TryParse(text, GroupedNumber, format, out number);
        if (wasNumber || (groupedText != text && double.TryParse(groupedText, GroupedNumber, format, out number)))
        {
            if (HasValidGrouping(groupedText, format))
                return Checked(number, out issue);
            issue = wasNumber ? WorksheetNumberIssue.InvalidGrouping : WorksheetNumberIssue.SeparatorText;
        }
        else
        {
            // A number with a foreign separator or a separator in its fractional
            // part or exponent can fail even the permissive .NET parse.
            string trimmed = text.Trim();
            string withoutSeparators = trimmed.Replace(".", "").Replace(",", "").Replace(" ", "")
                .Replace("\u00a0", "").Replace("\u202f", "").Replace(format.NumberDecimalSeparator, "");
            if (format.NumberGroupSeparator.Length > 0)
                withoutSeparators = withoutSeparators.Replace(format.NumberGroupSeparator, "");
            if (withoutSeparators.Length < trimmed.Length
                && withoutSeparators.AsSpan().IndexOfAnyInRange('0', '9') >= 0
                && double.TryParse(withoutSeparators, NumberStyles.Float, format, out _))
                issue = WorksheetNumberIssue.SeparatorText;
        }
        return Constant.MISSING;
    }

    private static bool HasValidGrouping(string text, NumberFormatInfo format)
    {
        string separator = format.NumberGroupSeparator;
        if (separator.Length == 0)
            return false;

        ReadOnlySpan<char> integral = text.AsSpan().Trim();
        if (integral.StartsWith(format.NegativeSign, StringComparison.Ordinal))
            integral = integral[format.NegativeSign.Length..];
        else if (integral.StartsWith(format.PositiveSign, StringComparison.Ordinal))
            integral = integral[format.PositiveSign.Length..];
        else if (integral.StartsWith("-", StringComparison.Ordinal))
            integral = integral[1..]; // The successful .NET parse has already accepted the hyphen as a minus.

        int exponent = integral.IndexOfAny('e', 'E');
        if (exponent >= 0)
            integral = integral[..exponent];
        int decimalPoint = integral.IndexOf(format.NumberDecimalSeparator, StringComparison.Ordinal);
        if (decimalPoint >= 0)
            integral = integral[..decimalPoint];

        string[] groups = integral.ToString().Split(separator, StringSplitOptions.None);
        int[] sizes = format.NumberGroupSizes;
        return GroupsMatch(groups, sizes) || sizes is [3, 2] && GroupsMatch(groups, [3]);
    }

    private static bool GroupsMatch(string[] groups, ReadOnlySpan<int> sizes)
    {
        if (groups.Length < 2 || sizes.IsEmpty)
            return false;
        for (int offset = 0; offset < groups.Length; offset++)
        {
            int size = sizes[Math.Min(offset, sizes.Length - 1)];
            int length = groups[^(offset + 1)].Length;
            // The leftmost group can be shorter. A final zero means its length is unrestricted.
            if (offset == groups.Length - 1)
                return length > 0 && (size == 0 || length <= size);
            if (size == 0 || length != size)
                return false;
        }
        return false;
    }
}

// Map each issue from its visible-row index to its physical worksheet row.
internal readonly record struct WorksheetNumericValues(double[] Values, int VisibleRows,
    Dictionary<int, (int PhysicalRow, WorksheetNumberIssue Issue)> Misplaced = null,
    Dictionary<int, bool> PossibleCancellations = null, Dictionary<int, double> DecimalCalculations = null)
{
    internal WorksheetNumberIssue IssueAt(int index) =>
        Misplaced != null && Misplaced.TryGetValue(index, out var cell) ? cell.Issue : WorksheetNumberIssue.None;

    internal void RequireValidNumbers(int column, int titleRows = 0, IReadOnlyList<bool> includedRows = null)
    {
        if (Misplaced == null)
            return;
        foreach (var (index, cell) in Misplaced)
        {
            int row = index - titleRows;
            if (row >= 0 && (includedRows == null || row < includedRows.Count && includedRows[row]))
                throw new WorksheetNumberFormatException(cell.PhysicalRow, column, cell.Issue);
        }
    }
}

internal sealed class WorksheetNumberFormatException(int row, int column, WorksheetNumberIssue issue) : InvalidOperationException(
    $"Cell {Formatting.ToExcelColumnName(column)}{(row + 1).ToString(CultureInfo.InvariantCulture)} " +
    (issue switch
    {
        WorksheetNumberIssue.OutOfRange => "contains a number outside the supported range. Check the value and its exponent.",
        _ => "has a misplaced number separator. Check the decimal and thousands separators for your regional settings, or enter the value as a number."
    }))
{
}

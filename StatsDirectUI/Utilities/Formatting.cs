using System;
using System.Globalization;
using System.Text;
using StatsDirect.Numerics;
using System.Text.RegularExpressions;

namespace StatsDirect.Utilities
{
    public static class Formatting
    {
        public const string ERRR = "error";
        private const string INFRES = "infinity";
        private const string INFRESNEG = "-infinity";
        public const string MISSINGLABEL = "* (missing)";
        public const string ASTERISK = "*";
        public const string WRNCOLON = "Warning: ";
        public const string ERRCOLON = "Error: ";

        private static string DecimalSeparator => CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;

        /// <summary>
        /// The order of two labels of categories.
        /// </summary>
        /// <remarks>
        /// A label that is a number is before one that is not.  Numbers are in order of size, and labels that are not numbers in
        /// the order of their characters (capital letters before small ones).  Labels that are the same number written in two ways
        /// are in the order of their characters.  A label that is empty is before every other: a list of categories from which
        /// some have been struck out, by making their labels empty, has those at its start when it is sorted.
        /// This is an order of all labels, which a sort needs: if one label is before a second, and that before a third, the first
        /// is before the third.
        /// </remarks>
        /// <returns>Below 0 if x is before y, 0 if they are the same label, above 0 if x is after y.</returns>
        public static int CompareLabels(string x, string y)
        {
            bool xIsEmpty = string.IsNullOrEmpty(x);
            bool yIsEmpty = string.IsNullOrEmpty(y);
            if (xIsEmpty || yIsEmpty)
                return xIsEmpty == yIsEmpty ? 0 : xIsEmpty ? -1 : 1;
            bool xIsNumber = double.TryParse(x, out double xNumber) && !double.IsNaN(xNumber) && !double.IsInfinity(xNumber);
            bool yIsNumber = double.TryParse(y, out double yNumber) && !double.IsNaN(yNumber) && !double.IsInfinity(yNumber);
            if (xIsNumber != yIsNumber)
                return xIsNumber ? -1 : 1;
            if (xIsNumber && xNumber != yNumber)
                return xNumber < yNumber ? -1 : 1;
            return string.CompareOrdinal(x, y);
        }

        public static string XRound(double amount, int places)
        {
            try
            {
                if (Constant.MISSING == amount || -Constant.MISSING == amount)
                    return ASTERISK;
                if (double.IsPositiveInfinity(amount))
                    return INFRES;
                if (double.IsNegativeInfinity(amount))
                    return INFRESNEG;
                if (double.IsNaN(amount))
                    return ASTERISK;
            }
            catch
            {
                return ERRR;
            }
            // a zero, including a negative zero, is 0; a value too small for the places, or beyond the 15 figures a double holds exactly
            // as a whole number, is shown in exponent form
            if (0.0 == amount)
                return "0";
            if (Math.Abs(amount) < Math.Pow(10, -places) || Math.Abs(amount) > 1e15)
                return amount.ToString("E");
            if (places >= 15)
            {
                // A custom format string rounds to 15 significant digits before it applies the places, so a value shown to 15 places
                // was rounded twice and its last figure could be off by one (0.024997895148220484 printed as 0.024997895148221). The
                // fixed-point format rounds the value itself, once; the places are held to 15 significant figures, all a double carries.
                int decimals = Math.Max(0, Math.Min(places, 15 - (Math.Abs(amount) < 1.0 ? 0 : (int)Math.Floor(Math.Log10(Math.Abs(amount))) + 1)));
                string fixedPoint = amount.ToString("F" + decimals);
                // trailing zeros are trimmed only after a decimal point: a whole number of 14 or more digits keeps its zeros
                return fixedPoint.Contains(DecimalSeparator) ? fixedPoint.TrimEnd('0').TrimEnd(DecimalSeparator.ToCharArray()) : fixedPoint;
            }
            // no thousands separators: the raw values printed beside rounded ones have none, and neither do the worksheet and the calculator
            return amount.ToString("0." + new string('#', places));
        }

        public static string XUnrounded(double amount)
        {
            try
            {
                if (Constant.MISSING == amount || -Constant.MISSING == amount)
                    return ASTERISK;
                if (double.IsPositiveInfinity(amount))
                    return INFRES;
                if (double.IsNegativeInfinity(amount))
                    return INFRESNEG;
                if (double.IsNaN(amount))
                    return ASTERISK;
            }
            catch
            {
                return ERRR;
            }
            return amount.ToString(CultureInfo.CurrentCulture);
        }

        public static string RoundMeta(double x, double min)
        {
            int decpm = 2;
            try
            {
                if (Math.Abs(min) < Math.Pow(10, -decpm) && min != 0)
                {
                    decpm = 3;
                    if (Math.Abs(min) < Math.Pow(10, -decpm) && min != 0)
                        decpm = 4;
                }
                if (Constant.MISSING == x || -Constant.MISSING == x)
                    return ASTERISK;
                if (double.IsPositiveInfinity(x))
                    return INFRES;
                if (double.IsNegativeInfinity(x))
                    return INFRESNEG;
                if (double.IsNaN(x))
                    return ASTERISK;
            }
            catch
            {
                return ERRR;
            }
            if (Math.Abs(x) < Math.Pow(10D, -decpm) && 0 != x)
                return x.ToString(PreferredScientificMask(decpm));
            return x.ToString("F" + decpm.ToString());
        }

        private static string PreferredScientificMask(int decpm)
        {
            int extraSigDigits = Math.Max(0, decpm - 2);
            return "0.0" + new string('#', extraSigDigits) + "E0";
        }

        public static string RoundMeta(double x, double min, int decpm)
        {
            if (Constant.MISSING == x || -Constant.MISSING == x)
                return ASTERISK;
            if (double.IsPositiveInfinity(x))
                return INFRES;
            if (double.IsNegativeInfinity(x))
                return INFRESNEG;
            if (double.IsNaN(x))
                return ASTERISK;
            try
            {
                if (Math.Abs(x) < Math.Pow(10, -decpm) && 0 != x)
                    return x.ToString(PreferredScientificMask(decpm));
            }
            catch (Exception)
            {
                return ERRR;
            }
            return x.ToString("F" + decpm.ToString(CultureInfo.CurrentCulture));
        }

        public static string pval(double p, int decimalPlaces, bool useScientificNotationForSmallPValues)
        {
            if (double.IsNaN(p) || double.IsInfinity(p) || Math.Abs(p) > 10)
                return "P = *";
            if (p < Math.Pow(10, -decimalPlaces))
            {
                if (useScientificNotationForSmallPValues && p != 0.0)
                    return "P = " + p.ToString("E");
                return "P < 0" + DecimalSeparator + new string('0', decimalPlaces - 1) + "1";
            }
            if (p > 1.0 - Math.Pow(10.0, -decimalPlaces))
                return "P > 0" + DecimalSeparator + new string('9', decimalPlaces);
            return p.ToString("P = 0." + new string('#', decimalPlaces));
        }

        public static string pval_half(double p, int decimalPlaces, bool useScientificNotationForSmallPValues)
        {
            if (Math.Abs(p) > 10)
                return "P = err";
            if (p < Math.Pow(10, -decimalPlaces))
            {
                if (useScientificNotationForSmallPValues && p != 0.0)
                    return "P = " + p.ToString("E");
                return "P < 0" + DecimalSeparator + new string('0', decimalPlaces - 1) + "1";
            }
            if (p > 0.5D - Math.Pow(10D, -decimalPlaces))
                return "P > 0" + DecimalSeparator + "4" + new string('9', decimalPlaces - 1);
            return p.ToString("P = 0." + new string('#', decimalPlaces));
        }

        public static string pwr(double pwr, double p0)
        {
            string pwr_o;
            if (Constant.MISSING == pwr)
                pwr_o = ASTERISK;
            else if (pwr > 0.9999)
                pwr_o = "> 99.99%";
            else if (pwr < 0.0001)
                pwr_o = "< 0.01%";
            else
                pwr_o = "= " + XRound(pwr * 100.0, 2) + "%";
            return "(for " + XRound(100 * p0, 1) + "% significance) " + pwr_o;
        }

        /// <summary>
        /// Returns Math.Exp(x) if safe to do so, otherwise MISSING.
        /// </summary>
        /// <param name="x"></param>
        /// <returns></returns>
        /// <remarks>Converted from Safe_Exp</remarks>
        public static double SafeExp(double x)
        {
            if (Math.Abs(x) > Math.Log(double.MaxValue))
                return Constant.MISSING;
            double z = Math.Exp(x);
            if (/* z > double.MaxValue - always true - || */ z < Constant.SPREAL)
                return Constant.MISSING;
            return z;
        }

        /// <summary>
        /// Returns the sum of the non-MISSING elements in array x, starting from lowerBound
        /// </summary>
        /// <param name="x"></param>
        /// <param name="lowerBound"></param>
        /// <returns></returns>
        public static double dsum(double[] x, int lowerBound)
        {
            double sum = 0;
            for (int i = lowerBound; i <= x.GetUpperBound(0); i++)
            {
                double v = x[i];
                if (v != Constant.MISSING)
                    sum += v;
            }
            return sum;
        }

        public static string SFormat(double x)
        {
            return Constant.MISSING == x ? ASTERISK : x.ToString(CultureInfo.CurrentCulture);
        }

        public static string RoundOut(double q, int flt)
        {
            if (Constant.MISSING == q)
                return ASTERISK;
            if (flt > 6)
                return q.ToString(CultureInfo.CurrentCulture);
            return XRound(q, flt);
        }

        public static string PadTo(string txt, int spaces)
        {
            int l = txt.Length;
            if (l < spaces)
                return txt.PadRight(spaces);
            if (l == spaces)
                return txt;
            return txt.Substring(0, spaces);
        }

        /// <summary>
        /// x rounded up to a whole number; a value that is whole to within floating-point noise (to nine places) is its own rounding.
        /// </summary>
        public static string RoundUp(double x)
        {
            return Math.Ceiling(Math.Round(x, 9)).ToString(CultureInfo.CurrentCulture);
        }

        /// <summary>A probability to 14 decimal places, the last place of 15 not being reliable in a running sum of hypergeometric terms (tiny values in exponent form)</summary>
        /// <summary>
        /// A probability as it is printed in a table of probabilities: with 14 decimal places, or, if it is below 0.0000001 and
        /// would have fewer than 8 figures so, as a power of ten with 11 figures.
        /// </summary>
        public static string pr14(double q) => q == 0.0 ? "0" : q.ToString(q < 0.0000001 ? "#.##########E+000" : "0.00000000000000");

        /// <summary>
        /// Try to return a relatively short path.
        /// If less than 40 characters, return the input path.
        /// Otherwise, return the first two components of the path, an ellipsis, and the last two components.
        /// </summary>
        /// <param name="path"></param>
        /// <returns></returns>
        public static string ShortPath(string path)
        {
            if (path.Length < 40)
                return path;

            const string pattern = @"^(\w+:|\\)(\\[^\\]+\\[^\\]+\\).*(\\[^\\]+\\[^\\]+)$";
            const string replacement = "$1$2...$3";
            return Regex.IsMatch(path, pattern) ? Regex.Replace(path, pattern, replacement) : path;
        }

        public static string ToExcelColumnName(int zeroBasedColumnNumber)
        {
            int pos2 = zeroBasedColumnNumber < 26 + 26 * 26 ? -1 : (zeroBasedColumnNumber - (26 + 26 * 26)) / (26 * 26) % 26;
            int pos1 = zeroBasedColumnNumber < 26 ? -1 : (zeroBasedColumnNumber - 26) / 26 % 26;
            int pos0 = zeroBasedColumnNumber % 26;

            StringBuilder sb = new();
            if (pos2 >= 0)
                sb.Append((char)('A' + pos2));
            if (pos1 >= 0)
                sb.Append((char)('A' + pos1));
            sb.Append((char)('A' + pos0));
            return sb.ToString();
        }

        /// <summary>
        /// The message when a selected predictor column provides a different number of data rows from the outcome, for a
        /// zero-based worksheet column. Shared with StatsDirect for Mac, so that both say the same.
        /// </summary>
        public static string PredictorRowCountMessage(int zeroBasedColumnNumber, int actual, int required) =>
            $"{ERRCOLON}column {ToExcelColumnName(zeroBasedColumnNumber)} provides {actual} data {(actual == 1 ? "row" : "rows")}. "
            + $"Each predictor column must provide {required} data {(required == 1 ? "row" : "rows")}.\r\n\r\n"
            + "Select matching row ranges, checking their first and last rows and any blank or hidden rows.";

        /// <summary>
        /// The message when a selected predictor column provides the right number of data rows, but not from the worksheet rows
        /// of the selection it is matched to, such as a range one row out. Rows are zero-based and shown as worksheet row
        /// numbers; a heading row of -1 means that no row was read as the column's heading. Shared with StatsDirect for Mac.
        /// </summary>
        public static string PredictorRowsMessage(int zeroBasedColumnNumber, int headingRow, int firstRow, int lastRow, int requiredFirstRow, int requiredLastRow) =>
            MatchedRowsMessage("predictor column", zeroBasedColumnNumber, headingRow, firstRow, lastRow, requiredFirstRow, requiredLastRow);

        /// <summary>
        /// As <see cref="PredictorRowsMessage"/>, for another selected column that is matched row by row, such as weights,
        /// exposure, events, totals, strata or a case-control indicator. Shared with StatsDirect for Mac.
        /// </summary>
        public static string SelectedRowsMessage(int zeroBasedColumnNumber, int headingRow, int firstRow, int lastRow, int requiredFirstRow, int requiredLastRow) =>
            MatchedRowsMessage("selected column", zeroBasedColumnNumber, headingRow, firstRow, lastRow, requiredFirstRow, requiredLastRow);

        /// <summary>
        /// What is added to the message about the number of data rows when the column that a selection is matched to was selected without
        /// its heading, so that its first cell of data was read as one: a column of names, for example. The row is zero-based and shown as
        /// a worksheet row number. Shared with StatsDirect for Mac.
        /// </summary>
        public static string HeadingRowHint(int headingRow) =>
            $"\r\n\r\nRow {headingRow + 1} was read as the heading of the column that this selection is matched to. If that row holds data, cancel, and select each column together with its heading.";

        private static string MatchedRowsMessage(string kind, int zeroBasedColumnNumber, int headingRow, int firstRow, int lastRow, int requiredFirstRow, int requiredLastRow)
        {
            static string Rows(int first, int last) => first == last ? $"row {first + 1}" : $"rows {first + 1} to {last + 1}";
            string heading = headingRow < 0 ? string.Empty : $" (row {headingRow + 1} was read as its heading)";
            string hidden = firstRow == requiredFirstRow && lastRow == requiredLastRow ? ", with the same rows hidden" : string.Empty;
            return $"{ERRCOLON}column {ToExcelColumnName(zeroBasedColumnNumber)} provides data from {Rows(firstRow, lastRow)}{heading}. "
                + $"Each {kind} must provide data from {Rows(requiredFirstRow, requiredLastRow)}{hidden}.\r\n\r\n"
                + "Select matching row ranges, checking their first and last rows and any blank or hidden rows.";
        }
    }
}

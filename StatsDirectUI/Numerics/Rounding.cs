using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace StatsDirect.Numerics
{
    /// <summary>
    /// What the rounding of arithmetic leaves of a number that should be 0, and between two numbers that should be the same.
    /// </summary>
    /// <remarks>
    /// Most decimals have no exact value in binary: the mean of 0.1, 0.1 and 0.1 can come out as 0.10000000000000002, and the sum of the
    /// squares of the differences from it as 1E-34 or so, not as 0. As the divisor of an F or a t such a remainder gives a result that looks
    /// significant where there is none to give. The same readings as whole numbers leave no remainder, and what a report says must not
    /// depend on where the decimal point is.
    /// </remarks>
    public static class Rounding
    {
        /// <summary>
        /// How far rounding can have moved a mean, or a difference between means, of numbers of this size: four units in the last place of
        /// the largest. A reading is held to within half a unit, and each step from there adds as much again. In 22 million made up sets
        /// of readings with nothing between their means, the root mean square of what rounding left never passed 1.3 units.
        /// </summary>
        public static double Reach(double largest) => 4.0 * (Math.BitIncrement(Math.Abs(largest)) - Math.Abs(largest));

        /// <summary>The size of the largest of n numbers, whatever their sign.</summary>
        public static double Largest(IReadOnlyList<double> values, int first, int n)
        {
            double largest = 0.0;
            for (int i = first; i < first + n; i++)
                largest = Math.Max(largest, Math.Abs(values[i]));
            return largest;
        }

        /// <summary>
        /// The mean of n numbers: their sum over n, corrected by the mean of the differences from it, which is the rounding of the sum.
        /// </summary>
        /// <param name="number">Gives the number of each place, from 1 to n.</param>
        public static double Mean(int n, Func<int, double> number)
        {
            double sum = 0.0;
            for (int i = 1; i <= n; i++)
                sum += number(i);
            double mean = sum / n, rest = 0.0;
            for (int i = 1; i <= n; i++)
                rest += number(i) - mean;
            return double.IsFinite(rest) ? mean + rest / n : mean;
        }

        /// <summary>
        /// The mean of n numbers and the sum of the squares of their differences from it, which is 0 if they are all the same but for rounding.
        /// </summary>
        public static void Spread(IReadOnlyList<double> values, int first, int n, out double mean, out double sumOfSquares)
        {
            sumOfSquares = 0.0;
            if (n < 1)
            {
                mean = double.NaN;
                return;
            }
            double least = values[first], greatest = values[first];
            for (int i = first; i < first + n; i++)
            {
                least = Math.Min(least, values[i]);
                greatest = Math.Max(greatest, values[i]);
            }
            mean = least;
            if (least == greatest)
                return;
            mean = Mean(n, i => values[first + i - 1]);
            for (int i = first; i < first + n; i++)
                sumOfSquares += (values[i] - mean) * (values[i] - mean);
            sumOfSquares = SumOfSquares(sumOfSquares, n, Reach(Math.Max(Math.Abs(least), Math.Abs(greatest))));
        }

        /// <summary>A sum of squares, or 0 if it is no more than rounding can have made of 0.</summary>
        /// <param name="sum">The sum of the squares of differences that were calculated.</param>
        /// <param name="terms">The number of squares in the sum.</param>
        /// <param name="reach">How far rounding can have moved a difference: <see cref="Reach"/> of the largest number behind them.</param>
        public static double SumOfSquares(double sum, double terms, double reach) =>
            Math.Sqrt(Math.Abs(sum) / terms) <= reach ? 0.0 : sum;   // by the root: the square of a large number can pass the greatest there is

        /// <summary>A calculated number, or 0 if it is within the reach of rounding from 0.</summary>
        public static double OrZero(double value, double reach) => Math.Abs(value) <= reach ? 0.0 : value;

        // a reading with more decimal places than this is not looked upon as a decimal that arithmetic has moved
        private const int MostPlaces = 9;
        private static readonly double[] PowerOf10 = { 1.0, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9 };

        /// <summary>
        /// Takes out of columns of readings what the computer's arithmetic put into those that were worked out in a worksheet. There 5.3 - 4.1 is
        /// 1.2000000000000002 and 0.3 - 0.2 is 0.09999999999999998, which are not the 1.2 and the 0.1 of a reading that was typed or that came
        /// from other numbers. A method that depends on which readings are the same, by their ranks or as times of events, would break the
        /// ties between them.
        /// </summary>
        /// <remarks>
        /// A decimal of up to nine places stays as it is, whatever it stands beside. If all the other readings of a column are such decimals
        /// but for rounding (1 part in 10^9 of the last place that the column has), they become those decimals. Otherwise, as with a
        /// difference of logarithms or of means of three, a reading that is within 1 part in 10^12 of another becomes the same number. A
        /// column most of whose readings have more than nine places and can all be written with 15 figures was typed so, and is left alone.
        /// </remarks>
        /// <param name="columns">The columns, which are changed.</param>
        /// <param name="earlier">Columns that were settled before, which are not changed, and which the readings may be the same as.</param>
        public static void SettleReadings(IReadOnlyList<double[]> columns, IEnumerable<double[]> earlier)
        {
            Dictionary<double[], List<int>> left = new();
            foreach (double[] column in columns.Distinct())
            {
                List<int> others = OtherThanDecimals(column, out int places, out int readings);
                if (others.Count > 0 && !(2 * others.Count > readings && others.All(i => CanBeTyped(column[i]))) && !TakeDecimals(column, others, places))
                    left.Add(column, others);
            }
            if (left.Count == 0)
                return;

            // the readings that are left take their places among those that stay as they are
            List<double> value = new();
            List<(double[] column, int place)> origin = new();    // without a column for one that stays
            foreach (double[] column in columns.Concat(earlier).Distinct())
            {
                List<int> others = left.GetValueOrDefault(column);
                for (int i = 0, k = 0; i < column.Length; i++)
                {
                    bool moves = others != null && k < others.Count && others[k] == i;
                    if (moves)
                        k++;
                    if (!IsReading(column[i]))
                        continue;
                    value.Add(column[i]);
                    origin.Add((moves ? column : null, i));
                }
            }
            double[] sorted = value.ToArray();
            (double[] column, int place)[] from = origin.ToArray();
            Array.Sort(sorted, from);
            for (int first = 0, next; first < sorted.Length; first = next)
            {
                for (next = first + 1; next < sorted.Length && sorted[next] - sorted[first] <= 1e-12 * Math.Abs(sorted[next]); next++) { }
                if (sorted[next - 1] == sorted[first])
                    continue;
                // each takes the nearest of those that stay, or all of them the first if there is none
                double[] nearest = new double[next - first];
                double stays = double.NaN;
                for (int i = first; i < next; i++)
                {
                    if (from[i].column == null)
                        stays = sorted[i];
                    nearest[i - first] = stays;
                }
                stays = double.NaN;
                for (int i = next - 1; i >= first; i--)
                {
                    if (from[i].column == null)
                    {
                        stays = sorted[i];
                        continue;
                    }
                    double below = nearest[i - first];
                    double taken = double.IsNaN(below) || stays - sorted[i] < sorted[i] - below ? stays : below;
                    from[i].column[from[i].place] = double.IsNaN(taken) ? sorted[first] : taken;
                }
            }
        }

        private static bool IsReading(double value) => double.IsFinite(value) && value != Constant.MISSING;

        /// <summary>Whether 15 figures, the most that a worksheet takes from the keyboard, can write the number.</summary>
        private static bool CanBeTyped(double value) =>
            double.Parse(value.ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) == value;

        /// <summary>The places in the column of the readings that are not decimals of up to nine places and 15 figures.</summary>
        /// <param name="places">On return, the most decimal places that the others have.</param>
        /// <param name="readings">On return, the number of readings that are not missing.</param>
        private static List<int> OtherThanDecimals(double[] column, out int places, out int readings)
        {
            List<int> others = new();
            places = readings = 0;
            for (int i = 0; i < column.Length; i++)
            {
                double value = column[i];
                if (!IsReading(value))
                    continue;
                readings++;
                int d = 0;
                while (d <= MostPlaces && !(Math.Round(value * PowerOf10[d]) / PowerOf10[d] == value && (d == 0 || Math.Abs(value) * PowerOf10[d] < 1e15)))
                    d++;
                if (d > MostPlaces)
                    others.Add(i);
                else
                    places = Math.Max(places, d);
            }
            return others;
        }

        /// <summary>Gives the readings at these places as the decimals that they are but for rounding, if that is what they all are.</summary>
        /// <param name="places">The decimal places of the other readings of the column.</param>
        private static bool TakeDecimals(double[] column, List<int> others, int places)
        {
            for (int d = places; d <= MostPlaces; d++)
            {
                bool all = true;
                foreach (int i in others)
                {
                    double units = column[i] * PowerOf10[d], whole = Math.Round(units);
                    // with more than nine or ten figures the double itself is too coarse to tell
                    if (Math.Abs(units) > 4294967296.0)
                        return false;
                    double reach = 1e-9 + 2.0 * (Math.BitIncrement(Math.Abs(units)) - Math.Abs(units));
                    if (Math.Abs(units - whole) <= reach && (whole != 0.0 || IsLeftOfZero(column[i])))
                        continue;
                    all = false;
                    break;
                }
                if (!all)
                    continue;
                foreach (int i in others)
                    column[i] = Math.Round(column[i] * PowerOf10[d]) / PowerOf10[d];
                return true;
            }
            return false;
        }

        /// <summary>
        /// Whether a very small number can be what a subtraction leaves of 0, such as 0.1 + 0.2 - 0.3. That is a small multiple of the last place
        /// of the numbers behind it, so that the last binary figures of it are all 0; a small reading, such as a P of 1.2E-12, has others.
        /// </summary>
        private static bool IsLeftOfZero(double value) => (BitConverter.DoubleToInt64Bits(value) & 0x1FFFFFF) == 0;
    }
}

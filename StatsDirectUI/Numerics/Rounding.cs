using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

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

        // The number of readings in a mean, up to 99, times the units of their last decimal place, up to the fourth
        private static readonly double[] Divisors = (from n in Enumerable.Range(3, 97) from d in Enumerable.Range(0, 5) select n * PowerOf10[d]).Distinct().OrderBy(divisor => divisor).ToArray();

        // Recover calculated decimal readings as elsewhere, unless that would
        // remove a nonzero observation or merge a reading with a measured level.
        // Decide for the whole column so the result is independent of row order.
        internal static double[] SummaryReadings(double[] readings)
        {
            double[] candidate = (double[])readings.Clone();
            SettleReadings(new[] { candidate }, Array.Empty<double[]>());
            if (readings.AsSpan().SequenceEqual(candidate)) return readings;
            var observed = new HashSet<double>(readings);
            // Check distinct neighbours at their supplied precision, independent
            // of row order. More distant subtractions elsewhere in the column
            // must not mask a close pair or change its measured separation.
            var typed = new Dictionary<double, double>();
            int previous = -1;
            foreach (int i in Enumerable.Range(0, readings.Length).Where(i => IsReading(readings[i])).OrderBy(i => readings[i]))
            {
                double x = readings[i], target = candidate[i];
                if (x != target)
                {
                    if (target == 0 || observed.Contains(target)) return readings;
                    if (CanBeTyped(x) && !typed.TryAdd(target, x) && typed[target] != x) return readings;
                }
                if (previous >= 0 && readings[previous] != x)
                {
                    double y = readings[previous], other = candidate[previous];
                    double reach = Reach(Math.Max(Math.Abs(x), Math.Abs(y)));
                    if (x - y <= 8 * reach && (x != target || y != other))
                    {
                        // One end can move on its own, or to a different level.
                        if (target != other) return readings;
                        // Differences of larger decimal readings can lie on a
                        // coarser binary grid. Keep the closest levels, exact
                        // midpoints and readings that still use their low bits.
                        double move = Math.Max(x - target, target - y);
                        if (move <= reach || move <= 4 * reach &&
                            (LastFigure(x) < 8 * LastPlace(x) || LastFigure(y) < 8 * LastPlace(y) ||
                             x - target == target - y))
                            return readings;
                    }
                }
                previous = i;
            }
            return candidate;
        }

        // What a subtraction leaves of zero settles to zero in the signed ranks as
        // in every other analysis, from a formula, a pasted value or a file alike.
        // Two typed readings can be too close for the test to tell them apart.
        // Return the first such pair, or zero if there is none.
        internal static int SettleForAnalysis(IReadOnlyList<double[]> columns, IEnumerable<double[]> earlier, bool signedRanks, bool checkPairs = true)
        {
            bool paired = columns.Count == 2 && columns[0].Length == columns[1].Length;
            double[][] before = signedRanks && paired && checkPairs
                ? columns.Select(c => c.ToArray()).ToArray() : null;
            SettleReadings(columns, earlier);
            if (before == null) return 0;
            int Review(int i)
            {
                before[0].CopyTo(columns[0], 0);
                before[1].CopyTo(columns[1], 0);
                return i + 1;
            }
            for (int i = 0; i < before[0].Length; i++)
            {
                double a = before[0][i], b = before[1][i];
                if (!IsReading(a) || !IsReading(b)) continue;
                // The mean of 6.6 and 6.8 misses 6.7 by a step. A pair with a
                // calculated reading is equal there, as in every other analysis.
                // Only two readings that can be typed have a difference to lose.
                if (!CanBeTyped(a) || !CanBeTyped(b)) continue;
                double x = columns[0][i], y = columns[1][i];
                if (a.CompareTo(b) != x.CompareTo(y)) return Review(i);
                // A non-zero difference of the recorded pair can also
                // fall inside the signed-rank test's cancellation allowance.
                if (x == y || x == 0 || y == 0 || (x == Math.Truncate(x) && y == Math.Truncate(y))) continue;
                double scale = Math.Max(Math.Abs(x), Math.Abs(y));
                if (Math.Abs(x - y) <= Math.Min(2.5e-15 * scale, 2 * Reach(scale))) return Review(i);
            }
            return 0;
        }

        /// <summary>
        /// Takes out of columns of readings what the computer's arithmetic put into those that were worked out in a worksheet. There 5.3 - 4.1 is
        /// 1.2000000000000002 and 0.3 - 0.2 is 0.09999999999999998, which are not the 1.2 and the 0.1 of a reading that was typed or that came
        /// from other numbers. A method that depends on which readings are the same, by their ranks or as times of events, would break the
        /// ties between them.
        /// </summary>
        /// <remarks>
        /// A reading that can be typed, with up to 15 figures, stays as it is, unless its binary figures show that it is what a subtraction left
        /// (<see cref="Decimal"/>). Each other reading becomes the decimal that it is but for rounding, or the mean of decimals
        /// (<see cref="MeanOfDecimals"/>). If all that are left of a column are decimals but for 1 part in 10^9 of the last place, as after a
        /// difference that was multiplied, they become those too. Otherwise, as with differences of logarithms, readings that are the same size
        /// but for rounding (<see cref="Off(double, bool, double, double)"/>) become the same number, with the sign that each has.
        /// </remarks>
        /// <param name="columns">The columns, which are changed.</param>
        /// <param name="earlier">Columns that were settled before, which are not changed, and which the readings may be the same as.</param>
        public static void SettleReadings(IReadOnlyList<double[]> columns, IEnumerable<double[]> earlier)
        {
            // for each column the places of the readings that are left, with how far rounding can have moved each
            Dictionary<double[], List<(int place, double off)>> left = new();
            foreach (double[] column in columns.Distinct())
            {
                double largest = 0.0;
                List<(int place, bool typed)> longer = new();    // the readings with more than nine decimal places
                for (int i = 0; i < column.Length; i++)
                    if (IsReading(column[i]))
                    {
                        largest = Math.Max(largest, Math.Abs(column[i]));
                        if (!IsShort(column[i]))
                            longer.Add((i, CanBeTyped(column[i])));
                    }
                if (longer.Count == 0)
                    continue;
                // what the last binary figure of a result is worth in this column: the median, as single results have zeros at their ends by chance
                bool allTyped = longer.All(reading => reading.typed);
                double[] figures = longer.Where(reading => allTyped || !reading.typed || IsLeftOver(column[reading.place])).Select(reading => LastFigure(column[reading.place])).OrderBy(figure => figure).ToArray();
                double grain = figures[(figures.Length - 1) / 2], zero = Zero(column, largest, grain);
                // A P value of 1 in 2^31 has no more figures than what a subtraction left of 0. In a column of numbers from 0 to 1 a small number is
                // taken for that only if it is no coarser than the others, or than the largest of them where they are of very different sizes.
                double[] finer = longer.Select(reading => (size: Math.Abs(column[reading.place]), figure: LastFigure(column[reading.place])))
                    .Where(reading => reading.size > 16.0 * reading.figure).Select(reading => reading.figure).OrderBy(figure => figure).ToArray();
                double coarsest = finer.Length == 0 || largest > 1.0 || column.Any(value => IsReading(value) && value < -zero)
                    ? double.PositiveInfinity : 1024.0 * Math.Max(finer[finer.Length / 2], LastPlace(largest));
                List<(int place, double off)> results = new();
                List<(int place, double settled)> typedResults = new();
                int typedOnes = 0;
                bool decimals = true;
                foreach ((int i, bool typed) in longer)
                {
                    double value = column[i], settled = Decimal(value, LastFigure(value) > coarsest ? 0.0 : zero, typed);
                    if (typed)
                    {
                        // 15 figures can write some results by chance
                        typedOnes++;
                        if (settled == value && LastFigure(value) >= 8.0 * LastPlace(value))
                        {
                            settled = MeanOfDecimals(value, Moved(value, largest, grain));
                            if (settled != value || IsLeftOver(value))
                                results.Add((i, Off(value, false, largest, grain)));
                        }
                        if (settled != value)
                            typedResults.Add((i, settled));
                        continue;
                    }
                    if (settled == value)
                    {
                        settled = MeanOfDecimals(value, Moved(value, largest, grain));
                        decimals = decimals && settled == value && !double.IsNaN(NearDecimal(value));
                        results.Add((i, Off(value, false, largest, grain)));
                    }
                    column[i] = settled;
                }
                // Where every reading can be typed and most of the long ones show no sign of a subtraction, the few that do have it by chance.
                // So have those that would pass another reading.
                if (typedResults.Count > 0 && (!allTyped || 2 * typedResults.Count > typedOnes))
                {
                    double[] settledColumn = (double[])column.Clone();
                    foreach ((int i, double settled) in typedResults)
                        settledColumn[i] = settled;
                    if (InOrder(column, settledColumn))
                        foreach ((int i, double settled) in typedResults)
                            column[i] = settled;
                }
                if (allTyped || results.Count == 0)
                    continue;
                if (!decimals)
                    left.Add(column, results);
                else
                    foreach ((int i, _) in results)
                        if (NearDecimal(column[i]) is double near && !double.IsNaN(near))
                            column[i] = near;
            }
            if (left.Count == 0)
                return;

            // the readings that are left take their places, by size, among those that stay as they are
            List<double> size = new();
            List<(double[] column, int place, double off)> origin = new();    // without a column for one that stays
            foreach (double[] column in columns.Concat(earlier).Distinct())
            {
                List<(int place, double off)> others = left.GetValueOrDefault(column);
                for (int i = 0, k = 0; i < column.Length; i++)
                {
                    bool moves = others != null && k < others.Count && others[k].place == i;
                    if (IsReading(column[i]) && column[i] != 0.0)
                    {
                        size.Add(Math.Abs(column[i]));
                        origin.Add(moves ? (column, i, others[k].off) : (null, i, 0.0));
                    }
                    if (moves)
                        k++;
                }
            }
            double[] sorted = size.ToArray();
            (double[] column, int place, double off)[] from = origin.ToArray();
            Array.Sort(sorted, from);
            for (int first = 0, next; first < sorted.Length; first = next)
            {
                for (next = first + 1; next < sorted.Length && sorted[next] - sorted[first] <= Math.Max(from[first].off, from[next].off); next++) { }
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
                    (double[] column, int place, _) = from[i];
                    if (column == null)
                    {
                        stays = sorted[i];
                        continue;
                    }
                    double below = nearest[i - first];
                    double taken = double.IsNaN(below) || stays - sorted[i] < sorted[i] - below ? stays : below;
                    column[place] = Math.CopySign(double.IsNaN(taken) ? sorted[first] : taken, column[place]);
                }
            }
        }

        /// <summary>
        /// Whether two numbers are the same but for the rounding of arithmetic: 1.4 - 1.1, which is 0.2999999999999998, and 0.3 are, and so are a third
        /// and 0.1 / 0.3. Two numbers that can both be typed are the same only if they are equal.
        /// </summary>
        public static bool AreSame(double a, double b)
        {
            if (a == b)
                return true;
            if (!IsReading(a) || !IsReading(b))
                return false;
            double largest = Math.Max(Math.Abs(a), Math.Abs(b)), zero = largest <= 1e-13 ? 1e-13 : 1e-11 * largest;
            bool typedA = CanBeTyped(a), typedB = CanBeTyped(b);
            double settledA = IsShort(a) ? a : Decimal(a, zero, typedA), settledB = IsShort(b) ? b : Decimal(b, zero, typedB);
            return settledA == settledB || !(typedA && typedB) && Math.Abs(a - b) <= Math.Max(Off(a, largest), Off(b, largest));
        }

        /// <summary>
        /// How far rounding can have moved a reading from what it stands for: 0 if it was typed.
        /// </summary>
        /// <param name="largest">The largest of the readings that it stands with, without a sign.</param>
        public static double Off(double value, double largest) =>
            IsReading(value) && !IsShort(value) ? Off(value, CanBeTyped(value) && !IsLeftOver(value), largest, LastFigure(value)) : 0.0;

        /// <remarks>Allow a relative difference of one part in a trillion, subject to the same bound as decimal reconstruction.</remarks>
        private static double Off(double value, bool typed, double largest, double grain) =>
            typed ? 0.0 : Math.Max(Moved(value, largest, grain), Math.Min(1e-12 * Math.Abs(value), MovementLimit(LastPlace(value))));

        // A calculated reading can have many trailing binary zeroes by chance.
        // Limit both matching and reconstruction to one part in ten billion of the unit
        // (8.64 microseconds for a serial day), or eight binary steps if larger.
        private static double MovementLimit(double place) => Math.Max(8.0 * place, 1e-10);

        /// <summary>How far rounding can have moved a result, by its binary figures.</summary>
        /// <remarks>
        /// The difference of two means of about 140 is a whole multiple of the last place of 140, 2.8E-14, and that is what its error is counted in,
        /// however small the difference is: 122.7 - 122.66666666666667 is 0.03333333333333 and four figures more that have nothing to do with a
        /// thirtieth. Its last binary figure shows how much that is.
        /// </remarks>
        /// <param name="grain">What the last binary figure of a result in the column is worth. One that is worth much more than that is so by
        /// chance, unless many figures before the end are 0 (<see cref="IsLeftOver"/>).</param>
        private static double Moved(double value, double largest, double grain)
        {
            double figure = LastFigure(value), place = LastPlace(value), moved = 8.0 * place;
            // A reading with 24 binary figures or fewer may come from a single-precision instrument.
            if (Math.Abs(value) < 67108864.0 * figure) return moved;
            double evidence = 16.0 * (IsLeftOver(value) ? figure : Math.Min(figure, 16.0 * grain));
            return Math.Min(MovementLimit(place), Math.Max(moved, Math.Min(evidence, 1e-9 * largest)));
        }

        /// <summary>
        /// The mean of up to 99 decimals that a result is but for rounding, or the result itself: 0.03333333333330302, the difference of two means of three
        /// readings, is a thirtieth. The simplest is taken, and only if hardly any number is so near to one of them by chance.
        /// </summary>
        /// <param name="moved">How far rounding can have moved the result.</param>
        private static double MeanOfDecimals(double value, double moved)
        {
            foreach (double divisor in Divisors)
            {
                double units = value * divisor, whole = Math.Round(units);
                if (moved * divisor > 1e-6 || Math.Abs(units) > 268435456.0)
                    break;
                if (Math.Abs(units - whole) <= moved * divisor && whole != 0.0)
                    return whole / divisor;
            }
            return value;
        }

        /// <summary>Whether the readings are still in the order that they had.</summary>
        private static bool InOrder(double[] before, double[] after)
        {
            double[] sorted = (double[])before.Clone(), follows = (double[])after.Clone();
            Array.Sort(sorted, follows);
            for (int i = 1; i < follows.Length; i++)
                if (follows[i] < follows[i - 1])
                    return false;
            return true;
        }

        /// <summary>Whether the reading has so few binary figures at its end, and so many before, that it must be what a subtraction left.</summary>
        private static bool IsLeftOver(double value)
        {
            double figure = LastFigure(value);
            return figure >= 1024.0 * LastPlace(value) && Math.Abs(value) >= 67108864.0 * figure;
        }

        /// <summary>
        /// The size below which a reading that is a few units of its last binary figure is what a subtraction left of 0: 1 part in 10^11 of the largest
        /// reading, or more if the results of the column are coarser. If there are others not much above that, as in a series of dilutions, the
        /// small ones belong to them, and it is 0.
        /// </summary>
        /// <param name="grain">What the last binary figure of a result in the column is worth.</param>
        private static double Zero(double[] column, double largest, double grain)
        {
            // nothing but 0 and what is left of it
            if (largest <= 1e-13)
                return 1e-13;
            double zero = Math.Max(1e-11 * largest, Math.Min(64.0 * grain, 1e-9 * largest));
            foreach (double value in column)
                if (Math.Abs(value) > zero && Math.Abs(value) <= 1000.0 * zero)
                    return 0.0;
            return zero;
        }

        private static bool IsReading(double value) => double.IsFinite(value) && value != Constant.MISSING;

        /// <summary>Whether the number is a decimal of up to nine places and 15 figures, a whole number, or a whole number of 65536ths, as a clock
        /// gives that counts 64 or 1024 times a second. A subtraction leaves so much only of numbers above 60 thousand million.</summary>
        private static bool IsShort(double value)
        {
            if (LastFigure(value) >= 1.0 / 65536.0)
                return true;
            for (int d = 0; d <= MostPlaces; d++)
                if (Math.Round(value * PowerOf10[d]) / PowerOf10[d] == value && (d == 0 || Math.Abs(value) * PowerOf10[d] < 1e15))
                    return true;
            return false;
        }

        /// <summary>Whether 15 figures, the most that a worksheet takes from the keyboard, can write the number.</summary>
        private static bool CanBeTyped(double value) =>
            double.Parse(value.ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) == value;

        /// <summary>What the last binary place of the number is worth.</summary>
        private static double LastPlace(double value) => Math.BitIncrement(Math.Abs(value)) - Math.Abs(value);

        /// <summary>
        /// The decimal of up to nine places that a reading is but for rounding, or the reading itself if there is no proof of one. The proof is in the
        /// number alone, so that it is settled in the same way whatever it stands beside.
        /// </summary>
        /// <remarks>
        /// A subtraction leaves a whole multiple of the last place of the numbers behind it. So all binary figures below that place are 0, and the
        /// distance from the decimal is a few times what the last figure that is not 0 is worth: 100.3 - 100.1 is 0.2 + 0.2 of that. Minutes
        /// or seconds that were worked out from days have up to 675 times as much, from the odd part of 86400. A reading that was typed has other
        /// figures there.
        /// </remarks>
        /// <param name="zero">The size below which a few units of its last binary figure are what a subtraction left of 0.</param>
        /// <param name="typed">Whether 15 figures can write it. If not, a few units of its own last place are proof enough.</param>
        private static double Decimal(double value, double zero, bool typed)
        {
            double size = Math.Abs(value), place = LastPlace(value), figure = LastFigure(value);
            if (size <= zero && size <= 16.0 * figure && size <= MovementLimit(place))
                return 0.0;
            for (int d = 0; d <= MostPlaces; d++)
            {
                double units = value * PowerOf10[d], whole = Math.Round(units);
                // with more than nine or ten figures the double itself is too coarse to tell
                if (Math.Abs(units) > 4294967296.0)
                    break;
                if (whole == 0.0)
                    continue;
                double nearest = whole / PowerOf10[d], off = Math.Abs(value - nearest);
                if (off > MovementLimit(place) || off * PowerOf10[d] > 1e-6)
                    continue;
                if (off <= 4.0 * figure && figure <= 3.7252902984619140625e-9    // 2^-28: the numbers behind it were below 33 million
                    || off <= 700.0 * figure && off > 4.0 * figure && figure >= 1024.0 * place && figure <= 1e-6
                    || !typed && off <= 8.0 * place)
                    return nearest;
            }
            return value;
        }

        /// <summary>The decimal of up to nine places that is within 1 part in 10^9 of its last place from the number, or NaN.</summary>
        private static double NearDecimal(double value)
        {
            for (int d = 0; d <= MostPlaces; d++)
            {
                double units = value * PowerOf10[d], whole = Math.Round(units);
                if (Math.Abs(units) > 4294967296.0)
                    break;
                if (whole != 0.0 && Math.Abs(units - whole) <= 1e-9 &&
                    Math.Abs(value - whole / PowerOf10[d]) <= MovementLimit(LastPlace(value)))
                    return whole / PowerOf10[d];
            }
            return double.NaN;
        }

        /// <summary>What the last binary figure of the number that is not 0 is worth.</summary>
        private static double LastFigure(double value)
        {
            long bits = BitConverter.DoubleToInt64Bits(value), figures = bits & 0xFFFFFFFFFFFFF;
            int exponent = (int)((bits >> 52) & 0x7FF);
            if (exponent == 0)
                exponent = 1;
            else
                figures |= 1L << 52;
            return Math.ScaleB(1.0, exponent - 1075 + BitOperations.TrailingZeroCount(figures));
        }
    }
}

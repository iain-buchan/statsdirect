using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Windows.Forms;
using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Expressions;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.Utilities;
using StatsDirect.UI;

/// <summary>
/// What the operations of this test do not reach: the step that takes the rounding of the worksheet's arithmetic out of the readings, with the
/// readings that it must leave as they are, and the two windows for extracting and grouping data.
/// </summary>
internal static class Direct
{
    private static int checks, failures;
    private static readonly CultureInfo inv = CultureInfo.InvariantCulture;

    public static int Run()
    {
        TypedReadingsStay();
        SerialDayRanks();
        TypedReadingsNextToEachOther();
        DifferencesBecomeDecimals();
        EqualButForRounding();
        MeansOfThree();
        VeryDifferentSizes();
        ReadAgain();
        Comparisons();
        Rules();
        Limits();
        Analyses();
        Selections();
        ChildGrowth();
        Worksheet.Run(Check);
        SavedFits.Run(Check);
        ReportsBesideR.Run(Check);
        RegressionZeros.Run(Check);
        PolynomialCoordinates.Run(Check);
        SummaryReadings.Run(Check);
        ReportZeros.Run(Check);
        MoreZeros.Run(Check);
        FittedLines.Run(Check);
        Exception stopped = null;
        Thread windows = new(() => { try { Windows(); } catch (Exception ex) { stopped = ex; } });
        windows.SetApartmentState(ApartmentState.STA);
        windows.Start();
        windows.Join();
        Check(stopped == null, "the windows stopped: " + stopped);
        Console.WriteLine($"{checks - failures} of {checks} direct checks pass");
        return failures;
    }

    private static readonly Dictionary<string, int> kinds = new();

    private static void Check(bool ok, string what)
    {
        checks++;
        // the first 6 of each kind
        if (ok) return;
        failures++;
        string kind = what.Length > 24 ? what[..24] : what;
        if ((kinds[kind] = kinds.GetValueOrDefault(kind) + 1) <= 6) Console.WriteLine("FAIL " + what);
    }

    private static string Text(IEnumerable<double> values) => string.Join(" ", values.Take(12).Select(v => v.ToString("R", inv)));

    private static double[] Settled(double[] column, params double[][] earlier)
    {
        double[] copy = (double[])column.Clone();
        Rounding.SettleReadings(new[] { copy }, earlier);
        return copy;
    }

    private static void Stays(string what, params double[] column)
    {
        double[] after = Settled(column);
        Check(column.SequenceEqual(after), $"{what} must stay: {Text(column)} became {Text(after)}");
    }

    // a number as it is typed: at most 15 figures
    private static double Typed(double value) => double.Parse(value.ToString("G15", inv), inv);

    private static void TypedReadingsStay()
    {
        // columns of the reference data for software: NIST's, and Wilkinson's
        Stays("Michelson's speed of light", 299.85, 299.74, 299.90, 300.07, 299.93, 299.85, 299.95, 299.98);
        Stays("NumAcc3", 1000000.2, 1000000.1, 1000000.3, 1000000.1, 1000000.3);
        Stays("NumAcc4", 10000000.2, 10000000.1, 10000000.3, 10000000.1, 10000000.3);
        Stays("Filip's x", -6.860120914, -4.324130045, -4.358625055, -4.358426747, -6.955852379, -6.661145254, -6.355462942, -6.118102026);
        Stays("Wampler 1's y", 1, 6, 63, 364, 1365, 3906, 9331, 19608, 37449, 66430, 111111, 177156, 271453, 402234, 579195, 813616);
        Stays("Wampler 2's y", 1.00000, 1.11111, 1.24992, 1.42753, 1.65984, 1.96875, 2.38336, 2.94117, 3.68928, 4.68559);
        Stays("BIG", 99999991, 99999992, 99999993, 99999994, 99999995, 99999996, 99999997, 99999998, 99999999);
        Stays("LITTLE", 0.99999991, 0.99999992, 0.99999993, 0.99999994, 0.99999995, 0.99999996, 0.99999997, 0.99999998, 0.99999999);
        Stays("HUGE", 1e12, 2e12, 3e12, 4e12, 5e12, 6e12, 7e12, 8e12, 9e12);
        Stays("TINY", 1e-12, 2e-12, 3e-12, 4e-12, 5e-12, 6e-12, 7e-12, 8e-12, 9e-12);
        Stays("P values", 0.05, 1.2e-12, 3.4567e-14, 1e-300, 0.000123456789, 0.9, 1);
        Stays("identity numbers", 9007199254740993, 9007199254740995, 12345678901234567, 1e22);
        Stays("a third and two thirds typed", 0.333333333333333, 0.666666666666667, 1.33333333333333);
        Stays("blank cells and what is not a number", 1.5, Constant.MISSING, double.NaN, double.PositiveInfinity, Constant.MISSING);
        Stays("nothing");
        Stays("one reading", 5.3);
        System.Random draw = new(20261231);
        for (int set = 0; set < 3000; set++)
        {
            // decimals of 0 to 9 places and up to 15 figures, and readings of 15 figures: alone, and mixed
            int places = draw.Next(10), n = 2 + draw.Next(30);
            double size = Math.Pow(10, draw.Next(0, 15 - places));
            double[] decimals = Enumerable.Range(0, n).Select(_ => double.Parse(((decimal)Math.Round((draw.NextDouble() - 0.3) * size * Math.Pow(10, places)) / (decimal)Math.Pow(10, places)).ToString(inv), inv)).ToArray();
            Stays($"decimals of {places} places", decimals);
            double[] full = Enumerable.Range(0, n).Select(_ => Typed((draw.NextDouble() - 0.3) * Math.Pow(10, draw.Next(-8, 9)))).ToArray();
            Stays("readings of 15 figures", full);
            // days with a time of day: whole minutes, as the worksheet has them
            Stays("days and times", Enumerable.Range(0, n).Select(_ => 45000.0 + draw.Next(4000) + draw.Next(1440) / 1440.0).Distinct().ToArray());
            // results with all their figures: none may move by more than 1 part in 10^12, and none that lies further apart at all
            double[] results = Enumerable.Range(0, n).Select(_ => Math.Exp(6 * draw.NextDouble() - 3)).ToArray();
            Stays("results with all their figures", results);
        }
    }

    private static void SerialDayRanks()
    {
        static ParameterBag Samples(double[] x, double[] y)
        {
            DataFrame data = new();
            data.Variables.Add(new DoubleVariable(x, "A"));
            data.Variables.Add(new DoubleVariable(y, "B"));
            ParameterBag bag = new();
            bag.AddInput("gamma", .99);
            bag.AddInput("data", data);
            return bag;
        }

        // The time at 1422 ms has ten trailing binary zeroes. The neighbouring
        // instant must stay separate, including in a different input order.
        double[] ticks = [1419, 1420, 1421, 1422, 1423, 1424];
        double[] times = ticks.Select(t => 46000 + t / 86400000).ToArray();
        double[] after = Settled(times);
        Check(times.SequenceEqual(after) && !Rounding.AreSame(times[2], times[3]) &&
            Rounding.Off(times[3], times[^1]) <= 1e-10, "Serial day, 1421 and 1422 ms remain distinct");
        double[] ranks = new double[after.Length];
        ExFortran.Rank(after, ranks, 0, after.Length, 1, out double ties);
        Check(ties == 0 && ranks.SequenceEqual(new double[] {1, 2, 3, 4, 5, 6}), "Rank of successive milliseconds");
        ParameterBag spearman = Nonparametric.RptSpearman(Samples(ticks, after)).ParameterBag;
        Check(spearman["rho"].AsDouble == 1 && spearman["ix"].AsDouble == 0, "Spearman of milliseconds against serial days");
        Stays("Reversed clock ticks", times.Reverse().ToArray());
        double[] duplicates = Settled([times[3], times[2], times[3]]);
        double[] midranks = new double[3];
        ExFortran.Rank(duplicates, midranks, 0, 3, 1, out double correction);
        Check(correction == .5 && midranks.SequenceEqual(new double[] {2.5, 1, 2.5}), "True duplicate times retain their midranks");

        // Decimal reconstruction used to move the fifth time back to midnight,
        // past four earlier readings, even with a bound on matching alone.
        foreach (double fifth in new[] { 37980.0, 48280.0 })
        {
            double[] micros = [1000, 11000, 21000, 31000, fifth, 51000];
            double[] serial = micros.Select(v => 46000 + v / 86400000000).ToArray();
            double[] checkedTimes = Settled(serial);
            Check(checkedTimes.SequenceEqual(serial) && !Rounding.AreSame(serial[4], 46000),
                $"Fractional times do not move across midnight at {fifth} microseconds");
            ParameterBag rank = Nonparametric.RptSpearman(Samples(micros, checkedTimes)).ParameterBag;
            Check(rank["rho"].AsDouble == 1, $"Rank order survives decimal reconstruction at {fifth} microseconds");
        }

        // At this date, twenty microseconds is over thirty binary steps.
        for (int block = 0; block < 20; block++)
        {
            double[] stamps = Enumerable.Range(block * 200, 200).Select(k => 46000 + k * 20.0 / 86400000000).ToArray();
            double[] checkedTimes = Settled(stamps);
            Check(Enumerable.Range(1, 199).All(i => checkedTimes[i] > checkedTimes[i - 1]),
                $"Twenty-microsecond order in block {block}");
        }

        // A short time interval beside a date must not be mistaken for zero.
        foreach (int exponent in new[] { -24, -20 })
            Stays("Small elapsed time beside a serial day", 0, Math.ScaleB(1.0, exponent), 46000);

        // When every result is close to a decimal the separate column-wide
        // fallback also has to respect the same bound.
        for (int us = 10; us <= 100; us++)
            Stays($"Time after midnight by {us} microseconds", 46000, 46000 + us / 86400000000.0);

        // Include arbitrary fractional seconds, with no millisecond alignment.
        System.Random draw = new(5);
        for (int set = 0; set < 800; set++)
        {
            double[] days = Enumerable.Range(0, 200).Select(_ => 45000 + draw.NextDouble() * .01).Order().ToArray();
            double[] settled = Settled(days);
            Check(Enumerable.Range(1, days.Length - 1).All(i => days[i] - days[i - 1] <= 1e-10 ||
                settled[i] > settled[i - 1]), $"Distinct fractional times in set {set}");
        }

        // The first time of the second sample has fifteen trailing zeroes. Its
        // neighbour is 300 ms earlier and belongs to the first sample.
        double[] a = [31244, 31544, 31844, 32144], b = [32444, 32744, 33044, 33344];
        double[] first = a.Select(t => 46000.375 + t / 86400000).ToArray();
        double[] second = b.Select(t => 46000.375 + t / 86400000).ToArray();
        Check(!Rounding.AreSame(first[^1], second[0]) && Settled(second, first).SequenceEqual(second),
            "Clock times 300 ms apart in successive selections");
        Host host = new(1, 0, false, false);
        foreach (bool reverse in new[] { false, true })
        {
            double[] one = first.ToArray(), two = second.ToArray();
            Rounding.SettleReadings(reverse ? new[] { two, one } : new[] { one, two }, Array.Empty<double[]>());
            Check(first.SequenceEqual(one) && second.SequenceEqual(two), "No tie across two serial day samples");
            foreach (ParameterBag sample in new[] { Samples(a, b), Samples(one, two) })
            {
                ParameterBag test = Nonparametric.RptMannWhitney(host, sample).ParameterBag;
                Check(test["u"].AsDouble == 0 && Math.Abs(test["p_2"].AsDouble - 2.0 / 70) < 1e-14,
                    "Mann-Whitney of two separated time samples, 2 of 70 assignments");
            }
        }
    }

    // readings that differ in their last figures only, small readings beside large ones, and readings that are whole binary figures
    private static void TypedReadingsNextToEachOther()
    {
        Stays("1 and 1.0000000001", 1, 1.0000000001);
        double[] first = { 1, 1.0000000001 }, second = { 1.00000000001, 1.00000000002 };
        double[] a = (double[])first.Clone(), b = (double[])second.Clone();
        Rounding.SettleReadings(new[] { a, b }, Enumerable.Empty<double[]>());
        Check(a.SequenceEqual(first) && b.SequenceEqual(second), "typed readings with 11 places in two columns must stay");
        Stays("doses in powers of 2 and a control", 0, 1 / 4294967296.0, 1 / 2147483648.0, 1 / 1073741824.0);
        Stays("dilutions by halves", Enumerable.Range(0, 48).Select(k => Math.Pow(2, -k)).ToArray());
        Stays("dilutions by halves from 1000", Enumerable.Range(0, 48).Select(k => 1000 * Math.Pow(2, -k)).ToArray());
        Stays("days a millisecond apart", 45000, 45000.0000000116, 45001);
        Stays("a clock that counts 64 times a second", 1700000000, 1700000000 + 15 / 64.0, 1700000000.5, 1700000001);
        Check(!Rounding.AreSame(1700000000, 1700000000 + 15 / 64.0) && !Rounding.AreSame(86400.25, 86400.25 + 1 / 1024.0), "two times of a clock must not be the same");
        Stays("readings that would pass one another", 0.666666666666659, 0.666666666666660, 2, 2.0000005, 2.00000062584877);
        Stays("P values, two of them of tests with all pairs one way", 0.0123456789012345, 0.512345678901234, Math.Pow(2, -31), 0.000123456789012345, Math.Pow(2, -40), 1, 0.05);
        Check(Settled(new[] { 45000.7 - 45000.4, 45000.1 + 0.2 - 45000.3, 45001.9 - 45000.4 }).SequenceEqual(new[] { 0.3, 0.0, 1.5 }), "three differences of days with a time, one of them 0: " + Text(Settled(new[] { 45000.7 - 45000.4, 45000.1 + 0.2 - 45000.3, 45001.9 - 45000.4 })));
        Stays("a file with short numbers", 5.300000190734863, 5.3000006675720215, 0.10000000149011612, 100000.1015625);
        System.Random draw = new(35);
        for (int set = 0; set < 3000; set++)
        {
            int places = 9 + draw.Next(6), n = (places == 14 ? 8 : 2) + draw.Next(12);
            double from = draw.Next(1, 10), step = Math.Pow(10, -places);
            Stays($"typed readings that differ in place {places}", Enumerable.Range(0, n).Select(_ => Typed(from + draw.Next(40) * step)).ToArray());
            double[] times = Enumerable.Range(0, n).Select(_ => 45000.0 + draw.Next(3) + draw.Next(40) / 86400000.0).ToArray(), after = Settled(times);
            Check(Same(times, after, (x, y) => x == y) && times.Zip(after).All(t => Math.Abs(t.First - t.Second) < 1e-9), $"days a millisecond apart: {Text(times)} became {Text(after)}");
            double[] small = Enumerable.Range(0, n).Select(_ => Math.Exp(-40 * draw.NextDouble())).ToArray();
            Stays("small P values", small);
        }
    }

    // whether the same pairs of readings are the same before and after
    private static bool Same<T, V>(T[] before, V[] after, Func<T, T, bool> same)
    {
        for (int i = 0; i < before.Length; i++)
            for (int j = 0; j < i; j++)
                if (same(before[i], before[j]) != after[i].Equals(after[j])) return false;
        return true;
    }

    // changes in the mean of three readings with one decimal: the sums of the tenths say which of them are the same, the same but for the sign, or 0
    private static void MeansOfThree()
    {
        System.Random draw = new(51);
        foreach ((int least, int most) in new[] { (350, 420), (1200, 1600), (5, 120), (1, 1800), (20, 400), (10000, 13000), (999000, 1000999) })
        {
            int apart = 0;
            string example = null;
            for (int set = 0; set < 1500; set++)
            {
                int n = 2 + draw.Next(24);
                double[] change = new double[n];
                int[] tenths = new int[n];
                for (int i = 0; i < n; i++)
                {
                    int[] before = { draw.Next(least, most), draw.Next(least, most), draw.Next(least, most) }, later = before.Select(r => Math.Max(1, r + draw.Next(-6, 7))).ToArray();
                    static double Mean(int[] r) => (r[0] / 10.0 + r[1] / 10.0 + r[2] / 10.0) / 3.0;
                    change[i] = Mean(later) - Mean(before);
                    tenths[i] = later.Sum() - before.Sum();
                }
                double[] after = Settled(change);
                if (Same(tenths, after, (x, y) => x == y) && Same(tenths, after.Select(Math.Abs).ToArray(), (x, y) => Math.Abs(x) == Math.Abs(y)) && tenths.Zip(after).All(t => t.First == 0 == (t.Second == 0)))
                    continue;
                apart++;
                example ??= Text(after.OrderBy(v => v));
            }
            Check(apart == 0, $"changes in means of three readings between {least / 10.0} and {most / 10.0}: {apart} of 1500 sets have other ties, {example}");
        }
    }

    // the mean of two readings less a third, and other results, of readings from 0.1 to 100,000 in one column: the median result says little of the largest
    private static void VeryDifferentSizes()
    {
        double[][] readings =
        {
            new[] { 8.6, 10.5, 8.8 }, new[] { 544.7, 639.5, 558.1 }, new[] { 9089.9, 9500.3, 9295.1 }, new[] { 104.8, 93.3, 117.4 }, new[] { 0.6, 0.6, 0.7 }, new[] { 8513.5, 8011.6, 7404.4 },
            new[] { 3.3, 3.5, 3.5 }, new[] { 0.3, 0.3, 0.2 }, new[] { 87483.6, 103002.5, 88624.1 }, new[] { 2.7, 2.6, 2.2 }, new[] { 1.6, 1.3, 1.3 }, new[] { 0.3, 0.2, 0.3 }
        };
        Check(Settled(readings.Select(r => (r[0] + r[1]) / 2.0 - r[2]).ToArray())[2] == 0.0, "the mean of 9089.9 and 9500.3 less 9295.1 is 0 beside smaller and larger ones");
        System.Random draw = new(151);
        for (int most = 3; most <= 6; most++)
            for (int kind = 0; kind < 4; kind++)
            {
                int apart = 0;
                string example = null;
                for (int set = 0; set < 1500; set++)
                {
                    int n = 6 + draw.Next(25);
                    double[] worked = new double[n];
                    int[] units = new int[n];
                    for (int i = 0; i < n; i++)
                    {
                        double size = Math.Pow(10.0, most * draw.NextDouble());
                        int[] r = Enumerable.Range(0, 3).Select(_ => Math.Max(1, (int)Math.Round(size * (0.9 + 0.2 * draw.NextDouble())))).ToArray();
                        if (draw.Next(5) == 0) (r[0], r[1]) = (r[2] - Math.Min(3, r[2] - 1), r[2] + Math.Min(3, r[2] - 1));    // so that many results are 0
                        double a = r[0] / 10.0, b = r[1] / 10.0, c = r[2] / 10.0;
                        (worked[i], units[i]) = kind switch
                        {
                            0 => ((a + b) / 2.0 - c, r[0] + r[1] - 2 * r[2]),
                            1 => (a - c + (b - c), r[0] + r[1] - 2 * r[2]),
                            2 => ((a + b + c) / 3.0 - c, r[0] + r[1] - 2 * r[2]),
                            _ => (a - (c - b), r[0] + r[1] - r[2])
                        };
                    }
                    double[] after = Settled(worked);
                    if (Same(units, after, (x, y) => x == y) && Same(units, after.Select(Math.Abs).ToArray(), (x, y) => Math.Abs(x) == Math.Abs(y)) && units.Zip(after).All(t => t.First == 0 == (t.Second == 0)))
                        continue;
                    apart++;
                    example ??= Text(after.OrderBy(v => v));
                }
                Check(apart == 0, $"readings from 0.1 to {Math.Pow(10, most - 1)}, kind {kind}: {apart} of 1500 sets have other ties, {example}");
            }
    }

    private static void DifferencesBecomeDecimals()
    {
        System.Random draw = new(5435);
        for (int set = 0; set < 6000; set++)
        {
            int places = draw.Next(7), n = 1 + draw.Next(40), most = (int)Math.Pow(10, 1 + draw.Next(6)), kind = draw.Next(6);
            decimal unit = 1m / (decimal)Math.Pow(10, places);
            double[] worked = new double[n], right = new double[n];
            for (int i = 0; i < n; i++)
            {
                decimal a = draw.Next(-most, most) * unit, b = draw.Next(1, most) * unit, c = draw.Next(1, 100);
                double x = double.Parse(a.ToString(inv), inv), y = double.Parse(b.ToString(inv), inv);
                (worked[i], decimal exact) = kind switch
                {
                    0 => (x - y, a - b),
                    1 => (x + y, a + b),
                    2 => (x * (double)c, a * c),
                    3 => (x - y - y, a - 2 * b),
                    4 => (x / 10.0, a / 10m),
                    _ => (draw.Next(3) == 0 ? x : x - y + y, a)
                };
                right[i] = double.Parse(exact.ToString(inv), inv);
                if (right[i] == 0) right[i] = 0;    // not minus zero
            }
            double[] after = Settled(worked);
            Check(after.Zip(right).All(p => p.First == p.Second), $"differences of {places} places, kind {kind}: {Text(after.Zip(right).Where(p => p.First != p.Second).SelectMany(p => new[] { p.First, p.Second }))}");
        }
        Check(Settled(new[] { 0.1 + 0.2 - 0.3, 5.3 - 4.1, 1.2 }).SequenceEqual(new[] { 0, 1.2, 1.2 }), "0.1 + 0.2 - 0.3 is 0, and 5.3 - 4.1 is 1.2");
        Check(Settled(new[] { 0.05, 1.2e-12, 5.3 - 4.1 })[1] == 1.2e-12, "a P of 1.2E-12 beside a difference is not 0");
    }

    // results that are no decimals: the same number reached in two ways is one reading, and two numbers stay two
    private static void EqualButForRounding()
    {
        System.Random draw = new(31);
        for (int set = 0; set < 2000; set++)
        {
            int n = 5 + draw.Next(40), kind = draw.Next(3);
            double[] value = new double[n];
            string[] exact = new string[n];
            for (int i = 0; i < n; i++)
            {
                int a = 1 + draw.Next(12), b = 1 + draw.Next(12), c = 1 + draw.Next(12), d = (int)BigInteger.GreatestCommonDivisor(a, b);
                (value[i], exact[i]) = kind switch
                {
                    0 => (draw.Next(2) == 0 ? Math.Log(a) - Math.Log(b) : Math.Log((double)a / b), $"{a / d}/{b / d}"),
                    1 => (draw.Next(2) == 0 ? (a / 10.0 + b / 10.0 + c / 10.0) / 3 : (c / 10.0 + (b / 10.0 + a / 10.0)) / 3.0, (a + b + c).ToString(inv)),
                    _ => (draw.Next(2) == 0 ? a / 10.0 / (b / 10.0) : (double)a / b, $"{a / d}/{b / d}")
                };
            }
            double[] after = Settled(value);
            bool same = true;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < i; j++)
                    // the logarithm of 1 is 0, and what a difference of logarithms leaves of 0 is told by its last figures
                    same &= after[i] == after[j] == (exact[i] == exact[j]);
            Check(same, $"kind {kind}: {Text(after.OrderBy(v => v))}");
            Check(after.Zip(value).All(p => Math.Abs(p.First - p.Second) <= 1e-12 * Math.Abs(p.Second)), $"kind {kind}: a reading has moved too far");
        }
        // the typed reading of an earlier column is the one that is taken
        double[] third = Settled(new[] { 1.0 / 3.0, 0.1 / 0.3, 0.7 }, new[] { 0.333333333333333, 2 });
        Check(third[0] == third[1], "a third is one reading");
        Check(Settled(new[] { Math.Log(3) - Math.Log(7) }, new[] { Math.Log(3.0 / 7.0) })[0] == Math.Log(3.0 / 7.0), "a reading takes the value that an earlier column has for it");
    }

    private static void ReadAgain()
    {
        object[][] columns = { new object[] { 5.3 - 4.1, "1.2", null, true, 1.2 }, new object[] { "a", "b" }, Array.Empty<object>() };
        object[][] settled = RunRecord.Settled(columns);
        Check(settled[0].SequenceEqual(new object[] { 1.2, "1.2", null, true, 1.2 }) && settled[1].SequenceEqual(columns[1]) && settled[2].Length == 0, "text, blank cells and flags stay beside the numbers");
        Check(columns[0][0].Equals(5.3 - 4.1), "the columns that are given do not change");
        // the mean of up to 99 decimals has all its figures again
        System.Random mean = new(99);
        for (int set = 0; set < 3000; set++)
        {
            int n = mean.Next(2, 100), places = mean.Next(0, 5);
            double unit = Math.Pow(10, places);
            double Mean(int[] r) => r.Sum(v => v / unit) / n;
            (double change, double right)[] changes = Enumerable.Range(0, 12).Select(_ =>
            {
                int[] before = Enumerable.Range(0, n).Select(_ => mean.Next(500, 2000)).ToArray(), after = before.Select(b => b + mean.Next(-40, 41)).ToArray();
                return (Mean(after) - Mean(before), (after.Sum() - before.Sum()) / (n * unit));
            }).ToArray();
            double[] got = Settled(changes.Select(c => c.change).ToArray());
            int other = Array.FindIndex(got, v => v != changes[Array.IndexOf(got, v)].right);
            Check(other < 0, $"changes in a mean of {n} readings with {places} places: {(other < 0 ? "" : $"{changes[other].change.ToString("R", inv)} became {got[other].ToString("R", inv)}, not {changes[other].right.ToString("R", inv)}")}");
        }
        // a reading is settled in the same way whatever it stands beside
        Check(Settled(new[] { 1 / 3.0, 5.3 - 4.1, 1.2, 0.3 - 0.2 }).SequenceEqual(new[] { 1 / 3.0, 1.2, 1.2, 0.1 }), "a third among differences");
        Check(Settled(new[] { 1 / 3.0, 5.3 - 4.1 }, new[] { 1.2, 9 }).SequenceEqual(Settled(new[] { 1 / 3.0, 5.3 - 4.1 })), "a column alone and beside another");
        Stopwatch(1_000_000, "a million differences", i => (i % 1000 + 317) / 10.0 - 31.7);
        System.Random draw = new(1);
        Stopwatch(1_000_000, "a million results", _ => Math.Exp(draw.NextDouble()));
    }

    private static void Stopwatch(int n, string what, Func<int, double> reading)
    {
        double[] column = Enumerable.Range(0, n).Select(reading).ToArray();
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        Settled(column);
        Check(clock.ElapsedMilliseconds < 5000, $"{what} took {clock.ElapsedMilliseconds} ms");
    }

    private static void Comparisons()
    {
        DataType[] two = { DataType.Double, DataType.Double };
        bool Holds(string rule, double x1, double x2) => new Calcit(rule, two, false).Evaluate<bool>(new[] { x1, x2 });
        Check(Holds("X2-X1>=0.3", 1.1, 1.4), "1.4 - 1.1 >= 0.3");
        Check(!Holds("X2-X1<0.3", 1.1, 1.4), "1.4 - 1.1 is not less than 0.3");
        Check(Holds("X1+X2=0.3", 0.1, 0.2), "0.1 + 0.2 = 0.3");
        Check(!Holds("X1+X2<>0.3", 0.1, 0.2), "0.1 + 0.2 is not other than 0.3");
        Check(!Holds("X1+X2>0.3", 0.1, 0.2) && Holds("X1+X2<=0.3", 0.1, 0.2), "0.1 + 0.2 is not above 0.3");
        Check(Holds("X1<X2", 0.3, 0.3000000001) && !Holds("X1=X2", 1e-20, 2e-20) && Holds("X1<X2", 1e-20, 2e-20), "numbers that differ stay different");
        Check(Holds("X1>X2", double.PositiveInfinity, 5) && !Holds("X1=X2", double.PositiveInfinity, 5) && Holds("X1=X2", double.PositiveInfinity, double.PositiveInfinity)
            && Holds("X1<X2", double.NegativeInfinity, double.PositiveInfinity) && Holds("X1<X2", double.MinValue, double.MaxValue), "what has no bound is not equal to a number");
        Check(new Calcit("7>5", Array.Empty<DataType>(), false).Evaluate<bool>(Array.Empty<double>()) && new Calcit("\"a\"<\"b\"", Array.Empty<DataType>(), false).Evaluate<bool>(Array.Empty<double>()), "whole numbers and texts");
    }

    // every rule against its own answer for each row, in which a comparison with a blank cell is neither true nor false
    private static void Rules()
    {
        static DataFrame Frame(params double[][] columns)
        {
            DataFrame frame = new();
            for (int j = 0; j < columns.Length; j++) frame.Variables.Add(new DoubleVariable(columns[j], "name " + (j + 1)));
            return frame;
        }
        const double none = Constant.MISSING;
        void Takes(string rule, int undecided, string rows, params double[][] identifiers)
        {
            bool[] taken = SubsetRule.Rows(new DoubleVariable(new double[] { 10, 20, 30, 40, none }, "score"), Frame(identifiers), rule, out int left);
            string got = string.Concat(taken.Select(t => t ? '1' : '0'));
            Check(got == rows && left == undecided, $"{rule}: takes {got}, {left} undecided, for {rows} and {undecided}");
        }
        double[] age = { 45, none, 60, 50, 20 }, sex = { 1, 1, none, 2, 1 };
        Takes("X1<50", 1, "10000", age);
        Takes("X1<>50", 1, "10100", age);
        Takes("not(X1>=50)", 1, "10000", age);
        Takes("X1=1 or X2>55", 0, "11100", sex, age);
        Takes("X1=1 and X2>40", 2, "10000", sex, age);
        Takes("X1=2 and X2>40", 1, "00010", sex, age);
        Takes("X2>0", 1, "10110", sex, age);
        Takes("X1=1", 2, "11000", new double[] { 1, 1 });     // a column that ends with its last number
        Takes("X1", 1, "10010", new double[] { 1, 0, none, 2, 1 });
        Takes("X1-X2=0.1", 0, "10000", new[] { 0.3, 1, 1, 1, 1 }, new[] { 0.2, 1, 1, 1, 1 });
        // two conditions are the same or not only if both are known, and an OR is known when one of its sides is true
        Takes("(X1=1 OR X2>55)=(1=1)", 0, "11100", sex, age);
        Takes("(X1=1 OR X2>55)<>(1=1)", 0, "00010", sex, age);
        Takes("(X1=1)=(X2>40)", 2, "10000", sex, age);

        System.Random draw = new(7);
        for (int set = 0; set < 60; set++)
        {
            int columns = 1 + draw.Next(3), n = 40;
            double[][] identifiers = Enumerable.Range(0, columns).Select(_ => Enumerable.Range(0, 1 + n - draw.Next(4)).Select(_ => draw.Next(5) == 0 ? none : draw.Next(6) / 10.0).ToArray()).ToArray();
            (string text, Func<double[], bool?> answer) Rule(int depth)
            {
                int kind = depth == 0 ? 0 : draw.Next(4);
                if (kind == 0)
                {
                    int j = draw.Next(columns), sign = draw.Next(6), limit = draw.Next(6);
                    string name = new[] { "<", "<=", "=", "<>", ">=", ">" }[sign];
                    return ($"X{j + 1}{name}{(limit / 10.0).ToString(inv)}", row => row[j] == none ? null : sign switch
                    {
                        0 => row[j] < limit / 10.0, 1 => row[j] <= limit / 10.0, 2 => row[j] == limit / 10.0, 3 => row[j] != limit / 10.0, 4 => row[j] >= limit / 10.0, _ => row[j] > limit / 10.0
                    });
                }
                (string text, Func<double[], bool?> answer) a = Rule(depth - 1);
                if (kind == 1) return ($"not({a.text})", row => !a.answer(row));
                (string text, Func<double[], bool?> answer) b = Rule(depth - 1);
                return kind == 2 ? ($"({a.text} and {b.text})", row => a.answer(row) == false || b.answer(row) == false ? false : a.answer(row) == true && b.answer(row) == true ? true : null)
                    : ($"({a.text} or {b.text})", row => a.answer(row) == true || b.answer(row) == true ? true : a.answer(row) == false && b.answer(row) == false ? false : null);
            }
            (string rule, Func<double[], bool?> right) = Rule(3);
            double[] readings = Enumerable.Range(0, n).Select(_ => draw.Next(6) == 0 ? none : draw.NextDouble()).ToArray();
            bool?[] answers = Enumerable.Range(0, n).Select(i => readings[i] == none ? false : right(identifiers.Select(c => i < c.Length ? c[i] : none).ToArray())).ToArray();
            bool[] taken = SubsetRule.Rows(new DoubleVariable(readings, "score"), Frame(identifiers), rule, out int undecided);
            Check(taken.SequenceEqual(answers.Select(a => a == true)) && undecided == answers.Count(a => a == null), rule);
        }
        foreach (string wrong in new[] { "X1<", "X3=1", "X1=\"a\"", "X1=1 X2=2" })
        {
            string message = null;
            try { SubsetRule.Rows(new DoubleVariable(new double[] { 1 }, "score"), Frame(new double[1], new double[1]), wrong, out _); }
            catch (Exception ex) { message = ex.Message; }
            Check(message != null && message.Length > 20, $"{wrong}: {message}");
        }
        Check(SubsetRule.WithTitles("X1=1 and X10>2 and X3<>0", Frame(Enumerable.Range(0, 10).Select(_ => new double[1]).ToArray())) == "name 1=1 and name 10>2 and name 3<>0", "X10 is not X1 and a 0");
    }

    private static void Limits()
    {
        System.Random draw = new(11);
        for (int set = 0; set < 4000; set++)
        {
            int places = draw.Next(6);
            decimal unit = 1m / (decimal)Math.Pow(10, places), least = draw.Next(-20000, 20000) * unit, width = draw.Next(1, 3000) * unit;
            int i = 1 + draw.Next(100);
            double limit = GroupLimits.Step(double.Parse(least.ToString(inv), inv), double.Parse(width.ToString(inv), inv), i);
            Check(limit == double.Parse((least + i * width).ToString(inv), inv), $"limit {i} from {least} by {width}: {limit.ToString("R", inv)}");
        }
        foreach (int k in new[] { 3, 4, 5, 10 })
            for (int n = 1; n <= 700; n++)
            {
                // the squares of the places, so that every reading and every mean of two of them is another number
                double[] sorted = Enumerable.Range(0, n + 1).Select(v => (double)v * v).ToArray();
                for (int i = 1; i <= k; i++)
                {
                    int whole = i * n / k, next = Math.Min(whole + 1, n);
                    double first = i * n % k == 0 ? (sorted[next - 1] + sorted[next]) / 2 : sorted[next];
                    int place = i * (n + 1) / k, bottom = Math.Clamp(place, 1, n), top = Math.Min(place + 1, n);
                    double second = (double)((decimal)sorted[bottom] + (decimal)(i * (n + 1) % k) / k * (decimal)(sorted[top] - sorted[bottom]));
                    Check(GroupLimits.Quantile(sorted, n, i, k, false) == first && Math.Abs(GroupLimits.Quantile(sorted, n, i, k, true) - second) <= 1e-13 * second, $"{i} of {k} for {n}");
                }
            }
    }

    private static void Analyses()
    {
        // a coefficient of 0.5 stands beside one of 9E14, and the third predictor is the sum of the others: there is no intercept
        ParameterBag asked = new();
        DataFrame predictors = new();
        predictors.Variables.Add(new DoubleVariable(new double[] { 1, 1, 0, 0 }, "X1"));
        predictors.Variables.Add(new DoubleVariable(new double[] { 0, 0, 1, 1 }, "X2"));
        predictors.Variables.Add(new DoubleVariable(new double[] { 1, 1, 1, 1 }, "X3"));
        asked.AddInput("outcome", new DataFrame(new DoubleVariable(new[] { 9e14, 9e14, 0, 1 }, "Y")));
        asked.AddInput("predictors", predictors);
        asked.AddInput("calculateIntercept", false);
        object context = Regress.RptMultipleLinearRegression(asked).ParameterBag["context"].AsObject;
        double Value(string name) => Convert.ToDouble(context.GetType().GetProperty(name).GetValue(context), inv);
        double[] b = (double[])context.GetType().GetProperty("B").GetValue(context);
        Check(b.SequenceEqual(new[] { 0, 9e14, 0.5, 0, 0 }) && Value("ResidualSS") == 0.5, "a small coefficient beside a large one: " + Text(b) + ", residual sum of squares " + Value("ResidualSS").ToString("R", inv));

        // a code that was worked out as 2.9999999999999996 is the whole number 3 for what is allowed to be selected
        Type validation = typeof(Rounding).Assembly.GetType("StatsDirect.TemplateProcessing.ValidationProcessor");
        FrameParameter question = new() { Name = "codes", Operation = Program.Load("Gini") };
        bool Allowed(params double[] codes)
        {
            ParameterBag selected = new();
            selected.AddInput(question.Name, new DataFrame(new DoubleVariable(codes, "Code")));
            object result = validation.GetMethod("Validate").Invoke(null, new object[] { null, "Integer", question, selected, null });
            return result.GetType().GetProperty("Validity").GetValue(result).ToString() == "Valid";
        }
        Check(Allowed(1, 2, 3) && !Allowed(1, 2, 2.5) && Allowed(1, 2, 2.9999999999999996) && !Allowed(1, 2, 2.99999999), "whole numbers that were worked out are allowed");
    }

    // A blank cell below a heading keeps its row where rows matter: in a table, and in a column whose result is written beside it.
    private static void Selections()
    {
        // their results do not stand beside the column: they are made of several rows, or of several columns one after the other
        string[] apart = { "Combine", "PairMeans", "PairDifferences", "UnivariateSummaryToWorksheetOnly", "ExpandFrequencies", "ContractFrequencies", "SearchAndReplaceAdvanced" };
        static IEnumerable<Step> All(IEnumerable<Step> steps) => steps.SelectMany(step => step switch
        {
            TestStep test => All(test.TrueSteps).Concat(All(test.FalseSteps)), IterationStep again => All(again.Steps), _ => new[] { step }
        });
        // more than one column; a number that depends on earlier answers is taken for more
        static bool Several(FrameParameter question)
        {
            try { return question.MaximumColumns(null, new ParameterBag()) != 1; }
            catch (Exception) { return true; }
        }
        foreach (string file in Directory.GetFiles(Program.Folder, "*.xml"))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            Step[] steps = All(Program.Load(name).Steps).ToArray();
            bool writes = steps.OfType<OutputFrameStep>().Any() && !steps.OfType<ReportStep>().Any() && !apart.Contains(name);
            // a question is matched to one that was asked before it, or, in the plots that follow a regression, to a question of that
            List<string> asked = new();
            foreach (Parameter question in steps.OfType<ParametersStep>().SelectMany(s => s.Parameters))
            {
                foreach (string other in (question as FrameParameter)?.SameLengthAsParameter ?? new List<string>())
                    Check(asked.Contains(other) || other == "response" && name is "LogisticRegressionFunnelPlot" or "PoissonRegressionFunnelPlot", $"{name}: the question {question.Name} is matched to {other}, which was not asked");
                asked.Add(question.Name);
            }
            foreach (FrameParameter question in steps.OfType<ParametersStep>().SelectMany(s => s.Parameters).OfType<FrameParameter>())
                if (question.CanSelect && question.Data == null && question.SelectionMode is DataAcquisitionMode.NumericReplaceMissing or DataAcquisitionMode.NumericSkipMissing or DataAcquisitionMode.NumericCodingTextToDummies or DataAcquisitionMode.Variant)
                    Check(!(writes && question.DataAcquisitionMode != DataAcquisitionMode.Variant) && !(question.ColumnsAreSameLength && (question.SameLengthAsParameter?.Count ?? 0) == 0 && Several(question)), $"{name}: the question {question.Name} does not keep the rows");
        }
    }

    // Every measure that child growth offers with every standard offered for it, beside the published method worked out here from the rows of the tables:
    // lambda, mu and sigma are interpolated by a cubic through four rows, but linearly in the first and in the last interval of each part of a standard.
    private static void ChildGrowth()
    {
        Operation growth = Program.Load("ChildGrowth");
        Parameter[] questions = growth.Steps.OfType<ParametersStep>().SelectMany(s => s.Parameters).ToArray();
        FrameParameter[] tables = questions.OfType<FrameParameter>().Where(f => f.Data != null).ToArray();
        MethodInfo calculate = typeof(Sheet).GetMethod("RptChildGrowth", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        double[] Numbers(FrameParameter table, int column) => ((DoubleVariable)table.Data.Frame.Variables[column]).Data;
        DataFrame Asked(string choice, string standard, string unit, double[] measure, double[] at, string[] sex, double[] weeks)
        {
            ParameterBag asked = new();
            foreach (FrameParameter table in tables) asked.AddInput(table.Name, table.Data.Frame);
            asked.AddInput("standardisation", choice);
            asked.AddInput("standard", standard);
            if (choice.Split('|')[1] == "age") asked.AddInput("age-unit", unit);
            asked.AddInput("sex-coding", "malefemale");
            asked.AddInput("z-correction", "all");
            asked.AddInput("include-centiles", true);
            asked.AddInput("measure", new DataFrame(new DoubleVariable(measure, "measure")));
            asked.AddInput("x", new DataFrame(new DoubleVariable(at, "x")));
            asked.AddInput("sex", new DataFrame(new StringVariable(sex, "sex")));
            if (weeks != null) asked.AddInput("gestational-age", new DataFrame(new DoubleVariable(weeks, "weeks")));
            return ((StepOutput)calculate.Invoke(null, new object[] { null, asked })).ParameterBag["output"].AsDataFrame;
        }
        System.Random r = new(31);
        int looked = 0;
        foreach (string choice in questions.OfType<OptionParameter>().First(o => o.Name == "standardisation").Options.Select(o => o.Value))
        {
            string[] parts = choice.Split('|');
            Check(parts.Length == 3, "child growth offers " + choice);
            if (parts.Length != 3) continue;
            foreach (string standard in parts[2].Split(','))
                foreach (string sex in new[] { "male", "female" })
                {
                    // the part for the older children first: it is the one that holds at an age where two parts meet
                    FrameParameter[] used = tables.Where(t => t.Name.StartsWith($"{parts[0]}-{parts[1]}-{standard}") && t.Name.Contains("-female") == (sex == "female")).OrderByDescending(t => t.Name, StringComparer.Ordinal).ToArray();
                    Check(used.Length > 0, $"child growth: no table for {choice} with {standard}, {sex}");
                    if (used.Length == 0) continue;
                    double first = used.Min(t => Numbers(t, 2)[0]), last = used.Max(t => Numbers(t, 2)[^1]);
                    // every row, the middle between two rows, and places at random
                    double[] at = used.SelectMany(t => Numbers(t, 2).Concat(Numbers(t, 2).Zip(Numbers(t, 2).Skip(1), (a, b) => (a + b) / 2))).Concat(Enumerable.Range(0, 200).Select(_ => first + r.NextDouble() * (last - first))).ToArray();
                    // half of the children were born early: the age since birth is the longer
                    double[] weeks = parts[1] == "age" ? at.Select(_ => r.Next(2) == 0 ? 40 : 25.0 + r.Next(15)).ToArray() : null, since = at.Select((a, i) => weeks == null ? a : a - (weeks[i] - 40) * 7 / 365.25).ToArray();
                    double[] sd = at.Select(_ => Math.Round(r.NextDouble() * 6 - 3, 2)).ToArray(), measure = new double[at.Length];
                    for (int i = 0; i < at.Length; i++)
                    {
                        FrameParameter table = used.First(t => Numbers(t, 2)[0] <= at[i] && at[i] <= Numbers(t, 2)[^1]);
                        double[] x = Numbers(table, 2);
                        int row = Math.Min(x.Length - 2, Array.FindLastIndex(x, v => v <= at[i]));
                        int[] near = row == 0 || row == x.Length - 2 ? new[] { row, row + 1 } : new[] { row - 1, row, row + 1, row + 2 };
                        double Between(int column) => near.Sum(j => Numbers(table, column)[j] * near.Where(k => k != j).Aggregate(1.0, (p, k) => p * (at[i] - x[k]) / (x[j] - x[k])));
                        double lambda = Between(6), mu = Between(10), sigma = Between(14);
                        measure[i] = mu * Math.Pow(1 + lambda * sigma * sd[i], 1 / lambda);
                    }
                    int[] can = Enumerable.Range(0, at.Length).Where(i => double.IsFinite(measure[i]) && measure[i] > 0).ToArray();   // some skewed distributions do not reach 3 standard deviations
                    DataFrame gave = Asked(choice, standard, "year", can.Select(i => measure[i]).ToArray(), can.Select(i => since[i]).ToArray(), can.Select(_ => sex).ToArray(), weeks == null ? null : can.Select(i => weeks[i]).ToArray());
                    double[] z = ((DoubleVariable)gave.Variables[0]).Data, centile = ((DoubleVariable)gave.Variables[1]).Data;
                    int wrong = Array.FindIndex(can, 0, i => { int j = Array.IndexOf(can, i); return !(Math.Abs(z[j] - sd[i]) < 1e-6); });
                    Check(can.Length > at.Length * 0.9, $"child growth, {choice} with {standard}, {sex}: only {can.Length} of {at.Length} places");
                    Check(wrong < 0, wrong < 0 ? "" : $"child growth, {choice} with {standard}, {sex}, at {at[can[wrong]].ToString("R", inv)}{(weeks == null ? "" : ", born in week " + weeks[can[wrong]])}: z {z[wrong].ToString("R", inv)} for {sd[can[wrong]]}; {can.Where((i, j) => !(Math.Abs(z[j] - sd[i]) < 1e-6)).Count()} of {can.Length} others");
                    Check(can.Select((i, j) => Math.Abs(centile[j] - 100 * Normal(sd[i])) < 1e-4).All(ok => ok), $"child growth, {choice} with {standard}, {sex}: the centiles");
                    looked += can.Length;
                }
        }
        Check(looked > 10000, "child growth: " + looked + " places looked at");

        // The example of the Help, worked out with the authors' own program: BMI, age and sex with the British 1990 reference
        (double Bmi, double Age, string Sex, double Z, string Category)[] example =
        {
            (12.9836, 13.23, "male", -3.92786, "Grade 3 thinness"), (16.6044, 13.45, "male", -.9190669, "Normal wt"), (16.3571, 13.95, "male", -1.251696, "Grade 1 thinness"), (19.3618, 13.66, "female", .0688321, "Normal wt"),
            (19.9865, 13.37, "male", .7128484, "Normal wt"), (23.9573, 13.91, "male", 1.752847, "Overweight"), (25.6782, 13.27, "male", 2.220984, "Overweight"), (18.1122, 13.39, "male", -.0810537, "Normal wt"),
            (18.5931, 13.35, "female", -.168254, "Normal wt"), (31.8787, 13.72, "female", 2.89563, "Obese"), (18.5544, 13.95, "female", -.3408737, "Normal wt"), (21.7519, 13.67, "male", 1.223346, "Normal wt")
        };
        string bmiForAge = questions.OfType<OptionParameter>().First(o => o.Name == "standardisation").Options.Select(o => o.Value).First(v => v.StartsWith("BMI|"));
        DataFrame twelve = Asked(bmiForAge, "uk1990", "year", example.Select(e => e.Bmi).ToArray(), example.Select(e => e.Age).ToArray(), example.Select(e => e.Sex).ToArray(), null);
        double[] given = ((DoubleVariable)twelve.Variables[0]).Data;
        string[] category = ((StringVariable)twelve.Variables[2]).Data;
        for (int i = 0; i < example.Length; i++)
            Check(Math.Abs(given[i] - example[i].Z) < 2e-5 && category[i] == example[i].Category, $"child growth, example {i + 1}: {given[i].ToString("R", inv)} {category[i]} for {example[i].Z.ToString(inv)} {example[i].Category}");

        // The limits of the BMI categories at every half year from 2 to 18 and between: just below a limit is the category below it
        string[] names = { "Grade 3 thinness", "Grade 2 thinness", "Grade 1 thinness", "Normal wt", "Overweight", "Obese" };
        foreach (string sex in new[] { "male", "female" })
        {
            FrameParameter limits = tables.First(t => t.Name == "bmicat-" + sex);
            double[] ages = Numbers(limits, 0);
            List<double> bmi = new(), age = new();
            List<string> right = new();
            for (int row = 0; row < ages.Length; row++)
                for (int limit = 0; limit < 5; limit++)
                {
                    double[] of = Numbers(limits, 2 + 4 * limit);
                    void Add(double at, double value)
                    {
                        bmi.AddRange(new[] { value - 1e-6, value + 1e-6 });
                        age.AddRange(new[] { at, at });
                        right.AddRange(new[] { names[limit], names[limit + 1] });
                    }
                    Add(ages[row], of[row]);
                    // a limit belongs to the category above it
                    bmi.Add(of[row]);
                    age.Add(ages[row]);
                    right.Add(names[limit + 1]);
                    if (row == ages.Length - 1) continue;
                    // half way to the next row: -1/16, 9/16, 9/16 and -1/16 of the four rows around it, or the mean of two at the ends
                    Add(ages[row] + 0.25, row == 0 || row == ages.Length - 2 ? (of[row] + of[row + 1]) / 2 : (9 * (of[row] + of[row + 1]) - of[row - 1] - of[row + 2]) / 16);
                }
            string[] found = ((StringVariable)Asked(bmiForAge, "uk1990", "year", bmi.ToArray(), age.ToArray(), age.Select(_ => sex).ToArray(), null).Variables[2]).Data;
            int off = Enumerable.Range(0, found.Length).FirstOrDefault(i => found[i] != right[i], -1);
            Check(off < 0, off < 0 ? "" : $"child growth, BMI category of {bmi[off].ToString("R", inv)} at {age[off].ToString(inv)}, {sex}: {found[off]} for {right[off]}; {found.Where((f, i) => f != right[i]).Count()} of {found.Length} others");
        }

        // the weeks of pregnancy correct an age, and neither a length nor a height; and a child without a sex has no result
        foreach (string choice in questions.OfType<OptionParameter>().First(o => o.Name == "standardisation").Options.Select(o => o.Value).Where(v => v.Split('|')[1] != "age"))
            foreach (string standard in choice.Split('|')[2].Split(','))
            {
                double[] Weighed(double[] weeks) => ((DoubleVariable)Asked(choice, standard, null, new[] { 12.0, 12.0 }, new[] { 85.0, 85.0 }, new[] { "male", "female" }, weeks).Variables[0]).Data;
                Check(Weighed(null).All(z => z != Constant.MISSING && Math.Abs(z) < 3) && Weighed(null).SequenceEqual(Weighed(new[] { 32.0, 32.0 })), $"child growth, {choice}, {standard}: the weeks of pregnancy must not change it: {Text(Weighed(null))} and {Text(Weighed(new[] { 32.0, 32.0 }))}");
                looked++;
            }
        Check(looked > 0 && ((DoubleVariable)Asked("waist|age|uk1990", "uk1990", "year", new[] { 55.0, 55.0 }, new[] { 8.0, 8.0 }, new[] { "male" }, null).Variables[0]).Data is var ofTwo
            && ofTwo[0] != Constant.MISSING && ofTwo.Skip(1).All(z => z == Constant.MISSING), "child growth, a child without a sex has no result");

        // the ends of the tables in other units, and just outside them
        double[] Z(string choice, string standard, string unit, params double[] at) => ((DoubleVariable)Asked(choice, standard, unit, at.Select(_ => 60.0).ToArray(), at, at.Select(_ => "male").ToArray(), null).Variables[0]).Data;
        Check(Z("waist|age|uk1990", "uk1990", "month", 35, 36, 204, 205).Select(v => v == Constant.MISSING).SequenceEqual(new[] { true, false, false, true })
            && Z("body-fat|age|uk1990", "uk1990", "month", 56, 57, 238, 239).Select(v => v == Constant.MISSING).SequenceEqual(new[] { true, false, false, true }), "child growth, the ends of the tables in months");
    }

    private static double Normal(double z)
    {
        // the integral of the density from 0 by Simpson's rule
        const int parts = 2000;
        double h = z / parts, sum = 0;
        for (int i = 0; i <= parts; i++) sum += (i == 0 || i == parts ? 1 : i % 2 == 1 ? 4 : 2) * Math.Exp(-0.5 * i * h * i * h);
        return 0.5 + sum * h / 3 / Math.Sqrt(2 * Math.PI);
    }

    // the windows themselves, not shown
    private static void Windows()
    {
        const BindingFlags inside = BindingFlags.Instance | BindingFlags.NonPublic;
        static T Find<T>(Control parent, string name) where T : Control => (T)parent.Controls.Find(name, true).Single();

        DataFrame score = new(new DoubleVariable(new[] { 2.3, 3.1, 3.2, 1.9, 4.2, 5.0, 1.1 }, "Score")), people = new();
        people.Variables.Add(new DoubleVariable(new double[] { 1, 1, 1, 2, 2, 2, 2 }, "Sex"));
        people.Variables.Add(new DoubleVariable(new[] { 23, 33, Constant.MISSING, 21, 43, 39 }, "Age"));
        using ctlExtraction extraction = new(new ExtractionOptions { Title = "Score", IdentifierNames = "X1: Sex", DataFrame = score, IdentifiersFrame = people });
        string Extracted(string rule, bool inPlace)
        {
            Find<TextBox>(extraction, "txtExpression").Text = rule;
            Find<CheckBox>(extraction, "chkKeepRowPositions").Checked = inPlace;
            ParameterBag bag = new();
            Control wrong = extraction.Fill(bag, true);
            if (wrong != null) return "refused at " + wrong.Name;
            DoubleVariable column = (DoubleVariable)bag["extracted"].AsDataFrame.Variables[0];
            return column.Title + ": " + string.Join(" ", column.Data.Select(v => v == Constant.MISSING ? "*" : v.ToString("R", inv)));
        }
        Check(Extracted("X1=2 AND X2>30", false) == "Score {Sex=2 AND Age>30}: 4.2 5", "the example of the Help: " + Extracted("X1=2 AND X2>30", false));
        Check(Extracted("X1=2 AND X2>30", true) == "Score {Sex=2 AND Age>30}: * * * * 4.2 5 *", "the example in place: " + Extracted("X1=2 AND X2>30", true));
        Check(Extracted("X2<50", false) == "Score {Age<50}: 2.3 3.1 1.9 4.2 5", "blank ages: " + Extracted("X2<50", false));
        Find<TextBox>(extraction, "txtExpression").Text = "X2<50";
        typeof(ctlExtraction).GetMethod("cmdCount_Click", inside).Invoke(extraction, new object[] { null, EventArgs.Empty });
        string said = Find<Label>(extraction, "lblMessage").Text;
        Check(said == "5 data points out of 7 match your expression. 2 are left out for blank identifiers.", said);

        // several columns: the values for which the rule holds are replaced, all others are kept (the other example of the Help)
        DataFrame rats = new(new DoubleVariable(new double[] { 67, 72, 81, 56, -7, 121, 44 }, "Drug"));
        rats.Variables.Add(new DoubleVariable(new[] { 72, 88, -9, 66, 91.5, Constant.MISSING }, "Placebo"));
        using ctlFindAndReplaceData replacing = new(new ExtractionOptions { DataFrame = rats });
        string Replaced(string rule, string replacement)
        {
            Find<TextBox>(replacing, "txtExpression").Text = rule;
            Find<TextBox>(replacing, "txtReplace").Text = replacement;
            ParameterBag bag = new();
            Control wrong = replacing.Fill(bag, true);
            if (wrong != null) return "refused at " + wrong.Name;
            return string.Join("; ", bag["extracted"].AsDataFrame.Variables.Select(v => v.Title + ": " + string.Join(" ", ((VariantVariable)v).Data.Select(d => Convert.ToString(d, inv) is { Length: > 0 } text ? text : "*"))));
        }
        foreach (var (rule, replacement, right) in new[]
        {
            ("X<0", "\"\"", "Drug: 67 72 81 56 * 121 44; Placebo: 72 88 * 66 91.5 *"),
            ("X<0", "0", "Drug: 67 72 81 56 0 121 44; Placebo: 72 88 0 66 91.5 *"),
            ("X>=91.5", "X+100", "Drug: 67 72 81 56 -7 221 44; Placebo: 72 88 -9 66 191.5 *"),
            ("X=56 OR X=66", "\"low\"", "Drug: 67 72 81 low -7 121 44; Placebo: 72 88 -9 low 91.5 *"),
            ("X>1000", "0", "Drug: 67 72 81 56 -7 121 44; Placebo: 72 88 -9 66 91.5 *"),
            ("", "0", "refused at txtExpression"), ("X<0", "", "refused at txtReplace")
        })
            Check(Replaced(rule, replacement) == right, "values replaced, " + rule + " by " + replacement + ": " + Replaced(rule, replacement));

        // text to numbers: codes of one's own, with decimals, and a top row that is no heading
        StringVariable words = new(new[] { "TB", "TA", "", "TB", "*", "TC" }, "TA") { Origin = new WorksheetOrigin("", "Data", 0, 0, 7, StatsDirect.Utilities.DataAcquisitionMode.Text, true, false, 1) };
        ParameterBag chosen = new(); chosen.AddInput("data", new DataFrame(words));
        using ctlTextToNumbers coding = new(chosen);
        string Coded(bool heading, params string[] codes)
        {
            Find<CheckBox>(coding, "chkIgnoreTitle").Checked = heading;
            DataGridView grid = Find<DataGridView>(coding, "gridNumbers");
            for (int i = 0; i < codes.Length; i++) grid.Rows[i].Cells[1].Value = codes[i];
            ParameterBag bag = new();
            if (coding.Fill(bag, true) != null) return "refused";
            DoubleVariable column = (DoubleVariable)bag["output"].AsDataFrame.Variables[0];
            return (column.Title ?? "no heading") + ": " + string.Join(" ", column.Data.Take(column.Length).Select(v => v == Constant.MISSING ? "*" : v.ToString("R", inv)));
        }
        Check(Coded(true) == "TA: 1 2 * 1 * 3", "text to numbers: " + Coded(true));
        Check(Coded(false) == "no heading: 1 2 1 * 2 * 3", "text to numbers, the top row as data: " + Coded(false));
        Check(Coded(true, "0.5", "1.5", "") == "TA: 0.5 1.5 * 0.5 * *", "text to numbers with codes of one's own: " + Coded(true, "0.5", "1.5", ""));

        double[] Grouped(double[] readings, string choice, Action<Form> set, Action<Form> then = null) => GroupedTwice(readings, choice, set, then, out double[] _);
        double[] GroupedTwice(double[] readings, string choice, Action<Form> set, Action<Form> then, out double[] before)
        {
            CategoriseOptions options = new() { Data = new DoubleVariable(readings, "x"), PassX = new double[readings.Length], Title = "x" };
            using frmCategorise form = new(options);
            typeof(frmCategorise).GetMethod("FillFormFromOptions", inside).Invoke(form, null);
            Find<RadioButton>(form, choice).Checked = true;
            set(form);
            typeof(frmCategorise).GetMethod("CalculateGroups", inside).Invoke(form, null);
            before = options.PassX.ToArray();
            then?.Invoke(form);
            return options.PassX;
        }
        // readings at every limit from 150 by 0.2, each on the upper limit of its own class
        double[] height = Enumerable.Range(0, 61).Select(i => double.Parse((150m + i * 0.2m).ToString(inv), inv)).ToArray();
        double[] classes = Grouped(height, "rdoUserDefined", form =>
        {
            Find<TextBox>(form, "txtMinimum").Text = 150.0.ToString();
            Find<TextBox>(form, "txtIntervals").Text = "61";
            Find<TextBox>(form, "txtInterval").Text = 0.2.ToString();
        });
        Check(classes.Select((c, i) => c == Math.Max(1, i)).All(ok => ok), "classes from 150 by 0.2: " + Text(classes));
        // two times that are a millisecond apart, 45000 and the next one, by a day from 44999
        double[] days = Grouped(new[] { 45000, 45000.0000000116, 45001 }, "rdoUserDefined", form =>
        {
            Find<TextBox>(form, "txtMinimum").Text = "44999";
            Find<TextBox>(form, "txtIntervals").Text = "2";
            Find<TextBox>(form, "txtInterval").Text = "1";
        });
        Check(Text(days) == "1 2 2", "days with a time: " + Text(days));
        // ages in whole years: the groups start at their limits, as their names say, and a limit that was changed keeps that
        double[] ages = Enumerable.Range(0, 101).Select(v => (double)v).ToArray();
        foreach (var (choice, limits) in new[]
        {
            ("rdoAge15By5", Enumerable.Range(3, 15).Select(v => 5.0 * v).ToArray()),
            ("rdoAge15By10", Enumerable.Range(0, 8).Select(v => 15.0 + 10 * v).ToArray()),
            ("rdoAge1By5", new[] { 1.0 }.Concat(Enumerable.Range(1, 17).Select(v => 5.0 * v)).ToArray()),
            ("rdoAge6Groups", new double[] { 1, 5, 15, 35, 65, 75 })
        })
        {
            string names = null, counts = null, again = null;
            GroupedTwice(ages, choice, _ => { }, form =>
            {
                DataGridView grid = Find<DataGridView>(form, "gridCutoffs");
                string Column(int c) => string.Join(" | ", grid.Rows.Cast<DataGridViewRow>().Where(r => r.Cells[0].Value != null).Select(r => r.Cells[c].Value));
                names = Column(0); counts = Column(1);
                grid.Rows[0].Cells[0].Value = "< 2";
                typeof(frmCategorise).GetMethod("CalculateCounts", inside).Invoke(form, null);
                again = grid.Rows[0].Cells[0].Value + " " + grid.Rows[0].Cells[1].Value;
            }, out double[] before);
            string rightNames = string.Join(" | ", Enumerable.Range(0, limits.Length + 1).Select(i => i == 0 ? "< " + limits[0] : i == limits.Length ? ">= " + limits[^1] : ">= " + limits[i - 1] + "; < " + limits[i]));
            string rightCounts = string.Join(" | ", Enumerable.Range(0, limits.Length + 1).Select(i => ages.Count(v => (i == 0 || v >= limits[i - 1]) && (i == limits.Length || v < limits[i]))));
            Check(before.Select((g, i) => g == 1 + limits.Count(l => ages[i] >= l)).All(ok => ok) && names == rightNames && counts == rightCounts && again == "< 2 2",
                "groups of age, " + choice + ": " + names + ", with " + counts + "; from 2: " + again);
        }
        // the example of the Help: 298 readings of IgM
        double[] igm = new[] { (0.1, 3), (0.2, 7), (0.3, 19), (0.4, 27), (0.5, 32), (0.6, 35), (0.7, 38), (0.8, 38), (0.9, 22), (1.0, 16), (1.1, 16), (1.2, 6), (1.3, 7), (1.4, 9), (1.5, 6),
            (1.6, 2), (1.7, 3), (1.8, 3), (2.0, 3), (2.1, 2), (2.2, 1), (2.5, 1), (2.7, 1), (4.5, 1) }.SelectMany(p => Enumerable.Repeat(p.Item1, p.Item2)).ToArray();
        string Sizes(double[] groups) => string.Join(" ", groups.GroupBy(g => g).OrderBy(g => g.Key).Select(g => g.Key + ":" + g.Count()));
        string quarters = Sizes(Grouped(igm, "rdoQuartiles", _ => { })), halves = Sizes(Grouped(igm, "rdoUserDefined", form =>
        {
            Find<TextBox>(form, "txtMinimum").Text = "0"; Find<TextBox>(form, "txtIntervals").Text = "10"; Find<TextBox>(form, "txtInterval").Text = 0.5.ToString();
        }));
        Check(igm.Length == 298 && quarters == "1:88 2:73 3:76 4:61" && halves == "1:88 2:149 3:44 4:11 5:4 6:1 9:1", "IgM in quartiles " + quarters + ", in steps of 0.5 " + halves);

        double[] tenths = Grouped(Enumerable.Range(1, 90).Select(v => (double)v).ToArray(), "rdoDeciles", form => Find<RadioButton>(form, "rdoCentileMethod1").Checked = true);
        Check(tenths.GroupBy(c => c).Count() == 10 && tenths.GroupBy(c => c).All(g => g.Count() == 9), "ninety readings in tenths: " + string.Join(" ", tenths.GroupBy(c => c).Select(g => g.Count())));
    }
}

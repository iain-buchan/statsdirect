using System;
using System.Linq;
using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.Utilities;

/// <summary>Descriptive statistics of the readings as supplied to the numerical routines.</summary>
internal static class SummaryReadings
{
    public static void Run(Action<bool, string> check)
    {
        Summary Measure(double[] x, double[] weights = null)
        {
            Summary result = new() { CentileType = 1 };
            bool ok = weights == null
                ? result.FullSummaryFromX(x, x.Length, "Reading", .95, 5, 95, 1)
                : result.FullSummary(x, weights, 0, x.Length, .95, 5, 95, Constant.MISSING, out _);
            check(ok && result.ValidData == x.Length && result.MissingData == 0, $"Summary kept all {x.Length} readings");
            return result;
        }

        // Allow one last place for rounding the variance before taking its square root.
        void Spread(Summary result, double expected, string label) =>
            check(result.SD >= Math.BitDecrement(expected) && result.SD <= Math.BitIncrement(expected),
                  $"{label} sample SD {result.SD:R}, expected {expected:R}");

        // With m ones between h and -h, the sample variance is
        // (2 h² + 2 m / (m + 2)) / (m + 1). With weights 1, 2, 1 scaled
        // to sum to three, it is 3 h² / 4 + 3 / 8. The roots below were
        // evaluated to 90 decimal digits before conversion to double.
        foreach (var (size, longSD, weightedSD) in new[]
        {
            (1e15, 19996001199600.14, 866025403784438.6),
            (1e16, 199960011996001.4, 8660254037844386.0)
        })
        foreach (double h in new[] { size, -size })
        {
            foreach (int count in new[] { 1, 5001 })
            {
                double[] x = [h, .. Enumerable.Repeat(1d, count), -h];
                Summary result = Measure(x);
                string label = $"Cancellation from {h} to {-h} with {x.Length} readings";
                check(result.Sum == count && result.Mean == (double)count / x.Length && result.Median == 1,
                      $"{label} sum {result.Sum:R}, mean {result.Mean:R}, median {result.Median:R}");
                Spread(result, count == 1 ? size : longSD, label);
            }
            Summary weighted = Measure([h, 1, -h], [1, 2, 1]);
            check(weighted.SumOfWeights == 4 && weighted.Mean == .5 && weighted.Median == 1,
                  $"Weighted cancellation at {h} gave mean {weighted.Mean:R} and median {weighted.Median:R}");
            Spread(weighted, weightedSD, $"Weighted cancellation at {h}");
        }

        foreach (bool reverse in new[] { false, true })
        {
            double[] Order(params double[] x) => reverse ? x.Reverse().ToArray() : x;
            string order = reverse ? "reversed" : "forward";
            // The exact third product is -9,999,999,999,999,999. Merely
            // summing rounded products would leave one instead of two.
            Summary product = Measure(Order(1e16, 1, -3333333333333333d), Order(1, 1, 3));
            check(product.SumOfWeights == 5 && product.Mean == 2d / 5, $"Weighted product {order} gave mean {product.Mean:R}");

            foreach (double origin in new[] { 0d, 46000d, -46000d })
            {
                double step = Math.ScaleB(1, -24);
                Summary clock = Measure(Order(origin, origin + step, origin + 2 * step, origin + 3 * step));
                check(clock.Mean == origin + 1.5 * step && clock.Median == clock.Mean && clock.Range == 3 * step,
                      $"Clock {origin} {order} lost a reading");
                Spread(clock, Math.Sqrt(5d / 3) * step, $"Clock {origin} {order}");
            }
            foreach (double first in new[] { 1d, 46000d })
            {
                double next = Math.BitIncrement(first), gap = next - first;
                Summary pair = Measure(Order(first, next));
                check(pair.Mean == first && pair.Median == first && pair.Range == gap && pair.Variance == gap * gap / 2,
                      $"Adjacent readings at {first} {order} have variance {pair.Variance:R}");
                Spread(pair, Math.Sqrt(.5) * gap, $"Adjacent readings at {first} {order}");
            }
            foreach (double unit in new[] { Math.ScaleB(1, -56), -Math.ScaleB(1, -56) })
            {
                Summary small = Measure(Order(unit, 2 * unit, 4 * unit));
                check(small.Sum == 7 * unit && small.Mean == 7 * unit / 3 && small.Median == 2 * unit,
                      $"Small readings {unit:R} {order} gave mean {small.Mean:R}");
                Spread(small, Math.Sqrt(7d / 3) * Math.Abs(unit), $"Small readings {unit:R} {order}");
            }
        }

        foreach ((double value, double[] w) in new (double, double[])[]
        {
            (.3, [.1, 1.3]), (.7, [.2, 1.9]),
            (.7, [1, 2.4, 2, 1.1, 1.4, .4, 2.1, 2.2, 1.5, .8, .6, 1.5, 1.6, 1.5, 1.2, 1.6, .6, .1, .2, 1.8, 2.2, 2.4])
        })
        {
            Summary constant = Measure(Enumerable.Repeat(value, w.Length).ToArray(), w);
            check(constant.Mean == value && constant.Variance == 0 && constant.SD == 0 && constant.SEM == 0 &&
                  constant.Skewness == Constant.MISSING && constant.Kurtosis == Constant.MISSING,
                  $"Constant {value} with {w.Length} weights has no spread");
        }

        var acquire = typeof(Rounding).GetMethod("SummaryReadings", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        double[] Read(params double[] x) => (double[])acquire.Invoke(null, [x, null])!;
        double[] Calculated(double[] x, Dictionary<int, double> targets) => (double[])acquire.Invoke(null, [x, targets])!;
        foreach (double[] x in new double[][]
        {
            [9.00000000000001, 9], [8.99999999999999, 9.00000000000001],
            [Math.BitDecrement(1d), Math.BitIncrement(1d)],
            [46000, Math.BitIncrement(46000)], [Math.ScaleB(1, -54), Math.ScaleB(1, -55), Math.ScaleB(1, -56)]
        })
        {
            var expected = x.ToArray();
            check(Read(x).SequenceEqual(expected) && Read(x.Reverse().ToArray()).SequenceEqual(expected.Reverse()),
                  "Summary acquisition preserves distinct measurements in both orders");
        }
        foreach (double anchor in new double[] { 9, 1, 8, 10, .1, 65, 100, 1e6, 46000 })
        foreach ((int lo, int hi) in new[] { (-6, 6), (-5, 5), (-7, 7), (-8, 8), (-9, 9), (-15, 15), (-12, 12), (5, 6), (7, 8), (8, 9), (6, 7), (4, 5) })
        {
            double step = Math.BitIncrement(anchor) - anchor;
            double a = anchor + lo * step, b = anchor + hi * step;
            check(Read(a, b).SequenceEqual(new[] { a, b }) && Read(b, a).SequenceEqual(new[] { b, a }) &&
                  Read(a, b, -1, 2).SequenceEqual(new[] { a, b, -1, 2 }),
                  $"Preserve distinct neighbours {lo}, {hi} of {anchor:R}, alone and in a mixed column");
            Summary measured = Measure(Read(a, b));
            check(measured.Range == b - a, $"Retain the measured range at {anchor:R}");
            Spread(measured, (b - a) / Math.Sqrt(2), $"Neighbour pair at {anchor:R}");
        }
        double u = Math.BitIncrement(.2) - .2;
        double[] mixed = [.2 - 5 * u, .2 + 5 * u, 52.3 - 52.1];
        check(Read(mixed).SequenceEqual(mixed), "A distant subtraction does not mask a close pair");
        check(Calculated([52.3 - 52.1, 5.3 - 4.1], new() { [0] = .2, [1] = 1.2 }).SequenceEqual(new[] { .2, 1.2 }),
            "Calculated tenths retain their decimal precision");
        foreach (double anchor in new double[] { 1, 9, 100, 46000, .1, 1e6 })
        foreach ((int lo, int hi) in new[] { (8, 16), (-8, 16), (16, 24), (16, 32), (8, 24) })
        {
            double step = Math.BitIncrement(anchor) - anchor;
            double a = anchor + lo * step, b = anchor + hi * step;
            foreach (double[] pair in new[] { new[] { a, b }, new[] { b, a } })
            {
                var measured = Measure(Read(pair));
                check(measured.Range == b - a, $"Coarse pair at {anchor:R}, {lo} to {hi} retains its range");
                Spread(measured, (b - a) / Math.Sqrt(2), "Coarse measured pair");
                double[] sample = [.. pair, .. pair, .. pair, anchor + 64 * step];
                check(Read(sample).SequenceEqual(sample) && Measure(Read(sample)).Range == anchor + 64 * step - a,
                    "Repeated coarse readings retain the full observed spread");
            }
        }
        double smaller = 16.1 - 15.1, larger = 32.2 - 31.2;
        double[] repeated = [smaller, larger, smaller, larger];
        var recovered = Calculated(repeated, new() { [0] = 1, [1] = 1 });
        check(recovered.SequenceEqual(new[] { 1d, 1d, smaller, larger }) && repeated[0] == smaller &&
              repeated[1] == larger, "Identical bits require separate evidence at each row");
        foreach (int power in new[] { -34, -54, -80, -400 })
        foreach (int sign in new[] { -1, 1 })
        {
            double weight = Math.ScaleB(sign, power);
            check(Read(4, weight, 5)[1] == weight, $"Preserve weight {weight:R} for validation");
        }
        foreach (double m in new[] { Math.ScaleB(1d, 48), 1e10 })
            check(Measure([5 * m, 1, -4 * m], [4, 1, 5]).Mean == .1, "Analytic weights are normalised after taking the mean");
        check(Measure([9, 9]).GeometricMean == 9, "Geometric mean of a constant is exact");
        bool unrepresentable = false;
        try { Measure([1e200, 0], [1e-200, 1e200]); }
        catch (TemplateOperationCancelledException) { unrepresentable = true; }
        check(unrepresentable, "Do not silently drop a weight which underflows after scaling");

        // The sum is out of range but the midpoint and the mean are finite.
        Summary large = Measure([1e308, 1e308]);
        check(large.Mean == 1e308 && large.Median == 1e308 && large.SD == 0, "Two equal large readings retain their centre and have no spread");

        // Omission and negative-weight refusal belong to the report entry point.
        // The middle observation contributes exactly 1 to the numerator.
        double tiny = Math.ScaleB(1, -54);
        check(WeightedMean(tiny) == 1.5 && WeightedMean(0) == 1, "Only the zero weight omits the middle observation");
        bool refused = false;
        try { WeightedMean(-tiny); }
        catch (TemplateOperationCancelledException e) when (e.Message.Contains("negative", StringComparison.OrdinalIgnoreCase)) { refused = true; }
        check(refused, "A negative weight remains invalid however small it is");
    }

    private static double WeightedMean(double middleWeight)
    {
        ParameterBag bag = new();
        bag.AddInput("data", new DataFrame(new DoubleVariable([1, Math.ScaleB(1, 54), 1], "Reading")));
        bag.AddInput("weights", new DataFrame(new DoubleVariable([1, middleWeight, 1], "Weight")));
        bag.AddInput("gamma", .95);
        bag.AddInput("report-udca", .05);
        bag.AddInput("report-udcb", .95);
        bag.AddInput("report-centile-type", "1");
        foreach (string option in new[] { "valid-data", "missing-data", "sum", "mean", "variance", "sd", "variance-coeff", "sem",
            "u95cl", "l95cl", "geometric-mean", "skewness", "kurtosis", "maximum", "uq", "median", "lq", "iqr", "minimum", "range", "udc" })
            bag.AddInput("report-" + option, option == "mean");
        bag.AddInput("output-to-frame", true);
        DataFrame frame = Describe.RptWeightedUnivariateSummary(bag).ParameterBag["output"].AsDataFrame;
        return ((DoubleVariable)frame.Variables[1]).Data[0];
    }
}

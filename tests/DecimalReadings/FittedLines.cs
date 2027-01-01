using System.Reflection;
using System.Xml.Linq;
using StatsDirect.Builtins;
using StatsDirect.Charting;
using StatsDirect.Data;
using StatsDirect.Templates;

/// <summary>
/// Every fitted line and curve is drawn over all of the data. Its places were once found by adding a step again and again: the rounding of the sum could leave out the last one,
/// and the line then ended one step short. A line that went below or above the readings was cut off at the edge of the plot.
/// </summary>
internal static class FittedLines
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private static ParameterBag Readings(double[] x, double[] y, string confidence)
    {
        DataFrame xs = new(), ys = new();
        xs.Variables.Add(new DoubleVariable(x, "x"));
        ys.Variables.Add(new DoubleVariable(y, "y"));
        return new() { ["x"] = FilledParameterFactory.Input(xs), ["y"] = FilledParameterFactory.Input(ys), [confidence] = FilledParameterFactory.Input(.95) };
    }

    public static void Run(Action<bool, string> check)
    {
        ICanvasFactory factory = (ICanvasFactory)Activator.CreateInstance(typeof(ChartDefinition).Assembly.GetType("StatsDirect.Charting.SvgCanvasFactory", true), true);
        string folder = Environment.GetEnvironmentVariable("STATSDIRECT_PICTURES");

        // The ends of the lines of one colour, beside the places of the first and the last reading
        void Look(string name, ChartDefinition chart, double first, double last, params ColorDescriptor[] colours)
        {
            using IChartRenderer renderer = ChartRendererFactory.ChartRendererFor(chart, factory);
            renderer.Plot(null, false);
            using Stream image = renderer.Canvas.DetachAndReturnImageStream();
            XElement picture = XElement.Load(image);
            if (folder != null) picture.Save(Path.Combine(folder, string.Concat(name.Select(c => char.IsLetterOrDigit(c) ? c : '-')) + ".svg"));
            MethodInfo place = null;
            for (Type type = renderer.GetType(); place == null; type = type.BaseType) place = type.GetMethod("ToCanvasX", Any, [typeof(double)]);
            double from = (double)place.Invoke(renderer, [first]), to = (double)place.Invoke(renderer, [last]);
            foreach (ColorDescriptor colour in colours)
            {
                string stroke = $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";
                // the axes and their marks are black as well, but go straight across or up
                double[] ends = picture.Descendants().Where(e => e.Name.LocalName == "line" && ((string)e.Attribute("style")).Contains(stroke)
                        && (colour != ColorDescriptor.Black || (double)e.Attribute("x1") != (double)e.Attribute("x2") && (double)e.Attribute("y1") != (double)e.Attribute("y2")))
                    .SelectMany(e => new[] { (double)e.Attribute("x1"), (double)e.Attribute("x2") }).ToArray();
                if (chart.ChartType == ChartType.Logit && colour == ColorDescriptor.Magenta)
                {
                    // One limit can reach the first observation and the other the last, with both curves cut short.
                    bool BothAt(double x) => ends.Chunk(2).Count(pair => Math.Min(pair[0], pair[1]) <= x && x < Math.Max(pair[0], pair[1])) >= 2;
                    check(BothAt(from + .01) && BothAt(to - .01), $"{name} shows both confidence limits at the first and last doses");
                }
                check(ends.Length > 0 && ends.Min() <= from + .01 && ends.Max() >= to - .01,
                    $"{name}: the {stroke} line goes from {(ends.Length > 0 ? ends.Min() : 0):F2} to {(ends.Length > 0 ? ends.Max() : 0):F2}, the readings from {from:F2} to {to:F2}");
            }
        }

        // When the observed response spans only 40% to 60%, both fitted models extend beyond it.
        foreach (bool probit in new[] { true, false })
            foreach (bool logDose in new[] { false, true })
            {
                DataFrame Column(string name, double[] values)
                {
                    DataFrame frame = new();
                    frame.Variables.Add(new DoubleVariable(values, name));
                    return frame;
                }
                double[] doses = Enumerable.Range(1, 8).Select(i => logDose ? Math.Pow(2, i) : (double)i).ToArray();
                ParameterBag input = new()
                {
                    ["dose"] = FilledParameterFactory.Input(Column("Dose", doses)),
                    ["subjects"] = FilledParameterFactory.Input(Column("Subjects", Enumerable.Repeat(100.0, 8).ToArray())),
                    ["responders"] = FilledParameterFactory.Input(Column("Responses", [40, 40, 40, 40, 60, 60, 60, 60])),
                    ["conf"] = FilledParameterFactory.Input(.95),
                    ["calc-log10-doses"] = FilledParameterFactory.Input(logDose),
                    ["nc"] = FilledParameterFactory.Input(0),
                    ["qld"] = FilledParameterFactory.Input(90.0)
                };
                StepOutput fit = probit ? Regress.RptProbit(input) : Regress.RptLogit(input);
                ChartDefinition chart = (ChartDefinition)Regress.PlotProbit(fit.ParameterBag).ParameterBag["chart"].AsObject;
                Look($"Narrow {(probit ? "probit" : "logit")} responses, log dose {logDose}", chart, doses.First(), doses.Last(), ColorDescriptor.Green, ColorDescriptor.Magenta);
            }

        // Even when there are fewer representable values than preferred
        // ticks, the labeler must choose separate positions on both axes.
        foreach (double low in new[] { 46000d, 1e12, -1e14 })
        foreach (int steps in new[] { 1, 2, 3, 10 })
        foreach (bool vertical in new[] { false, true })
        {
            double high = low + steps * (Math.BitIncrement(low) - low);
            Layout.Range range = new(low, high);
            var axis = new Layout.AxisLayout(vertical, range, range, null, new System.Drawing.RectangleF(0, 0, 1100, 800)).LayoutAxis(null);
            check(axis != null && axis.Labels.Count >= 2 &&
                axis.Labels.Select(p => (double)p.Item1).Distinct().Count() == axis.Labels.Count &&
                axis.Labels.Select(p => p.Item2).Distinct().Count() == axis.Labels.Count,
                $"Distinct labels and positions over {steps} binary steps at {low:R}, vertical {vertical}");
        }


        // A small spread at a large baseline must retain every visible
        // position. Multiplying the full value before translating to the
        // axis formerly overlaid adjacent observations at 10^12.
        foreach ((double level, double step) in new[] { (1e14, 1d), (-1e14, 1d), (46000d, Math.ScaleB(1, -24)), (1e12, 1d / 8192) })
        {
            double[] predictor = Enumerable.Range(1, 10).Select(i => level + i * step).ToArray();
            double[] response = Enumerable.Range(1, 10).Select(i => i == 5 ? i + .5 : i).ToArray();
            ChartDefinition xy = ChartRendererFactory.PrepForLater(ChartType.LinearRegression,
                new LinearRegressionOptions { Slope = 1 / step, Intercept = -level / step, FullWidth = true, XAxisTitle = "x", YAxisTitle = "y" },
                new DoubleSeries(predictor, "x"), new DoubleSeries(response, "y"));
            void CheckMarks(ChartDefinition definition, string coordinate)
            {
                using IChartRenderer renderer = ChartRendererFactory.ChartRendererFor(definition, factory);
                renderer.Plot(null, false);
                using Stream image = renderer.Canvas.DetachAndReturnImageStream();
                XElement picture = XElement.Load(image);
                double[] marks = picture.Descendants().Where(e => e.Name.LocalName == "ellipse")
                    .Select(e => (double)e.Attribute(coordinate)).Order().ToArray();
                check(marks.Length == predictor.Length && marks[1] > marks[0] && marks.Select((v, i) =>
                    Math.Abs(v - (marks[0] + i * (marks[^1] - marks[0]) / (marks.Length - 1)))).Max() < .01,
                    $"Evenly spaced points on the {coordinate} axis at {level:R}, step {step:R}, {definition.ChartType}");
            }
            CheckMarks(xy, "cx");
            CheckMarks((ChartDefinition)Regress.PlotSeCi(Readings(predictor, response, "reggamma")).ParameterBag["chart"].AsObject, "cx");
            CheckMarks((ChartDefinition)Regress.PlotPredictionInterval(Readings(predictor, response, "gamma")).ParameterBag["chart"].AsObject, "cx");
            CheckMarks((ChartDefinition)Regress.PlotResidualsSimple(Readings(predictor, response, "gamma")).ParameterBag["residualsVsPredictor"].AsObject, "cx");
            CheckMarks(ChartRendererFactory.PrepForLater(ChartType.LinearRegression,
                new LinearRegressionOptions { Slope = step, Intercept = level, FullWidth = true, XAxisTitle = "x", YAxisTitle = "y" },
                new DoubleSeries(response, "x"), new DoubleSeries(predictor, "y")), "cy");
        }


        // The readings of Longley (1967): price deflator and employment
        double[] prices = [83, 88.5, 88.2, 89.5, 96.2, 98.1, 99, 100, 101.2, 104.6, 108.4, 110.8, 112.6, 114.2, 115.7, 116.9];
        double[] employed = [60323, 61122, 60171, 61187, 63221, 63639, 64989, 63761, 66019, 67857, 68169, 66513, 68655, 69564, 69331, 70551];
        List<(string, double[], double[])> sets = [("Longley", prices, employed)];
        foreach (double start in new[] { 0, .1, 1.7, 1234.5, -7.3 })
            foreach (double width in new[] { .3, 1, 7, 33.9, 1e4 })
            {
                double[] x = Enumerable.Range(0, 12).Select(i => start + width * i / 11).ToArray();
                sets.Add(($"x from {start} over {width}", x, x.Select((v, i) => 5 + 3 * (v - start) / width + (i % 3 - 1) * .4).ToArray()));
            }

        ColorDescriptor green = ColorDescriptor.Green, magenta = ColorDescriptor.Magenta, black = ColorDescriptor.Black;
        foreach ((string set, double[] x, double[] y) in sets)
        {
            double first = x.Min(), last = x.Max(), mean = x.Average(), up = y.Average();
            double slope = x.Zip(y, (a, b) => (a - mean) * (b - up)).Sum() / x.Sum(a => (a - mean) * (a - mean)), intercept = up - slope * mean;
            ChartDefinition Chart(ChartType type, ChartOptions options, double[] ys) => ChartRendererFactory.PrepForLater(type, options, new DoubleSeries(x, "x"), new DoubleSeries(ys, "y"));
            foreach (bool fullWidth in new[] { false, true })
                Look($"Straight line, {(fullWidth ? "over the axis" : "over the readings")}, {set}",
                    Chart(ChartType.LinearRegression, new LinearRegressionOptions { Slope = slope, Intercept = intercept, FullWidth = fullWidth, XAxisTitle = "x", YAxisTitle = "y" }, y), first, last, green);
            Look($"Line with the interval of the mean, {set}", (ChartDefinition)Regress.PlotSeCi(Readings(x, y, "reggamma")).ParameterBag["chart"].AsObject, first, last, green, magenta, black);
            Look($"Line with the prediction interval, {set}", (ChartDefinition)Regress.PlotPredictionInterval(Readings(x, y, "gamma")).ParameterBag["chart"].AsObject, first, last, green, black);

            // Readings near a curve, some above it at one end and below it at the other
            void Curve(string name, int model, double a, double b, Func<double, double> value) =>
                Look($"{name}, {set}", Chart(ChartType.LinearizedEstimation, new LinearizedEstimationOptions("", model, a, b, "x", "y"),
                    x.Select(v => value(v) * (v == first || v == last ? .95 : 1)).ToArray()), first, last, black);
            double rate = Math.Log(2) / (last - first), scale = Math.Exp(-rate * first);
            if (Math.Abs(rate * first) < 300)   // within the range of double precision
            {
                Curve("Exponential curve", 0, scale, rate, v => scale * Math.Exp(rate * v));
                Curve("Falling exponential curve", 0, 1 / scale, -rate, v => Math.Exp(-rate * v) / scale);
            }
            if (first > 0)
            {
                Curve("Geometric curve", 1, 2, 1.5, v => 2 * Math.Pow(v, 1.5));
                Curve("Falling geometric curve", 1, 2, -.7, v => 2 * Math.Pow(v, -.7));
                Curve("Hyperbolic curve", 2, last, 1, v => v / (last + v));
            }
            double squares = x.Sum(v => (v - mean) * (v - mean)), left = x.Zip(y, (v, w) => Math.Pow(w - intercept - slope * v, 2)).Sum();
            double[,] inverse = { { 0, 0, 0 }, { 0, 1.0 / x.Length + mean * mean / squares, -mean / squares }, { 0, -mean / squares, 1 / squares } };
            foreach (int mode in new[] { 0, 1, 2 })
                Look($"Polynomial with interval {mode}, {set}", Chart(ChartType.PolynomialRegression, new PolynomialRegressionOptions("", mode, inverse, [0, intercept, slope], left, x.Length, 2, .95, "x", "y"), y),
                    first, last, mode == 0 ? [green] : [green, black]);
            foreach (bool log in new[] { false, true })
                if (!log || first > 0)
                {
                    double At(double v) => log ? Math.Log10(v) : v;
                    double b = 2 / (At(last) - At(first)), a = -b * (At(last) + At(first)) / 2;
                    Look($"Probit curve{(log ? " on log dose" : "")}, {set}", Chart(ChartType.Logit, new LogitOptions("", 1, 1.96, 100, 100 * Math.Pow(At(last) - At(first), 2), a, b, "x", "y", log),
                        x.Select(v => 1 / (1 + Math.Exp(-a - b * At(v)))).ToArray()), first, last, green, magenta);
                }
        }
    }
}

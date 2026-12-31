using System.Globalization;
using System.Reflection;
using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Templates;

/// <summary>
/// The commands that write new columns into the worksheet, each against its own formula as its label and the Help give it. No R script goes with
/// them, so that nothing else compares their figures.
/// </summary>
internal static class Worksheet
{
    private const double None = double.MinValue;
    private static readonly CultureInfo inv = CultureInfo.InvariantCulture;
    private static Action<bool, string> check;

    public static void Run(Action<bool, string> report)
    {
        check = report;
        Transformations();
        Columns();
        Units();
        Dates();
        RandomNumbers();
    }

    private static DoubleVariable V(string title, params double[] data) => new(data, title);

    private static StringVariable S(string title, params string[] data) => new(data, title);

    private static ClassifierVariable G(string title, params string[] groups)
    {
        ClassifierVariable variable = new() { Title = title };
        List<string> labels = groups.Where(g => g != null).Distinct().ToList();
        variable.EnsureLength(groups.Length);
        variable.EnsureGroups(labels.Count);
        for (int i = 0; i < labels.Count; i++) variable.Groups[i] = new Group(labels[i], i) { NBin = groups.Count(g => g == labels[i]) };
        for (int i = 0; i < groups.Length; i++) variable.Data[i] = groups[i] == null ? None : labels.IndexOf(groups[i]);
        return variable;
    }

    private static DataFrame F(params IVariable[] variables)
    {
        DataFrame frame = new();
        foreach (IVariable variable in variables) frame.Variables.Add(variable);
        return frame;
    }

    // the function of a command with these answers: all its columns, or why it stopped
    private static DataFrame Columns(string function, params (string Name, object Value)[] answers)
    {
        ParameterBag bag = new();
        foreach ((string name, object value) in answers)
            switch (value)
            {
                case DataFrame frame: bag.AddInput(name, frame); break;
                case IVariable variable: bag.AddInput(name, F(variable)); break;
                case double number: bag.AddInput(name, number); break;
                case int whole: bag.AddInput(name, whole); break;
                case bool yes: bag.AddInput(name, yes); break;
                case DateTime date: bag.AddInput(name, date); break;
                default: bag.AddInput(name, (string)value); break;
            }
        MethodInfo method = new[] { typeof(Sheet), typeof(Tables) }.SelectMany(type => type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)).First(m => m.Name == function);
        object[] with = method.GetParameters().Select(p => p.ParameterType == typeof(ParameterBag) ? (object)bag : new Host(1, 0, false, false)).ToArray();
        return ((StepOutput)method.Invoke(null, with)).ParameterBag["output"].AsDataFrame;
    }

    private static string Text(object value) => value switch { null => ".", double d => d == None ? "." : d.ToString("G12", inv), "" => ".", _ => value.ToString() };

    private static string Gives(string function, params (string, object)[] answers)
    {
        try { return string.Join(" | ", Columns(function, answers).Variables.Select(v => v.Title + ": " + string.Join(" ", Enumerable.Range(0, v.Length).Select(i => Text(v.DataAsObject(i)))))); }
        catch (TargetInvocationException ex) { return "stopped: " + ex.InnerException.Message; }
    }

    private static string Column(string title, IEnumerable<double> data) => title + ": " + string.Join(" ", data.Select(d => Text(d)));

    private static void Same(string what, string gave, string right) => check(gave == right, $"{what} gives {gave} for {right}");

    private static double[] Each(double[] data, Func<double, double> of) => data.Select(d => d == None ? None : of(d)).ToArray();

    // the standard normal quantile, by halving on the density's integral by Simpson's rule
    private static double Quantile(double p)
    {
        double low = -9, high = 9;
        for (int i = 0; i < 100; i++)
        {
            double z = (low + high) / 2, step = z / 2000, sum = 0;
            for (int k = 0; k <= 2000; k++) sum += (k is 0 or 2000 ? 1 : k % 2 == 1 ? 4 : 2) * Math.Exp(-k * step * k * step / 2);
            if (0.5 + sum * step / 3 / Math.Sqrt(2 * Math.PI) < p) low = z; else high = z;
        }
        return (low + high) / 2;
    }

    private static void Transformations()
    {
        double[] x = { 3, 5, None, 10, 2 };
        double sd = Math.Sqrt(38 / 3.0);
        Same("Standardization, subtract mean and divide by SD,", Gives("ShtStandardize", ("data", V("x", x)), ("mode", "msd")), Column("Std ((x-mean)/SD): x", Each(x, v => (v - 5) / sd)));
        Same("Standardization, divide by SD,", Gives("ShtStandardize", ("data", V("x", x)), ("mode", "sd")), Column("Std (x/SD): x", Each(x, v => v / sd)));
        Same("Standardization, subtract mean,", Gives("ShtStandardize", ("data", V("x", x)), ("mode", "m")), Column("Std (x-mean): x", Each(x, v => v - 5)));
        Same("Standardization, cumulative proportion,", Gives("ShtStandardize", ("data", V("x", x)), ("mode", "ecdf")), "Std (ecdf): x: 0.5 0.75 . 1 0.25");
        Same("Z Scores", Gives("ShtTransformZsd", ("data", V("x", x))), Column("Z: x", Each(x, v => (v - 5) / sd)));

        double[] tied = { 3, 5, None, 10, 2, 5 }, ranks = { 2, 3.5, None, 5, 1, 3.5 };
        Same("Normal Scores, van der Waerden,", Gives("ShtNormal", ("data", V("x", tied)), ("method", "vdW")), Column("Nml Score (vdW): x", Each(ranks, r => Quantile(r / 6))));
        Same("Normal Scores, Blom,", Gives("ShtNormal", ("data", V("x", tied)), ("method", "Blom")), Column("Nml Score (Blom): x", Each(ranks, r => Quantile((r - 0.375) / 5.25))));
        // Harter's table for five: 1.16296, 0.49502 and 0; equal readings have the mean of their scores
        Same("Normal Scores, expected normal order,", Gives("ShtNormal", ("data", V("x", tied)), ("method", "EO")), "Nml Score (EO): x: -0.495018970458 0.247509485229 . 1.16296447364 -1.16296447364 0.247509485229");
        Same("Empirical Cumulative Distribution", Gives("ShtTransformECDF", ("data", V("x", tied))), "ECDF: x: 0.4 0.8 . 1 0.2 0.8");
        Same("Cumulative", Gives("ShtTransformCumulate", ("data", V("x", x))), "Cumulate: x: 3 8 . 18 20");

        // ties of two and of three
        double[] ties = { 1, 1, 2, 3, None, 3, 3 }, ranked = { 1.5, 1.5, 3, 5, None, 5, 5 };
        Func<double, double>[] corrections = { null, t => (t * t * t - t) / 12, t => t * (t - 1) / 2, t => t * (t - 1) * (2 * t + 5), t => t * (t - 1) * (t - 2), t => t * (t - 1) * (t + 1) };
        OptionParameter choice = Program.Load("Rank").Steps.OfType<ParametersStep>().SelectMany(step => step.Parameters).OfType<OptionParameter>().First(o => o.Name == "tie-correction");
        check(choice.Options.Select(o => o.Label).SequenceEqual(new[] { "None", "Sum (t^3 - t) / 12", "Sum t * (t-1) / 2", "Sum t * (t-1) * (2*t+5)", "Sum t * (t-1) * (t-2)", "Sum t * (t-1) * (t+1)" }), "Ranks offers " + string.Join(", ", choice.Options.Select(o => o.Label)));
        for (int c = 0; c < choice.Options.Count; c++)
            Same("Ranks, " + choice.Options[c].Label + ",", Gives("ShtRank", ("data", V("x", ties)), ("tie-correction", choice.Options[c].Value)),
                Column("Rank: x" + (c == 0 ? "" : " [tie correction = " + (corrections[c](2) + corrections[c](3)).ToString(CultureInfo.CurrentCulture) + "]"), ranked));

        double[] any = { 1, 10, None, 0, -3, 2.5 };
        Same("Log (natural)", Gives("ShtTransformLog", ("data", V("x", any))), Column("Log(natural): x", Each(any, v => v > 0 ? Math.Log(v) : None)));
        Same("Log (base 10)", Gives("ShtTransformLog10", ("data", V("x", any))), Column("Log(base 10): x", Each(any, v => v > 0 ? Math.Log10(v) : None)));
        Same("Log (natural) of x + 4", Gives("ShtTransformLog", ("data", V("x", any)), ("c", 4.0)), Column("Log(natural): 4 + x", Each(any, v => Math.Log(v + 4))));
        Same("Ladder of Powers", Gives("ShtLadderPowers", ("data", V("x", any))), string.Join(" | ", Column("x^-2", Each(any, v => v == 0 ? None : 1 / (v * v))), Column("x^-1", Each(any, v => v == 0 ? None : 1 / v)),
            Column("x^-0.5", Each(any, v => v > 0 ? 1 / Math.Sqrt(v) : None)), Column("ln(x)", Each(any, v => v > 0 ? Math.Log(v) : None)), Column("x^0.5", Each(any, v => v >= 0 ? Math.Sqrt(v) : None)), Column("x^2", Each(any, v => v * v))));

        // proportions, and the same as parts of the largest value; numbers that are not proportions are missing
        double[] p = { 0.1, 0.5, None, 0, 1, 0.9, -0.2 };
        foreach ((string kind, double[] data) in new[] { ("proportion", p), ("discrete", new[] { 1, 5, None, 0, 10, 9, -12 }) })
        {
            Same("Logit, " + kind + ",", Gives("ShtTransformLogit", ("data", V("x", data)), ("discrete", kind)), Column("Logit: x", Each(p, v => v is > 0 and < 1 ? Math.Log(v / (1 - v)) : None)));
            Same("Probit, " + kind + ",", Gives("ShtTransformProbit", ("data", V("x", data)), ("discrete", kind)), Column("Probit: x", Each(p, v => v is > 0 and < 1 ? 5 + Quantile(v) : None)));
            Same("Angular, " + kind + ",", Gives("ShtTransformAngular", ("data", V("x", data)), ("discrete", kind)), Column("Angle: x", Each(p, v => v < 0 ? None : v == 1 ? 90 : Math.Atan(Math.Sqrt(v / (1 - v))) * 180 / Math.PI)));
        }
        Same("Logit of a percentage", Gives("ShtTransformLogit", ("data", V("x", 20, 0.5)), ("discrete", "proportion")), "Logit: x: . 0");
    }

    private static void Columns()
    {
        Same("Pairwise Differences", Gives("ShtPairDifferences", ("x", V("a", 1, 4)), ("y", V("b", 2, 7, None))), "Differences (a - b): -1 -6 2 -3");
        Same("Pairwise Means", Gives("ShtPairMeans", ("y", V("b", 2, 7, None, 3))), "Means within b: 2 4.5 2.5 7 5 3");
        Same("Pairwise Slopes", Gives("ShtPairSlopes", ("x", V("a", 1, 2, 4)), ("y", V("b", 2, 7, 3)), ("calculate-slope", false), ("gamma", 0.95)), "Slopes(a, b): 5 0.333333333333 -2");

        Same("Sort", Gives("ShtSort", ("data", V("b", 3, 1, None, 2)), ("sort", "desc")), "Sort: b: 3 2 1");
        double[] place = Enumerable.Range(0, 40).Select(i => (double)i).ToArray();
        foreach (string sort in new[] { "asc", "desc" })
            Same("Sort by another column with equal values, " + sort + ",", Gives("ShtSort", ("data", V("b", place)), ("sort", sort), ("linkdata", V("a", place.Select(i => i % 3).ToArray()))),
                Column("Sort: b (by a)", sort == "asc" ? place.OrderBy(i => i % 3) : place.OrderBy(i => -(i % 3))));

        // one column split by its groups, and the parts put together again
        DataFrame parts = Columns("ShtGroupSplit", ("gids", G("Gp", "1", "2", null, "1", null)), ("data", F(V("w", 5, 6, 7, 8, None))));
        Same("Split Combined Groups", string.Join(" | ", parts.Variables.Select(v => Column(v.Title, ((DoubleVariable)v).Data.Take(v.Length)))), "w~Gp=1: 5 8 | w~Gp=2: 6 | w~Gp=* (missing): 7");
        Same("Combine Groups after a split", Gives("ShtCombine", ("data", F(V("w~Gp=1", 5, 8), V("w~Gp=2", 6)))), "Gp: 1 1 2 | w: 5 8 6");
        Same("Combine Groups of other columns", Gives("ShtCombine", ("data", F(V("G1", 1, 2), V("G2", 3, 4)))), "Group ID: G1 G1 G2 G2 | Data: 1 2 3 4");
        Same("Tabulate", Gives("ShtTabulate", ("rows", G("r", "a", "b", null, "a", "b")), ("columns", G("c", "x", "y", "x", "y", "y")), ("sorted", false)), ": (n = 4) r:a r:b | : c:x 1 0 | : c:y 1 2");
        Same("Detabulate", Gives("ShtDetabulate", ("data", F(V("a", 1, 0), V("b", 2, 1)))), "Row Category: 1 1 1 2 | Column Category: 1 2 2 2");
        DataFrame gaps = F(S("a", "1", "", "3", "9"), S("b", "x", "y", "", "NA"));
        Same("Clear Missing by rows", Gives("ShtClearMissing", ("data", gaps), ("row-or-cell", "row"), ("missing-double", 9.0), ("missing-text", "NA")), "a [no gaps]: 1 . . . | b [no gaps]: x . . .");
        Same("Clear Missing by cells", Gives("ShtClearMissing", ("data", gaps), ("row-or-cell", "cell"), ("missing-double", 9.0), ("missing-text", "NA")), "a [no gaps]: 1 3 . . | b [no gaps]: x y . .");
        Same("Fill Series", Gives("ShtFillSeries", ("rows", 5), ("startval", 2.0), ("formula", "X*2+1"), ("title", "t")), "t: 2 5 11 23 47");
        Same("Rotate", Gives("ShtRotate", ("data", F(S("a", "1", "2", "3"), S("b", "x", "y", "z")))), ": 1 x | : 2 y | : 3 z");
    }

    // every factor against the definitions of the units, in the worksheet's command and in the window
    private static void Units()
    {
        const double inch = 0.0254, foot = 0.3048, pound = 0.45359237, gravity = 9.80665, gallon = 4.54609e-3, gallonUs = 231 * inch * inch * inch, cubicFoot = foot * foot * foot;
        const double atmosphere = 101325, perSquareInch = pound * gravity / (inch * inch), perSquareFoot = pound * gravity / (foot * foot), inchOfMercury = 3386.38864, footOfWater = 2988.984;
        const double horsepower = 550 * foot * pound * gravity, btu = 1055.05585262;
        Dictionary<string, double> right = new()
        {
            ["Atmospheres to CM of Mercury"] = 76, ["Atmospheres to Inches of Mercury"] = atmosphere / inchOfMercury, ["Atmospheres to Pounds/sq ft"] = atmosphere / perSquareFoot, ["Atmospheres to Pounds/sq in"] = atmosphere / perSquareInch,
            ["Barrels, oil to Gallon (US)"] = 42, ["Barrels (API) to Meter"] = 42 * gallonUs, ["BTU (15.56"] = 1054.68, ["BTU/Minute to Horsepower"] = btu / 60 / horsepower, ["Calories (mean) to Joule"] = 4.19002, ["Centimetres to Inches"] = 0.01 / inch,
            ["Cubic centimetres to Cubic inches"] = 1e-6 / (inch * inch * inch), ["Cubic Centimetres to Gallons (British)"] = 1e-6 / gallon, ["Cubic Centimetres to Gallons (US)"] = 1e-6 / gallonUs, ["Cubic Feet to Cubic Yards (US)"] = 1 / 27.0, ["Cubic Feet to Gallons (British)"] = cubicFoot / gallon,
            ["Cubic Feet to Gallons (US)"] = cubicFoot / gallonUs, ["Cubic Feet to Litres"] = 1000 * cubicFoot, ["Cubic Inches to Cubic Cm"] = 16.387064, ["Cubic Meters to Cubic Feet"] = 1 / cubicFoot, ["Cubic Meters to Gallons (British)"] = 1 / gallon, ["Cubic Meters to Gallons (US)"] = 1 / gallonUs,
            ["Feet to Meters"] = foot, ["Feet of Water (39.2\u00B0F) to Inches"] = footOfWater / inchOfMercury, ["Feet of Water (39.2\u00B0F) to Pounds"] = footOfWater / perSquareFoot, ["Feet/minute to Kilometres/hour"] = foot * 0.06, ["Feet/minute to Meters/second"] = foot / 60, ["Gallons (British) to Cubic Ft"] = gallon / cubicFoot,
            ["Gallons (British) to Gallons(US)"] = gallon / gallonUs, ["Gallons (British) to Litres"] = 4.54609, ["Gallons (US) to Cubic Ft"] = gallonUs / cubicFoot, ["Gallons (US) to Gallons(British)"] = gallonUs / gallon, ["Gallons (US) to Litres"] = 1000 * gallonUs, ["Grams to Ounces"] = 0.016 / pound,
            ["Horsepower to Cheval-Vapeur"] = horsepower / (75 * gravity), ["Horsepower to Watts"] = horsepower, ["Inches to Centimetres"] = 2.54, ["Inches of Mercury (32\u00B0F) to Atmospheres"] = inchOfMercury / atmosphere, ["Kilograms to Pounds"] = 1 / pound, ["Kilometres to Feet"] = 1000 / foot, ["Kilometres to Miles"] = 1000 / (5280 * foot),
            ["Kilowatts to BTU/Minute"] = 60000 / btu, ["Litres to Cubic Feet"] = 0.001 / cubicFoot, ["Litres to Gallons (British)"] = 0.001 / gallon, ["Litres to Gallons (US)"] = 0.001 / gallonUs, ["Meters to Feet"] = 1 / foot, ["Miles to Feet"] = 5280, ["Miles to Kilometres"] = 1.609344, ["Miles to Rods"] = 320, ["Miles (nautical) to Feet"] = 1852 / foot,
            ["Millilitres to Ounces (Fluid-British)"] = 160e-6 / gallon, ["Millilitres to Ounces (Fluid-US)"] = 128e-6 / gallonUs, ["Millimetres to Inches"] = 0.001 / inch, ["Ounces to Grams"] = 1000 * pound / 16, ["Ounces (British) to Cubic centimetres"] = 1e6 * gallon / 160, ["Ounces (US) to Cubic centimetres"] = 1e6 * gallonUs / 128,
            ["Pounds to Grams"] = 453.59237, ["Pounds/sq ft to Atmospheres"] = perSquareFoot / atmosphere, ["Pounds/sq in to Atmospheres"] = perSquareInch / atmosphere, ["Pounds/sq in to Inches"] = perSquareInch / inchOfMercury, ["Quarts (British) to Cubic centimetres"] = 1e6 * gallon / 4, ["Quarts (US) to Cubic centimetres"] = 1e6 * gallonUs / 4,
            ["Tons (long) to Kilograms"] = 2240 * pound, ["Tons (long) to Pounds"] = 2240, ["Tons (long) to Tons (metric)"] = 2.24 * pound, ["Tons (long) to Tons (short)"] = 1.12, ["Yards to Centimetres"] = 91.44
        };
        OptionParameter list = Program.Load("ConvertUnits").Steps.OfType<ParametersStep>().SelectMany(step => step.Parameters).OfType<OptionParameter>().First(o => o.Name == "conversion");
        int found = 0;
        foreach (OptionOption option in list.Options)
        {
            double at100 = Answer(100), at0 = Answer(0);
            if (option.Label.StartsWith("Degrees"))
            {
                check(option.Label.StartsWith("Degrees (F)") ? Math.Abs(at100 - 340 / 9.0) < 1e-12 && Math.Abs(at0 + 160 / 9.0) < 1e-12 : at100 == 212 && at0 == 32, "Convert Units, " + option.Label + ": " + at100.ToString(inv));
                continue;
            }
            string name = right.Keys.SingleOrDefault(option.Label.StartsWith);
            check(name != null && at0 == 0 && Math.Abs(at100 / 100 / right[name] - 1) < 6e-9, $"Convert Units, {option.Label}: {(at100 / 100).ToString("G10", inv)} for {(name == null ? "?" : right[name].ToString("G10", inv))}");
            found++;
            double Answer(double x) => ((DoubleVariable)Columns("ShtConvertUnits", ("data", V("x", x)), ("conversion", option.Value)).Variables[0]).Data[0];
        }
        check(found == right.Count, $"Convert Units has {found} factors for {right.Count}");
        object[] window = null;
        Thread shown = new(() => { using StatsDirect.UI.ctlConvertUnits control = new(); window = control.Controls.Cast<System.Windows.Forms.Control>().SelectMany(All).OfType<System.Windows.Forms.ComboBox>().First(box => box.Items.Count > 9).Items.Cast<object>().ToArray(); });
        shown.SetApartmentState(ApartmentState.STA);
        shown.Start();
        shown.Join();
        static IEnumerable<System.Windows.Forms.Control> All(System.Windows.Forms.Control control) => control.Controls.Cast<System.Windows.Forms.Control>().SelectMany(All).Prepend(control);
        string[] shows = window.Select(item => string.Join("|", item.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Where(q => q.PropertyType == typeof(string)).Select(q => (string)q.GetValue(item)))).ToArray();
        check(shows.Length == list.Options.Count && list.Options.All(option => shows.Any(text => text.Contains(option.Value.Split('|')[0]) && text.Contains(option.Label))), $"the window for converting units has {shows.Length} conversions, not all the same as the command's {list.Options.Count}");
    }

    private static void Dates()
    {
        DateVariable dates = new() { Title = "d" };
        dates.EnsureLength(4);
        string[] of = { "2026-01-31 00:00", "2026-03-01 12:00", "2025-12-31 06:30", "2027-01-01 00:00" };
        for (int i = 0; i < 4; i++) dates.Data[i] = DateTime.Parse(of[i], inv);
        foreach ((string interval, string right) in new[] { ("yyyy", "0 0 0 1"), ("m", "0 2 0 12"), ("w", "4 8 0 52"), ("d", "30 59 0 365"), ("h", "720 1428 -17 8760"), ("n", "43200 85680 -1050 525600"), ("s", "2592000 5140800 -63000 31536000") })
            Same("Dates, " + interval + ",", Gives("ShtDates", ("data", dates), ("interval", interval), ("indate", new DateTime(2026, 1, 1))).Split(": ")[^1], right);
    }

    // the mean and the variance of 40,000 numbers, against those of the distribution with the parameters as the labels name them
    private static void RandomNumbers()
    {
        const int n = 40000;
        double[] Drawn(string function, params (string, object)[] parameters) => ((DoubleVariable)Columns(function, new (string, object)[] { ("cols", 1), ("rows", n), ("seed", 4711) }.Concat(parameters).ToArray()).Variables[0]).Data;
        // with the excess of the kurtosis, for how far the variance can be off
        void Moments(string function, double mean, double variance, double excess, params (string, object)[] parameters)
        {
            double[] data = Drawn(function, parameters);
            double m = data.Average(), v = data.Sum(d => (d - m) * (d - m)) / (n - 1);
            check(Math.Abs(m - mean) < 4.5 * Math.Sqrt(variance / n) && Math.Abs(v / variance - 1) < 5 * Math.Sqrt((excess + 2) / n), $"{function} {string.Join(" ", parameters)}: mean {m.ToString("G6", inv)} for {mean.ToString("G6", inv)}, variance {v.ToString("G6", inv)} for {variance.ToString("G6", inv)}");
        }
        Moments("ShtRndUniform01", 0.5, 1 / 12.0, 0);
        Moments("ShtRndUniformAB", 3.5, 0.75, 0, ("a", 2.0), ("b", 5.0), ("numberType", "interval"));
        Moments("ShtRndUniformAB", 3.5, 35 / 12.0, 0, ("a", 1.0), ("b", 6.0), ("numberType", "count"));
        Moments("ShtRndNormal", 3, 4, 0, ("xm", 3.0), ("sd", 2.0));
        Moments("ShtRndLogNormal", Math.Exp(0.625), (Math.Exp(0.25) - 1) * Math.Exp(1.25), 9, ("xm", 0.5), ("sd", 0.5));
        Moments("ShtRndExponential", 0.25, 0.0625, 6, ("xm", 4.0));
        Moments("ShtRndGamma", 6, 12, 2, ("a", 3.0), ("b", 2.0));
        Moments("ShtRndGamma", 1.5, 4.5, 12, ("a", 0.5), ("b", 3.0));
        Moments("ShtRndBeta", 0.4, 0.04, 0, ("a", 2.0), ("b", 3.0));
        Moments("ShtRndBeta", 5 / 12.0, 0.35 / (1.44 * 2.2), 0, ("a", 0.5), ("b", 0.7));
        Moments("ShtRndWeibull", 3 * 0.88622692545275801, 9 * (1 - Math.PI / 4), 0.3, ("a", 2.0), ("b", 3.0));
        Moments("ShtRndLogit", 2, 3 * Math.PI * Math.PI, 1.2, ("mu", 2.0), ("sigma", 3.0));
        Moments("ShtRndChiSquare", 5, 10, 2.4, ("df", 5.0));
        Moments("ShtRndT", 0, 1.25, 1, ("df", 10.0));
        Moments("ShtRndF", 20 / 18.0, 2.0 * 400 * 23 / (5 * 18.0 * 18 * 16), 8, ("dfn", 5.0), ("dfd", 20.0));
        Moments("ShtRndPoisson", 3.7, 3.7, 0.3, ("xm", 3.7));
        Moments("ShtRndPoisson", 45, 45, 0.1, ("xm", 45.0));
        Moments("ShtRndBinomial", 3, 2.1, 0, ("nn", 10), ("p", 0.3));
        Moments("ShtRndBinomial", 160, 32, 0, ("nn", 200), ("p", 0.8));
        Moments("ShtRndGeometric", 7 / 3.0, 0.7 / 0.09, 7, ("p", 0.3));
        Moments("ShtRndNegativeBinomial", 35 / 3.0, 3.5 / 0.09, 2, ("n", 5.0), ("p", 0.3));
        double[] cauchy = Drawn("ShtRndCauchy", ("l", 2.0), ("s", 3.0)).OrderBy(d => d).ToArray();
        check(Math.Abs(cauchy[n / 2] - 2) < 0.12 && Math.Abs(cauchy[3 * n / 4] - cauchy[n / 4] - 6) < 0.25, $"ShtRndCauchy: median {cauchy[n / 2].ToString("G5", inv)} for 2, quartiles {(cauchy[3 * n / 4] - cauchy[n / 4]).ToString("G5", inv)} apart for 6");
    }
}

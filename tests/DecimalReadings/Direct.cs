using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Windows.Forms;
using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Expressions;
using StatsDirect.Numerics;
using StatsDirect.Templates;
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
        DifferencesBecomeDecimals();
        EqualButForRounding();
        ReadAgain();
        Comparisons();
        Rules();
        Limits();
        Exception stopped = null;
        Thread windows = new(() => { try { Windows(); } catch (Exception ex) { stopped = ex; } });
        windows.SetApartmentState(ApartmentState.STA);
        windows.Start();
        windows.Join();
        Check(stopped == null, "the windows stopped: " + stopped);
        Console.WriteLine($"{checks - failures} of {checks} direct checks pass");
        return failures;
    }

    private static void Check(bool ok, string what)
    {
        checks++;
        if (!ok && ++failures <= 20) Console.WriteLine("FAIL " + what);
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

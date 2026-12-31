using System.Globalization;
using System.Reflection;
using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Templates;

/// <summary>
/// The columns of fitted values, residuals and limits that the regressions save to the worksheet: each value stands in the row of its record, in
/// whatever order the records are and whichever of them are left out for a missing value.
/// </summary>
internal static class SavedFits
{
    private const double None = double.MinValue;
    private static readonly CultureInfo inv = CultureInfo.InvariantCulture;

    public static void Run(Action<bool, string> check)
    {
        // y, x, z, responders, total, 0 or 1, events and time of twelve records, in the order of x
        double[][] records =
        {
            new[] { 3.1, 1, 0.5, 1, 20, 0, 4, 10.5 }, new[] { 2.7, 2, 1.5, 2, 18, 0, 6, 12 }, new[] { 4.9, 3, 0.2, 3, 21, 1, 5, 9.5 }, new[] { 5.2, 4, 2.2, 3, 17, 0, 9, 14 },
            new[] { 4.4, 5, 1.1, 5, 19, 0, 8, 11 }, new[] { 7.3, 6, 0.9, 6, 22, 1, 12, 13.5 }, new[] { 6.8, 7, 3.0, 5, 16, 0, 10, 10 }, new[] { 9.1, 8, 2.4, 9, 20, 1, 15, 12.5 },
            new[] { 8.2, 9, 1.8, 10, 21, 0, 13, 9 }, new[] { 10.6, 10, 0.4, 12, 19, 1, 19, 11.5 }, new[] { 9.9, 11, 2.9, 11, 18, 1, 16, 10 }, new[] { 12.3, 12, 1.3, 15, 20, 1, 24, 13 }
        };
        (string Name, Func<double[][], List<(string Title, double[] Values)>> Of)[] commands =
        {
            ("simple linear regression", data => Frame(Step("CalcSimpleLinearRegressionCi", Bag(("y", V(data, 0)), ("x", V(data, 1)), ("gamma", 0.95))), "data")),
            ("multiple linear regression", data => Multiple(data, null)),
            ("polynomial regression", data => Frame(Step("RptPolynomialRegressionConfidence", Polynomial(data), ("gamma", 0.95)), "results")),
            ("polynomial regression after a change of degree", data => Frame(Step("RptPolynomialRegressionConfidence", Step("RptPolynomialRegression", Polynomial(data), ("degree", "3")), ("gamma", 0.95)), "results")),
            ("logistic regression, grouped data", data => Logistic(data, "grouped", 3, "grouped")),
            ("logistic regression, individual data", data => Logistic(data, "individual", 5, "individual")),
            ("Poisson regression", data => Poisson(data))
        };
        System.Random draw = new(77);
        foreach ((string name, Func<double[][], List<(string Title, double[] Values)>> of) in commands)
        {
            List<(string Title, double[] Values)> right = of(records);
            check(right.Count >= 3 && right.All(c => c.Values.Length == records.Length && c.Values.All(v => v != None)), $"{name}: {right.Count} columns saved for complete records");
            string wrong = null;
            for (int set = 0; set < 12; set++)
            {
                // the records in another order, with others between them that lack one of their values
                List<(double[] Row, int Record)> rows = records.Select((row, i) => (row, i)).ToList();
                for (int i = 0; i < 3; i++)
                {
                    double[] incomplete = (double[])records[draw.Next(records.Length)].Clone();
                    for (int c = draw.Next(2); c < incomplete.Length; c += 2) incomplete[c] = None;    // y or x, with the others of that analysis
                    rows.Add((incomplete, -1));
                }
                if (set > 0) rows = rows.OrderBy(_ => draw.Next()).ToList();
                List<(string Title, double[] Values)> saved = of(rows.Select(r => (double[])r.Row.Clone()).ToArray());
                for (int c = 0; c < right.Count && wrong == null; c++)
                {
                    int last = rows.FindLastIndex(r => r.Record >= 0);
                    for (int i = 0; i < rows.Count && wrong == null; i++)
                    {
                        double value = i < saved[c].Values.Length ? saved[c].Values[i] : None, expected = rows[i].Record < 0 ? None : right[c].Values[rows[i].Record];
                        if (saved[c].Title != right[c].Title || (expected == None ? value != None : value == None || Math.Abs(value - expected) > 1e-7 * (1 + Math.Abs(expected))) || saved[c].Values.Length <= last)
                            wrong = $"{saved[c].Title}, row {i + 1} of set {set}: {(value == None ? "missing" : value.ToString("G6", inv))} for {(expected == None ? "missing" : expected.ToString("G6", inv))}";
                    }
                }
            }
            check(wrong == null, $"{name}: each value that is saved stands in the row of its record ({wrong})");
        }
        // the quadratic and the cubic in R 4.6.2: predict() of lm(y ~ poly(x, degree, raw = TRUE)) with se.fit, the half widths of the 95%
        // confidence and prediction limits, and the root of the curve at y = 6 and y = 7.5
        double[][][] inR = { new[]
            {
                new[] { 2.828296703297, 3.486638361638, 4.177297702298, 4.900274725275, 5.655569430569, 6.443181818182, 7.263111888112, 8.11535964036, 8.999925074925, 9.916808191808, 10.86600899101, 11.84752747253 },
                new[] { 0.6541244303223, 0.4655895903657, 0.3637741403425, 0.3438865388507, 0.3637741403425, 0.3826294535985, 0.3826294535985, 0.3637741403425, 0.3438865388507, 0.3637741403425, 0.4655895903657, 0.6541244303223 },
                new[] { 1.479732265415, 1.05323682677, 0.8229142772165, 0.7779253970511, 0.8229142772165, 0.8655679591554, 0.8655679591554, 0.8229142772165, 0.7779253970511, 0.8229142772165, 1.05323682677, 1.479732265415 },
                new[] { 2.48891922825, 2.261508160654, 2.163862115544, 2.147156089067, 2.163862115544, 2.18044014808, 2.18044014808, 2.163862115544, 2.147156089067, 2.163862115544, 2.261508160654, 2.48891922825 }
            }, new[]
            {
                new[] { 2.818681318681, 3.487512487512, 4.183416583417, 4.907559107559, 5.661105561106, 6.445221445221, 7.261072261072, 8.109823509824, 8.992640692641, 9.910689310689, 10.86513486513, 11.85714285714 },
                new[] { 0.8170547506077, 0.4953730470001, 0.4735876425798, 0.4898180274465, 0.4589154235782, 0.4160239157314, 0.4160239157314, 0.4589154235782, 0.4898180274465, 0.4735876425798, 0.4953730470001, 0.8170547506077 },
                new[] { 1.884131633589, 1.142332294851, 1.092095062171, 1.129522396789, 1.05826086448, 0.9593528700205, 0.9593528700205, 1.05826086448, 1.129522396789, 1.092095062171, 1.142332294851, 1.884131633589 },
                new[] { 2.869106617582, 2.446782344677, 2.423735215567, 2.44082805933, 2.408679477982, 2.36689220278, 2.36689220278, 2.408679477982, 2.44082805933, 2.423735215567, 2.446782344677, 2.869106617582 }
            } };
        (double Y, double[] X)[] roots = { (6, new[] { 5.442370662801, 5.437083093101 }), (7.5, new[] { 7.281794158905, 7.285518859241 }) };
        for (int degree = 2; degree <= 3; degree++)
        {
            ParameterBag Fitted() => Step("RptPolynomialRegression", Bag(("y", V(records, 0)), ("x", V(records, 1)), ("degree", degree.ToString(inv))));
            List<(string Title, double[] Values)> limits = Frame(Step("RptPolynomialRegressionConfidence", Fitted(), ("gamma", 0.95)), "results");
            check(limits.Count == 4 && limits.Zip(inR[degree - 2]).All(p => p.First.Values.Zip(p.Second).All(v => Math.Abs(v.First - v.Second) < 1e-10 * Math.Abs(v.Second))), $"polynomial of degree {degree}: fitted values, standard errors and limits as in R");
            check(roots.All(root => Math.Abs(Step("RptPolynomialRegressionBackInterpolation", Fitted(), ("newy", root.Y))["x"].AsDouble - root.X[degree - 2]) < 1e-9), $"polynomial of degree {degree}: X from Y as in R");
        }
        // a record without weight is not fitted; the report names the records by their rows
        double[] weights = Enumerable.Range(0, records.Length).Select(i => i == 4 ? 0.0 : 1.0).ToArray();
        List<(string Title, double[] Values)> weighted = Multiple(records, weights), without = Multiple(records.Where((_, i) => i != 4).ToArray(), null);
        check(weighted.Zip(without).All(p => p.First.Values[4] == None && p.First.Values.Where((_, i) => i != 4).Zip(p.Second.Values).All(v => Math.Abs(v.First - v.Second) < 1e-9)), "a record with no weight has an empty row among the saved fits");
        double[][] gap = records.Select((row, i) => i == 2 ? row.Select(_ => None).ToArray() : row).ToArray();
        string Numbers(ParameterBag bag, string list, string name) => string.Join(" ", ((IEnumerable<ParameterBag>)bag[list].AsObject).Select(b => Convert.ToString(b[name].AsObject, inv)));
        ParameterBag influence = Step("RptMultipleLinearRegressionResiduals", MultipleBag(gap, null), ("saveFittedY", false), ("saveStudentised", false), ("saveJackknife", false));
        ParameterBag events = Step("RptPoissonRegressionFit", PoissonBag(gap));
        foreach (string numbers in new[] { Numbers(influence, "*yfit", "index"), Numbers(influence, "*studentised", "index"), Numbers(influence, "*jackknife", "index"), Numbers(events, "*predictorValues", "idx"), Numbers(events, "*events", "idx"), Numbers(events, "*residuals", "idx"), Numbers(events, "*pearson", "idx") })
            check(numbers == "1 2 4 5 6 7 8 9 10 11 12", "a report of residuals names the records by their rows in the data: " + numbers);

        // a variable that does not vary has no correlation with the others: the report was empty and did not say why
        string said = null;
        try { Step("RptPrincipalComponentsRegressionCorrelation", Bag(("data", V(Enumerable.Range(1, 8).Select(i => new double[] { i, 7.0, i * i }).ToArray(), 0, 1, 2)), ("correctForReversal", false))); }
        catch (TargetInvocationException ex) { said = ex.InnerException.Message; }
        check(said?.StartsWith("v1 has the same value in every row", StringComparison.Ordinal) == true, "principal components of correlations name a variable that does not vary: " + said);
    }

    private static DataFrame V(double[][] data, params int[] columns)
    {
        DataFrame frame = new();
        foreach (int c in columns) frame.Variables.Add(new DoubleVariable(data.Select(row => row[c]).ToArray(), "v" + c));
        return frame;
    }

    private static ParameterBag Bag(params (string Name, object Value)[] answers)
    {
        ParameterBag bag = new();
        foreach ((string name, object value) in answers) Add(bag, name, value);
        return bag;
    }

    private static void Add(ParameterBag bag, string name, object value) => bag[name] = value switch
    {
        DataFrame frame => FilledParameterFactory.Input(frame),
        double number => FilledParameterFactory.Input(number),
        bool yes => FilledParameterFactory.Input(yes),
        _ => FilledParameterFactory.Input((string)value)
    };

    // the answers and results so far, with those of one more function of the program
    private static ParameterBag Step(string function, ParameterBag before, params (string Name, object Value)[] answers)
    {
        ParameterBag bag = new();
        foreach (KeyValuePair<string, FilledParameter> pair in before.Pairs) bag[pair.Key] = pair.Value;
        foreach ((string name, object value) in answers) Add(bag, name, value);
        MethodInfo method = typeof(Sheet).Assembly.GetType("StatsDirect.Builtins.Regress").GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).First(m => m.Name == function);
        ParameterBag output = ((StepOutput)method.Invoke(null, method.GetParameters().Select(p => p.ParameterType == typeof(ParameterBag) ? (object)bag : new Host(1, 0, false, false)).ToArray())).ParameterBag;
        foreach (KeyValuePair<string, FilledParameter> pair in output.Pairs) bag[pair.Key] = pair.Value;
        return bag;
    }

    private static List<(string, double[])> Frame(ParameterBag bag, params string[] names) =>
        names.SelectMany(name => bag[name].AsDataFrame.Variables.Cast<DoubleVariable>()).Select(v => (v.Title, v.Data.Take(v.Length).ToArray())).ToList();

    private static ParameterBag MultipleBag(double[][] data, double[] weights)
    {
        ParameterBag bag = Bag(("outcome", V(data, 0)), ("predictors", V(data, 1, 2)), ("calculateIntercept", true), ("ci", 0.95));
        if (weights != null) Add(bag, "weights", V(weights.Select(w => new[] { w }).ToArray(), 0));
        return Step("RptMultipleLinearRegression", bag);
    }

    private static List<(string, double[])> Multiple(double[][] data, double[] weights) =>
        Frame(Step("RptMultipleLinearRegressionResiduals", MultipleBag(data, weights), ("saveFittedY", true), ("saveStudentised", true), ("saveJackknife", true)), "yfit", "studentised", "jackknife");

    private static ParameterBag Polynomial(double[][] data) => Step("RptPolynomialRegression", Bag(("y", V(data, 0)), ("x", V(data, 1)), ("degree", "2")));

    private static List<(string, double[])> Logistic(double[][] data, string grouping, int response, string rows)
    {
        ParameterBag bag = Bag(("total", V(data, 4)), ("response", V(data, response)), ("predictors", V(data, 2)), ("grouping", grouping), ("intercept", true), ("weights", false), ("gamma", 0.95));
        if (grouping == "individual") bag.Remove("total");
        return Frame(Step("GridLogisticRegressionFit", Step("RptLogisticRegressionFit", Step("RptLogisticRegression", bag), ("row_type", rows)), new[] { "trials", "events", "eventProbability", "devianceResidual", "pearsonResidual",
            "leverage", "stdPearsonResidual", "deltaBeta", "stdDeltaBeta", "deltaDeviance", "deltaChiSquare" }.Select(name => (name, (object)true)).ToArray()), "results");
    }

    private static ParameterBag PoissonBag(double[][] data) => Step("RptPoissonRegression", Bag(("response", V(data, 6)), ("exposure", V(data, 7)), ("has-exposure", "true"), ("predictors", V(data, 1, 2)), ("intercept", true), ("weights", false), ("gamma", 0.95)));

    private static List<(string, double[])> Poisson(double[][] data) => Frame(Step("GridPoissonRegressionFit", PoissonBag(data), new[] { "expectedEvents", "expectedIncidence", "residualEvents", "freemanTukeyResidual", "devianceResidual",
        "pearsonResidual", "leverage", "stdPearsonResidual" }.Select(name => (name, (object)true)).ToArray()), "results");
}

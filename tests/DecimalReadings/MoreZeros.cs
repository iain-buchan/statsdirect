using StatsDirect.Builtins;
using StatsDirect.Charting;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;

/// <summary>Further results that are 0 but for rounding, each beside one that is small and real.</summary>
internal static class MoreZeros
{
    private static ParameterBag Inputs(params (string Name, object Value)[] values)
    {
        ParameterBag bag = new();
        foreach ((string name, object value) in values) bag[name] = FilledParameterFactory.Input(value);
        return bag;
    }

    private static DataFrame Data(params double[][] columns)
    {
        DataFrame frame = new();
        foreach (double[] column in columns)
            frame.Variables.Add(new DoubleVariable(column, "v" + frame.VariableCount));
        return frame;
    }

    private static DataFrame Names(string title, IEnumerable<string> labels)
    {
        string[] all = labels.ToArray(), names = all.Distinct().Order(StringComparer.Ordinal).ToArray();
        return new DataFrame(new ClassifierVariable
        {
            Title = title, Data = all.Select(name => (double)Array.IndexOf(names, name)).ToArray(),
            Groups = names.Select((name, i) => new Group(name, i) { NBin = all.Count(x => x == name) }).ToList()
        });
    }

    private static IList<ParameterBag> Rows(ParameterBag bag, string table) => (IList<ParameterBag>)bag[table].AsObject;

    public static void Run(Action<bool, string> check)
    {
        Host host = new(1, 0, false, false);

        // Kappa, Scott's pi and Gwett's AC1 of every 2 by 2 table with counts up to 6. Whole numbers say which are 0, and the sign of the others.
        double[,] identity = { { 1, 0 }, { 0, 1 } };
        int tables = 0, zeros = 0;
        string wrong = "";
        for (int code = 1; code < 7 * 7 * 7 * 7; code++)
        {
            int a = code % 7, b = code / 7 % 7, c = code / 49 % 7, d = code / 343, n = a + b + c + d;
            int row1 = a + b, row2 = c + d, column1 = a + c, column2 = b + d, first = row1 + column1, second = row2 + column2;
            if (row1 * column1 + row2 * column2 == n * n) continue;   // both raters use one category: undefined
            Tables.Kappa(new double[,] { { a, b }, { c, d } }, identity, 2, out double kappa, out _, out _, out _, out _, out _, out _, out _, out _, out _,
                out _, out _, out _, out _, 1.96, out _, out double pi, out double ac1, out _, out _, out _, out _, out _);
            int cohen = (a + d) * n - row1 * column1 - row2 * column2, scott = 4 * (a + d) * n - first * first - second * second,
                gwett = 2 * (a + d) * n - first * second;
            tables++;
            if (cohen == 0 || scott == 0 || gwett == 0) zeros++;
            if (Math.Sign(kappa) != Math.Sign(cohen) || Math.Sign(pi) != Math.Sign(scott) || Math.Sign(ac1) != Math.Sign(gwett))
                wrong = $"{a} {b} {c} {d}: {kappa:R} {pi:R} {ac1:R}";
        }
        check(wrong == "" && tables > 2000 && zeros > 100, $"Chance-corrected agreement of {tables} tables, {zeros} with a 0: {wrong}");

        // Spearman's score of ranks that agree throughout, and with one pair of neighbours the other way round
        for (int n = 4; n <= 60; n++)
        {
            double[] x = Enumerable.Range(1, n).Select(i => i / 10.0).ToArray(), y = (double[])x.Clone();
            double Score() => Nonparametric.RptSpearman(Inputs(("data", Data(x, y)), ("gamma", .95))).ParameterBag["ix"].AsDouble;
            double same = Score();
            (y[0], y[1]) = (y[1], y[0]);
            double swapped = Score();
            if (same != 0 || Math.Abs(swapped - 2) > 1e-6) { check(false, $"Spearman's score of {n} pairs: {same:R}, {swapped:R}"); break; }
        }

        ParameterBag Crossover(double last) => Anova.RptCrossover(Inputs(("gamma", .95), ("group1drug", Data([.4, .7, .1])), ("group1placebo", Data([.3, .5, last])),
            ("group2drug", Data([.5, .2, .9])), ("group2placebo", Data([.1, .3, .6])))).ParameterBag;
        check(Crossover(.4)["grp1_diff"].AsDouble == 0, "Crossover: mean difference of the first group");
        check(Math.Abs(Crossover(.400003)["grp1_diff"].AsDouble + .000001) < 1e-12, "Crossover: a small difference stays");

        double Skewness(double last)
        {
            Summary summary = new();
            summary.FullSummaryFromX([.08, .04, .03, last], 4, "x", .95, 25, 75, 1);
            return summary.Skewness;
        }
        check(Skewness(.09) == 0 && Skewness(.090000001) > 0 && Skewness(.089999999) < 0, $"Univariate summary: skewness {Skewness(.09):R}");

        // Three questions without any correlation: alpha is 0, and also when one of them is dropped
        foreach (double scale in new[] { 1, .1, .3, .7 })
        {
            ParameterBag answers = Inputs(("data", Data(new[] { new[] { 0, 0, 1, 1 }, new[] { 0, 1, 0, 1 }, new[] { 0, 1, 1, 0 } }
                .Select(item => item.Select(v => .2 + v * scale).ToArray()).ToArray())), ("ci", .95), ("correctForReversal", false));
            answers["context"] = Regress.RptPrincipalComponentsRegressionCovariance(answers).ParameterBag["context"];
            ParameterBag alpha = Regress.RptCronbach(answers).ParameterBag;
            check(alpha["raw_t"].AsDouble == 0 && alpha["standard_t"].AsDouble == 0 && Rows(alpha, "*raw").Concat(Rows(alpha, "*standard")).All(row => row["a"].AsDouble == 0),
                $"Alpha of questions without correlation, scale {scale}: {alpha["raw_t"].AsDouble:R}, {alpha["standard_t"].AsDouble:R}, " +
                string.Join(" ", Rows(alpha, "*raw").Concat(Rows(alpha, "*standard")).Select(row => row["a"].AsDouble.ToString("R"))));
        }

        // Two observers whose readings have nothing to do with each other: every pair of the three values once
        foreach (double scale in new[] { 1, .1, .3, .7 })
        {
            double[] one = Enumerable.Range(0, 9).Select(i => i / 3 * scale).ToArray(), two = Enumerable.Range(0, 9).Select(i => i % 3 * scale).ToArray();
            ParameterBag agreement = Agreement.RptUniversalAgreement(Inputs(("data", Data([.. one, .. two])),
                ("raters", Names("Observer", Enumerable.Range(0, 18).Select(i => i < 9 ? "A" : "B"))),
                ("objects", Names("Object", Enumerable.Range(0, 18).Select(i => "object " + (i % 9 + 1)))))).ParameterBag;
            check(agreement["R"].AsDouble == 0, $"Universal agreement by chance alone, scale {scale}: {agreement["R"].AsDouble:R}");
        }

        // The middle observation lies on the line
        ParameterBag line = Regress.RptMultipleLinearRegression(Inputs(("ci", .95), ("calculateIntercept", true), ("outcome", Data([.3, .1, .3, .5, .3])),
            ("predictors", Data([1, 2, 3, 4, 5])))).ParameterBag;
        line.AddInput("ci", .95);
        foreach (string save in new[] { "saveFittedY", "saveJackknife", "saveStudentised" }) line.AddInput(save, false);
        double[] residuals = Rows(Regress.RptMultipleLinearRegressionResiduals(line).ParameterBag, "*yfit").Select(row => row["res"].AsDouble).ToArray();
        check(residuals[2] == 0 && residuals.Where((r, i) => i != 2).All(r => Math.Abs(r) > .01), "Residual of an observation on the line: " + string.Join(" ", residuals));

        // The selection of predictors for an outcome that does not vary: every model fits as the intercept alone does
        double[] total = [4, 2, 5, 5, 5, 5, 3, 2, 5, 1, 1, 3, 2, 2, 1];
        foreach (bool varies in new[] { false, true })
        {
            double[] responses = (double[])total.Clone();
            if (varies) responses[7]--;
            ParameterBag fit = Regress.RptLogisticRegression(host, Inputs(("total", Data(total)), ("response", Data(responses)),
                ("predictors", Data(Enumerable.Range(0, total.Length).Select(i => (2 * i + 1) / 10.0).ToArray(), Enumerable.Range(0, total.Length).Select(i => (double)(i * i % 7)).ToArray())),
                ("grouping", "grouped"), ("intercept", true), ("weights", false), ("gamma", .95))).ParameterBag;
            IList<ParameterBag> models = Rows(Regress.RptLogisticRegressionModelSelection(host, fit).ParameterBag, "*parameters");
            check(models.Count > 1 && models.All(model => varies
                ? model["r2"].AsDouble is >= 0 and <= 1 && model["x2dev"].AsDouble >= 0
                : model["r2"].AsDouble == Constant.MISSING && model["x2dev"].AsDouble == 0 && model["p_dev"].AsDouble == 1 && model["aic"].AsDouble == 2 * model["ncoef"].AsDouble),
                $"Selection of predictors, outcome varies {varies}: " + string.Join("; ", models.Select(model => $"{model["aic"].AsDouble:R} {model["r2"].AsDouble:R} {model["x2dev"].AsDouble:R} {model["p_dev"].AsDouble:R}")));
        }

        // The plots of a straight line with its intervals come to an end, also when every x is the same (one of them went on for ever)
        foreach (bool varies in new[] { false, true })
            foreach ((Func<ParameterBag, StepOutput> plot, string confidence) in new (Func<ParameterBag, StepOutput>, string)[] { (Regress.PlotSeCi, "reggamma"), (Regress.PlotPredictionInterval, "gamma") })
            {
                ChartDefinition chart = (ChartDefinition)plot(Inputs(("y", Data([2, 2, 3, 2, 2])), ("x", Data(varies ? [1, 2, 3, 4, 5] : [2, 2, 2, 2, 2])), (confidence, .95))).ParameterBag["chart"].AsObject;
                string said = "";
                Task drawing = Task.Run(() =>
                {
                    try { using IChartRenderer renderer = ChartRendererFactory.ChartRendererFor(chart, ChartRendererFactory.NULL_FACTORY); renderer.Plot(null, false); }
                    catch (Exception ex) { said = ex.Message; }
                });
                bool ended = drawing.Wait(TimeSpan.FromSeconds(20));
                check(ended && (varies ? said.Length == 0 : said.Contains("range of zero")), $"Plot of a line with its interval ({confidence}), x varies {varies}: ended {ended} {said}");
            }
    }
}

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
        foreach (int n in Enumerable.Range(4, 57).Append(4096))
        {
            double[] x = Enumerable.Range(1, n).Select(i => i / 10.0).ToArray(), y = (double[])x.Clone();
            double Score() => Nonparametric.RptSpearman(Inputs(("data", Data(x, y)), ("gamma", .95))).ParameterBag["ix"].AsDouble;
            double same = Score();
            (y[0], y[1]) = (y[1], y[0]);
            double swapped = Score();
            check(same == 0 && swapped == 2, $"Spearman's score of {n} pairs: {same:R}, {swapped:R}");
        }

        ParameterBag Crossover(double last) => Anova.RptCrossover(Inputs(("gamma", .95), ("group1drug", Data([.4, .7, .1])), ("group1placebo", Data([.3, .5, last])),
            ("group2drug", Data([.5, .2, .9])), ("group2placebo", Data([.1, .3, .6])))).ParameterBag;
        check(Crossover(.4)["grp1_diff"].AsDouble == 0, "Crossover: mean difference of the first group");
        check(Math.Abs(Crossover(.400003)["grp1_diff"].AsDouble + .000001) < 1e-12, "Crossover: a small difference stays");

        // Adding an exact common offset leaves both tests unchanged. One unit is eight
        // binary steps at this magnitude. The two half-unit effects must survive.
        foreach ((double offset, double step) in new[] { (0.0, 1.0), (6e14, 1.0), (-6e14, 1.0), (80.0, Math.ScaleB(1.0, -43)) })
        {
            double[] sample = Enumerable.Range(0, 20).Select(i => offset + step * (i % 2 == 0 ? -1 : 1)).ToArray();
            ParameterBag welch = Anova.RptEqualityOfVariance(Inputs(("data", Data(sample, sample.Select(v => v + step).ToArray())))).ParameterBag;
            check(Math.Abs(welch["fWelch"].AsDouble - 9.5) < 1e-12 && Math.Abs(welch["pWelch"].AsDouble - .00381318888046412) < 1e-12,
                $"Welch under translation by {offset}");
            double[] drug = Enumerable.Range(0, 40).Select(i => offset + step * (i % 2 == 0 ? 0 : 2)).ToArray();
            double[] placebo = Enumerable.Range(0, 40).Select(i => offset + step * (i % 2 == 0 ? -2 : 3)).ToArray();
            ParameterBag treatment = Anova.RptCrossover(Inputs(("gamma", .95), ("group1drug", Data(drug)), ("group1placebo", Data(placebo)),
                ("group2drug", Data(drug)), ("group2placebo", Data(placebo)))).ParameterBag;
            check(treatment["treatment_diff"].AsDouble == step && Math.Abs(treatment["treatment_p"].AsDouble - .00426812325374119) < 1e-12,
                $"Crossover under translation by {offset}");
        }

        // Four unit changes among 64 readings give means of +/-1/16 around the
        // baseline. SS between = 1/2 and SS within = 15/2 even after translation.
        foreach (double baseline in new[] { 0d, 1e14, -1e14, 6e14, -6e14, 1e14 + .5, -1e14 - .25, 6e14 + .25, -6e14 - .5 })
        {
            double[] up = Enumerable.Range(0, 64).Select(i => baseline + (i < 4 ? 1 : 0)).ToArray();
            double[] down = Enumerable.Range(0, 64).Select(i => baseline - (i < 4 ? 1 : 0)).ToArray();
            double[] unchanged = Enumerable.Repeat(baseline, 64).ToArray();
            const double expectedP = .00442696005570184;
            var one = Anova.RptOneWay(Inputs(("data", Data(up, down)))).ParameterBag;
            check(one["b_sum"].AsDouble == .5 && one["w_sum"].AsDouble == 7.5 && one["t_sum"].AsDouble == 8 &&
                Math.Abs(one["f"].AsDouble - 8.4) < 1e-12 && Math.Abs(one["p"].AsDouble - expectedP) < 1e-12,
                $"One way ANOVA of sparse changes around {baseline}");
            var cacheMeans = (double[])one["mean"].AsObject;
            check(cacheMeans[0] == baseline + .0625 && cacheMeans[1] == baseline - .0625, $"One way ANOVA means on the input scale {baseline}");
            foreach (bool cached in new[] { false, true })
            {
                var compare = Inputs(("data", Data(up, down)), ("gamma", .95), ("variables", new[] { 0, 1 }),
                    ("comparisons", 1), ("indexvariable", new[] { 1 }));
                if (cached)
                    foreach (string key in new[] { "mean", "tnx", "dfres", "msres", "oneway_offsets" })
                        if (one.TryGetValue(key, out var value)) compare[key] = value;
                var bonf = Anova.RptBonferroni(compare).ParameterBag;
                check(bonf["a-b"].AsDouble == .125 && Math.Abs(bonf["p"].AsDouble - expectedP) < 1e-12,
                    $"Bonferroni at {baseline}, cached {cached}");
                foreach (var report in new Func<ParameterBag, StepOutput>[] { Anova.RptTukey, Anova.RptScheffe, Anova.RptNewmanKeuls, Anova.RptDunnett })
                {
                    var compared = report(compare).ParameterBag;
                    check(Math.Abs(Rows(compared, "*differences")[0]["delta"].AsDouble) == .125, $"{report.Method.Name} at {baseline}, cached {cached}");
                    if (compared.ContainsKey("*summary"))
                        foreach (var row in Rows(compared, "*summary"))
                            check(row["mean"].AsDouble == cacheMeans[row["cf1"].AsString == "v0" ? 0 : 1],
                                $"{report.Method.Name} displayed mean at {baseline}, cached {cached}");
                }
            }

            var same = Anova.RptOneWay(Inputs(("data", Data(up, up.Reverse().ToArray())))).ParameterBag;
            check(same["f"].AsDouble == 0 && same["p"].AsDouble == 1, $"One way ANOVA of identical means around {baseline}");
            var welch = Anova.RptEqualityOfVariance(Inputs(("data", Data(up, down)))).ParameterBag;
            check(Math.Abs(welch["fWelch"].AsDouble - 8.4) < 1e-12 && Math.Abs(welch["pWelch"].AsDouble - expectedP) < 1e-12,
                $"Welch ANOVA of sparse changes around {baseline}");
            var cross = Anova.RptCrossover(Inputs(("gamma", .95), ("group1drug", Data(up)), ("group1placebo", Data(unchanged)),
                ("group2drug", Data(up)), ("group2placebo", Data(unchanged)))).ParameterBag;
            check(cross["treatment_mag"].AsDouble == .0625 && Math.Abs(cross["treatment_p"].AsDouble - expectedP) < 1e-12,
                $"Crossover with four unit changes in each sequence around {baseline}");
            double[] left = Enumerable.Range(0, 64).Select(i => baseline + (i % 2 == 0 ? -1 : 1)).ToArray();
            double[] right = Enumerable.Range(0, 64).Select(i => baseline + (i % 2 == 0 ? -1 : i < 12 ? 2 : 1)).ToArray();
            var levene = Anova.RptEqualityOfVariance(Inputs(("data", Data(left, right)))).ParameterBag;
            check(Math.Abs(levene["f"].AsDouble - 189.0 / 29) < 1e-12 && Math.Abs(levene["pLevene"].AsDouble - .01187639828744923) < 1e-12,
                $"Levene W50 with six changes to the absolute deviations around {baseline}");
        }

        // Both the common offset and the contrasts can have fractional parts.
        // Translating and rescaling the four changes leaves all these tests unchanged.
        foreach (double baseline in new[] { 1e14 + .25, -1e14 - .5, 6e14 + .5, -6e14 - .25 })
        foreach (double step in new[] { 1.0, .5, .25 })
        {
            double[] up = Enumerable.Range(0, 64).Select(i => baseline + (i < 4 ? step : 0)).ToArray();
            double[] down = Enumerable.Range(0, 64).Select(i => baseline - (i < 4 ? step : 0)).ToArray();
            double[] flat = Enumerable.Repeat(baseline, 64).ToArray();
            var one = Anova.RptOneWay(Inputs(("data", Data(up, down)))).ParameterBag;
            var welch = Anova.RptEqualityOfVariance(Inputs(("data", Data(up, down)))).ParameterBag;
            check(Math.Abs(one["f"].AsDouble - 8.4) < 1e-12 && Math.Abs(welch["fWelch"].AsDouble - 8.4) < 1e-12,
                $"Fractional offset {baseline:R}, contrast {step}: one way and Welch");
            var interaction = Anova.RptCrossover(Inputs(("gamma", .95), ("group1drug", Data(up)), ("group1placebo", Data(flat)),
                ("group2drug", Data(flat)), ("group2placebo", Data(down)))).ParameterBag;
            check(interaction["tpi_sum"].AsDouble == step / 8 && Math.Abs(interaction["tpi_p"].AsDouble - .00442696005570184) < 1e-12,
                $"Fractional offset {baseline:R}, contrast {step}: crossover interaction");
        }

        // A difference between integer means can be smaller than one input step.
        double[] many = Enumerable.Range(0, 4096).Select(i => 6e14 + (i % 2 == 0 ? -1 : 1)).ToArray();
        double[] some = many.Select((value, i) => i % 8 == 0 ? value + 1 : value).ToArray();
        ParameterBag sparse = Anova.RptEqualityOfVariance(Inputs(("data", Data(many, some)))).ParameterBag;
        check(Math.Abs(sparse["fWelch"].AsDouble - 585.0 / 17) < 1e-12, "Welch with a change to every eighth reading");

        foreach (double origin in new[] { 0d, 6e14, -6e14 })
        {
            double[] v = [origin, origin, origin + 1];
            var lev = Anova.RptEqualityOfVariance(Inputs(("data", Data(v, [origin, origin + 2, origin + 3])))).ParameterBag;
            check(Math.Abs(lev["f"].AsDouble - 1) < 1e-12, $"Levene with common origin {origin}");
            DataFrame placebo = Data([origin, origin, origin]);
            var interaction = Anova.RptCrossover(Inputs(("gamma", .95), ("group1drug", Data(v)), ("group1placebo", placebo),
                ("group2drug", Data([origin, origin + 1, origin + 1])), ("group2placebo", placebo))).ParameterBag;
            check(Math.Abs(interaction["tpi_t"].AsDouble + 1 / Math.Sqrt(2)) < 1e-12, $"Crossover interaction with common origin {origin}");
        }

        double[] equalA = [100, 100.1, 100.2], equalB = [100, 100.15, 100.15];
        check(Anova.RptEqualityOfVariance(Inputs(("data", Data(equalA, equalB)))).ParameterBag["fWelch"].AsDouble == 0,
            "Welch equal decimal means after removing a common offset");
        check(Anova.RptCrossover(Inputs(("gamma", .95), ("group1drug", Data(equalA)), ("group1placebo", Data(equalB)),
            ("group2drug", Data(equalB)), ("group2placebo", Data(equalA)))).ParameterBag["grp1_diff"].AsDouble == 0,
            "Crossover equal decimal means after pairing");

        ParameterBag shifted = Regress.RptMultipleLinearRegression(Inputs(("ci", .95), ("calculateIntercept", true),
            ("outcome", Data([6e14 + 3, 6e14 - 4, 6e14 + 1, 6e14 - 3, 6e14 + 3])), ("predictors", Data([1, 2, 3, 4, 5])))).ParameterBag;
        shifted.AddInput("ci", .95);
        foreach (string save in new[] { "saveFittedY", "saveJackknife", "saveStudentised" }) shifted.AddInput(save, false);
        check(Math.Abs(Rows(Regress.RptMultipleLinearRegressionResiduals(shifted).ParameterBag, "*yfit")[2]["res"].AsDouble - 1) < 1e-12,
            "A one-unit residual at the mean predictor survives a common offset");

        // At a large offset a rounding allowance based on the uncentred y can
        // otherwise be greater than the entire residual standard deviation.
        foreach (double origin in new[] { 0.0, 6e14, -6e14 })
        {
            double[] xValues = [0, 1, 2, 3];
            double[] yValues = [origin, origin + 2, origin + 2, origin + 4];
            SimpleLinearRegressionContext simple = new(xValues, yValues, "x", "y");
            simple.CalculateLeastSquaresMethod();
            check(!simple.IsPerfectCorrelation && Math.Abs(simple.Slope - 1.2) < 1e-13 &&
                Math.Abs(simple.SSY - 8) < 1e-12 && Math.Abs(simple.SSREG - 7.2) < 1e-12 &&
                Math.Abs(simple.ResidualSS - .8) < 1e-12 && Math.Abs(simple.R * simple.R - .9) < 1e-12 &&
                Math.Abs(simple.YIntercept - (origin + .2)) < 1e-12 && yValues[0] == origin,
                $"Simple regression with a common offset {origin}");

            ParameterBag multiple = Regress.RptMultipleLinearRegression(Inputs(("ci", .95), ("calculateIntercept", true),
                ("outcome", Data(yValues)), ("predictors", Data(xValues)))).ParameterBag;
            multiple.AddInput("ci", .95);
            ParameterBag analysis = Regress.RptMultipleLinearRegressionAnova(host, multiple).ParameterBag;
            check(Math.Abs(analysis["tot_sum"].AsDouble - 8) < 1e-11 && Math.Abs(analysis["reg_sum"].AsDouble - 7.2) < 1e-11 &&
                Math.Abs(analysis["res_sum"].AsDouble - .8) < 1e-11 && Math.Abs(analysis["r2"].AsDouble - 90) < 1e-10,
                $"Multiple regression with a common offset {origin}");

            // The deviations from the mean are orthogonal to both x and x squared.
            // The fitted curve is constant but the observed response varies.
            double[] pattern = [0, -1, -1, 0, -1, 0, 0, -1];
            ParameterBag polynomial = Regress.RptPolynomialRegression(Inputs(("degree", "2"),
                ("x", Data([1, 2, 3, 4, 5, 6, 7, 8])), ("y", Data(pattern.Select(v => origin + v).ToArray())))).ParameterBag;
            polynomial.AddInput("ci", .95);
            ParameterBag quadratic = Regress.RptMultipleLinearRegressionAnova(host, polynomial).ParameterBag;
            check(Math.Abs(quadratic["tot_sum"].AsDouble - 2) < 1e-11 && Math.Abs(quadratic["res_sum"].AsDouble - 2) < 1e-11 &&
                quadratic["reg_sum"].AsDouble == 0 && quadratic["f"].AsDouble == 0 && quadratic["p"].AsDouble == 1,
                $"Polynomial with level fit and genuine residual variation at {origin}");

            SimpleLinearRegressionContext exact = new(xValues, [origin, origin + 2, origin + 4, origin + 6], "x", "y");
            exact.CalculateLeastSquaresMethod();
            check(exact.IsPerfectCorrelation && exact.ResidualSS == 0 && exact.Slope == 2 && exact.YIntercept == origin,
                $"A genuine perfect fit remains perfect at {origin}");
        }

        // The through-origin line and a real intercept at x = 0 have distinct answers.
        foreach (double intercept in new[] { 0.0, Math.ScaleB(1.0, -52), .125 })
        {
            SimpleLinearRegressionContext fit = new([0, 0, 1, 1], [intercept, intercept, 1, 1], "x", "y");
            fit.CalculateLeastSquaresMethod();
            check(fit.YIntercept == intercept, $"Intercept at the origin {intercept:R}");
        }

        foreach (double high in new[] { 9e14, -9e14 })
        {
            SimpleLinearRegressionContext twoLevels = new([0, high, high, high], [.125, high, high, high], "x", "y");
            twoLevels.CalculateLeastSquaresMethod();
            check(twoLevels.YIntercept == .125, $"A small intercept beside the other predictor level {high}");
        }

        // Different units on the first, independent, variable leave the second variance intact.
        ParameterBag principal = Regress.RptPrincipalComponentsRegressionCovariance(
            Inputs(("data", Data([5e7, -5e7, 0, 0], [0, 0, 1, -1])), ("correctForReversal", false))).ParameterBag;
        check(Math.Abs(Rows(principal, "*table")[1]["eigen"].AsDouble - 2.0 / 3.0) < 1e-14,
            "Covariance PCA of two uncorrelated variables with different scales");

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

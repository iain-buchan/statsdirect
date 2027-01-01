using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.Utilities;

internal static class ReportsBesideR
{
    private static readonly Host Host = new(1, 0, false, false);

    private static DataFrame Frame(params double[][] data)
    {
        DataFrame frame = new();
        foreach (double[] numbers in data) frame.Variables.Add(new DoubleVariable(numbers, "x" + frame.Variables.Count));
        return frame;
    }

    private static ParameterBag Columns(string names, params double[][] data)
    {
        ParameterBag bag = new();
        int i = 0;
        foreach (string key in names.Split(' ')) bag[key] = FilledParameterFactory.Input(Frame(data[i++]));
        bag["gamma"] = FilledParameterFactory.Input(.95);
        return bag;
    }

    private static IList<ParameterBag> Rows(ParameterBag bag, string key) =>
        bag.TryGetValue("*" + key, out var value) && value.AsObject is IList<ParameterBag> rows ? rows : [];

    public static void Run(Action<bool, string> check)
    {
        Bias(check);
        // Adding a constant to all eight effects and confidence limits leaves
        // their standardised deviations unchanged. Check ordinary and tied limits.
        foreach (double origin in new[] { 0d, 6e14, -6e14 })
        foreach (bool symmetric in new[] { false, true })
        {
            double[] effect = new double[9], lower = new double[9], upper = new double[9];
            for (int i = 1; i <= 8; i++)
            {
                effect[i] = origin + (i > 4 ? 1 : 0);
                double width = symmetric ? Math.Min(i, 9 - i) : i;
                lower[i] = effect[i] - width;
                upper[i] = effect[i] + width;
            }
            double level = .95;
            ParameterBag figures = new();
            Meta.Metabias(Host, figures, effect, lower, upper, 8, ref level, StatsDirect.Charting.Transformation.None);
            double tau = symmetric ? 0 : 4.0 / 7;
            double p = symmetric ? 1 : .06101190476190477;
            check(Math.Abs(figures["tau"].AsDouble - tau) < 1e-14 &&
                  Math.Abs(figures["p2"].AsDouble - p) < 1e-14,
                  $"Begg with common origin {origin} and symmetric limits {symmetric}");
        }
        Effect(check);
        Multiple(check);
        Components(check);
    }

    private static void Bias(Action<bool, string> check)
    {
        // Equal numbers of events. Five log ratios are zero, and the other four cancel in pairs.
        double[] events = [2,3,4,5,6,7,8,9,10], p = [2,1,1,2,2,2,2,1,1], q = [2,1,2,2,1,1,2,2,1];
        foreach (bool reverse in new[] { false, true })
        {
            if (reverse) { Array.Reverse(events); Array.Reverse(p); Array.Reverse(q); }
            var ratio = Meta.RptMetaIncidenceRateRatio(Host, Columns("pt1 a pt2 b", p, events, q, events)).ParameterBag;
            var bias = Rows(ratio, "egger").Single();
            check(bias["tau"].AsDouble == 0 && bias["p2"].AsDouble == 1, "Rate ratios: studies at the pooled estimate tie in either order");
        }
        double[] two = [2,2,2,2,2,2], three = [3,3,3,3,3,3];
        var peto = Meta.RptPetoMeta(Host, Columns("sn sr xn xr", two, two, [6,6,6,6,6,6], three)).ParameterBag;
        check(peto["qc"].AsDouble == 0 && peto["xp"].AsDouble == 1, "Peto: identical estimates give Q zero and P one");
        var changed = Meta.RptPetoMeta(Host, Columns("sn sr xn xr", two, two, [6,6,6,6,6,6], [3,3,3,3,3,4])).ParameterBag;
        check(changed["qc"].AsDouble > 0 && changed["xp"].AsDouble < 1, "Peto: a difference remains");
        var difference = Meta.RptMetaIncidenceRateDifference(Host, Columns("pt1 a pt2 b",
            [2,1,1,2,2,2,2], [5,3,3,5,5,5,5], [2,2,2,2,1,1,2], [2,1,1,2,2,2,2])).ParameterBag;
        double[] s = [1,1,3,5], x = [5,3,1,1];
        var risk = Meta.RptRelativeRiskMeta(Host, Columns("sn sr xn xr", s, s, x, x)).ParameterBag;
        foreach (var bag in new[] { difference, risk })
        {
            var egger = Rows(bag, "egger").Single();
            check(egger["a"].AsDouble == 0 && egger["p"].AsDouble == 1 && egger["cl"].AsDouble == -egger["cu"].AsDouble,
                "Egger: cancelling bias for " + (bag == risk ? "relative risk" : "rate difference"));
        }
        foreach (string side in new[] { "sr", "xr" })
        {
            var invalid = Columns("sn sr xn xr", s, s, x, x);
            invalid[side] = FilledParameterFactory.Input(Frame([6,1,1,1]));
            try { Meta.RptRelativeRiskMeta(Host, invalid); check(false, side + " exceeds total"); }
            catch (StatsDirect.Templates.InvalidDataException e) { check(e.Message.Contains("must not be more than the sample size"), side + ": all may respond"); }
        }
    }

    private static void Effect(Action<bool, string> check)
    {
        foreach (string mode in new[] { "d", "g", "m" })
        {
            var bag = Columns("en em es cn cm cs g", [2,2,2,5,2,4,1,4], [3,2,5,2,3,3,1,2], [4,5,4,5,4,4,3,1],
                [3,1,3,1,5,2,4,3], [3,3,1,3,2,1,4,4], [2,5,8,11,14,17,20,23], [0,.1,.2,.3,.4,.5,.6,.7]);
            bag["type"] = FilledParameterFactory.Input(mode);
            DataFrame strata = new();
            strata.Variables.Add(new StringVariable(["A","B","C","D","E","F","G","H"], "trial"));
            bag["strata"] = FilledParameterFactory.Input(strata);
            var result = Meta.RptEffect(Host, bag).ParameterBag;
            var pool = Rows(result, "poolok").SingleOrDefault();
            check(Rows(result, "approximate").Select(row => row["lb"].AsString).SequenceEqual(["A","C","E","F","H"]) &&
                Rows(result, "excluded").Select(row => row["study"].AsString).SequenceEqual(["B","D","G"]),
                "Effect " + mode + ": name the three omitted studies and keep the labels of those pooled");
            check(pool != null && pool["df"].AsDouble == 4 && Rows(result, "egger").Count == 1, "Effect " + mode + ": only five contribute");
            if (mode == "d") check(pool != null && Math.Abs(pool["dplus"].AsDouble - .09051003728155756) < 1e-12 &&
                Math.Abs(pool["qc"].AsDouble - .21835761675705798) < 1e-12, "Effect: fixed estimate and Q independently calculated from the five studies");
        }
        var gap = Columns("en cn g", [4,Constant.MISSING,1,5], [4,Constant.MISSING,3,5], [.1,Constant.MISSING,.2,.3]);
        gap["type"] = FilledParameterFactory.Input("g");
        var numbered = Meta.RptEffect(Host, gap).ParameterBag;
        check(Rows(numbered,"excluded").Single()["study"].AsString == "stratum 2" &&
              Rows(numbered,"approximate").Select(row => row["st"].AsDouble).SequenceEqual([1.0,3.0]),
              "Effect: empty rows do not change the numbering of retained or excluded studies");
        foreach (int valid in new[] { 0, 1, 3, 4 })
        {
            double[] n = Enumerable.Range(0,5).Select(i => i < valid ? 5.0 : 1.0).ToArray();
            var bag = Columns("en cn g", n, [9,8,7,6,5], [1,1.2,.5,.7,.2]);
            bag["type"] = FilledParameterFactory.Input("g");
            try
            {
                var result = Meta.RptEffect(Host, bag).ParameterBag;
                check(valid > 0 && Rows(result,"approximate").Count == valid && Rows(result,"poolok").Count == (valid > 1 ? 1 : 0) &&
                      Rows(result,"egger").Count == (valid >= 4 ? 1 : 0), $"Effect: pooling and bias with {valid} valid studies");
            }
            catch (TemplateOperationCancelledException e) { check(valid == 0 && e.Message.Contains("two"), "Effect: no study can be pooled"); }
        }
    }

    private static void Multiple(Action<bool, string> check)
    {
        double[] y = [7,11,3,4,11,10,11,10,9,6,7];
        foreach (int sign in new[] { 1, -1 })
        {
            double[] x = [7,6,9,10,11,10,11,4,3,11,7];
            foreach (bool intercept in new[] { true, false })
            {
                var bag = Columns("outcome predictors", y, x.Select(v => sign * v).ToArray());
                bag["calculateIntercept"] = FilledParameterFactory.Input(intercept);
                bag["ci"] = bag["gamma"];
                var fit = Regress.RptMultipleLinearRegression(bag).ParameterBag;
                bag["context"] = fit["context"];
                var anova = Regress.RptMultipleLinearRegressionAnova(Host, bag).ParameterBag;
                check(anova["r"].AsDouble > 0 && Math.Abs(Math.Pow(anova["r"].AsDouble,2)*100 - anova["r2"].AsDouble) < 1e-11,
                    "Multiple R: the magnitude for either sign, including through the origin");
                if (intercept)
                {
                    string limits = anova["r_extra"].AsString;
                    check(Math.Abs(anova["r"].AsDouble - .16995614035087717) < 1e-13 && limits.Contains("= 0 to 0.6986065"), "Multiple R: map a Fisher interval containing zero to magnitudes");
                }
                else check(!anova.ContainsKey("r_extra"), "No Pearson interval for an uncentred correlation");
            }
        }
        // stats::cor.test gives a wholly negative interval for the first example.
        // Its ends exchange places when reported on the magnitude scale.
        foreach (bool exact in new[] { false, true })
        {
            double[] x = [1,2,3,4,5,6,7,8];
            double[] outcome = exact ? [8,7,6,5,4,3,2,1] : [9,7,8,4,5,3,2,1];
            var bag = Columns("outcome predictors", outcome, x);
            bag["calculateIntercept"] = FilledParameterFactory.Input(true);
            bag["ci"] = bag["gamma"];
            bag["context"] = Regress.RptMultipleLinearRegression(bag).ParameterBag["context"];
            var anova = Regress.RptMultipleLinearRegressionAnova(Host, bag).ParameterBag;
            string limits = anova["r_extra"].AsString;
            check(exact ? anova["r"].AsDouble == 1 && limits.Contains("= 1 to 1")
                        : limits.Contains("= 0.7664758") && limits.Contains(" to 0.9920957"),
                "Multiple R: interval for a negative " + (exact ? "perfect" : "strong") + " association");
        }
    }

    private static void Components(Action<bool,string> check)
    {
        ParameterBag bag = new();
        bag["data"] = FilledParameterFactory.Input(Frame([3,1],[2,3],[5,3],[1,3]));
        bag["correctForReversal"] = FilledParameterFactory.Input(true);
        var pca = Regress.RptPrincipalComponentsRegressionCovariance(bag).ParameterBag;
        var table = Rows(pca, "table");
        check(Math.Abs(table[0]["eigen"].AsDouble - 6.5) < 1e-12 && table.Skip(1).All(row => row["eigen"].AsDouble == 0 && row["prop"].AsDouble == 0), "Covariance: rank one, three null components");
        // z = x + y, while the second component is proportional to x - y.
        bag["data"] = FilledParameterFactory.Input(Frame([1,-1,1,-1],[1,-1,-1,1],[2,-2,0,0]));
        bag["context"] = Regress.RptPrincipalComponentsRegressionCovariance(bag).ParameterBag["context"];
        var loadings = Rows(Regress.RptPrincipalComponentsRegressionCoefficients(bag).ParameterBag, "var");
        var scores = Rows(Regress.RptPrincipalComponentsRegressionScores(bag).ParameterBag, "row");
        check(Rows(loadings[2],"res")[1]["res"].AsDouble == 0 && Math.Abs(Rows(loadings[0],"res")[1]["res"].AsDouble) > .7,
            "Coefficients: z contributes nothing to the contrast of x and y");
        check(scores.All(row => Rows(row,"res")[2]["res"].AsDouble == 0) &&
            Rows(scores[0],"res")[1]["res"].AsDouble == 0 && Math.Abs(Rows(scores[2],"res")[1]["res"].AsDouble) > 1.4,
            "Scores: the exact dependence and cancelling contrast give zeros");
        bag["data"] = FilledParameterFactory.Input(Frame([1e-10,-1e-10,0,0],[0,0,2e-10,-2e-10]));
        table = Rows(Regress.RptPrincipalComponentsRegressionCovariance(bag).ParameterBag, "table");
        check(table.All(row => row["eigen"].AsDouble > 0 && row["eigen"].AsDouble < 1e-18), "Covariance: small genuine eigenvalues survive");
    }
}

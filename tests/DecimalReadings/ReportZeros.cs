using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Templates;

/// <summary>Contrasts that vanish exactly, and small but genuine differences alongside them.</summary>
internal static class ReportZeros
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

    private static ClassifierVariable Categories(string name, string labels) => new()
    {
        Title = name, Data = labels.Select(c => (double)(c - 'A')).ToArray(),
        Groups = labels.Distinct().Order().Select(c => new Group(c.ToString(), c - 'A') { NBin = labels.Count(x => x == c) }).ToList()
    };

    private static ParameterBag Row(ParameterBag bag, string table, int index = 0) =>
        ((IList<ParameterBag>)bag[table].AsObject)[index];

    public static void Run(Action<bool, string> check)
    {
        Host host = new(1, 0, false, false);
        void Zero(ParameterBag bag, string name, string label, string p = null)
        {
            check(bag[name].AsDouble == 0, $"{label} {name} = {bag[name].AsDouble:R}, expected 0");
            if (p != null) check(bag[p].AsDouble == 1, $"{label} {p} = {bag[p].AsDouble:R}, expected 1");
        }

        // The corrected odds ratio of every table is 9.
        DataFrame counts = Data([12, 5, 12]);
        ParameterBag woolf = Tables.RptChiWoolfWorksheet(Inputs(("sn", counts), ("sr", counts), ("xn", Data([16, 9, 16])),
            ("xr", counts), ("cco", .95), ("show_intermediates", true))).ParameterBag;
        Zero(Row(woolf, "*combined_with_haldane"), "het_chi_2x", "Woolf heterogeneity", "het_chi_px");
        ParameterBag uncorrected = Tables.Woolf(new double[,] { { 0, 0, 0, 0, 0 }, { 0, 1, 1, 1, 9 },
            { 0, 3, 1, 1, 3 }, { 0, 9, 1, 1, 1 } }, 3, true, 1.96, .95, out _);
        Zero(Row(uncorrected, "*combined_no_haldane"), "het_chi_2", "Uncorrected Woolf heterogeneity", "het_chi_p");
        check(Row(uncorrected, "*combined_with_haldane")["het_chi_2x"].AsDouble > 0, "Haldane correction gives unequal odds ratios");

        // R by C from the worksheet or screen uses the same calculations as each table in Crosstabs.
        ParameterBag Table(DataFrame data) => Chi.RptChiRbyC(host, Inputs(("cco", .95), ("data", data), ("doExact", false),
            ("doMonteCarlo", false), ("show_pc", true), ("xp", false), ("cs", false), ("xs", false), ("specify_scores", false))).ParameterBag;
        ParameterBag trend = Table(Data([5, 5, 5], [3, 3, 3], [3, 3, 3]));
        Zero(trend, "r", "Table correlation");
        Zero(trend, "chit", "Table linear trend", "pt");
        Zero(Table(Data([1, 2], [1, 2], [1, 2])), "chie", "Table mean scores", "pe");
        ParameterBag associated = Table(Data([3, 1], [1, 3]));
        check(associated["r"].AsDouble == .5 && associated["chit"].AsDouble == 1.75 && associated["chie"].AsDouble == 1.75,
            "Table with nonzero correlation, linear trend and mean scores");

        // The occupied columns of the weight matrix are constant. The unweighted agreement is not zero.
        DataFrame ratings = new(Categories("first", "ABCBAAA"));
        ratings.Variables.Add(Categories("second", "ABBBBBB"));
        ParameterBag kappa = Tables.RptKappa(host, Inputs(("responses", ratings), ("method", "3"),
            ("weights", Data([4, 4, 4], [8, 8, 8], [2, 3, 1])), ("ci", .95))).ParameterBag;
        foreach (string value in new[] { "kappaw", "sekwci", "fromw", "tow" }) Zero(kappa, value, "Weighted agreement");
        check(Math.Abs(kappa["kappa"].AsDouble - 5.0 / 33) < 1e-15, "Unweighted kappa is 5/33");

        ParameterBag cuzick = Nonparametric.RptCuzick(Inputs(("data", Data([.02, .01], [.02, .01])), ("scores", Data([.05, .04])))).ParameterBag;
        Zero(cuzick, "z", "Cuzick", "p_2");
        Zero(Row(cuzick, "*ties"), "ztie", "Cuzick with ties", "p_2tie");
        ParameterBag ordered = Nonparametric.RptCuzick(Inputs(("data", Data([1, 2], [3, 4])))).ParameterBag;
        check(Math.Abs(ordered["z"].AsDouble - 2 / Math.Sqrt(5.0 / 3)) < 1e-14, "Cuzick with strictly ordered groups");
        foreach (bool covariance in new[] { false, true })
        {
            ParameterBag answers = Inputs(("data", Data([.03, .01, .01, .03, .01, .01], [.01, .02, .02, .03, .03, .01])),
                ("ci", .95), ("correctForReversal", true));
            answers["context"] = (covariance ? Regress.RptPrincipalComponentsRegressionCovariance(answers)
                : Regress.RptPrincipalComponentsRegressionCorrelation(answers)).ParameterBag["context"];
            Zero(Regress.RptCronbach(answers).ParameterBag, "raw_t", covariance ? "Alpha after covariance" : "Alpha after correlation");
        }

        ParameterBag Stratified(string stage, string stratum, double[] deaths, double[] times)
        {
            ParameterBag test = Survival.RptLogRank(host, Inputs(("gamma", .95), ("gid", new DataFrame(Categories("group", stage))),
                ("strata", new DataFrame(Categories("stratum", stratum))), ("times", Data(times)), ("deaths", Data(deaths)),
                ("wt_method", "1"), ("group_scores", Data([5, 6, 5])))).ParameterBag;
            return Row(Row(test, "*outer", 4), "*strata");
        }
        ParameterBag combined = Stratified("ABCCCBBBAACBBAC", "ABCAAABBBCCCABA",
            [0, 1, 0, 1, 1, 1, 0, 1, 0, 0, 1, 0, 0, 0, 0], Enumerable.Range(0, 15).Select(i => (2 * i + 1) / 100.0).ToArray());
        Zero(Row(combined, "*strata_trend"), "strata_trend", "Log-rank trend", "p_strata_trend");
        check(Math.Abs(combined["chi_strata"].AsDouble - 3.6439864984899613) < 1e-12, "Log-rank overall remains nonzero");
        Zero(Stratified("ABCABCABC", "AAABBBCCC", [1, 0, 0, 0, 1, 0, 0, 0, 1], [1, 2, 2, 2, 1, 2, 2, 2, 1]),
            "chi_strata", "Log-rank overall", "p_strata");

        ParameterBag Welch(double last) => Anova.RptEqualityOfVariance(Inputs(("data", Data([.01, .11, .07], [.07, .11, last])))).ParameterBag;
        Zero(Welch(.01), "fWelch", "Welch equal means", "pWelch");
        check(Welch(.010000001)["fWelch"].AsDouble > 0, "Welch retains a small difference of means");

        double Skew(double x)
        {
            Parametric.normality_sk([.08, .04, .03, x], 0, 4, out _, out _, out double skewness, out _, out _, out _, out _, out _, out _, out _);
            return skewness;
        }
        check(Skew(.09) == 0, "Symmetric decimal observations have zero skewness");
        check(Skew(.090000001) > 0, "A slight departure from symmetry has nonzero skewness");

        ParameterBag diagnostic = Analysis.RptMiscDiagnostic(host, Inputs(("a", 2.0), ("b", 1.0), ("c", 2.0), ("d", 1.0), ("cco", .95))).ParameterBag;
        foreach (string change in new[] { "likely_change", "likely_negative_change", "likely_despite_change" })
            Zero(diagnostic, change, "Diagnostic test with equal odds");
        ParameterBag informative = Analysis.RptMiscDiagnostic(host, Inputs(("a", 7.0), ("b", 1.0), ("c", 1.0), ("d", 1.0), ("cco", .95))).ParameterBag;
        check(Math.Abs(informative["likely_despite_change"].AsDouble + 30) < 1e-14, "Prevalence 80%, probability despite negative test 50%");

        ParameterBag Gini(double[] values) => Row(Nonparametric.RptGini(host,
            Inputs(("data", Data(values)), ("gamma", .95), ("boots", 100000), ("seed", 4711))).ParameterBag, "*data");
        ParameterBag limits = Gini([.1, .1, .1, .2, .2, .2, .2, .2, .2]);
        Zero(limits, "from", "Gini percentile limit");
        Zero(limits, "BCafrom", "Gini BCa limit");
        Zero(limits, "from-unbiased", "Unbiased Gini percentile limit");
        Zero(limits, "BCafrom-unbiased", "Unbiased Gini BCa limit");
        check(Math.Abs(limits["gini"].AsDouble - 2.0 / 15) < 1e-15, "Gini point estimate");
        check(Math.Abs(limits["to"].AsDouble - 20.0 / 117) < 1e-15, "Gini positive percentile limit");
        ParameterBag constant = Gini(Enumerable.Repeat(.2, 9).ToArray());
        foreach (string value in new[] { "gini", "bias", "se", "cv" }) Zero(constant, value, "Gini of identical readings");

        ParameterBag grouped = Grouped([[1, 1, 1, 1, 2], [2, 1, 1, 2, 2], [1, 1, 2, 2, 1]]);
        Zero(grouped, "uc_bet_xy", "Grouped covariance between groups");
        check(Math.Abs(grouped["uc_with_xy"].AsDouble - 4.6) < 1e-14, "Grouped covariance within groups remains 4.6");
        ParameterBag cancelling = Grouped([[1, 2, 2, 2, 2], [2, 1, 1, 1, 1], [1, 1, 1, 1, 1]]);
        Zero(cancelling, "uc_tot_xy", "Opposite sums of products within and between groups");
        check(Math.Abs(cancelling["uc_bet_xy"].AsDouble + 2) < 1e-14 && Math.Abs(cancelling["uc_with_xy"].AsDouble - 2) < 1e-14,
            "The two contributions remain nonzero");
    }

    private static ParameterBag Grouped(int[][] y)
    {
        int[][] x = [[2, 1, 4, 5, 8], [4, 3, 5, 6, 2], [1, 8, 4, 7, 6]];
        GroupedCovarianceData data = new()
        {
            k = 3, maxr = 5, maxreps = 1, GAMMA = .95, xlab = "x", minMax = new MinMax(), nxi = [0, 5, 5, 5],
            a = new double[4], b = new double[4], bnam = new string[4], cx = new ColumnData[4], rssx = new double[4],
            xmean = new double[4], ymean = new double[4], xt = new double[4, 6], ny = new int[4, 6], y = new double[4, 6, 2]
        };
        for (int g = 1; g <= 3; g++)
        {
            data.cx[g] = new ColumnData { Title = "Group " + g, Rows = 5 };
            for (int row = 1; row <= 5; row++)
            {
                data.xt[g, row] = x[g - 1][row - 1];
                data.y[g, row, 1] = y[g - 1][row - 1];
                data.ny[g, row] = 1;
            }
        }
        data.SettleReadings();
        return RegressRpt.RptGroupedCovariance(Inputs(("gcd", data), ("mx0-prompted", 4.4))).ParameterBag;
    }
}

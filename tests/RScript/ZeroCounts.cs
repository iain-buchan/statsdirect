using System.Text.RegularExpressions;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.R;
using StatsDirect.Templates;
using StatsDirect.Utilities;

internal static partial class Program
{
    // Counts of nothing and counts of everybody.  A limit is then 0 or without end, a ratio can not be given or a search has no root.
    // The report has a rule for each, and the script must give every figure of the report and not stop.
    private static void CheckZeroCounts()
    {
        RRecipes.Folder = Metadata("Recipes");
        string root = Path.Combine(TemporaryRoot, "statsdirect-rscript-checks", "zero-counts");
        List<(string set, string name, string op, Dictionary<string, object> answers, string parent, Dictionary<string, object> parentAnswers)> cases = new();
        void Add(string set, string name, string op, Dictionary<string, object> answers, string parent = null, Dictionary<string, object> parentAnswers = null) => cases.Add((set, name, op, answers, parent, parentAnswers));
        DataFrame Columns(params (string title, double[] values)[] columns)
        {
            DataFrame frame = new();
            foreach ((string title, double[] values) in columns) frame.Variables.Add(Column(title, values));
            return frame;
        }

        // the first group with more of the outcome and with less of it; a zero in each place; two zeros across; equal proportions; and
        // a ratio far from 1
        double[][] tables =
        {
            new double[] { 9, 6, 7, 12 }, new double[] { 6, 9, 12, 7 }, new double[] { 0, 9, 12, 7 }, new double[] { 6, 0, 12, 7 }, new double[] { 6, 9, 0, 7 }, new double[] { 6, 9, 12, 0 },
            new double[] { 0, 9, 12, 0 }, new double[] { 9, 0, 0, 12 }, new double[] { 6, 6, 9, 9 }, new double[] { 1, 500, 400, 2 }, new double[] { 500, 1, 2, 400 },
            new double[] { 0, 0, 12, 7 }, new double[] { 6, 9, 0, 0 }, new double[] { 0, 9, 0, 7 }, new double[] { 6, 0, 12, 0 }, new double[] { 6.4, 9.3, 12.2, 7.4 }
        };
        void Tables(string set, string op, Func<double[], Dictionary<string, object>> answers) { foreach (double[] t in tables) Add(set, set + " " + string.Join(",", t), op, answers(t)); }
        foreach (string study in new[] { "casecontrol", "cohort", "neither" })
            Tables("chi-square 2 by 2, " + study, "Chi2by2", t => new() { ["scrap"] = t, ["cco"] = 0.95, ["study_type"] = study, ["doFisher"] = true });
        Tables("risk, prospective", "MiscRelRisk", t => new() { ["scrap"] = t, ["pe"] = null, ["cco"] = 0.95 });
        Tables("risk, prospective with an exposure given", "MiscRelRisk", t => new() { ["scrap"] = t, ["pe"] = 0.4, ["cco"] = 0.9 });
        Tables("risk, retrospective", "MiscRetroRisk", t => new() { ["scrap"] = t, ["pe"] = null, ["cco"] = 0.95 });
        Tables("risk, retrospective with an exposure given", "MiscRetroRisk", t => new() { ["scrap"] = t, ["pe"] = 0.4, ["cco"] = 0.9 });
        Tables("diagnostic test", "MiscDiagnostic", t => new() { ["scrap"] = t, ["cco"] = 0.95 });
        Tables("odds ratio, exact", "ExactORCML", t => new() { ["scrap"] = t, ["gamma"] = 0.95 });
        Tables("Fisher", "ExactFisher", t => new() { ["scrap"] = t });
        Tables("Fisher, extended", "ExactFisherX", t => new() { ["scrap"] = t });
        Tables("McNemar", "ExactMcNamar", t => new() { ["scrap"] = t, ["gamma"] = 0.95 });
        Tables("two proportions", "PropUnPaired", t => new() { ["n1"] = t[0] + t[2], ["r1"] = t[0], ["n2"] = t[1] + t[3], ["r2"] = t[1], ["cco"] = 0.95 });
        Tables("two proportions, paired", "PropPairs", t => new() { ["n"] = t.Sum(), ["r"] = t[0], ["s"] = t[1], ["t"] = t[2], ["cco"] = 0.95 });
        Tables("number needed to treat", "MiscNumberNeededToTreat", t => new() { ["nc"] = t[1] + t[3], ["xc"] = t[1], ["nt"] = t[0] + t[2], ["xt"] = t[0], ["brr"] = 0.3, ["cco"] = 0.95 });
        foreach (double[] r in new[] { new double[] { 6, 20 }, new double[] { 0, 20 }, new double[] { 20, 20 }, new double[] { 0, 1 }, new double[] { 1, 1 } })
            Add("one proportion", $"one proportion {r[0]} of {r[1]}", "PropSingle", new() { ["n"] = r[1], ["r"] = r[0], ["qpi"] = 0.4, ["cco"] = 0.95 });
        foreach (bool cml in new[] { false, true })
            foreach (double[] t in new[] { new double[] { 9, 6, 100, 150 }, new double[] { 4, 11, 120, 90 }, new double[] { 0, 6, 100, 150 }, new double[] { 9, 0, 100, 150 }, new double[] { 0, 0, 100, 150 } })
                Add("two rates" + (cml ? ", conditional" : ""), $"two rates{(cml ? ", conditional" : "")} {string.Join(",", t)}", "RateCompareTwo", new() { ["scrap"] = t, ["gamma"] = 0.95, ["do_cml"] = cml });
        foreach ((string name, double[] with, double[] without) in new[]
        {
            ("no zeros", new double[] { 9, 11, 13, 2 }, new double[] { 1, 15, 26, 8 }), ("none with the feature at a level", new double[] { 9, 0, 13, 2 }, new double[] { 1, 15, 26, 8 }),
            ("none without the feature at a level", new double[] { 9, 11, 13, 2 }, new double[] { 0, 15, 26, 8 }), ("a level of nobody", new double[] { 9, 0, 13, 2 }, new double[] { 1, 0, 26, 8 })
        })
            Add("likelihood ratios", "likelihood ratios, " + name, "MiscLikely", new() { ["data"] = Columns(("mi", with), ("no_mi", without)), ["z1"] = 0.95 });

        // Survival: a code above 1 is that number of deaths; a group or a study in which nobody died
        DataFrame Groups(params string[] labels) => FunnelUnits("groups", labels);
        double[] time = { 4, 6, 19, 6, 32, 10, 11, 42, 13, 43, 17, 94, 20, 126, 21, 169 }, died = { 1, 1, 1, 1, 1, 1, 0, 0, 1, 1, 1, 0, 1, 1, 0, 0 };
        string[] arm = { "A", "B", "B", "A", "B", "A", "A", "B", "A", "B", "A", "B", "A", "B", "A", "B" }, arms = { "A", "B", "C", "A", "B", "C", "A", "B", "C", "A", "B", "C", "A", "B", "C", "A" }, site = { "N", "S", "N", "S", "S", "N", "S", "N", "N", "S", "S", "N", "N", "S", "S", "N" };
        double[] Codes(params (int row, double code)[] changes) { double[] copy = (double[])died.Clone(); foreach ((int row, double code) in changes) copy[row] = code; return copy; }
        double[] nobodyInB = died.Select((d, i) => arm[i] == "B" ? 0 : d).ToArray(), everybody = died.Select(_ => 1d).ToArray(), nobody = died.Select(_ => 0d).ToArray();
        (string name, double[] deaths)[] outcomes =
        {
            ("codes of 0 and 1", died), ("a code of 2", Codes((3, 2))), ("codes of 2 and 3", Codes((3, 2), (8, 3), (9, 2))), ("every death coded 2", died.Select(d => 2 * d).ToArray()),
            ("nobody dies in a group", nobodyInB), ("everybody dies", everybody), ("nobody dies", nobody)
        };
        foreach ((string name, double[] deaths) in outcomes)
        {
            foreach (string[] g in new[] { arm, null })
                Add("Kaplan-Meier" + (g == null ? ", one group" : ""), "Kaplan-Meier" + (g == null ? ", one group" : "") + ", " + name, "KaplanMeier", new() { ["times"] = Columns(("Time", time)), ["deaths"] = Columns(("Death", deaths)), ["groups"] = g == null ? null : Groups(g), ["gamma"] = 0.95, ["use-tics"] = true, ["use-markers"] = false, ["save"] = false });
            foreach (string[] s in new[] { null, site })
                foreach (string[] g in new[] { arm, arms })
                    Add($"log-rank, {g.Distinct().Count()} groups{(s == null ? "" : ", strata")}", $"log-rank, {g.Distinct().Count()} groups{(s == null ? "" : ", strata")}, {name}", "LogRank", new() { ["gid"] = Groups(g), ["times"] = Columns(("Time", time)), ["deaths"] = Columns(("Death", deaths)), ["strata"] = s == null ? null : Groups(s), ["gamma"] = 0.95, ["wt_method"] = "1", ["group_scores"] = g == arms ? Columns(("Column 1", new double[] { 1, 2, 5 })) : null });
            // (with nobody dying in a group the estimate is infinite, and where an algorithm stops is its own affair)
            foreach (string[] s in deaths == nobodyInB ? Array.Empty<string[]>() : new[] { null, site })
                Add("Cox regression" + (s == null ? "" : ", strata"), "Cox regression" + (s == null ? "" : ", strata") + ", " + name, "CoxRegression", new() { ["times"] = Columns(("Time", time)), ["events"] = Columns(("Death", deaths)), ["predictors"] = Columns(("Arm", arm.Select(a => a == "B" ? 1d : 0).ToArray()), ("Age", new double[] { 51, 62, 47, 70, 58, 66, 49, 55, 73, 61, 52, 68, 57, 64, 71, 50 })), ["strata"] = s == null ? null : Groups(s), ["centre-continuous-covariates"] = false, ["useTimesAdjustment"] = false });
        }
        // 2 by k tables with an empty column; and with everybody or nobody in a row
        foreach (string op in new[] { "Chi2byNWithoutTrend", "Chi2byNWithTrend", "Chi2byNLinearTrend" })
            foreach ((string name, double[] with, double[] without) in new[]
            {
                ("no zeros", new double[] { 19, 29, 24, 9 }, new double[] { 497, 560, 269, 80 }), ("an empty column", new double[] { 19, 0, 24, 9 }, new double[] { 497, 0, 269, 80 }), ("an empty last column", new double[] { 19, 29, 24, 0 }, new double[] { 497, 560, 269, 0 }),
                ("no successes in a column", new double[] { 19, 0, 24, 9 }, new double[] { 497, 560, 269, 80 }), ("nobody has the outcome", new double[] { 0, 0, 0, 0 }, new double[] { 497, 560, 269, 80 }), ("everybody has the outcome", new double[] { 19, 29, 24, 9 }, new double[] { 0, 0, 0, 0 })
            })
                Add(op, op + ", " + name, op, new() { ["data"] = op == "Chi2byNWithTrend" ? Columns(("Column 1", with), ("Column 2", without), ("Column 3", new double[] { 1, 2, 3, 5 })) : Columns(("Column 1", with), ("Column 2", without)), ["doExactP"] = false });
        // series of 2 by 2 tables: strata in which none or all have the outcome
        foreach ((string name, double[] sn, double[] sr, double[] xn, double[] xr) in new[]
        {
            ("no zeros", new double[] { 100, 120, 90, 60 }, new double[] { 30, 45, 20, 12 }, new double[] { 110, 100, 95, 70 }, new double[] { 20, 25, 18, 9 }),
            ("none with the outcome in a group", new double[] { 100, 120, 90, 60 }, new double[] { 30, 0, 20, 12 }, new double[] { 110, 100, 95, 70 }, new double[] { 20, 25, 18, 9 }),
            ("all with the outcome in a group", new double[] { 100, 120, 90, 60 }, new double[] { 30, 45, 90, 12 }, new double[] { 110, 100, 95, 70 }, new double[] { 20, 25, 18, 9 }),
            ("all with the outcome in the first group of every stratum", new double[] { 100, 120, 90, 60 }, new double[] { 100, 120, 90, 60 }, new double[] { 110, 100, 95, 70 }, new double[] { 20, 25, 18, 9 }),
            ("none with the outcome in the first group of any stratum", new double[] { 100, 120, 90, 60 }, new double[] { 0, 0, 0, 0 }, new double[] { 110, 100, 95, 70 }, new double[] { 20, 25, 18, 9 }),
            ("all with the outcome in the second group of every stratum", new double[] { 100, 120, 90, 60 }, new double[] { 30, 45, 20, 12 }, new double[] { 110, 100, 95, 70 }, new double[] { 110, 100, 95, 70 }),
            ("none with the outcome in the second group of any stratum", new double[] { 100, 120, 90, 60 }, new double[] { 30, 45, 20, 12 }, new double[] { 110, 100, 95, 70 }, new double[] { 0, 0, 0, 0 }),
            ("a stratum with nobody in a group", new double[] { 100, 0, 90, 60 }, new double[] { 30, 0, 20, 12 }, new double[] { 110, 100, 95, 70 }, new double[] { 20, 25, 18, 9 }),
            ("a stratum without the outcome", new double[] { 100, 120, 90, 60 }, new double[] { 30, 0, 20, 12 }, new double[] { 110, 100, 95, 70 }, new double[] { 20, 0, 18, 9 })
        })
        {
            Add("Woolf", "Woolf, " + name, "ChiWoolfWorksheet", new() { ["cco"] = 0.95, ["sn"] = Columns(("sn", sn)), ["sr"] = Columns(("sr", sr)), ["xn"] = Columns(("xn", xn)), ["xr"] = Columns(("xr", xr)), ["show_intermediates"] = false });
            foreach (bool late in new[] { false, true })
            foreach (bool exact in new[] { true, false })
                Add("Mantel-Haenszel" + (exact ? ", exact" : "") + (late ? ", late correction" : ""), "Mantel-Haenszel" + (exact ? ", exact" : "") + (late ? ", late correction" : "") + ", " + name, "Mantel", new() { ["gamma"] = 0.95, ["strata"] = null, ["sn"] = Columns(("sn", sn)), ["sr"] = Columns(("sr", sr)), ["xn"] = Columns(("xn", xn)), ["xr"] = Columns(("xr", xr)), ["metaExact"] = exact, ["metaCC"] = late ? 0.5 : -9d, ["delayContinuityCorrection"] = late });
        }
        // Large effects, whose exact limits depend on terms smaller than the smallest number that R can hold: ten trials at 90% against
        // 50%, one study of 3,000 in a group, and odds ratios of thousands and of thousandths
        double[] Ten(params double[] values) => values;
        foreach ((string name, double[] sn, double[] sr, double[] xn, double[] xr) in new[]
        {
            ("ten trials, 90% against 50%", Ten(300, 300, 300, 300, 300, 300, 300, 300, 300, 300), Ten(270, 268, 275, 262, 271, 269, 273, 266, 270, 277), Ten(300, 300, 300, 300, 300, 300, 300, 300, 300, 300), Ten(150, 158, 143, 155, 149, 161, 147, 152, 139, 150)),
            ("a study of 3,000 in a group beside two small ones", Ten(3000, 20, 35), Ten(2700, 14, 30), Ten(3000, 25, 30), Ten(1500, 11, 16)),
            ("odds ratios of thousands", Ten(600, 500, 700), Ten(594, 492, 695), Ten(600, 500, 700), Ten(5, 9, 6)),
            ("odds ratios of thousandths", Ten(600, 500, 700), Ten(5, 9, 6), Ten(600, 500, 700), Ten(594, 492, 695))
        })
            Add("Mantel-Haenszel, exact", "Mantel-Haenszel, exact, " + name, "Mantel", new() { ["gamma"] = 0.95, ["strata"] = null, ["sn"] = Columns(("sn", sn)), ["sr"] = Columns(("sr", sr)), ["xn"] = Columns(("xn", xn)), ["xr"] = Columns(("xr", xr)), ["metaExact"] = true, ["metaCC"] = -9d, ["delayContinuityCorrection"] = false });
        // the Wei-Lachin tests with a time at which nobody failed, or at which the groups are alike
        double[] failed = died, alike = time.Select((_, i) => 5d + i / 4 * 3).ToArray();
        double[][] later = { time, time.Select((t, i) => t + i % 5).ToArray(), time.Select((t, i) => 40 - i * 2 + t / 10).ToArray() };
        foreach ((string name, double[][] at, double[][] deaths) in new[]
        {
            ("failures at every time", later, new[] { failed, everybody, failed }), ("nobody fails at the second time", later, new[] { failed, nobody, everybody }), ("nobody fails at the first time", later, new[] { nobody, failed, everybody }),
            ("nobody fails at any time", later, new[] { nobody, nobody, nobody }), ("a time given twice", new[] { time, time, later[2] }, new[] { failed, failed, everybody }), ("one time", new[] { time }, new[] { failed })
        })
            Add("Wei-Lachin", "Wei-Lachin, " + name, "WeiLachin", new() { ["nr"] = at.Length, ["gid"] = Groups(arm), ["scrapTimes"] = new Queue<object>(at.Select((v, i) => (object)Columns(("Time " + (i + 1), v)))), ["scrapCensor"] = new Queue<object>(deaths.Select((v, i) => (object)Columns(("Censor " + (i + 1), v)))) });
        // the plots that follow a Cox regression, where a code above 1 has that number of records; and the line of a simple regression
        // in which every x is the same
        foreach (string set in new[] { "Cox regression", "Cox regression, strata" })
            foreach (var fit in cases.Where(c => c.set == set).ToArray())
                Add(set + ", plots", fit.name + ", plots", "CoxHazardPlots", new() { ["use-tics"] = true, ["use-markers"] = true, ["group"] = set == "Cox regression" ? new[] { true, false } : new[] { true } }, "CoxRegression", fit.answers);
        double[] measured = { 4, 9, 6, 12, 7, 15, 11, 3, 8, 14 }, given = { 1, 4, 2, 6, 3, 7, 5, 1, 4, 6 };
        foreach ((string name, double[] x) in new[] { ("x varies", given), ("every x is the same", given.Select(_ => 7d).ToArray()) })
            Add("simple regression, plot", "simple regression, plot, " + name, "PlotSimpleLinearRegression", new(), "SimpleLinearRegression", new() { ["y"] = Columns(("Response", measured)), ["x"] = Columns(("Dose", x)), ["gamma"] = .95 });
        // indirect and direct standardization: strata without events
        foreach ((string name, double[] a, double[] b) in new[]
        {
            ("no zeros", new double[] { 5, 9, 14, 8, 21 }, new double[] { 8, 11, 9, 12, 16 }), ("none in a stratum of the second group", new double[] { 5, 9, 14, 8, 21 }, new double[] { 8, 0, 9, 12, 16 }), ("none in a stratum of the first group", new double[] { 5, 0, 14, 8, 21 }, new double[] { 8, 11, 9, 12, 16 }),
            ("none in the first group", new double[] { 0, 0, 0, 0, 0 }, new double[] { 8, 11, 9, 12, 16 }), ("none in the second group", new double[] { 5, 9, 14, 8, 21 }, new double[] { 0, 0, 0, 0, 0 }), ("none in a stratum of either", new double[] { 5, 0, 14, 8, 21 }, new double[] { 8, 0, 9, 12, 16 })
        })
            foreach (string model in new[] { "poisson", "binomial" })
                Add("standardized rates, " + model, $"standardized rates, {model}, {name}", "Stdrr", new() { ["cco"] = .95, ["a"] = Columns(("a", a)), ["pt1"] = Columns(("n1", new double[] { 900, 1100, 1300, 700, 800 })), ["b"] = Columns(("b", b)), ["pt2"] = Columns(("n2", new double[] { 1000, 900, 1200, 850, 700 })), ["ref"] = Columns(("ref", new double[] { 5000, 7000, 6500, 4200, 3100 })), ["strata"] = null, ["nunit"] = "1000", ["model"] = model });
        foreach (string model in new[] { "poisson", "binomial" })
        {
            Dictionary<string, object> standard = cases.First(c => c.set == "standardized rates, " + model).answers.ToDictionary(p => p.Key, p => p.Value);
            standard["pt1"] = Columns(("n1", new double[] { 900.5, 1100.25, 1300, 700, 800.4 })); standard["pt2"] = Columns(("n2", new double[] { 1000, 900.125, 1200, 850, 700.3 }));
            Add("standardized rates, " + model, $"standardized rates, {model}, a total of person-time that is not a whole number", "Stdrr", standard);
        }
        // logistic regression in which nobody or everybody responds
        double[] total = { 60, 17, 8, 2, 187, 85, 51, 23 }, some = { 5, 2, 1, 0, 35, 13, 15, 8 };
        foreach ((string name, double[] response) in new[] { ("some respond", some), ("nobody responds", total.Select(_ => 0d).ToArray()), ("everybody responds", total) })
            foreach (bool intercept in response == some ? new[] { true, false } : new[] { true })
                Add("logistic regression" + (intercept ? "" : " without an intercept"), $"logistic regression{(intercept ? "" : " without an intercept")}, {name}", "LogisticRegression", new() { ["response"] = Columns(("Respond", response)), ["total"] = Columns(("Total", total)), ["weight"] = null, ["predictors"] = Columns(("Smoking", new double[] { 0, 1, 0, 1, 0, 1, 0, 1 }), ("Obesity", new double[] { 0, 0, 1, 1, 0, 0, 1, 1 })), ["gamma"] = .95, ["grouping"] = "grouped", ["intercept"] = intercept, ["weights"] = false });
        // sample sizes at the ends of their ranges, and the comparison of two agreements without a difference
        foreach ((string name, double at, double fut, string kind) in new[] { ("accrual and follow-up", 24d, 12d, "time"), ("no accrual time", 0d, 12d, "time"), ("no accrual time, from the hazard ratio", 0d, 12d, "hr"), ("no further follow-up", 24d, 0d, "time") })
            Add("size, survival", "size, survival, " + name, "SizeSurvival", new() { ["ct"] = 12d, ["time-or-hr"] = kind, ["et"] = 18d, ["hr"] = 1.5, ["at"] = at, ["fut"] = fut, ["m"] = 2d, ["p"] = 0.8, ["a"] = 0.05 });
        foreach (double d in new[] { 20d, -20d, 0.5, 0.001, 0d })
        {
            Add("size, paired", $"size, paired, a difference of {d}", "SizePaired", new() { ["d"] = d, ["sd"] = 35d, ["p"] = 0.8, ["a"] = 0.05 });
            foreach (double m in new[] { 1d, 2d, 0.7, 1.35 }) Add("size, unpaired", $"size, unpaired, a difference of {d} with {m} controls", "SizeUnPaired", new() { ["d"] = d, ["sd"] = 35d, ["m"] = m, ["p"] = 0.8, ["a"] = 0.05 });
        }
        foreach ((string name, double mu2, double var2, double gam2) in new[] { ("two groups", 1.6024, 0.00101, -0.28425), ("a mean of 0", 0d, 0.00101, -0.28425), ("a variance of 0", 1.6024, 0d, 0d), ("no skewness", 1.6024, 0.00101, 0d) })
            Add("two agreements", "two agreements, " + name, "UniversalRCompare", new() { ["r1_in"] = 0.11578, ["r2_in"] = 0.1978, ["mu1_in"] = 1.2705, ["mu2_in"] = mu2, ["var1_in"] = 0.0004678, ["var2_in"] = var2, ["gam1_in"] = -0.34145, ["gam2_in"] = gam2, ["gamma"] = 0.95 });
        // A column with one value throughout, a total less than its part, predictors that are equal, powers up to the 9th, and the best sub-set
        double[] eight = { 1, 2, 3, 4, 5, 6, 7, 8 }, risen = { 2.1, 3.9, 6.2, 7.8, 10.1, 12.2, 13.8, 16.1 }, seven = eight.Select(_ => 7d).ToArray();
        foreach ((string name, double[] values, double mu) in new[]
        {
            ("values that differ", new double[] { 128, 118, 144, 133, 132, 111, 149, 139 }, 120d), ("two values", new double[] { 4, 9 }, 5d), ("one value throughout", new double[] { 5, 5, 5, 5 }, 4d),
            ("one value throughout, that of the population", new double[] { 5, 5, 5, 5 }, 5d)
        })
            Add("single sample t", "single sample t, " + name, "TSingle", new() { ["data"] = Columns(("Observed", values)), ["gamma"] = .95, ["population-mean"] = mu });
        foreach ((string name, double[] y, double[] x) in new[]
        {
            ("a slope", risen, eight), ("a predictor with one value", risen, seven), ("an outcome with one value", seven, eight),
            ("a negative constant outcome", seven.Select(v => -v).ToArray(), eight),
            ("a constant outcome and translated predictor", seven, eight.Select(v => v + 1e9).ToArray()),
            ("two rows", risen[..2], eight[..2]), ("three rows", risen[..3], eight[..3]), ("four rows", risen[..4], eight[..4])
        })
            Add("simple linear regression", "simple linear regression, " + name, "SimpleLinearRegression", new() { ["y"] = Columns(("Outcome", y)), ["x"] = Columns(("Predictor", x)), ["gamma"] = .95 });
        foreach ((double n, double r) in new[] { (11d, 9d), (9d, 11d), (5d, 0d), (5d, 5d), (1d, 1d), (12d, 6d) })
            Add("sign test", $"sign test, {r} of {n}", "ExactSign", new() { ["n"] = n, ["r"] = r, ["cco"] = .95 });
        double[] rated = { 8, 10.5, 17.6, 9, 9.5, 11, 16, 8.5, 7.8, 10.2, 18.1, 9.9 };
        foreach ((string name, double[] values) in new[] { ("ratings that differ", rated), ("all ratings equal but one", rated.Select((_, i) => i == 4 ? 6d : 5d).ToArray()), ("all ratings equal", rated.Select(_ => 5d).ToArray()) })
            Add("universal agreement", "universal agreement, " + name, "UniversalAgreement", new()
            {
                ["data"] = Columns(("Rating", values)), ["raters"] = Groups(rated.Select((_, i) => "Rater " + (i / 4 + 1)).ToArray()), ["objects"] = Groups(rated.Select((_, i) => "Case " + (i % 4 + 1)).ToArray()),
                ["categories"] = null, ["reference"] = null
            });
        foreach (int raters in new[] { 1, 2, 6 })
            Add("universal agreement", $"universal agreement, {raters} raters and {rated.Length / raters} objects", "UniversalAgreement", new()
            {
                ["data"] = Columns(("Rating", rated)), ["raters"] = Groups(rated.Select((_, i) => "Rater " + (char)('A' + i % raters)).ToArray()), ["objects"] = Groups(rated.Select((_, i) => "Case " + (char)('A' + i / raters)).ToArray()),
                ["categories"] = null, ["reference"] = null
            });
        foreach (string degree in new[] { "2", "3", "4", "5", "6", "7", "8", "9" })
            Add("polynomial", "polynomial of degree " + degree, "PolynomialRegression", ExampleAnswers("PolynomialRegression.json", new() { ["degree"] = degree }));
        Dictionary<string, object> regression(bool intercept, bool weighted, int rows)
        {
            Dictionary<string, object> answers = ExampleAnswers("MultipleLinearRegressionBestSubset.json", new() { ["ci"] = .95, ["calculateIntercept"] = intercept, ["useWeights"] = weighted });
            DataFrame y = (DataFrame)answers["outcome"], x = (DataFrame)answers["predictors"];
            double[] first = ((DoubleVariable)x.Variables[0]).Data, second = ((DoubleVariable)x.Variables[1]).Data;
            DataFrame wider = Columns(("Size", first), ("Age", second), ("Third", first.Select((v, i) => Math.Sqrt(v) * (3 + i % 5)).ToArray()));
            DataFrame Cut(DataFrame f) => Columns(f.Variables.Select(v => (v.Title.TrimEnd('1', '2'), ((DoubleVariable)v).Data[..rows])).ToArray());
            x = Columns(("Size", first), ("Age", second));
            answers["outcome"] = Cut(y); answers["predictors"] = Cut(rows < 10 ? x : wider);
            if (weighted) answers["weights"] = Columns(("Weight", second[..rows].Select(v => v / 50).ToArray()));
            return answers;
        }
        foreach (string selector in new[] { "minimumMallows", "maximumF" })
            foreach ((string name, bool intercept, bool weighted, int rows, bool[] kept) in new[]
            {
                ("three predictors", true, false, 53, new bool[3]), ("a predictor kept", true, false, 53, new[] { false, false, true }), ("weights", true, true, 53, new bool[3]),
                ("no intercept", false, false, 53, new bool[3]), ("five rows", true, false, 5, new bool[2])
            })
                Add("best sub-set", $"best sub-set by {selector}, {name}", "MultipleLinearRegressionBestSubset", new() { ["selectedPredictors"] = kept, ["selector"] = selector }, "MultipleLinearRegression", regression(intercept, weighted, rows));
        foreach (string type in new[] { "d", "m" }) Add("effect size, " + type, "effect size, type " + type, "Effect", new()
            {
                ["gamma"] = .95, ["type"] = type, ["strata"] = null, ["g"] = null, ["en"] = Columns(("en", new double[] { 34, 50, 39, 24, 41, 28 })), ["cn"] = Columns(("cn", new double[] { 39, 44, 35, 29, 48, 36 })),
                ["em"] = Columns(("em", new double[] { 11, 8, 9, 10, 14, 13 })), ["es"] = Columns(("es", new[] { 4, 3.5, 5, 4.4, 6, 5.1 })), ["cm"] = Columns(("cm", new[] { 9.5, 8.6, 7, 9.1, 12, 10.5 })), ["cs"] = Columns(("cs", new[] { 4.2, 3.1, 4.6, 4, 6.3, 4.9 }))
            });
        foreach ((string name, Func<int, double> third) in new (string, Func<int, double>)[] { ("two predictors", null), ("two equal predictors", i => i % 2), ("a predictor with one value", _ => 3) })
        {
            double[] x = Enumerable.Range(0, 12).Select(i => (double)(i % 2)).ToArray(), z = Enumerable.Range(0, 12).Select(i => (double)(i * i % 7)).ToArray();
            DataFrame predictors = third == null ? Columns(("A", x), ("B", z)) : Columns(("A", x), ("B", z), ("C", x.Select((_, i) => third(i)).ToArray()));
            Add("logistic regression, equal predictors", "logistic regression, " + name, "LogisticRegression", new()
            {
                ["grouping"] = "grouped", ["intercept"] = true, ["weights"] = false, ["gamma"] = .95, ["predictors"] = predictors, ["weight"] = null,
                ["total"] = Columns(("Total", x.Select((_, i) => 20d + i).ToArray())), ["response"] = Columns(("Responders", x.Select((_, i) => (double)(3 + i * 5 % 11)).ToArray()))
            });
        }
        double[] dose = Enumerable.Range(0, 24).Select(i => (double)(i * i % 7)).ToArray(), age = Enumerable.Range(0, 24).Select(i => (double)(40 + i * 5 % 11)).ToArray(), place = age.Select((_, i) => (double)(i / 4)).ToArray();
        foreach ((string name, DataFrame predictors) in new[]
        {
            ("two predictors", Columns(("Dose", dose), ("Age", age))), ("two equal predictors", Columns(("Dose", dose), ("Same", dose), ("Age", age))), ("a predictor with one value", Columns(("Fixed", dose.Select(_ => 3d).ToArray()), ("Dose", dose), ("Age", age))),
            ("a predictor with one value in each stratum", Columns(("Dose", dose), ("Place", place), ("Age", age))), ("the sum of two others", Columns(("Dose", dose), ("Age", age), ("Sum", dose.Select((v, i) => v + age[i]).ToArray()))),
            ("no predictor that varies", Columns(("Fixed", dose.Select(_ => 3d).ToArray())))
        })
        {
            Add("conditional logistic regression", "conditional logistic regression, " + name, "ConditionalLogisticRegression", new()
            {
                ["stratum"] = Groups(dose.Select((_, i) => "Set " + (char)('A' + i / 4)).ToArray()), ["case-control"] = Columns(("Case", dose.Select((_, i) => i % 4 == i / 4 % 3 ? 1d : 0).ToArray())), ["gamma"] = .95, ["show-counts"] = false,
                ["predictors"] = predictors
            });
            if (name == "a predictor with one value in each stratum") continue;
            Dictionary<string, object> survival = cases.First(c => c.set == "Cox regression").answers.ToDictionary(p => p.Key, p => p.Value);
            survival["predictors"] = Columns(predictors.Variables.Select(v => (v.Title, ((DoubleVariable)v).Data[..time.Length])).ToArray());
            Add("logistic regression, equal predictors, one row to a person", "logistic regression, one row to a person, " + name, "LogisticRegression", new()
            {
                ["grouping"] = "individual", ["intercept"] = true, ["weights"] = false, ["weight"] = null, ["gamma"] = .95, ["predictors"] = predictors, ["response"] = Columns(("Response", dose.Select((v, i) => v + i % 5 > 5 ? 1d : 0).ToArray()))
            });
            Add("Cox regression, equal predictors", "Cox regression, " + name, "CoxRegression", survival);
            Add("Poisson regression, equal predictors", "Poisson regression, " + name, "PoissonRegression", new()
            {
                ["response"] = Columns(("Count", dose.Select((v, i) => v + i % 5).ToArray())), ["weights"] = false, ["weight"] = null, ["predictors"] = predictors, ["exposure"] = Columns(("Exposure", age.Select(v => v * 10).ToArray())),
                ["has-exposure"] = "true", ["grouping"] = "individual", ["intercept"] = true, ["gamma"] = .95
            });
        }
        Dictionary<string, object> matched = ExampleAnswers("ConditionalLogisticRegression.json", new() { ["gamma"] = .95, ["show-counts"] = false });
        double[] Values(string input, int variable = 0) => ((DoubleVariable)((DataFrame)matched[input]).Variables[variable]).Data;
        foreach (int rows in new[] { Values("stratum").Length, 20, 12, 7 })
            Add("conditional logistic regression, the Help's example", $"conditional logistic regression, {rows} rows of the Help's example", "ConditionalLogisticRegression", matched.ToDictionary(p => p.Key, p => p.Key switch
            {
                "stratum" => Groups(Values("stratum")[..rows].Select(v => "Pair " + v).ToArray()), "case-control" => Columns(("Case", Values("case-control")[..rows])),
                "predictors" => Columns(((DataFrame)p.Value).Variables.Select((v, i) => (v.Title, Values("predictors", i)[..rows])).ToArray()), _ => p.Value
            }));
        foreach (bool shown in new[] { false, true })
            Add("Woolf, one table" + (shown ? ", its figures shown" : ""), "Woolf, one table" + (shown ? ", its figures shown" : ""), "ChiWoolfWorksheet", new() { ["cco"] = .95, ["show_intermediates"] = shown, ["sn"] = Columns(("sn", new[] { 86d })), ["sr"] = Columns(("sr", new[] { 83d })), ["xn"] = Columns(("xn", new[] { 86d })), ["xr"] = Columns(("xr", new[] { 72d })) });
        Dictionary<string, object> apart = cases.First(c => c.set == "log-rank, 2 groups").answers.ToDictionary(p => p.Key, p => p.Value);
        apart["times"] = Columns(("Time", time.Select((v, i) => arm[i] == arm[0] ? v + 100 : v).ToArray())); apart["deaths"] = Columns(("Death", time.Select((_, i) => arm[i] == arm[0] ? 1d : 0d).ToArray()));
        Add("log-rank, 2 groups", "log-rank, 2 groups, one gone before the first death in the other", "LogRank", apart);
        foreach (string[] g in new[] { arm, arms })
            Add($"log-rank, {g.Distinct().Count()} groups", $"log-rank, {g.Distinct().Count()} groups, all times equal", "LogRank", cases.First(c => c.set == $"log-rank, {g.Distinct().Count()} groups").answers.ToDictionary(p => p.Key, p => p.Key == "times" ? Columns(("Time", time.Select(_ => 9d).ToArray())) : p.Value));

        // Crosstabs: categories that are numbers with gaps (1, 2, 10), text or both, blanks, several column variables, tables made
        // symmetrical, tables that the user leaves out, given scores, and the tables of strata with each of their analyses
        string[] Pick(int people, int seed, params string[] from) { Random random = new(seed); return Enumerable.Range(0, people).Select(_ => from[random.Next(from.Length)]).ToArray(); }
        string[] Blank(string[] values, params int[] at) => values.Select((v, i) => at.Contains(i) ? null : v).ToArray();
        DataFrame Classes(params (string title, string[] values)[] columns)
        {
            DataFrame frame = new();
            foreach ((string title, string[] values) in columns) frame.Variables.Add(FunnelUnits(title, values).Variables[0]);
            return frame;
        }
        ParameterBag Scores(double[] rows, double[] columns) { ParameterBag bag = new(); bag.AddInput("values1", rows); bag.AddInput("values2", columns); return bag; }
        Dictionary<string, object> Cross(string[] rows, DataFrame columns, params (string name, object value)[] more)
        {
            Dictionary<string, object> answers = new()
            {
                ["c1"] = Classes(("Dose", rows)), ["c2"] = columns, ["c3"] = null, ["cco"] = .95, ["doExact"] = true, ["show_pc"] = true, ["xp"] = true, ["cs"] = true, ["xs"] = false,
                ["specify_scores"] = false, ["doMonteCarlo"] = false, ["study_type"] = "casecontrol"
            };
            foreach ((string name, object value) in more) answers[name] = value;
            return answers;
        }
        string[] amount = Pick(60, 1, "1", "2", "10"), reply = Pick(60, 2, "none", "some", "full"), again = Pick(60, 3, "1", "2", "10", "20"), sexes = Pick(60, 4, "F", "M"), region = Pick(60, 5, "North", "South", "West"),
            letters = Pick(60, 6, "a", "b", "c", "d", "e", "f", "g", "h", "i", "j", "k"), either = Pick(60, 7, "0", "1"), mixed = Pick(60, 8, "2", "10", "low", "High", "1.5");
        foreach ((string name, Dictionary<string, object> answers) in new (string, Dictionary<string, object>)[]
        {
            ("numbers by text", Cross(amount, Classes(("Reply", reply)))), ("numbers by numbers", Cross(amount, Classes(("Second", again)))),
            ("numbers and text together", Cross(mixed, Classes(("Reply", reply)))), ("two by two", Cross(sexes, Classes(("Either", either)))),
            ("blanks", Cross(Blank(amount, 3, 20), Classes(("Reply", Blank(reply, 5, 20, 41))))), ("no exact test", Cross(amount, Classes(("Reply", reply)), ("doExact", false))),
            ("made symmetrical", Cross(amount, Classes(("Second", again)), ("Crosstabs: symmetry", true))),
            ("one row", Cross(amount.Select(_ => "1").ToArray(), Classes(("Reply", reply)))),
            ("scores", Cross(amount, Classes(("Reply", reply)), ("specify_scores", true), ("scores", (Func<StatsDirect.Builtins.ScoresOptions, ParameterBag>)(_ => Scores(new[] { 1d, 2, 10 }, new[] { 5d, 0, 1.5 }))))),
            ("a large table", Cross(amount, Classes(("Letter", letters)), ("Crosstabs: Large table warning", true), ("doExact", false)))
        }) Add("crosstabs", "crosstabs, " + name, "Crosstabs", answers);
        foreach ((string name, Dictionary<string, object> answers) in new (string, Dictionary<string, object>)[]
        {
            ("three", Cross(amount, Classes(("Reply", reply), ("Second", again), ("Either", either)))),
            ("blanks", Cross(Blank(amount, 3), Classes(("Reply", Blank(reply, 5, 41)), ("Second", Blank(again, 0, 3)), ("Either", either)))),
            ("the second made symmetrical", Cross(amount, Classes(("Reply", reply), ("Second", again), ("Either", either)), ("Crosstabs: symmetry", new Queue<bool>(new[] { true, false })))),
            ("the second left out", Cross(amount, Classes(("Reply", reply), ("Letter", letters), ("Either", either)))),
            ("scores", Cross(amount, Classes(("Reply", reply), ("Second", again)), ("specify_scores", true), ("scores", (Func<StatsDirect.Builtins.ScoresOptions, ParameterBag>)(o => Scores(new[] { 1d, 2, 10 }, o.Values2.Select(v => v * v).ToArray())))))
        }) Add("crosstabs, several column variables", "crosstabs, several column variables, " + name, "Crosstabs", answers);
        // two by two tables in strata: exposure and outcome related, a stratum where nobody has the outcome and one where nobody is exposed
        string[] exposed = Pick(150, 11, "0", "1"), stratum = Pick(150, 12, "Site 1", "Site 2", "Site 3", "Site 10");
        double[] chance = Pick(150, 13, Enumerable.Range(0, 100).Select(i => i.ToString(inv)).ToArray()).Select(v => double.Parse(v, inv)).ToArray();
        string[] ill = chance.Select((c, i) => c < (exposed[i] == "1" ? 55 : 30) ? "yes" : "no").ToArray();
        string[] nobodyIll = ill.Select((v, i) => stratum[i] == "Site 2" ? "no" : v).ToArray(), nobodyExposed = exposed.Select((v, i) => stratum[i] == "Site 3" ? "0" : v).ToArray();
        foreach (string study in new[] { "casecontrol", "cohort", "neither" })
            foreach ((string name, string[] rows, string[] columns, string[] strata) in new[]
            {
                ("four strata", exposed, ill, stratum), ("a stratum where nobody is ill", exposed, nobodyIll, stratum), ("a stratum where nobody is exposed", nobodyExposed, ill, stratum),
                ("blanks", Blank(exposed, 2, 9), Blank(ill, 9, 30), Blank(stratum, 40, 41, 90))
            })
                foreach ((bool exact, double correction, bool late) in study == "neither" ? new[] { (true, -9d, false) } : new[] { (true, -9d, false), (false, -9d, false), (false, .5, true) })
                    Add("crosstabs in strata, " + study + (exact ? "" : ", not exact"), $"crosstabs in strata, {study}, {name}{(exact ? "" : ", not exact")}{(late ? ", a late correction of 0.5" : "")}", "Crosstabs",
                        Cross(rows, Classes(("Ill", columns)), ("c3", Classes(("Site", strata))), ("study_type", study), ("metaExact", exact), ("metaCC", correction), ("delayContinuityCorrection", late)));
        // larger tables in strata, of which one has a single person and one has nobody in a row
        string[] alone = region.Select((v, i) => i == 7 ? "Alone" : v).ToArray(), emptied = amount.Select((v, i) => region[i] == "West" && v == "10" ? "1" : v).ToArray();
        foreach ((string name, Dictionary<string, object> answers) in new (string, Dictionary<string, object>)[]
        {
            ("numbers by text", Cross(amount, Classes(("Reply", reply)))), ("two rows", Cross(sexes, Classes(("Reply", reply)))), ("two columns", Cross(amount, Classes(("Either", either)))),
            ("numbers by numbers", Cross(amount, Classes(("Second", again)))), ("nobody in a row of a stratum", Cross(emptied, Classes(("Reply", reply)))),
            ("made symmetrical", Cross(amount, Classes(("Second", again)), ("Crosstabs: symmetry", true))), ("blanks", Cross(Blank(amount, 3, 20), Classes(("Reply", Blank(reply, 5, 20, 41)))))
        })
            foreach (string[] strata in new[] { region, alone })
                foreach (bool scored in new[] { false, true })
                {
                    int rows = answers.ContainsKey("Crosstabs: symmetry") ? 4 : ((ClassifierVariable)((DataFrame)answers["c1"]).Variables[0]).Groups.Count(g => g.Label != Formatting.MISSINGLABEL);
                    int columns = ((ClassifierVariable)((DataFrame)answers["c2"]).Variables[0]).Groups.Count(g => g.Label != Formatting.MISSINGLABEL);
                    Dictionary<string, object> stratified = new(answers) { ["c3"] = Classes(("Place", strata)) };
                    if (scored) stratified["scores"] = (Func<StatsDirect.Builtins.ScoresOptions, ParameterBag>)(_ => Scores(Enumerable.Range(1, rows).Select(i => i * i * 1d).ToArray(), Enumerable.Range(1, columns).Select(i => 7 - 1.5 * i).ToArray()));
                    stratified["values1"] = Enumerable.Range(1, rows).Select(i => scored ? i * i * 1d : i).ToArray();
                    stratified["values2"] = Enumerable.Range(1, columns).Select(i => scored ? 7 - 1.5 * i : i).ToArray();
                    Add("crosstabs in strata, larger tables", $"crosstabs in strata, {name}{(strata == alone ? ", a stratum of one person" : "")}{(scored ? ", scores" : "")}", "Crosstabs", stratified);
                }
        // the scores that the user gives for a table that is typed or selected as counts
        double[][] support = { new double[] { 17, 9, 8 }, new double[] { 6, 5, 1 }, new double[] { 3, 5, 4 }, new double[] { 1, 2, 5 } };
        foreach (bool scored in new[] { false, true })
            Add("r by c", "r by c" + (scored ? ", scores" : ""), "ExactChiRbyC", new()
            {
                ["data"] = Columns(Enumerable.Range(0, 3).Select(c => ("Support " + (c + 1), support.Select(r => r[c]).ToArray())).ToArray()), ["cco"] = .95, ["doExact"] = true, ["show_pc"] = true, ["xp"] = true,
                ["cs"] = true, ["xs"] = false, ["specify_scores"] = scored, ["doMonteCarlo"] = false, ["scores"] = (Func<StatsDirect.Builtins.ScoresOptions, ParameterBag>)(_ => Scores(new[] { 1d, 2, 4, 9 }, new[] { 0d, 1, 5 }))
            });

        string only = Environment.GetEnvironmentVariable("STATSDIRECT_RSCRIPT_CASES");
        if (only != null) cases.RemoveAll(c => !Regex.IsMatch(c.set, only));

        // every figure of a report, by name and place: numbers, and the texts that hold a number
        void Figures(ParameterBag bag, string at, List<(string name, object value)> found)
        {
            foreach (string key in bag.Keys)
            {
                if (bag[key] == null || bag[key].Direction != FilledParameterDirection.Output) continue;
                object value = bag[key].AsObject;
                if (value is IList<ParameterBag> rows) for (int i = 0; i < rows.Count; i++) Figures(rows[i], at + key + "[" + (i + 1) + "].", found);
                else if (value is double or int or long) found.Add((at + key, Convert.ToDouble(value, inv)));
                else if (value is string text && Regex.IsMatch(text, "[0-9]|^\\*$|^Infinity")) found.Add((at + key, text));
            }
        }
        // whether a script prints a figure: to its six places; a P value to its four; a percentage to its two; without end as Inf; and
        // not available as *
        bool Has(string printed, (double value, char kind)[] numbers, object figure)
        {
            if (figure is string text)
            {
                if (text == "*") return printed.Contains('*');
                if (text.StartsWith("(for", StringComparison.Ordinal) || text.StartsWith("Infinity", StringComparison.Ordinal)) return printed.Contains(text.Replace("Infinity", "Inf").Replace("= *%", "*"), StringComparison.Ordinal);
                // the last number of "6/18 = 0.333333333", of "4.363636_harm" with its direction, and of "0.264648 [97.5% one-sided CI]"
                Match last = Regex.Matches(Regex.Replace(text, @"\[[^\]]*\]", ""), @"(-?\d+(?:\.\d+)?(?:E[-+]\d+)?)(_[hb])?").LastOrDefault();
                if (last == null) return true;
                double number = double.Parse(last.Groups[1].Value, System.Globalization.NumberStyles.Float, inv);
                char direction = last.Groups[2].Length > 0 ? last.Groups[2].Value[1] : ' ';
                return numbers.Any(n => n.kind == direction && Math.Abs(n.value - number) <= 0.501e-6 + 1e-7 * Math.Abs(number));
            }
            double v = (double)figure;
            if (v == Constant.MISSING || double.IsNaN(v)) return printed.Contains('*');
            if (double.IsInfinity(v)) return printed.Contains(v > 0 ? "inf" : "-inf", StringComparison.OrdinalIgnoreCase);
            if (v > 0 && v < 0.0001 && printed.Contains("P < 0.0001", StringComparison.Ordinal)) return true;
            return numbers.Any(n => Math.Abs(n.value - v) <= 0.501e-6 + 1e-7 * Math.Abs(v) || (n.kind == 'P' && v >= 0 && v <= 1 && Math.Abs(n.value - v) <= 0.501e-4) || (n.kind == '%' && Math.Abs(n.value - v) <= 0.501e-2));
        }
        // the exact methods and the continuity correction of a meta-analysis are preferences of the program, not answers to its questions
        Dictionary<string, List<(string prefix, string label)>> droppedPoisson = new();
        (bool exact, double correction, bool late) preferred = (MetaExact, MetaCC, DelayContinuityCorrection);
        (string set, string name, List<(string name, object value)> figures, string script, string refused)[] runs = cases.Select(c =>
        {
            MetaExact = c.answers.TryGetValue("metaExact", out object exact) ? (bool)exact : preferred.exact;
            MetaCC = c.answers.TryGetValue("metaCC", out object correction) ? (double)correction : preferred.correction;
            DelayContinuityCorrection = c.answers.TryGetValue("delayContinuityCorrection", out object late) ? (bool)late : preferred.late;
            List<(string, object)> figures = new();
            if (Environment.GetEnvironmentVariable("STATSDIRECT_RSCRIPT_DETAIL") == "2") Console.WriteLine($"{DateTime.Now:HH:mm:ss} {c.name}");
            try
            {
                ParameterBag context = c.parent == null ? null : Run(c.parent, c.parentAnswers).output.ParameterBag;
                var (run, output) = Run(c.op, c.answers, context);
                if (output == null) return (c.set, c.name, figures, (string)null, "no report");
                Figures(output.ParameterBag, "", figures);
                if (c.op == "PoissonRegression" && output.ParameterBag["*pred"].AsObject is IList<ParameterBag> rows)
                {
                    droppedPoisson[c.name] = rows.Select((row, index) => (row, index))
                        .Where(x => x.row["p"].AsObject is "* error: drop this variable *" &&
                                    x.row["z"].AsDouble == Constant.MISSING)
                        .Select(x => ($"*pred[{x.index + 1}].", x.row["lab"].AsString)).ToList();
                }
                RScript script = RScriptWriter.Write(Record(run), null, null);
                return (c.set, c.name, figures, script.Text, (string)null);
            }
            catch (Exception ex) { return (c.set, c.name, figures, (string)null, ex.Message.Split('\n')[0].Trim()); }
        }).ToArray();
        (MetaExact, MetaCC, DelayContinuityCorrection) = preferred;
        string[] printed = new string[runs.Length], stopped = new string[runs.Length];
        Parallel.For(0, runs.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            if (runs[i].script == null) return;
            try { printed[i] = RunR(runs[i].script, Path.Combine(root, "case-" + i)).Replace("\r", ""); }
            catch (Exception ex) { stopped[i] = string.Join(" | ", ex.Message.Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).TakeLast(3)); }
        });
        List<string> failures = new();
        // the counts, times and totals of two rates are shown with the data, not among the results
        // (and I squared is printed to one place; and a logistic regression in which nobody or everybody responds has infinite estimates, for which it is enough that the script runs)
        // a fit without a maximum goes on towards infinity, and R and the report stop at different points on the way: only that the script does not stop is looked for
        bool Shown(string run, string name) => !Regex.IsMatch(run, "^conditional.* (20|12|7) rows of the Help") && !(run.StartsWith("two rates", StringComparison.Ordinal) && name is "m" or "a_out" or "b_out" or "pt1_out" or "pt2_out" or "pt") && !name.EndsWith("isq", StringComparison.Ordinal) && !(run.StartsWith("logistic", StringComparison.Ordinal) && run.EndsWith("body responds", StringComparison.Ordinal));
        Dictionary<string, HashSet<string>> left = new();
        string Place(string name) => Regex.Replace(name, @"\[\d+\]", "[]");
        int compared = 0;
        for (int i = 0; i < runs.Length; i++)
        {
            if (runs[i].script == null) { if (Environment.GetEnvironmentVariable("STATSDIRECT_RSCRIPT_DETAIL") != null) Console.WriteLine($"      {runs[i].name}: no report ({runs[i].refused})"); continue; }
            if (printed[i] == null) { failures.Add($"{runs[i].name}: the script stops: {stopped[i]}"); continue; }
            (double, char)[] numbers = Regex.Matches(printed[i], @"(P[a-z ]* = )?(?<![\w.])(-?\d+(?:\.\d+)?(?:e[-+]?\d+)?)(%|_[hb])?").Select(m => (double.Parse(m.Groups[2].Value, System.Globalization.NumberStyles.Float, inv), m.Groups[1].Success ? 'P' : m.Groups[3].Length > 0 ? m.Groups[3].Value[^1] : ' ')).ToArray();
            // not results: the scores of a trend, the count in a warning and the number of a coefficient; and R's own summary gives the standard error of a slope
            (string name, object value)[] figures = runs[i].figures.Where(f => Shown(runs[i].name, f.name) && !Regex.IsMatch(f.name, @"score\[\d+\]\.score$|warn\[\d+\]\.num$|col\[\d+\]\.b$|slope_err$")).ToArray();
            // A dropped term's native coefficient/IRR placeholders are not
            // estimates. Check the identified row and all its unavailable cells
            // directly, rather than matching a zero or one elsewhere in the output.
            if (droppedPoisson.TryGetValue(runs[i].name, out var dropped))
                foreach (var (prefix, label) in dropped)
                {
                    string marker = @"(?m)^" + Regex.Escape(label) + @" +\* error: drop this variable \*( +\*){4} *$";
                    if (!Regex.IsMatch(printed[i], marker)) failures.Add($"{runs[i].name}: missing unavailable row for {label}");
                    figures = figures.Where(f => !f.name.StartsWith(prefix, StringComparison.Ordinal) ||
                        f.name[prefix.Length..] is not ("res" or "irr" or "lci" or "uci")).ToArray();
                }
            if (!left.ContainsKey(runs[i].set))
            {
                left[runs[i].set] = figures.Where(f => !Has(printed[i], numbers, f.value)).Select(f => Place(f.name)).ToHashSet();
                if (Environment.GetEnvironmentVariable("STATSDIRECT_RSCRIPT_DETAIL") != null && left[runs[i].set].Count > 0) Console.WriteLine($"      {runs[i].set}: not in the script of {runs[i].name}: {string.Join(" ", figures.Where(f => !Has(printed[i], numbers, f.value)).GroupBy(f => Place(f.name)).Select(g => g.Key + "=" + (g.First().value is double d ? d.ToString("0.######", inv) : g.First().value)))}");
            }
            figures = figures.Where(f => !left[runs[i].set].Contains(Place(f.name))).ToArray();
            compared += figures.Length;
            if (Environment.GetEnvironmentVariable("STATSDIRECT_RSCRIPT_DETAIL") == "3") Console.WriteLine($"      {runs[i].name}: {string.Join(" ", figures.Select(x => x.name + "=" + (x.value is double d ? d.ToString("R", inv) : x.value)))}");
            string[] wrong = figures.Where(f => !Has(printed[i], numbers, f.value)).Select(f => f.name + " " + (f.value is double d ? d.ToString("0.######", inv) : f.value)).ToArray();
            if (wrong.Length > 0) failures.Add($"{runs[i].name}: not in the script's output: {string.Join("; ", wrong.Take(6))}");
        }
        foreach (string failure in failures) Console.WriteLine("      " + failure);
        Check(failures.Count == 0, $"the scripts of {runs.Count(r => r.script != null)} runs with counts of nothing or of everybody, one value throughout, equal predictors and few rows give the {compared} figures of their reports, and none stops");
    }
}

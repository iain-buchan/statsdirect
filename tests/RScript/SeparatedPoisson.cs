using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.R;
using StatsDirect.TemplateProcessing;
using StatsDirect.Templates;

internal static partial class Program
{
    private static void CheckSeparatedPoisson()
    {
        RRecipes.Folder = Metadata("Recipes");
        static bool Missing(ParameterBag row, params string[] fields) =>
            fields.All(key => Models539Number(row, key) == Constant.MISSING);
        static bool Withheld(ParameterBag row) => Missing(row, "res", "z", "p", "irr", "lci", "uci");
        static DataFrame Worksheet(ParameterBag fit) => Run("PoissonRegressionFitToWorksheet", new()
        {
            ["expectedEvents"] = true, ["expectedIncidence"] = true, ["residualEvents"] = true,
            ["freemanTukeyResidual"] = true, ["devianceResidual"] = true, ["pearsonResidual"] = true,
            ["leverage"] = true, ["stdPearsonResidual"] = true
        }, fit).output.ParameterBag["results"].AsDataFrame;
        static void CheckBlocked(ParameterBag fit, string label)
        {
            string message = Models5310Refused(() => Worksheet(fit));
            Check(message != null && message.Contains("may be infinite") && message.Contains("not saved"),
                label + " refuses to save fitted values and residuals");
        }

        // RegressionUnits/InfiniteCoefficients, seed 543146. Only six observations
        // at X2 = 1, X3 = 0 inform the finite slope. Conditioning on their 22 events,
        // the score equation is sum(t*x*exp(b*x))/sum(t*exp(b*x)) = -30/22.
        const double beta = -.6233191447383262, se = .21585032136074828;
        double[] y = new double[29];
        y[12] = 1; y[17] = 8; y[19] = 2; y[21] = 11;
        double[] t = { 5,18,17,10,1,10,13,20,18,1,18,12,12,20,18,7,4,13,9,7,8,20,8,15,16,15,14,8,13 };
        double[] x1 = { 2,2,-1,2,1,1,-2,-1,2,0,2,0,2,-1,2,0,-1,-1,-2,-1,-2,-2,0,2,-1,2,1,1,2 };
        double[] x2 = { 0,0,1,0,1,1,1,1,0,1,0,0,1,1,0,0,0,1,0,1,1,1,0,1,1,0,1,1,1 };
        double[] x3 = { 0,1,2,2,2,2,1,9,0,0,1,9,0,9,1,1,2,0,2,0,9,0,0,9,1,9,0,1,9 };
        int[] original = Enumerable.Range(0, y.Length).ToArray();
        // This permutation also lost numerical rank in the original Windows fit.
        int[] shuffled = { 17,14,6,8,21,22,24,26,13,10,2,3,4,20,12,5,7,27,1,28,19,11,25,0,23,18,9,15,16 };
        foreach (var (label, order) in new[] { ("original", original), ("reversed", original.Reverse().ToArray()), ("shuffled", shuffled) })
        {
            double[] Rows(double[] data) => order.Select(i => data[i]).ToArray();
            var sheet = Models539Sheet(("Events", Rows(y)), ("Time", Rows(t)), ("X1", Rows(x1)), ("X2", Rows(x2)), ("X3", Rows(x3)));
            ParameterBag Report(string operation, Dictionary<string, object> answers, ParameterBag context = null)
            {
                Host host = new(answers, null);
                ITemplateProcessor processor = new TemplateProcessor(host);
                var output = processor.Execute(Load(operation), context ?? new ParameterBag());
                CheckReportText(operation, host);
                string caseName = label + " " + operation;
                string warning = output.ParameterBag.TryGetValue("poissonFitWarning", out var item) ? item.AsString : "";
                Check(warning.Contains("intercept") && warning.Contains("X2") && warning.Contains("X3") &&
                    !warning.Contains("X1") && warning.Contains("may be infinite"), caseName + " names only the separated terms");
                if (warning.Contains("Rank changed"))
                    Check(!warning.Contains("likelihood ratio test stand"), caseName + " gives no assurance after a rank change");
                string report = ReportText(host);
                Check(report.Contains("may be infinite") && report.Contains("X2") && report.Contains("X3"),
                    caseName + " displays the warning");
                var record = Record(host.LastRun);
                var values = record.GetProperty("values");
                string script = RScriptWriter.Write(record, null, null).Text;
                Check(values.GetProperty("poissonFitWarning").GetString() == warning &&
                    script.Contains("StatsDirect Poisson regression warning. " + warning),
                    caseName + " carries the named warning through the saved record into Continue in R");
                if (operation != "PoissonRegressionFunnelPlot")
                    Check(values.GetProperty("poissonUnavailable").GetString() == "1011" &&
                        script.Contains("sd_unavailable <- \"1011\""), caseName + " preserves the unbounded terms by position");
                if (order == original && (operation == "PoissonRegression" || operation == "PoissonRegressionIRR") ||
                    order == shuffled && operation == "PoissonRegressionModel")
                {
                    string printed = RunR(script + "\n" + """
                        stopifnot(inherits(fit, "glm"), length(coef(fit)) == 4L, is.finite(coef(fit)[2]),
                                  all(is.na(s[index[c(1,3,4)], , drop=FALSE])), is.finite(s[index[2], 1]),
                                  !sd_unstable || (is.na(p_lr) && is.na(p_dev)))
                        """, Path.Combine(TemporaryRoot, "separated-" + operation));
                    var lines = printed.Split('\n').Select(line => string.Join(" ", line.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim()).ToArray();
                    Check(printed.Contains(warning) && (operation switch
                    {
                        "PoissonRegression" => lines.Contains("Intercept b0 = * * * * *") &&
                            lines.Contains("X2 b2 = * * * * *") && lines.Contains("X3 b3 = * * * * *") &&
                            lines.Any(line => line.StartsWith("X1 b1 = -0.623319 ")) && printed.Contains("fitted equation is unavailable"),
                        "PoissonRegressionIRR" => lines.Count(line => line.StartsWith("X1 ") && line.Contains(" to ")) == 2 &&
                            lines.Contains("X1 -0.623319 * *"),
                        _ => lines.Contains("X2 * *") && lines.Contains("X2 * * *") && lines.Contains("X3 * * *")
                    }), caseName + " R retains its glm and omits unavailable figures from the displayed tables");
                }
                return output.ParameterBag;
            }
            var fit = Report("PoissonRegression", new()
            {
                ["response"] = Models539Select(sheet, 0), ["exposure"] = Models539Select(sheet, 1),
                ["predictors"] = Models539Select(sheet, 2, 3, 4), ["weight"] = null, ["gamma"] = .95,
                ["grouping"] = "individual", ["intercept"] = true, ["weights"] = false, ["has-exposure"] = "true"
            });
            var rows = Models539Block(fit, "pred");
            var model = Report("PoissonRegressionModel", new(), fit);
            var unscaled = Models539Block(model, "unscaled");
            var scaled = Models539Block(model, "scaled");
            if (fit["poissonFitWarning"].AsString.Contains("Rank changed"))
                Check(Missing(fit, "p_x2", "p_dev") && Missing(model, "x2p", "x2p_scaled", "p_dev", "p_pearson"),
                    label + " suppresses the model and likelihood ratio tests after a change in rank");
            Check(new[] { 0, 2, 3 }.All(i => Withheld(rows[i]) && Missing(unscaled[i], "coef", "err") &&
                Missing(scaled[i], "err", "z", "p")), label + " withholds unbounded estimates and both sets of Wald tests");
            double tolerance = order == shuffled ? 1e-6 : 1e-9;
            Check(Math.Abs(Models539Number(rows[1], "res") - beta) < tolerance &&
                Math.Abs(Models539Number(rows[1], "z") - beta / se) < 5 * tolerance &&
                Math.Abs(Models539Number(rows[1], "p") - .0038802310444148824) < tolerance &&
                Math.Abs(Models539Number(unscaled[1], "coef") - beta) < tolerance &&
                Math.Abs(Models539Number(unscaled[1], "err") - se) < tolerance,
                label + " retains the independently estimable X1 coefficient, SE and test");
            var irr = Report("PoissonRegressionIRR", new() { ["gamma"] = .95, ["cov"] = new[] { true } }, fit);
            var tables = Models539Block(irr, "pop");
            Check(tables.Count == 3 && tables[1]["pop"].AsString == "X2 = 1" && tables[2]["pop"].AsString == "X2 = 0" &&
                tables.All(table => Models539Block(table, "par").All(row =>
                    row["par"].AsString == "X1" && table != tables[1]
                    ? Math.Abs(Models539Number(row, "irr") - Math.Exp(beta)) < tolerance
                    : Missing(row, "irr", "lci", "uci"))), label + " retains X1 ratios only when they do not depend on X2");
            Report("PoissonRegressionFitToReport", new(), fit);
            Report("PoissonRegressionResiduals", new(), fit);
            Report("PoissonRegressionFunnelPlot", new()
            {
                ["unit"] = FunnelUnits("Hospital", order.Select(i => "Group " + i % 3).ToArray()),
                ["overdispersion"] = false, ["plot"] = "ratio"
            }, fit);
            CheckBlocked(fit, label);
        }

        // One event in the second group restores a finite slope and permits export.
        foreach (double events in new[] { 0.0, 1.0 })
        {
            var sheet = Models539Sheet(("Events", new[] { 3.0, 4, events, 0 }), ("Prior", new[] { 1.0, 1, 1, 1 }),
                ("Time", new[] { 1.0, 1, 1, 1 }), ("Group", new[] { 0.0, 0, 1, 1 }));
            var fit = Run("PoissonRegression", Models539PoissonAnswers(sheet, new[] { 3 }, true, true, false)).output.ParameterBag;
            var rows = Models539Block(fit, "pred");
            Check(Close(Models539Number(rows[0], "res"), Math.Log(3.5), 1e-8), "the first group's finite intercept is retained");
            if (events == 0)
            {
                Check(Withheld(rows[1]) && fit["poissonFitWarning"].AsString.Contains("Group may be infinite"),
                    "a group without events has no finite rate ratio or Wald test");
                CheckBlocked(fit, "zero events");
            }
            else
            {
                Check(!fit.ContainsKey("poissonFitWarning") && Close(Models539Number(rows[1], "irr"), 1.0 / 7, 1e-8),
                    "one event restores a finite rate ratio");
                var columns = Worksheet(fit).Variables;
                Check(columns.Count == 8 && ((DoubleVariable)columns[0]).Data.Length == 4 &&
                    ((DoubleVariable)columns[0]).Data.Zip(new[] { 3.5, 3.5, .5, .5 })
                    .All(pair => Close(pair.First, pair.Second, 1e-8)), "one event restores the expected worksheet values");
            }
        }
    }
}

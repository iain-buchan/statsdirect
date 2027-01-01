using System.Text.RegularExpressions;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.R;
using StatsDirect.TemplateProcessing;
using StatsDirect.Templates;

internal static partial class Program
{
    private static void CheckLogisticSeparation()
    {
        RRecipes.Folder = Metadata("Recipes");
        string folder = Path.Combine(TemporaryRoot, "logistic-separation");
        static bool Missing(ParameterBag row, params string[] names) =>
            names.All(name => Models539Number(row, name) == Constant.MISSING);
        static bool OddsWithheld(ParameterBag row) => Missing(row, "or", "z", "p_var") &&
            Missing(Models539Block(row, "ci").Single(), "lci", "uci");
        static DataFrame Save(ParameterBag fit)
        {
            string[] fields = { "trials", "events", "eventProbability", "devianceResidual", "pearsonResidual", "leverage",
                "stdPearsonResidual", "deltaBeta", "stdDeltaBeta", "deltaDeviance", "deltaChiSquare" };
            return Run("LogisticRegressionFitToWorksheet", new()
            {
                ["row_type"] = "individual", ["options"] = fields.ToDictionary(name => name, _ => true)
            }, fit).output.ParameterBag["results"].AsDataFrame;
        }

        // Eight observations at each predictor combination. In the first design
        // the odds at A=0 and A=1 are 2/6 and 5/3. In the second, the odds at
        // A=-1, 0, 1 are 1/7, 1 and 7. The last group has A=0 and B=1.
        static Dictionary<string, object> Inputs(int[] counts, double[] levels, bool withB)
        {
            var indices = Enumerable.Range(0, 8 * counts.Length).ToArray();
            var sheet = Models539Sheet(("Outcome", indices.Select(i => i % 8 < counts[i / 8] ? 1.0 : 0).ToArray()),
                ("A", indices.Select(i => levels[i / 8]).ToArray()),
                ("B", indices.Select(i => i / 8 == counts.Length - 1 ? 1.0 : 0).ToArray()));
            return new()
            {
                ["response"] = Models539Select(sheet, 0), ["predictors"] = Models539Select(sheet, withB ? new[] { 1, 2 } : new[] { 1 }),
                ["gamma"] = .95, ["grouping"] = "individual", ["intercept"] = true, ["weights"] = false
            };
        }

        foreach (bool separated in new[] { true, false })
        {
            int events = separated ? 0 : 1;
            var (_, output) = Run("LogisticRegression", Inputs(new[] { 2, 5, events }, new[] { 0.0, 1, 0 }, true));
            var odds = Models539Block(output.ParameterBag, "var");
            Check(Close(Models539Number(odds[1], "or"), 5, 1e-8) &&
                (separated ? OddsWithheld(odds[2]) : Close(Models539Number(odds[2], "or"), 3.0 / 7, 1e-8)),
                "saturated logistic model retains OR 5 and requires events for B");
            if (!separated)
                Check(!output.ParameterBag.ContainsKey("regressionWarning") && Save(output.ParameterBag).Variables.Count == 11,
                    "a saturated fit with all terms estimable still exports the fitted values and residuals");
            string warning = null;
            ParameterBag Report(string operation, Dictionary<string, object> answers, ParameterBag parent = null)
            {
                Host host = new(answers, null);
                ITemplateProcessor processor = new TemplateProcessor(host);
                ParameterBag result = processor.Execute(Load(operation), parent ?? new ParameterBag()).ParameterBag;
                CheckReportText(operation, host);
                string text = ReportText(host);
                var record = Record(host.LastRun);
                var values = record.GetProperty("values");
                string script = RScriptWriter.Write(record, null, null).Text;
                if (separated)
                {
                    warning ??= result["regressionWarning"].AsString;
                    Check(warning.Contains("coefficient of B may be infinite") && !warning.Contains("coefficient of A") &&
                        text.Contains("coefficient of B may be infinite") && values.GetProperty("regressionWarning").GetString() == warning &&
                        values.GetProperty("regressionUnavailable").GetString() == "001", operation + " shows and records the warning for B");
                    Check(script.Contains("StatsDirect regression warning. " + warning) && script.Contains("sd_unavailable <- \"001\""),
                        operation + " passes the affected position and warning to R");
                    if (operation == "LogisticRegressionModel")
                    {
                        string printed = Models539Verify(folder, "separated", host.LastRun, """
                            stopifnot(inherits(fit, "glm"), !sd_unstable, abs(exp(coef(fit)["A"])-7) < 1e-6,
                                      all(is.na(s[3, ])), all(is.na(ci[3, ])), is.finite(s[2, 1]))
                            """);
                        Check(printed.Contains(warning) && !printed.Contains("logit =") &&
                            Regex.Matches(printed, @"(?m)^B +\* +\* +\* +P = \*\s*$").Count == 2,
                            "R keeps the original glm and masks the odds and coefficient tables for B");
                    }
                }
                else
                    Check(!text.Contains("may be infinite") && !values.TryGetProperty("regressionWarning", out _) &&
                        !values.TryGetProperty("regressionUnavailable", out _) && !script.Contains("StatsDirect regression warning."),
                        operation + " clears the warning after adding a single event");
                return result;
            }
            var fit = Report("LogisticRegression", Inputs(new[] { 1, 4, 7, events }, new[] { -1.0, 0, 1, 0 }, true));
            var terms = Models539Block(fit, "var");
            var model = Report("LogisticRegressionModel", new(), fit);
            var coefficients = Models539Block(model, "parameters");
            Check(Close(Models539Number(terms[1], "or"), 7, 1e-8) &&
                Close(Models539Number(terms[1], "p_var"), .010047299972372858, 1e-7) &&
                Close(Models539Number(coefficients[1], "coef"), Math.Log(7), 1e-8), "A retains its exact finite odds ratio and Wald test");
            var diagnostics = Report("LogisticRegressionFitToReport", new() { ["row_type"] = "individual" }, fit);
            Report("LogisticRegressionDiagnostics", new(), fit);
            Report("LogisticRegressionClassification", new() { ["cutoff"] = .5, ["gamma"] = .95 }, fit);
            // Each of the four groups is its own hospital. With no events in the
            // fourth, its adjusted ratio would be 0/0 in the limit.
            Dictionary<string, object> funnel = new()
            {
                ["unit"] = FunnelUnits("Hospital", Enumerable.Range(0, 32).Select(i => "Group " + i / 8).ToArray()),
                ["plot"] = "ratio", ["overdispersion"] = false, ["leastcases"] = 1
            };
            if (separated)
                Check(Models5310Refused(() => Run("LogisticRegressionFunnelPlot", funnel, fit))?.Contains("coefficient of B may be infinite") == true,
                    "a separated funnel is refused with the name of B");
            else
                Report("LogisticRegressionFunnelPlot", funnel, fit);
            var selection = Report("LogisticRegressionModelSelection", new() { ["gamma"] = .95 }, fit);
            var bootstrap = Report("LogisticRegressionBootstrap", new() { ["boots"] = 100, ["gamma"] = .95 }, fit);
            var candidates = fit["candidatePredictors"].AsDataFrame;
            ParameterBag Predict() => Report("LogisticRegressionPrediction", new() { ["candidatePredictors"] = candidates, ["gamma"] = .95 }, fit);
            var prediction = Predict();
            if (separated)
            {
                Check(OddsWithheld(terms[2]) && Missing(coefficients[2], "coef", "err", "z", "p_var") &&
                    fit["logit"].AsString.Contains("unavailable"), "no finite odds, Wald test or equation for an infinite coefficient");
                Check(Models539Block(diagnostics, "covar").Count(row => Missing(row, "cov")) == 3 &&
                    Missing(Models539Block(bootstrap, "parameters")[2], "obs", "bias", "lci", "uci") &&
                    Models539Block(selection, "parameters")[0]["model"].AsString.Contains("[unavailable] B"),
                    "no covariance, bootstrap interval or significance label for B");
                Check(Missing(prediction, "y", "from", "to"), "no prediction at the mean of B");
                var inputs = (StringVariable)candidates.Variables[1];
                inputs.SetData(0, "1");
                inputs.SetData(1, "0");
                Check(Close(Models539Number(Predict(), "y"), 7.0 / 8, 1e-8), "prediction at B=0 depends only on the finite terms");
                string refused = Models5310Refused(() => Save(fit));
                Check(refused != null && refused.Contains(warning) && refused.Contains("not saved"), "separated fits are not exported as observations");
            }
            else
                Check(Close(Models539Number(terms[2], "or"), 1.0 / 7, 1e-8) && !Missing(prediction, "y") &&
                    Save(fit).Variables.Count == 11, "one event restores the odds, prediction and worksheet export");
        }

        // A large common origin can cost a rank without explicitly dropping a column.
        foreach (var (origin, step) in new[] { (0.0, 1.0), (46000.0, 1.0 / 86400000), (1e8, 1.0) })
        {
            var (run, output) = Run("LogisticRegression", Inputs(new[] { 1, 4, 7 }, new[] { origin - step, origin, origin + step }, false));
            var fit = output.ParameterBag;
            var slope = Models539Block(fit, "var")[1];
            if (origin == 0)
                Check(Close(Models539Number(slope, "or"), 7, 1e-8) && Models539Number(fit, "p_lr") < .002,
                    "centred logistic regression retains the signal");
            else
            {
                var values = Record(run).GetProperty("values");
                var model = Run("LogisticRegressionModel", new(), fit).output.ParameterBag;
                Check(values.GetProperty("regressionUnstable").GetBoolean() && values.GetProperty("regressionUnavailable").GetString() == "11" &&
                    OddsWithheld(slope) && Missing(fit, "p", "p_lr") && Missing(model, "p", "p_good", "p_hl", "x2p") &&
                    Models5310Refused(() => Save(fit))?.Contains("not of full rank") == true,
                    $"unresolved rank loss at {origin} cannot produce an odds ratio of 1, a spurious P value or worksheet results");
                string printed = Models539Verify(folder, "rank-" + origin.ToString(inv), run, """
                    stopifnot(inherits(fit, "glm"), sd_unstable, all(is.na(s)), all(is.na(ci)), is.na(lr), is.na(dev))
                    """);
                Check(printed.Contains("not of full rank") && !printed.Contains("logit ="), "R warns on unresolved rank loss");
            }
        }

        // Changing units cannot remove the slope. At extreme scales the numerical
        // fit can lose the column, or its variance alone can overflow or underflow.
        foreach (var (scale, first, intercept) in new[]
        {
            (1e-170, 1, true), (1e170, 2, true), (1e-16, 1, true),
            (1e-160, 1, false), (1e170, 2, false),
            (1e-6, 1, true), (1.0, 2, true), (1e6, 2, false)
        })
        {
            var answers = Inputs(new[] { first, 4, 8 - first }, new[] { -scale, 0, scale }, false);
            answers["intercept"] = intercept;
            var (run, output) = Run("LogisticRegression", answers);
            var fit = output.ParameterBag;
            var values = Record(run).GetProperty("values");
            var model = Run("LogisticRegressionModel", new(), fit).output.ParameterBag;
            var slope = Models539Block(model, "parameters").Last();
            if (scale >= 1e-6 && scale <= 1e6)
            {
                var probabilities = ((DoubleVariable)Save(fit).Variables[2]).Data;
                Check(!values.TryGetProperty("regressionWarning", out _) &&
                    Close(Models539Number(slope, "p_var"), first == 1 ? .010047299972372858 : .0570598203655166, 1e-7) &&
                    Close(probabilities[0], first / 8.0, 1e-8) && Close(probabilities[8], .5, 1e-8) &&
                    Close(probabilities[16], 1 - first / 8.0, 1e-8), $"logistic regression retains the finite fit at scale {scale}");
            }
            else
            {
                Check(values.TryGetProperty("regressionUnstable", out var flag) && flag.GetBoolean() &&
                    values.GetProperty("regressionUnavailable").GetString() == (intercept ? "11" : "1") &&
                    values.GetProperty("regressionWarning").GetString() == model["regressionWarning"].AsString &&
                    OddsWithheld(Models539Block(fit, "var").Last()) && Missing(slope, "coef", "err", "z", "p_var") &&
                    Missing(model, "p", "p_good", "p_hl", "x2p") &&
                    Models5310Refused(() => Save(fit))?.Contains(model["regressionWarning"].AsString) == true &&
                    RScriptWriter.Write(Record(run), null, null).Text.Contains("sd_unstable <- TRUE"),
                    $"a lost slope or variance at scale {scale}, intercept {intercept}, cannot supply inference or fitted probabilities");
            }
        }

        // An explicitly dropped column does not invalidate a full-rank fit of the others.
        var alias = Inputs(new[] { 1, 4, 7 }, new[] { -1.0, 0, 1 }, false);
        var predictors = (DataFrame)alias["predictors"];
        predictors.Variables.Add(Column("Fixed", Enumerable.Repeat(1.0, 24).ToArray()));
        var (aliasRun, aliasOutput) = Run("LogisticRegression", alias);
        var aliasFit = aliasOutput.ParameterBag;
        var dropped = Models539Block(aliasFit, "var")[2];
        Check(!Record(aliasRun).GetProperty("values").TryGetProperty("regressionUnavailable", out _) &&
            Models539Warnings(aliasFit).Any(message => message.Contains("Fixed dropped")) &&
            Missing(dropped, "or", "z") && Missing(Models539Block(dropped, "ci").Single(), "lci", "uci") &&
            Close(Models539Number(Models539Block(aliasFit, "var")[1], "or"), 7, 1e-8) && Save(aliasFit).Variables.Count == 11,
            "dropping a redundant constant keeps the finite fit, its warning and worksheet export");
        var pair = Inputs(new[] { 1, 4, 7 }, new[] { -1.0, 0, 1 }, false);
        ((DataFrame)pair["predictors"]).Variables.Add(Column("TwiceA", Enumerable.Range(0, 24).Select(i => 2.0 * (i / 8 - 1)).ToArray()));
        var redundant = Run("LogisticRegression", pair).output.ParameterBag;
        Check(!redundant.ContainsKey("regressionUnstable") && Models539Warnings(redundant).Any(message => message.Contains("dropped")) &&
            Close(Models539Number(Models539Block(redundant, "var")[1], "or"), 7, 1e-8) && Save(redundant).Variables.Count == 11,
            "a genuinely collinear predictor leaves the independent slope and fitted values available");
    }
}

using System.Globalization;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using StatsDirect.R;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;

internal static partial class Program
{
    /// <summary>
    /// The finished reports of the four regressions when nobody in a group had the outcome, so that the coefficient of the group is without a finite
    /// estimate: each says so once, in the same words, and says nothing of the other predictor, whose coefficient is the one that R gives.
    /// tests/RegressionUnits/InfiniteCoefficients.cs checks which coefficients are named.
    /// </summary>
    private static void CheckInfiniteReports(string folder)
    {
        double[] dose = { 1.2, 2.5, 3.1, 0.4, 4.4, 2.2, 5.0, 3.6, 1.9, 4.1, 2.8, 3.3, 0.9, 5.4, 2.0, 4.7, 1.5, 3.9, 2.6, 4.9, 0.7, 3.5, 2.1, 4.3 };
        double[] vaccine = Enumerable.Range(0, 24).Select(i => i < 16 ? 0.0 : 1.0).ToArray();
        double[] ill = { 0, 1, 0, 0, 1, 0, 1, 1, 1, 0, 0, 1, 0, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0 };
        double[] attacks = { 1, 2, 4, 0, 5, 3, 7, 3, 1, 6, 2, 4, 2, 8, 1, 5, 0, 0, 0, 0, 0, 0, 0, 0 };
        double[] days = { 9, 7, 8, 14, 3, 10, 2, 5, 6, 9, 11, 4, 15, 1, 8, 3, 12, 6, 13, 9, 7, 16, 5, 10 };
        DataFrame Two() => Models539Frame(("Vaccine", vaccine), ("Dose", dose));
        var glm = new Dictionary<string, object> { ["gamma"] = .95, ["grouping"] = "individual", ["intercept"] = true, ["weights"] = false, ["has-exposure"] = "false", ["predictors"] = Two() };
        InfiniteReport(folder, "LogisticRegression", new(glm) { ["response"] = Models539Frame(("Ill", ill)) }, "for example, nobody in a group has the outcome",
            output => ((double[])output["context"].AsObject.GetType().GetProperty("B")!.GetValue(output["context"].AsObject))[3]);
        InfiniteReport(folder, "PoissonRegression", new(glm) { ["response"] = Models539Frame(("Attacks", attacks)) }, "when a group has no events",
            output => ((double[])output["context"].AsObject.GetType().GetProperty("B")!.GetValue(output["context"].AsObject))[3]);
        InfiniteReport(folder, "CoxRegression", new() { ["times"] = Models539Frame(("Days", days)), ["events"] = Models539Frame(("Ill", ill)), ["predictors"] = Two(), ["strata"] = null,
            ["centre-continuous-covariates"] = false, ["useTimesAdjustment"] = false }, "for example, nobody in a group had the event", output => ((double[,,])output["ARR3"].AsObject)[1, 2, 1]);
        // twelve pairs of a case and a control: in the three that differ in vaccination it is the control who is vaccinated
        ClassifierVariable pair = new() { Title = "Pair" };
        pair.EnsureLength(24);
        for (int i = 0; i < 24; i++) pair.SetData(i, i / 2);
        for (int g = 0; g < 12; g++) pair.Groups.Add(new StatsDirect.Data.Group((g + 1).ToString(CultureInfo.InvariantCulture), g) { NBin = 2 });
        DataFrame pairs = new();
        pairs.Variables.Add(pair);
        InfiniteReport(folder, "ConditionalLogisticRegression", new() { ["gamma"] = .95, ["show-counts"] = false, ["stratum"] = pairs,
            ["case-control"] = Models539Frame(("Case", Enumerable.Range(0, 24).Select(i => i % 2 == 0 ? 1.0 : 0).ToArray())),
            ["predictors"] = Models539Frame(("Vaccine", Enumerable.Range(0, 24).Select(i => i is 1 or 9 or 15 ? 1.0 : 0).ToArray()), ("Dose", dose)) },
            "when the cases that differ from their controls always differ in the same direction", output => output["*est"].AsParameterBagList[1]["b"].AsDouble);
    }

    private static void CheckLegacySeparation()
    {
        RRecipes.Folder = Metadata("Recipes");
        // Earlier reports stored the model data but no coefficient warning or mask.
        string Replay(JsonElement record, string label, string assertions)
        {
            var archived = JsonNode.Parse(record.GetRawText());
            var values = archived["values"].AsObject();
            foreach (string key in new[] { "regressionUnavailable", "regressionWarning", "regressionUnstable" })
                values.Remove(key);
            var recipe = RScriptWriter.Write(JsonSerializer.SerializeToElement(archived), null, null);
            Check(recipe.HasRecipe && recipe.Text.Contains("sd_unavailable <- \"\"") &&
                !recipe.Text.Contains("StatsDirect regression warning."), label + " replays a record without prior warnings");
            string result = RunR(recipe.Text + "\n" + assertions + "\ncat('REPLAYED_OLD_FIT\\n')\n", Path.Combine(TemporaryRoot, label));
            Check(result.Contains("REPLAYED_OLD_FIT"), label + " evaluates the archived fit");
            return result;
        }

        foreach (bool separated in new[] { false, true })
        {
            int[] rows = Enumerable.Range(0, 24).ToArray();
            int[] counts = { 2, 5, separated ? 0 : 1 };
            var (run, result) = Run("LogisticRegression", new()
            {
                ["grouping"] = "individual", ["gamma"] = .95, ["intercept"] = true, ["weights"] = false,
                ["response"] = Models539Frame(("Y", rows.Select(i => i % 8 < counts[i / 8] ? 1.0 : 0).ToArray())),
                ["predictors"] = Models539Frame(("A", rows.Select(i => i / 8 == 1 ? 1.0 : 0).ToArray()),
                    ("B", rows.Select(i => i / 8 == 2 ? 1.0 : 0).ToArray()))
            });
            var (model, _) = Run("LogisticRegressionModel", new(), result.ParameterBag);
            foreach (var (name, record) in new[] { ("first", run), ("model", model) })
            {
                string text = Replay(Record(record), "old-logistic-" + name + separated,
                    "stopifnot(abs(exp(s[2, 1]) - 5) < 1e-6, is.finite(s[2, 4]))\n" +
                    (separated ? "stopifnot(sd_unavailable == '001', all(is.na(s[3, ])), all(is.na(ci[3, ])))"
                               : "stopifnot(all(is.finite(s[3, ])), abs(exp(s[3,1]) - 3/7) < 1e-6)"));
                Check(text.Contains("separation detected") == separated, "Earlier logistic fit and model retain only finite results");
            }
            var (matched, _) = Run("ConditionalLogisticRegression", new()
            {
                ["stratum"] = FunnelUnits("Pair", rows.Select(i => $"Pair {i / 2}").ToArray()),
                ["case-control"] = Models539Frame(("Ill", rows.Select(i => i % 2 == 0 ? 1.0 : 0.0).ToArray())),
                ["predictors"] = Models539Frame(("Treated", rows.Select(i => (i % 2 == 0) ^ (!separated && i < 2) ? 1.0 : 0.0).ToArray())),
                ["show-counts"] = false, ["gamma"] = .95
            });
            string report = Replay(Record(matched), "old-matched-" + separated,
                separated ? "stopifnot(sd_unavailable == '1', all(is.na(s)), all(is.na(ci)))"
                          : "stopifnot(abs(ci[1,1] - 11) < 1e-6)");
            Check(report.Contains("separation detected") == separated, "Old matched records flag an infinite odds ratio and retain a finite one");
        }

        // A large residual deviance can stop the iteration long before a
        // separated group's linear predictor reaches a fixed threshold.
        {
            var (grouped, _) = Run("LogisticRegression", new()
            {
                ["grouping"] = "grouped", ["gamma"] = .95, ["intercept"] = true, ["weights"] = false,
                ["response"] = Models539Frame(("Events", new[] { 900d, 100, 900, 0 })),
                ["total"] = Models539Frame(("Total", new[] { 1000d, 1000, 1000, 8 })),
                ["predictors"] = Models539Frame(("A", new[] { -1d, 0, 1, 0 }), ("B", new[] { 0d, 0, 0, 1 }))
            });
            Replay(Record(grouped), "old-logistic-deviance",
                "stopifnot(sd_unavailable == '001', is.finite(s[2,4]), all(is.na(s[3,])), all(is.na(ci[3,])))");
        }

        // All three contrasts separate jointly. A is the only one that
        // can be identified by looking at individual columns alone.
        {
            int[] indices = Enumerable.Range(0, 24).ToArray();
            double[] Repeated(params double[] block) => indices.Select(i => block[i % block.Length]).ToArray();
            var (mixed, _) = Run("ConditionalLogisticRegression", new()
            {
                ["stratum"] = FunnelUnits("Pair", indices.Select(i => $"Pair {i / 2}").ToArray()),
                ["case-control"] = Models539Frame(("Ill", Repeated(1, 0))),
                ["predictors"] = Models539Frame(("A", Repeated(1, 0, 0, 0, 0, 0)),
                    ("B", Repeated(0, 0, 2, 0, -1, 0)), ("C", Repeated(0, 0, -1, 0, 2, 0))),
                ["show-counts"] = false, ["gamma"] = .95
            });
            Replay(Record(mixed), "old-matched-joint", "stopifnot(sd_unstable, all(is.na(s)), all(is.na(ci)), is.na(ll))");
        }

        // A replay must not silently substitute an intercept-only model for
        // a varying clock predictor. A genuinely constant column stays aliased.
        foreach (bool varying in new[] { true, false })
        {
            var rows = Enumerable.Range(0, 24).ToArray();
            var counts = new[] { 1, 4, 7 };
            var (run, _) = Run("LogisticRegression", new()
            {
                ["grouping"] = "individual", ["gamma"] = .95, ["intercept"] = true, ["weights"] = false,
                ["response"] = Models539Frame(("Y", rows.Select(i => i % 8 < counts[i / 8] ? 1.0 : 0).ToArray())),
                ["predictors"] = varying
                    ? Models539Frame(("A", rows.Select(i => 46000 + (i / 8 - 1) / 86400000.0).ToArray()))
                    : Models539Frame(("A", rows.Select(i => (double)(i / 8 - 1)).ToArray()),
                        ("Fixed", Enumerable.Repeat(46000d, rows.Length).ToArray()))
            });
            string output = Replay(Record(run), "old-logistic-clock-" + varying,
                varying ? "stopifnot(sd_unstable, is.na(dev), is.na(lr), all(is.na(s)))"
                        : "stopifnot(!sd_unstable, fit$rank == 2L, is.finite(dev), abs(exp(s[2,1]) - 7) < 1e-6)");
            Check(output.Contains("rank after centring") == varying &&
                  output.Contains("Pearson chi-square goodness of fit") != varying &&
                  output.Contains("Hosmer-Lemeshow test") != varying,
                "An old clock predictor lost to numerical rank masks fit statistics, a true constant does not");
        }

        // A missing native warning must not let a variance overflow or underflow
        // masquerade as evidence for or against the predictor.
        foreach (var (scale, low) in new[] { (1e-170, 1), (1e170, 2) })
        {
            var rows = Enumerable.Range(0, 24).ToArray();
            var counts = new[] { low, 4, 8 - low };
            var (run, _) = Run("LogisticRegression", new()
            {
                ["grouping"] = "individual", ["gamma"] = .95, ["intercept"] = true, ["weights"] = false,
                ["response"] = Models539Frame(("Y", rows.Select(i => i % 8 < counts[i / 8] ? 1.0 : 0).ToArray())),
                ["predictors"] = Models539Frame(("X", rows.Select(i => (i / 8 - 1) * scale).ToArray()))
            });
            string label = "extreme-coefficient-" + scale.ToString("R", inv);
            string assertion = "stopifnot(sd_unstable, is.na(lr), all(is.na(s)), all(is.na(ci)))";
            string legacy = Replay(Record(run), label, assertion);
            string actual = Models539Verify(TemporaryRoot, label + "-current", run, assertion);
            Check(legacy.Contains("valid standard errors") && actual.Contains("StatsDirect regression warning.") &&
                  !legacy.Contains("logit =") && !actual.Contains("logit ="),
                label + " suppresses invalid inference with and without saved warnings");
        }
    }

    private static void CheckMatchedSeparation()
    {
        StatsDirect.R.RRecipes.Folder = Metadata("Recipes");
        foreach (bool swapped in new[] { false, true })
        {
            int[] rows = Enumerable.Range(0, 16).ToArray();
            var (run, output) = Run("ConditionalLogisticRegression", new()
            {
                ["stratum"] = FunnelUnits("Pair", rows.Select(i => $"Pair {i / 2}").ToArray()),
                ["case-control"] = Models539Frame(("Ill", rows.Select(i => i % 2 == 0 ? 1.0 : 0.0).ToArray())),
                ["predictors"] = Models539Frame(("Treated", rows.Select(i => (i % 2 == 0) ^ (swapped && i < 2) ? 1.0 : 0.0).ToArray())),
                ["show-counts"] = false, ["gamma"] = .95
            });
            ParameterBag bag = output.ParameterBag;
            double odds = bag["*or"].AsParameterBagList.Single()["or"].AsDouble;
            var values = Record(run).GetProperty("values");
            Check(swapped
                ? Close(odds, 7, 1e-7) && Math.Abs(bag["p_dev"].AsDouble - .02446) < .0001 &&
                    !values.TryGetProperty("regressionUnavailable", out _)
                : odds == Constant.MISSING && bag["*est"].AsParameterBagList.Single()["p"].AsDouble == Constant.MISSING &&
                    values.GetProperty("regressionUnavailable").GetString() == "1",
                "Matched pairs suppress the separated treatment odds ratio and restore it for seven of eight cases");
            string console = Models539Verify(TemporaryRoot, $"matched-separation-{swapped}", run, swapped
                ? "stopifnot(abs(ci[1, 1] - 7) < 1e-6, is.finite(s[1,1]))"
                : "stopifnot(all(is.na(ci)), all(is.na(s)))");
            Check(console.Contains("Treated may be infinite") == !swapped, "R preserves the warning only for the separated pairs");
        }
    }

    private static DataFrame Models539Frame(params (string Title, double[] Values)[] columns)
    {
        DataFrame frame = new();
        foreach (var (title, values) in columns) frame.Variables.Add(Column(title, values));
        return frame;
    }

    private static void InfiniteReport(string folder, string operation, Dictionary<string, object> answers, string example, Func<ParameterBag, double> dose)
    {
        Host host = new(answers, null);
        StepOutput output = ((ITemplateProcessor)new StatsDirect.TemplateProcessing.TemplateProcessor(host)).Execute(Load(operation), new ParameterBag());
        CheckReportText(operation, host);
        string html = ReportText(host), keep = Environment.GetEnvironmentVariable("STATSDIRECT_FUNNEL_SVG");   // a folder for the reports, to look at them
        if (!string.IsNullOrEmpty(keep)) File.WriteAllText(Path.Combine(keep, operation + "-infinite.html"), html);
        string text = Regex.Replace(System.Net.WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ");
        MatchCollection said = Regex.Matches(text, @"warning: the coefficient of Vaccine may be infinite, as happens [^.]*\. Its estimate, standard error, confidence interval and P value should not be relied upon; the other coefficients and the likelihood ratio test stand\.", RegexOptions.IgnoreCase);
        if (said.Count != 1) Console.WriteLine($"      {operation}: {text[..Math.Min(1200, text.Length)]}");
        Check(said.Count == 1 && said[0].Value.Contains(example, StringComparison.Ordinal) && Regex.Matches(text, "may be infinite").Count == 1,
            $"{operation}: the report names the coefficient that may be infinite, once: {(said.Count == 1 ? said[0].Value : "no such warning")}");
        string extra = "";
        if (operation == "ConditionalLogisticRegression")
        {
            var estimates = output.ParameterBag["*est"].AsParameterBagList;
            var odds = output.ParameterBag["*or"].AsParameterBagList;
            Check(new[] { "b", "se", "z", "p" }.All(key => estimates[0][key].AsDouble == Constant.MISSING) &&
                new[] { "or", "from", "to" }.All(key => odds[0][key].AsDouble == Constant.MISSING) &&
                estimates[1]["p"].AsDouble is >= 0 and <= 1 && odds[1]["or"].AsDouble > 0,
                "Conditional logistic regression withholds the unbounded term and retains Dose");
            extra = "stopifnot(sd_unavailable == '10', all(is.na(s[1, ])), all(is.na(ci[1, ])), is.finite(s[2, 1]), is.finite(ci[2, 1]))\n";
        }
        string printed = Models539Verify(folder, operation + "-infinite", host.LastRun, extra + "b <- unname(coef(fit)['Dose'])\nstopifnot(abs(b - " + dose(output.ParameterBag).ToString("R", inv) + ") < 1e-6)\n");
        if (operation == "ConditionalLogisticRegression")
            Check(printed.Contains("the coefficient of Vaccine may be infinite") && Regex.IsMatch(printed, @"Vaccine\s+\*\s+\*"),
                "The generated conditional logistic report preserves the warning and omits the spurious odds ratio");
    }
}

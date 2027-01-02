using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using StatsDirect.Charting;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.R;
using StatsDirect.Templates;
using StatsDirect.Utilities;

internal static partial class Program
{
    // The funnel plot that follows a logistic regression (5.4.16): each unit's cases, observed and expected events, and where it lies
    // about Spiegelhalter's exact limits: binomial on both plots since 5.4.28, because each case has the event or not.  Three things are held to independent figures: the limits themselves, against sums of the
    // binomial and Poisson probabilities worked out here term by term; the report's figures, against the recipe run in R on the
    // run's record (R's own glm, qbinom and pbeta); and the over-dispersion figures, against R's quantile and the
    // moment estimate written out in the recipe.  The worked example is of eight invented hospitals: synthetic figures.
    private static void CheckFunnelPlot()
    {
        RRecipes.Folder = Metadata("Recipes");
        string folder = Path.Combine(TemporaryRoot, "statsdirect-rscript-checks", "funnel-plot");

        // the limits against the probabilities summed term by term
        double worstBinomial = 0, worstPoisson = 0, worstRatio = 0;
        foreach (long n in new long[] { 1, 2, 5, 17, 60, 150, 320, 900, 5000 })
            foreach (double theta in new[] { 0.004, 0.0971428571428571, 0.31, 0.5, 0.93 })
                foreach (double p in new[] { 0.001, 0.025, 0.975, 0.999 })
                    worstBinomial = Math.Max(worstBinomial, Math.Abs(FunnelLimits.BinomialProportionLimit(theta, n, p) - DirectBinomialLimit(theta, n, p)));
        foreach (double expected in new[] { 0.05, 0.7, 2.5, 17.2, 140.6, 2000.0 })
            foreach (double target in new[] { 1.0, 0.8 })
                foreach (double p in new[] { 0.001, 0.025, 0.975, 0.999 })
                    worstPoisson = Math.Max(worstPoisson, Math.Abs(FunnelLimits.PoissonRatioLimit(target, expected, p) - DirectPoissonLimit(target, expected, p)));
        // observed/expected of cases: the proportion of the expected / overall proportion cases, whose number is seldom whole
        foreach (double cases in new[] { 0.3, 1, 1.5, 4.25, 17, 60.6, 150, 900.9, 5000.1 })
            foreach (double overallProportion in new[] { 0.004, 0.0971428571428571, 0.31, 0.6 })
                foreach (double target in new[] { 1.0, 0.8, 1.3 })
                    foreach (double p in new[] { 0.001, 0.025, 0.975, 0.999 })
                        worstRatio = Math.Max(worstRatio, Math.Abs(FunnelLimits.BinomialRatioLimit(target, overallProportion, cases * overallProportion, p) * overallProportion - DirectBinomialLimit(target * overallProportion, cases, p, double.MaxValue)));
        Console.WriteLine($"      limits against direct sums: binomial worst difference {worstBinomial:E2}, Poisson {worstPoisson:E2}, observed/expected of cases {worstRatio:E2}");
        Check(worstBinomial < 1e-9 && worstPoisson < 1e-9 && worstRatio < 1e-9, "the funnel plot's exact binomial and Poisson limits are those of the probabilities summed term by term, at 180, 48 and 432 settings");
        // a limit never crosses the target, the outer limits lie outside the inner, and a small unit cannot lie below a lower limit of 0
        FunnelLimits.Limits(FunnelKind.Proportion, 0.1, 20, FunnelLimits.InnerTail, 0, out double l95, out double u95);
        FunnelLimits.Limits(FunnelKind.Proportion, 0.1, 20, FunnelLimits.OuterTail, 0, out double l998, out double u998);
        Check(l998 == 0 && l95 == 0 && u95 > 0.1 && u998 > u95 && u998 <= 1 && FunnelLimits.Flag(0, l95, u95, l998, u998) == 0 && FunnelLimits.Flag(u998 + 1e-9, l95, u95, l998, u998) == 2,
              "the limits of 20 cases about a target of 0.1: the lower limits are 0, where no unit can lie below them, and the outer upper limit is beyond the inner");

        // The allowance for over-dispersion against FunnelPlotR 0.6.0 (the R package, from CRAN), which was run once on the worked
        // example's eight hospitals on 22 December 2026; its figures are kept here, so the package is not needed to run this check.
        // Crude proportions (deaths over operations) about the overall proportion: its over-dispersion factor and its variance
        // between units, and its 99.8% and 95% limits at 80 and at 600 cases (FunnelPlotR rounds z to six decimal places).
        {
            double[] operations = { 400, 160, 900, 80, 240, 600, 120, 320 }, died = { 35, 13, 86, 11, 19, 102, 4, 15 };
            double overallProportion = died.Sum() / operations.Sum();
            FunnelLimits.Overdispersion(FunnelKind.Proportion, died.Zip(operations, (d, n) => d / n).ToArray(), operations, overallProportion, out double phi, out double tau2);
            double worst = 0;
            foreach ((double n, double[] theirs) in new[] { (80.0, new[] { 0.0085783850, 0.0310575311, 0.2050108593, 0.2770302668 }), (600.0, new[] { 0.0247631799, 0.0470094212, 0.1726358426, 0.2206744183 }) })
            {
                FunnelLimits.Limits(FunnelKind.Proportion, overallProportion, n, FunnelLimits.OuterTail, tau2, out double lowerOuter, out double upperOuter);
                FunnelLimits.Limits(FunnelKind.Proportion, overallProportion, n, FunnelLimits.InnerTail, tau2, out double lowerInner, out double upperInner);
                worst = new[] { lowerOuter - theirs[0], lowerInner - theirs[1], upperInner - theirs[2], upperOuter - theirs[3] }.Max(Math.Abs).CompareTo(worst) > 0
                    ? new[] { lowerOuter - theirs[0], lowerInner - theirs[1], upperInner - theirs[2], upperOuter - theirs[3] }.Max(Math.Abs) : worst;
            }
            Console.WriteLine($"      over-dispersion of crude proportions: phi {phi:F10}, tau squared {tau2:F10}, limits' worst difference from FunnelPlotR {worst:E2}");
            Check(Math.Abs(phi - 3.6638462904) < 1e-9 && Math.Abs(tau2 - 0.0024515419) < 1e-9 && worst < 1e-6,
                  "the allowance for over-dispersion of proportions is FunnelPlotR's: the same over-dispersion factor and variance between units, and the same limits");
        }

        // the worked example: the regression, then its funnel plot on the hospital column
        JsonElement example = JsonDocument.Parse(File.ReadAllText(Path.Combine(Metadata("Examples"), "LogisticRegressionFunnelPlot.json"))).RootElement;
        Dictionary<string, object> answers = new() { ["grouping"] = "grouped", ["intercept"] = true, ["weights"] = false, ["gamma"] = 0.95 };
        string[] hospitals = null;
        foreach (JsonElement input in example.GetProperty("inputs").EnumerateArray())
        {
            string name = input.GetProperty("name").GetString();
            if (name == "unit")
            {
                hospitals = input.GetProperty("columns")[0].GetProperty("values").EnumerateArray().Select(v => v.GetString()).ToArray();
                continue;
            }
            DataFrame frame = new();
            foreach (JsonElement c in input.GetProperty("columns").EnumerateArray())
                frame.Variables.Add(Column(c.GetProperty("title").GetString(), c.GetProperty("values").EnumerateArray().Select(v => v.GetDouble()).ToArray()));
            answers[name] = frame;
        }
        DataFrame unitFrame = FunnelUnits("hospital", hospitals);
        var (_, regression) = Run("LogisticRegression", answers);

        foreach ((string title, Dictionary<string, object> choices) in new (string, Dictionary<string, object>)[]
        {
            ("risk-adjusted proportions about the overall proportion", new() { ["plot"] = "proportion", ["targetkind"] = "overall", ["overdispersion"] = false, ["leastcases"] = 1 }),
            ("risk-adjusted proportions about an entered target of 0.08", new() { ["plot"] = "proportion", ["targetkind"] = "typed", ["target"] = 0.08, ["overdispersion"] = false, ["leastcases"] = 1 }),
            ("observed/expected against expected events", new() { ["plot"] = "ratio", ["overdispersion"] = false, ["leastcases"] = 1 }),
            ("risk-adjusted proportions with over-dispersion allowed for", new() { ["plot"] = "proportion", ["targetkind"] = "overall", ["overdispersion"] = true, ["leastcases"] = 1 }),
            ("observed/expected with over-dispersion allowed for", new() { ["plot"] = "ratio", ["overdispersion"] = true, ["leastcases"] = 1 }),
        })
        {
            choices["unit"] = unitFrame;
            var (run, output) = Run("LogisticRegressionFunnelPlot", choices, regression.ParameterBag);
            ParameterBag native = output.ParameterBag;
            IList<ParameterBag> units = (IList<ParameterBag>)native["*unit"].AsObject;
            string r = FunnelAgainstR(title, run, native, 8, folder);
            if ((bool)choices["overdispersion"])
            {
                ParameterBag od = ((IList<ParameterBag>)native["*od"].AsObject)[0];
                double phi = Figure(r, @"phi = ([-0-9.eE]+)"), tau2 = Figure(r, @"tau squared = ([-0-9.eE]+)");
                Console.WriteLine($"      {title}: phi {od["phi"].AsDouble:F6} (R {phi:F6}), tau squared {od["tau2"].AsDouble:F6} (R {tau2:F6})");
                Check(Math.Abs(phi - od["phi"].AsDouble) < 2e-6 && Math.Abs(tau2 - od["tau2"].AsDouble) < 2e-6 && od["tau2"].AsDouble > 0 && native["limits"].AsString.Contains("over-dispersion"),
                      title + ": the over-dispersion factor and the variance between units are R's, and the limits are said to allow for it");
                // observed/expected as counts of events, without cases: FunnelPlotR 0.6.0 with its "CQC" method (Spiegelhalter's square root
                // scale) gave these two figures for the worked example; it draws its limits on the square root scale, so only the two
                // estimates are compared. After a logistic regression the scale is that of a proportion, the arcsine of the square root.
                // The limits are brought back to the scale of the plot: a unit lies outside one exactly when its z-score
                // on the stabilised scale, with the variance between units added, is beyond the normal deviate of that limit.
                if ((string)choices["plot"] == "ratio")
                {
                    FunnelLimits.Overdispersion(FunnelKind.Ratio, units.Select(b => b["oe"].AsDouble).ToArray(), units.Select(b => b["e"].AsDouble).ToArray(), 1.0, out double countPhi, out double countTau2);
                    double overallProportion = native["overall"].AsDouble;
                    Check(Math.Abs(countPhi - 2.1678223579) < 1e-6 && Math.Abs(countTau2 - 0.0114075248) < 1e-6 && od["odscale"].AsString == "arcsine square root"
                        && units.All(b =>
                        {
                            double z = (Math.Asin(Math.Sqrt(b["oe"].AsDouble * overallProportion)) - Math.Asin(Math.Sqrt(overallProportion))) / Math.Sqrt(overallProportion / (4 * b["e"].AsDouble) + od["tau2"].AsDouble);
                            string expected = z > 3.090232306 ? "above 99.8% limit" : z > 1.959963985 ? "above 95% limit" : z < -3.090232306 ? "below 99.8% limit" : z < -1.959963985 ? "below 95% limit" : "";
                            return b["flag"].AsString == expected;
                        }),
                          "observed/expected: the over-dispersion factor and the variance between units on the square root scale are FunnelPlotR's, and after a logistic regression each unit's flag is the one that its z-score on the arcsine scale gives");
                }
            }
            else
                Check(((IList<ParameterBag>)native["*od"].AsObject).Count == 0 && native["limits"].AsString == "exact binomial", title + ": without the allowance the limits are the exact binomial limits and the report has no over-dispersion lines");
            if (title.StartsWith("risk-adjusted proportions about an entered", StringComparison.Ordinal))
            {
                // an entered target moves the funnel, not the units: each unit keeps its risk-adjusted proportion
                var (_, about) = Run("LogisticRegressionFunnelPlot", new() { ["unit"] = unitFrame, ["plot"] = "proportion", ["targetkind"] = "overall", ["overdispersion"] = false, ["leastcases"] = 1 }, regression.ParameterBag);
                IList<ParameterBag> overallUnits = (IList<ParameterBag>)about.ParameterBag["*unit"].AsObject;
                Check(native["targetused"].AsDouble == 0.08 && native["targetnote"].AsString == " (entered)"
                    && Enumerable.Range(0, 8).All(u => units[u]["rap"].AsDouble == overallUnits[u]["rap"].AsDouble && units[u]["u998"].AsDouble < overallUnits[u]["u998"].AsDouble),
                      "an entered target of 0.08 moves the limits down and leaves each unit's risk-adjusted proportion where it was");
            }
            if (title.StartsWith("risk-adjusted proportions about the overall", StringComparison.Ordinal))
            {
                // with a constant in the model the expected events add up to the observed, and the target is the overall proportion
                Check(Math.Abs(native["expected"].AsDouble - native["events"].AsDouble) < 1e-6 && native["events"].AsDouble == 285 && native["cases"].AsDouble == 2820
                    && native["cases"].IsInt32 && units[0]["n"].IsInt32 && units[0]["o"].IsInt32
                    && Math.Abs(native["targetused"].AsDouble - 285.0 / 2820.0) < 1e-12 && native["units"].AsInt32 == 8,
                      "the worked example's totals: 8 units, 2820 cases, 285 events observed and expected, a target of 285/2820, and the counts given as whole numbers");
                // the units the example was built to show: Dene (few cases and the riskiest patients: a high crude rate that its
                // case mix explains), Firth (many cases, poor results) and Holme (good results)
                ParameterBag dene = units.First(b => b["label"].AsString == "Dene");
                Check(dene["o"].AsDouble / dene["n"].AsDouble > native["overall"].AsDouble && dene["rap"].AsDouble < native["overall"].AsDouble && dene["oe"].AsDouble < 1 && dene["flag"].AsString == "",
                      "risk adjustment does its work: Dene's crude proportion is above the overall proportion, and its risk-adjusted proportion is below it and within the limits");
                string FlagOf(string label) => units.First(b => b["label"].AsString == label)["flag"].AsString;
                Console.WriteLine("      flags: " + string.Join("; ", units.Select(b => b["label"].AsString + " " + (b["flag"].AsString.Length > 0 ? b["flag"].AsString : "within"))));
                Check(FlagOf("Firth") == "above 99.8% limit" && FlagOf("Ashby") == "" && FlagOf("Calder") == "" && FlagOf("Holme").StartsWith("below", StringComparison.Ordinal),
                      "the worked example's units lie where they were built to lie: Firth above the 99.8% limit, Holme below a limit, Ashby and Calder within");
                // the chart: a funnel chart of the eight units that draws, names the limits and labels the unit beyond the outer limits
                ChartDefinition chart = (ChartDefinition)native["chart"].AsObject;
                FunnelOptions options = (FunnelOptions)chart.ChartOptions;
                var (svg, _) = RenderNativeChartD(chart);
                string drawn = string.Concat(svg.Descendants().Where(e => e.Name.LocalName == "text").Select(e => e.Value + "|"));
                Console.WriteLine("      chart text: " + drawn.Substring(0, Math.Min(300, drawn.Length)));
                Check(chart.ChartType == ChartType.Funnel && options.X.Length == 8 && options.Kind == FunnelKind.Proportion && options.Tau2 == 0
                    && drawn.Contains("99.8%", StringComparison.Ordinal) && drawn.Contains("95%", StringComparison.Ordinal) && drawn.Contains("Firth", StringComparison.Ordinal)
                    && !drawn.Contains("Ashby", StringComparison.Ordinal) && drawn.Contains("Number of cases", StringComparison.Ordinal) && drawn.Contains("Risk-adjusted proportion", StringComparison.Ordinal),
                      "the funnel chart draws: its limits are named 95% and 99.8%, the unit beyond the outer limits is labelled and a unit within them is not");
            }
        }

        CheckLimitsByRisk(folder);
        CheckProportionAboveOne(answers, hospitals, folder);
        CheckHeightOfRatioPlot();

        // The target that the dialog offers for entry is worked out by the definition's own expression, through the script engine
        // as the dialog works it out; and the report as the program lays it out from the definition's template.
        {
            double? offered = null;
            Dictionary<string, object> asked = new()
            {
                ["unit"] = unitFrame, ["plot"] = "proportion", ["targetkind"] = "typed", ["overdispersion"] = true, ["leastcases"] = 1,
                ["target"] = new Func<ITemplateProcessor, Parameter, ParameterBag, ITemplateHost, ParameterBag>((processor, parameter, context, host) =>
                {
                    offered = ((DoubleParameter)parameter).DefaultValue(processor, context);
                    return new ParameterBag(parameter.Name, FilledParameterFactory.Input(offered ?? -1.0));
                })
            };
            Host reportHost = new(asked);
            ParameterBag typed = ((ITemplateProcessor)new StatsDirect.TemplateProcessing.TemplateProcessor(reportHost)).Execute(Load("LogisticRegressionFunnelPlot"), regression.ParameterBag).ParameterBag;
            Console.WriteLine($"      target offered for entry: {offered}");
            Check(offered == Math.Round(285.0 / 2820.0, 4) && typed["targetused"].AsDouble == offered && typed["targetnote"].AsString == " (entered)",
                  "the dialog offers the overall proportion of the regression's rows as the target to enter, worked out by the definition's own expression");
            ReportTemplateAndParameters report = (ReportTemplateAndParameters)reportHost.LastReport;
            string html = new StatsDirect.TemplateProcessing.CreoleHtmlReportRenderer().Render(reportHost, report.Template.Content, report.Parameters);
            string keep = Environment.GetEnvironmentVariable("STATSDIRECT_FUNNEL_SVG");
            if (!string.IsNullOrEmpty(keep))
                File.WriteAllText(Path.Combine(keep, "report.html"), html);
            string text = Regex.Replace(Regex.Replace(html, "<svg.*?</svg>", " ", RegexOptions.Singleline), "<[^>]+>", " ");
            text = Regex.Replace(System.Net.WebUtility.HtmlDecode(text), @"\s+", " ");
            Console.WriteLine("      report text: " + text.Substring(0, Math.Min(900, text.Length)));
            Check(text.Contains("Logistic regression - funnel plot", StringComparison.Ordinal) && hospitals.Distinct().All(h => text.Contains(h, StringComparison.Ordinal))
                && text.Contains("above 95% limit", StringComparison.Ordinal) && text.Contains("(entered)", StringComparison.Ordinal) && text.Contains("over-dispersion", StringComparison.OrdinalIgnoreCase)
                && text.Contains("arcsine square root", StringComparison.Ordinal) && !text.Contains("@", StringComparison.Ordinal) && !text.Contains("{", StringComparison.Ordinal),
                  "the report is laid out from the definition's template: its title, a line for each unit with its flag, the entered target, the over-dispersion lines, and no placeholder left unfilled");
        }

        // rows the model left out, and rows without a unit, are left out and said so; the units keep the order in which the unit
        // column first names them, also where a unit's first row is one the model left out
        {
            Dictionary<string, object> partial = new(answers);
            double[] deaths = ((DoubleVariable)((DataFrame)answers["response"]).Variables[0]).Data.ToArray();
            deaths[0] = Constant.MISSING;   // the first row has no response: the model drops it
            DataFrame responseWithGap = new();
            responseWithGap.Variables.Add(Column("deaths", deaths));
            partial["response"] = responseWithGap;
            string[] names = (string[])hospitals.Clone();
            names[0] = "Holme";   // the row the model drops is the first to name Holme
            names[4] = null;      // Brook's first row has no unit
            var (_, gapRegression) = Run("LogisticRegression", partial);
            var (gapRun, gap) = Run("LogisticRegressionFunnelPlot", new() { ["unit"] = FunnelUnits("hospital", names), ["plot"] = "proportion", ["targetkind"] = "overall", ["overdispersion"] = false, ["leastcases"] = 1 }, gapRegression.ParameterBag);
            IList<ParameterBag> units = (IList<ParameterBag>)gap.ParameterBag["*unit"].AsObject;
            string notes = string.Join(" | ", ((IList<ParameterBag>)gap.ParameterBag["*note"].AsObject).Select(b => b["note"].AsString));
            Console.WriteLine("      notes: " + notes);
            Check(units.Count == 8 && units[0]["label"].AsString == "Holme" && units[0]["n"].AsDouble == 320 && units[1]["label"].AsString == "Ashby" && units[1]["n"].AsDouble == 240
                && units[2]["label"].AsString == "Brook" && units[2]["n"].AsDouble == 80 && gap.ParameterBag["cases"].AsDouble == 2820 - 160 - 80
                && notes.Contains("1 row was left out because the model could not use it", StringComparison.Ordinal)
                && notes.Contains("1 row of the model was left out because it has no unit", StringComparison.Ordinal),
                  "a row the model could not use and a row with no unit are left out of the units' cases, the report says so, and the units keep the unit column's order");
            FunnelAgainstR("with a row left out by the model and a row without a unit", gapRun, gap.ParameterBag, 8, folder);
        }

        // individual data, one row a case with a 0 or 1 response: five invented units of 80 cases, an age and a sex
        {
            const int perUnit = 80;
            string[] names = new string[5 * perUnit];
            double[] age = new double[names.Length], sex = new double[names.Length], died = new double[names.Length];
            double[] effect = { 0.0, 0.2, 1.3, -0.1, -0.9 };
            uint state = 20261222;
            for (int i = 0; i < names.Length; i++)
            {
                int u = i / perUnit;
                names[i] = "Unit " + (char)('A' + u);
                age[i] = 45 + (i * 7) % 40;
                sex[i] = (i / 3) % 2;
                double p = 1 / (1 + Math.Exp(-(-2.0 + 0.04 * (age[i] - 65) + 0.5 * sex[i] + effect[u])));
                state = state * 1664525u + 1013904223u;   // a fixed sequence, so that the figures never change
                died[i] = state / 4294967296.0 < p ? 1 : 0;
            }
            DataFrame response = new(), predictors = new();
            response.Variables.Add(Column("died", died));
            predictors.Variables.Add(Column("age", age));
            predictors.Variables.Add(Column("sex", sex));
            var (_, individual) = Run("LogisticRegression", new() { ["grouping"] = "individual", ["intercept"] = true, ["weights"] = false, ["gamma"] = 0.95, ["response"] = response, ["predictors"] = predictors });
            foreach (string plot in new[] { "proportion", "ratio" })
            {
                Dictionary<string, object> choices = new() { ["unit"] = FunnelUnits("unit", names), ["plot"] = plot, ["overdispersion"] = false, ["leastcases"] = 1 };
                if (plot == "proportion") choices["targetkind"] = "overall";
                var (run, output) = Run("LogisticRegressionFunnelPlot", choices, individual.ParameterBag);
                Check(output.ParameterBag["cases"].AsDouble == names.Length && output.ParameterBag["events"].AsDouble == died.Sum(),
                      $"individual data ({plot}): each row is one case, {names.Length} cases and {died.Sum()} events in all");
                FunnelAgainstR("individual data, " + plot, run, output.ParameterBag, 5, folder);
            }
        }

        // a predictor that the others determine (here their sum) takes no part in the model, in StatsDirect and in R alike
        {
            Dictionary<string, object> aliased = new(answers);
            DataFrame predictors = (DataFrame)answers["predictors"], withSum = new();
            double[] older = ((DoubleVariable)predictors.Variables[0]).Data, urgent = ((DoubleVariable)predictors.Variables[1]).Data;
            withSum.Variables.Add(Column("older", older));
            withSum.Variables.Add(Column("urgent", urgent));
            withSum.Variables.Add(Column("both", older.Zip(urgent, (a, b) => a + b).ToArray()));
            aliased["predictors"] = withSum;
            string outcome;
            try
            {
                var (_, aliasedRegression) = Run("LogisticRegression", aliased);
                var (run, output) = Run("LogisticRegressionFunnelPlot", new() { ["unit"] = unitFrame, ["plot"] = "proportion", ["targetkind"] = "overall", ["overdispersion"] = false, ["leastcases"] = 1 }, aliasedRegression.ParameterBag);
                FunnelAgainstR("with a predictor that the others determine", run, output.ParameterBag, 8, folder);
                outcome = "fitted";
            }
            catch (Exception refused) when (!refused.Message.StartsWith("FAIL", StringComparison.Ordinal)) { outcome = "refused: " + (refused.InnerException ?? refused).Message; }
            Console.WriteLine("      a predictor that the others determine: " + outcome);
        }

        // what the funnel plot refuses, and why: prior weights, a unit column of one unit, and a target of 0
        {
            Dictionary<string, object> weighted = new(answers) { ["weights"] = true };
            DataFrame weight = new();
            weight.Variables.Add(Column("weight", Enumerable.Repeat(2.0, 32).ToArray()));
            weighted["weight"] = weight;
            var (_, weightedRegression) = Run("LogisticRegression", weighted);
            string refusal = FunnelRefusal(new() { ["unit"] = unitFrame, ["plot"] = "proportion", ["targetkind"] = "overall", ["overdispersion"] = false, ["leastcases"] = 1 }, weightedRegression.ParameterBag);
            Check(refusal.Contains("prior weights", StringComparison.Ordinal) && refusal.Contains("Fit the model without prior weights", StringComparison.Ordinal),
                  "the funnel plot refuses a model fitted with prior weights, and says what to do: " + refusal);
            refusal = FunnelRefusal(new() { ["unit"] = FunnelUnits("hospital", Enumerable.Repeat("Ashby", 32).ToArray()), ["plot"] = "proportion", ["targetkind"] = "overall", ["overdispersion"] = false, ["leastcases"] = 1 }, regression.ParameterBag);
            Check(refusal.Contains("at least two units", StringComparison.Ordinal), "the funnel plot refuses a unit column that names one unit: " + refusal);
            refusal = FunnelRefusal(new() { ["unit"] = unitFrame, ["plot"] = "proportion", ["targetkind"] = "typed", ["target"] = 0.0, ["overdispersion"] = false, ["leastcases"] = 1 }, regression.ParameterBag);
            Check(refusal.Contains("greater than 0 and less than 1", StringComparison.Ordinal), "the funnel plot refuses an entered target of 0: " + refusal);
            refusal = FunnelRefusal(new() { ["unit"] = FunnelUnits("hospital", hospitals.Take(20).ToArray()), ["plot"] = "proportion", ["targetkind"] = "overall", ["overdispersion"] = false, ["leastcases"] = 1 }, regression.ParameterBag);
            Check(refusal.Contains("same worksheet rows", StringComparison.Ordinal), "the funnel plot refuses a unit column that does not cover the rows of the regression: " + refusal);
        }

        // the proportion first offered where a target is to be entered: the overall proportion, to four places
        Check(StatsDirect.Builtins.Regress.FunnelPlotOverallProportion(regression.ParameterBag) == Math.Round(285.0 / 2820.0, 4),
              "the target first offered for entry is the overall proportion of events to four decimal places");
    }

    // The funnel plot's record and script, the script run in R, and R's table of units against the report's: every figure, each
    // unit's name in the same order, and each unit's place about the limits.
    // A risk-adjusted proportion is observed / expected times the overall proportion, so in a small unit it can lie above 1. The axis
    // ended at 1 up to StatsDirect 5.4.29: such a unit was in the table, flagged, and not on the plot, while R's plot showed it.
    private static void CheckProportionAboveOne(Dictionary<string, object> worked, string[] hospitals, string folder)
    {
        // the worked example with a ninth hospital: two patients of the lowest risk, of whom so many died
        (OperationRun Run, ParameterBag Native) WithNinth(double deaths, string plot, int least = 1)
        {
            Dictionary<string, object> answers = new(worked);
            Dictionary<string, double> ninth = new() { ["deaths"] = deaths, ["operations"] = 2 };
            foreach (string input in worked.Keys.Where(k => worked[k] is DataFrame).ToArray())
            {
                DataFrame longer = new();
                foreach (DoubleVariable variable in ((DataFrame)worked[input]).Variables.Cast<DoubleVariable>())
                    longer.Variables.Add(Column(variable.Title, variable.Data.Append(ninth.TryGetValue(variable.Title, out double value) ? value : 0.0).ToArray()));
                answers[input] = longer;
            }
            var (_, regression) = Run("LogisticRegression", answers);
            var (run, output) = Run("LogisticRegressionFunnelPlot", new() { ["unit"] = FunnelUnits("hospital", hospitals.Append("Juno").ToArray()), ["plot"] = plot, ["targetkind"] = "overall", ["overdispersion"] = false, ["leastcases"] = least }, regression.ParameterBag);
            return (run, output.ParameterBag);
        }
        var (run, native) = WithNinth(2, "proportion");
        FunnelAgainstR("a risk-adjusted proportion above 1", run, native, 9, folder);
        // when both live, the upper limit of the ninth is far above every unit, for next to no death was expected of it: the plot leaves that out
        var (livingRun, living) = WithNinth(0, "ratio");
        FunnelAgainstR("a small unit without an event", livingRun, living, 9, folder);
        Check(LimitsLeavePlot(living), "after a logistic regression the limits of the smallest unit leave the plot where they would press the units together, as in R");
        ParameterBag juno = ((IList<ParameterBag>)native["*unit"].AsObject).Single(b => b["label"].AsString == "Juno");
        double proportion = juno["rap"].AsDouble;
        var (svg, _) = RenderNativeChartD((ChartDefinition)native["chart"].AsObject);
        // the plot: its frame is the two axes' lines; every unit's marker, and the names of those beyond the outer limits, lie within it
        static double Number(XElement e, string name) => double.Parse(e.Attribute(name)!.Value, inv);
        XElement[] Drawn(params string[] names) => svg.Descendants().Where(e => names.Contains(e.Name.LocalName)).ToArray();
        XElement across = Drawn("line").First(e => e.Attribute("y1")!.Value == e.Attribute("y2")!.Value), up = Drawn("line").First(e => e.Attribute("x1")!.Value == e.Attribute("x2")!.Value);
        double top = Math.Min(Number(up, "y1"), Number(up, "y2")), bottom = Number(across, "y1");
        double[] markers = Drawn("ellipse", "circle").Select(e => Number(e, "cy")).ToArray();
        double Named(string text) => Number(Drawn("text").Single(e => e.Value == text), "y");
        Console.WriteLine($"      a risk-adjusted proportion of {proportion:F3}: the axis from {bottom} up to {top}, the markers from {markers.Max():F1} up to {markers.Min():F1}, Juno's name at {Named("Juno"):F1}");
        Check(proportion > 1 && juno["flag"].AsString == "above 99.8% limit" && markers.Length == 9 && markers.All(y => y >= top - 0.01 && y <= bottom + 0.01) && Math.Abs(Named("Juno") - markers.Min()) < 1,
              "a unit whose risk-adjusted proportion is above 1 is on the plot, within its axis, with its name");

        // the same hospitals with those of fewer than 10 cases left off the plot: the picture is that of the other eight, and nothing else changes
        static string Table(ParameterBag output) => string.Join(";", ((IList<ParameterBag>)output["*unit"].AsObject).Select(u => string.Join(",", new[] { "label", "n", "o", "e", "oe", "rap", "l95", "u95", "l998", "u998", "flag" }.Select(field => Convert.ToString(u[field].AsObject, inv)))));
        static string Notes(ParameterBag output) => string.Join(" | ", ((IList<ParameterBag>)output["*note"].AsObject).Select(b => b["note"].AsString));
        static FunnelOptions Picture(ParameterBag output) => (FunnelOptions)((ChartDefinition)output["chart"].AsObject).ChartOptions;
        foreach (string plot in new[] { "proportion", "ratio" })
        {
            ParameterBag all = WithNinth(2, plot).Native;
            var (fewerRun, fewer) = WithNinth(2, plot, 10);
            FunnelAgainstR("units with fewer than 10 cases not shown, " + plot, fewerRun, fewer, 9, folder);
            FunnelOptions before = Picture(all), after = Picture(fewer);
            Check(Table(fewer) == Table(all) && new[] { "units", "cases", "events", "outside95", "outside998" }.All(name => fewer[name].AsInt32 == all[name].AsInt32) && fewer["overall"].AsDouble == all["overall"].AsDouble
                && fewer["targetused"].AsDouble == all["targetused"].AsDouble && before.X.Length == 9 && all["units"].AsInt32 == 9,
                  plot + ": leaving a small unit off the plot changes no figure of the report, which still counts and lists it");
            Check(after.Labels.SequenceEqual(before.Labels.Where(label => label != "Juno")) && after.X.SequenceEqual(before.X.Where((_, i) => before.Labels[i] != "Juno")) && after.Y.SequenceEqual(before.Y.Where((_, i) => before.Labels[i] != "Juno"))
                && after.Flags.SequenceEqual(before.Flags.Where((_, i) => before.Labels[i] != "Juno")) && after.Target == before.Target && after.Tau2 == before.Tau2,
                  plot + ": the plot shows the other eight units where they were, with their marks and about the same target");
            Check(after.XAxisTitle == before.XAxisTitle + " (units with fewer than 10 cases not shown)" && Notes(fewer).StartsWith("1 unit with fewer than 10 cases is not shown on the plot. It is in the table and in all the calculations. It lies outside the 95% limits.", StringComparison.Ordinal)
                && !Notes(all).Contains("not shown", StringComparison.Ordinal) && !before.XAxisTitle.Contains("not shown", StringComparison.Ordinal),
                  plot + ": the plot and the report say what is left out, and that it lies outside the limits: " + after.XAxisTitle + " | " + Notes(fewer));
        }
        {
            // "at least": the smallest of the eight hospitals is shown when as many cases as it has are asked for, and not when one more is
            ParameterBag[] lines = ((IList<ParameterBag>)native["*unit"].AsObject).Where(b => b["label"].AsString != "Juno").OrderBy(b => b["n"].AsDouble).ToArray();
            int smallest = lines[0]["n"].AsInt32;
            string name = lines[0]["label"].AsString;
            ParameterBag just = WithNinth(2, "proportion", smallest).Native, over = WithNinth(2, "proportion", smallest + 1).Native;
            Check(Picture(just).Labels.Length == 8 && Picture(just).Labels.Contains(name) && Picture(over).Labels.Length == 7 && !Picture(over).Labels.Contains(name)
                && Notes(over).StartsWith($"2 units with fewer than {smallest + 1} cases are not shown on the plot. They are in the table and in all the calculations. Of these, Juno lies outside the 95% limits.", StringComparison.Ordinal),
                  $"a unit that has as many cases as are asked for ({name}, {smallest}) is shown, and with one more it is not: " + Notes(over));
            string refusal;
            try { WithNinth(2, "proportion", 5000); refusal = "nothing refused"; }
            catch (Exception refused) { refusal = (refused.InnerException ?? refused).Message; }
            Check(refusal.Contains("The plot would be empty: no unit has 5000 cases or more. The largest has " + lines[^1]["n"].AsInt32 + ". Enter a smaller number of cases.", StringComparison.Ordinal), "a number of cases that no unit has is refused, with the largest unit's: " + refusal);
        }
        // the names of the limits at the right of the plot, from the top: none lies on another, and each is near the end of its line
        double[] limits = Drawn("text").Where(e => e.Value is "95%" or "99.8%").OrderBy(e => Number(e, "y")).Select(e => Number(e, "y")).ToArray();
        string order = string.Join(" ", Drawn("text").Where(e => e.Value is "95%" or "99.8%").OrderBy(e => Number(e, "y")).Select(e => e.Value));
        Console.WriteLine("      the names of the limits: " + order + " at " + string.Join(", ", limits.Select(y => y.ToString("F1", inv))));
        Check(order == "99.8% 95% 95% 99.8%" && limits.Zip(limits.Skip(1), (a, b) => b - a).All(gap => gap > 14) && limits.All(y => y >= top && y <= bottom + 0.01),
              "the names of the 95% and 99.8% limits stand apart where their lines end close together");
        // the lower 99.8% limit ends close to 0 here: a name on the axis itself (y = bottom) would touch the numbers under it
        Check(limits[^1] <= bottom - 5 && limits[^1] > bottom - 12, "the lowest name of a limit stands clear of the numbers under the axis, and still at the end of its line");
        // where they are wanted well apart they stay; two on the axis stand on it, one above the other; a close pair opens about its middle
        Type drawing = typeof(FunnelLimits).Assembly.GetType("StatsDirect.Charting.Renderer.FunnelChartRenderer", true);
        double[] Apart(params double[] wanted) => (double[])drawing.GetMethod("Apart", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, new object[] { wanted, 20.0, 100.0 });
        Check(Apart(110, 150, 300, 400).SequenceEqual(new[] { 110.0, 150, 300, 400 }) && Apart(100, 100, 300, 400).SequenceEqual(new[] { 100.0, 120, 300, 400 })
            && Apart(200, 210, 300, 400).SequenceEqual(new[] { 195.0, 215, 300, 400 }) && Apart(200, 201, 202, 203).SequenceEqual(new[] { 171.5, 191.5, 211.5, 231.5 }) && Apart().Length == 0,
              "names that would lie on one another are moved apart, and the others stay where they are");
    }

    private static string FunnelAgainstR(string title, OperationRun run, ParameterBag native, int expectedUnits, string folder, string[] fields = null)
    {
        fields ??= new[] { "n", "o", "e", "oe", "rap", "l95", "u95", "l998", "u998" };
        IList<ParameterBag> units = (IList<ParameterBag>)native["*unit"].AsObject;
        JsonElement record = Record(run);
        RScript script = RScriptWriter.Write(record, null, null);
        Check(script.HasRecipe && script.Text.Contains("exact_limit <- function", StringComparison.Ordinal)
            && record.GetProperty("inputs").EnumerateArray().Any(i => i.GetProperty("name").GetString() == "unit")
            && record.GetProperty("inputs").EnumerateArray().Any(i => i.GetProperty("name").GetString() == "predictors"),
              title + ": the funnel plot's record carries its unit column and the regression's data, and its script is the funnel plot's own recipe");
        string slug = Regex.Replace(title.ToLowerInvariant(), "[^a-z0-9]+", "-");
        string r = RunR(script.Text + "\ncat(\"the plot ends at\", format(par(\"usr\")[4], digits = 15), \"\\n\")\ncat(\"units on the plot =\", if (exists(\"shown\")) sum(shown) else length(observed), \"\\n\")\n", Path.Combine(folder, slug));
        // for a look at the drawings while developing: each chart is kept in the folder that STATSDIRECT_FUNNEL_SVG names
        string keep = Environment.GetEnvironmentVariable("STATSDIRECT_FUNNEL_SVG");
        if (!string.IsNullOrEmpty(keep)) RenderNativeChartD((ChartDefinition)native["chart"].AsObject).svg.Save(Path.Combine(keep, slug + ".svg"));
        // R's lines of units: the name, cases, observed, then seven figures to six places, then the unit's place about the limits
        string[] lines = r.Replace("\r", "").Split('\n');
        int head = Array.FindIndex(lines, l => l.StartsWith("Unit  ", StringComparison.Ordinal) && l.Contains("95% limits") && l.Contains("99.8% limits"));
        double worst = 0;
        int compared = 0;
        bool same = head > 0 && lines.Length > head + units.Count;
        for (int u = 0; same && u < units.Count; u++)
        {
            ParameterBag unit = units[u];
            string label = unit["label"].AsString, line = lines[head + 1 + u];
            if (!line.StartsWith(label + " ", StringComparison.Ordinal)) { same = false; Console.WriteLine($"      R's line {u + 1} is not of {label}: {line}"); break; }
            string[] parts = line.Substring(label.Length).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Check(parts.Count(item => item == "to") == 2, title + ": both limit pairs labelled for " + label);
            parts = parts.Where(item => item != "to").ToArray();
            if (string.Join(" ", parts.Skip(fields.Length)) != unit["flag"].AsString) { same = false; Console.WriteLine($"      {label}: R says '{string.Join(" ", parts.Skip(fields.Length))}', the report '{unit["flag"].AsString}'"); }
            for (int f = 0; f < fields.Length; f++)
            {
                worst = Math.Max(worst, Math.Abs(double.Parse(parts[f], inv) - (unit.ContainsKey(fields[f]) ? unit : ((IList<ParameterBag>)unit["*unittime"].AsObject)[0])[fields[f]].AsDouble));
                compared++;
            }
        }
        worst = Math.Max(worst, Math.Max(Math.Abs(Figure(r, @"target = ([-0-9.eE]+)") - native["targetused"].AsDouble), Math.Abs(Figure(r, @"expected = ([-0-9.eE]+)") - native["expected"].AsDouble)));
        if (native.ContainsKey("overall"))
            worst = Math.Max(worst, Math.Abs(Figure(r, @"overall proportion = ([-0-9.eE]+)") - native["overall"].AsDouble));
        else if (((IList<ParameterBag>)native["*time"].AsObject).FirstOrDefault() is ParameterBag about)
            worst = Math.Max(worst, Math.Max(Math.Abs(Figure(r, "overall rate" + Regex.Escape(about["per"].AsString) + @" = ([-0-9.eE]+)") - about["overall"].AsDouble), Math.Abs(Figure(r, @"exposure = ([-0-9.eE]+)") - about["exposuretotal"].AsDouble)));
        Console.WriteLine($"      {title}: {units.Count} units, {compared} figures, worst difference from R {worst:E2}; outside 95% {native["outside95"].AsInt32}, outside 99.8% {native["outside998"].AsInt32}");
        Check(units.Count == expectedUnits && same && compared == fields.Length * expectedUnits && worst < 2e-6,
              title + ": every figure of the report's table, the target, the units' order and each unit's place about the limits are those of the recipe run in R");
        // the two plots end at the same height; R's proportions have their usual room above 1, where StatsDirect ends the axis unless a unit lies there
        ChartDefinition chart = (ChartDefinition)native["chart"].AsObject;
        FunnelOptions plot = (FunnelOptions)chart.ChartOptions;
        double topInR = Figure(r, @"the plot ends at ([-0-9.eE+]+)");
        if (plot.Kind == FunnelKind.Proportion && plot.Y.Max() <= 1) topInR = Math.Min(1, topInR);
        bool asInR = EndsAt(RenderNativeChartD(chart).svg, topInR, out double top);
        plot.Limits(plot.X.Min(), FunnelLimits.OuterTail, out _, out double widest);
        Console.WriteLine($"      the plot ends at {top:F4}, R's at {topInR:F4}, {(widest > top ? "below" : "above")} the upper limit of the smallest unit, {widest:F4}");
        Check(asInR && (int)Figure(r, @"units on the plot = ([0-9]+)") == plot.X.Length, title + ": the plot shows as many units as R's, and ends at the height at which R's does");
        return r;
    }

    private static bool LimitsLeavePlot(ParameterBag native)
    {
        ChartDefinition chart = (ChartDefinition)native["chart"].AsObject;
        FunnelOptions plot = (FunnelOptions)chart.ChartOptions;
        plot.Limits(plot.X.Min(), FunnelLimits.OuterTail, out _, out double widest);
        EndsAt(RenderNativeChartD(chart).svg, 0, out double top);
        return widest > 1.5 * top;
    }

    // Whether the vertical axis of a plot ends at the height that is wanted, read from its drawing: the numbers at the left of the axis give the
    // scale, the axis' own line the end. The program may take an axis a little further, to its next number, but never less far.
    private static bool EndsAt(XElement svg, double wanted, out double top)
    {
        static double Number(XElement e, string name) => double.Parse(e.Attribute(name)!.Value, inv);
        XElement up = svg.Descendants().First(e => e.Name.LocalName == "line" && e.Attribute("x1")!.Value == e.Attribute("x2")!.Value);
        (double At, double Value)[] numbers = svg.Descendants().Where(e => e.Name.LocalName == "g").Select(g => (Place: Regex.Match(g.Attribute("transform")?.Value ?? "", @"^translate\(([-\d.]+),([-\d.]+)\)$"), Text: g.Value.Trim()))
            .Where(g => g.Place.Success && double.Parse(g.Place.Groups[1].Value, inv) < Number(up, "x1") && double.TryParse(g.Text, out _))
            .Select(g => (double.Parse(g.Place.Groups[2].Value, inv), double.Parse(g.Text))).OrderBy(n => n.Item2).ToArray();
        top = numbers[0].Value + (numbers[^1].Value - numbers[0].Value) * (Math.Min(Number(up, "y1"), Number(up, "y2")) - numbers[0].At) / (numbers[^1].At - numbers[0].At);
        double tiny = 1e-6 * Math.Abs(wanted), highest = numbers[^1].Value;
        return Math.Abs(top - wanted) < tiny || Math.Abs(top - highest) < tiny && top > wanted && numbers[^2].Value < wanted;
    }

    // The limits of observed / expected, and of a rate, rise without end as the expected events go to none. Up to StatsDirect 5.4.30 those of
    // the smallest unit set the height of the plot, so that many small units were pressed together at the bottom. All units are invented.
    private static void CheckHeightOfRatioPlot()
    {
        static double Number(XElement e, string name) => double.Parse(e.Attribute(name)!.Value, inv);
        void Height(string what, FunnelKind kind, double[] along, double[] up, double target, Func<double, double, double, double> expectedTop)
        {
            FunnelOptions options = new(kind, target, 0.0, along, up, along.Select((_, i) => "Unit " + (i + 1)).ToArray(), null)
                { Proportion = kind == FunnelKind.Proportion ? 0 : 0.1, Title = "Funnel plot", XAxisTitle = "Expected events", YAxisTitle = "Observed / expected" };
            options.Flags = along.Select((x, i) =>
            {
                options.Limits(x, FunnelLimits.InnerTail, out double lowerInner, out double upperInner);
                options.Limits(x, FunnelLimits.OuterTail, out double lowerOuter, out double upperOuter);
                return options.Place(x, up[i], FunnelLimits.Flag(up[i], lowerInner, upperInner, lowerOuter, upperOuter));
            }).ToArray();
            double[] sorted = along.OrderBy(x => x).ToArray();
            options.Limits(sorted[0], FunnelLimits.OuterTail, out double lowestLimit, out double atSmallest);
            options.Limits((sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2, FunnelLimits.OuterTail, out _, out double atMiddle);
            double lowest = Math.Min(Math.Min(target, up.Min()), lowestLimit), wanted = expectedTop(up.Max(), atMiddle, atSmallest);
            wanted = kind == FunnelKind.Proportion ? Math.Min(1, wanted + 0.04 * (wanted - lowest)) : wanted + 0.04 * (wanted - lowest);
            var (svg, _) = RenderNativeChartD(ChartRendererFactory.PrepForLater(ChartType.Funnel, options));
            bool asWanted = EndsAt(svg, wanted, out double top);
            XElement[] Drawn(params string[] names) => svg.Descendants().Where(e => names.Contains(e.Name.LocalName)).ToArray();
            XElement axis = Drawn("line").First(e => e.Attribute("x1")!.Value == e.Attribute("x2")!.Value);
            double end = Math.Min(Number(axis, "y1"), Number(axis, "y2")), bottom = Math.Max(Number(axis, "y1"), Number(axis, "y2"));
            double[] markers = Drawn("ellipse", "circle").Select(e => Number(e, "cy")).ToArray();
            string[] named = Drawn("text").Select(e => e.Value).Where(t => t.StartsWith("Unit ", StringComparison.Ordinal)).ToArray(), flagged = options.Labels.Where((_, i) => Math.Abs(options.Flags[i]) == 2).ToArray();
            Console.WriteLine($"      {what}: the highest unit {up.Max():F2}, the upper 99.8% limit of the middle unit {atMiddle:F2} and of the smallest {atSmallest:F2}; the plot ends at {top:F2}; named: {string.Join(", ", named)}");
            Check(asWanted && markers.Length == along.Length && markers.All(y => y > end && y <= bottom + 0.01)
                && Drawn("line").All(l => Math.Min(Number(l, "y1"), Number(l, "y2")) >= end - 0.01) && named.SequenceEqual(flagged),
                  "the height of a funnel plot: " + what);
        }
        double[] small = Enumerable.Range(0, 30).Select(i => 0.15 + 9 * Math.Pow(i / 29.0, 2)).ToArray(), large = { 14, 18, 25, 33, 47, 60 };
        double[] about = small.Select((_, i) => i % 5 == 0 ? 0 : 0.6 + 0.2 * (i % 7)).ToArray(), one = about.Select((y, i) => i == 24 ? 4.5 : y).ToArray();
        Height("among many small units it ends at the highest one, which is beyond its limit and named", FunnelKind.Ratio, small, one, 1, (unit, middle, smallest) => unit);
        Height("without such a unit it ends at the upper limit of the middle unit", FunnelKind.Ratio, small, about, 1, (unit, middle, smallest) => middle);
        Height("among large units the whole funnel is shown", FunnelKind.Ratio, large, new[] { 0.9, 1.2, 1.1, 0.8, 1.3, 1 }, 1, (unit, middle, smallest) => smallest);
        Height("the limits of a proportion are always shown whole", FunnelKind.Proportion, new double[] { 2, 40, 55, 80, 120, 200, 260 }, new[] { 0, 0.05, 0.02, 0.05, 0.05, 0.04, 0.06 }, 0.05, (unit, middle, smallest) => smallest);
        // the limits of the smallest unit are shown as long as they take no more than half as much height again as the units need
        double needed = 0, low = 0.05, high = 20;
        FunnelOptions limit = new(FunnelKind.Ratio, 1, 0, new[] { 20.0 }, new[] { 1.0 }, new[] { "" }, null) { Proportion = 0.1 };
        limit.Limits(20, FunnelLimits.OuterTail, out _, out needed);
        double Smallest(double times) { double a = low, b = high; for (int k = 0; k < 60; k++) { double m = (a + b) / 2; limit.Limits(m, FunnelLimits.OuterTail, out _, out double u); if (u > times * needed) a = m; else b = m; } return b; }
        foreach ((double times, bool whole) in new[] { (1.45, true), (1.55, false) })
            Height($"limits of {times} times the height that the units need {(whole ? "are shown whole" : "leave the plot")}", FunnelKind.Ratio, new[] { Smallest(times), 20, 20, 20, 20 }, new[] { 1, 0.8, 1.1, 1.2, 0.9 }, 1, (unit, middle, smallest) => whole ? smallest : middle);
    }

    private static string FunnelRefusal(Dictionary<string, object> choices, ParameterBag context, string operation = "LogisticRegressionFunnelPlot")
    {
        try { Run(operation, choices, context); }
        catch (Exception refusal) { return (refusal.InnerException ?? refusal).Message; }
        return "(not refused)";
    }

    // A unit column as the program reads one: the units numbered in the order the column first names them, and an empty cell
    // read as missing under the missing label, which becomes a group that no row belongs to.
    private static DataFrame FunnelUnits(string title, string[] values)
    {
        List<string> labels = new();
        double[] data = new double[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            string label = values[i] ?? Formatting.MISSINGLABEL;
            if (!labels.Contains(label)) labels.Add(label);
            data[i] = values[i] == null ? Constant.MISSING : labels.IndexOf(label);
        }
        ClassifierVariable variable = new() { Title = title, Data = data, Groups = labels.Select((s, i) => new StatsDirect.Data.Group(s, i) { NBin = values.Count(v => (v ?? Formatting.MISSINGLABEL) == s) }).ToList() };
        DataFrame frame = new();
        frame.Variables.Add(variable);
        return frame;
    }

    // Spiegelhalter's interpolated limit from the binomial probabilities themselves: each term from the one before, on the
    // logarithmic scale so that the first terms of a large unit, too small to hold, are no obstacle. Where the number of cases is
    // not whole, the next whole number of events is the last, and has what is left of the probability.
    private static double DirectBinomialLimit(double theta, double n, double p, double most = 1)
    {
        double logTerm = n * Math.Log(1 - theta), term = Math.Exp(logTerm), cumulative = term;
        long r = 0;
        while (cumulative < p && r < n)
        {
            logTerm += Math.Log((n - r) / (r + 1)) + Math.Log(theta / (1 - theta));
            r++;
            term = r > n ? 1 - cumulative : Math.Exp(logTerm);
            cumulative = r > n ? 1 : cumulative + term;
        }
        return Math.Min(most, Math.Max(0, (r - Math.Min(1, Math.Max(0, (cumulative - p) / term))) / n));
    }

    private static double DirectPoissonLimit(double target, double expected, double p)
    {
        double mean = target * expected, logTerm = -mean, term = Math.Exp(logTerm), cumulative = term;
        long r = 0;
        while (cumulative < p)
        {
            r++;
            logTerm += Math.Log(mean / r);
            term = Math.Exp(logTerm);
            cumulative += term;
        }
        return Math.Max(0, (r - Math.Min(1, Math.Max(0, (cumulative - p) / term))) / expected);
    }
}

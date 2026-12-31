using System.Text.Json;
using System.Text.RegularExpressions;
using StatsDirect.Charting;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.R;
using StatsDirect.Templates;
using StatsDirect.Utilities;

internal static partial class Program
{
    // The funnel plot that follows a Poisson regression (5.4.28): each unit's observed and expected events with exact Poisson limits, as
    // observed/expected or as risk-adjusted rates.  Every figure is compared with the recipe run in R, and the worked example's with
    // an independent calculation in R (examples/PoissonRegressionFunnelPlot.R).  All data are invented.
    private static readonly string[] RateFields = { "t", "o", "e", "oe", "rate", "l95", "u95", "l998", "u998" }, CountFields = { "o", "e", "oe", "l95", "u95", "l998", "u998" };

    private static void CheckFunnelPlotOfRates()
    {
        RRecipes.Folder = Metadata("Recipes");
        string folder = Path.Combine(TemporaryRoot, "statsdirect-rscript-checks", "funnel-plot-of-rates");
        JsonElement example = JsonDocument.Parse(File.ReadAllText(Path.Combine(Metadata("Examples"), "PoissonRegressionFunnelPlot.json"))).RootElement;
        JsonElement Column(string input, int c) => example.GetProperty("inputs").EnumerateArray().First(i => i.GetProperty("name").GetString() == input).GetProperty("columns")[c].GetProperty("values");
        double[] Values(string input, int c = 0) => Column(input, c).EnumerateArray().Select(v => v.GetDouble()).ToArray();
        string[] hospitals = Column("unit", 0).EnumerateArray().Select(v => v.GetString()).ToArray();
        double[] infections = Values("response"), days = Values("exposure"), surgical = Values("predictors"), intensive = Values("predictors", 1);

        ParameterBag Regression(double[] events, double[] time, params double[][] predictors)
        {
            DataFrame x = new();
            for (int k = 0; k < predictors.Length; k++) x.Variables.Add(Program.Column(new[] { "Surgical", "Intensive care", "third" }[k], predictors[k]));
            Dictionary<string, object> answers = new() { ["grouping"] = "individual", ["has-exposure"] = time == null ? "false" : "true", ["intercept"] = true, ["weights"] = false, ["gamma"] = 0.95,
                ["response"] = OneColumn("Infections", events), ["predictors"] = x };
            if (time != null) answers["exposure"] = OneColumn("Bed-days", time);
            return Run("PoissonRegression", answers).output.ParameterBag;
        }
        Dictionary<string, object> Choices(string plot, double? target = null, bool overdispersion = false, string[] units = null)
        {
            Dictionary<string, object> choices = new() { ["unit"] = FunnelUnits("Hospital", units ?? hospitals), ["overdispersion"] = overdispersion };
            if (plot != null) choices["plot"] = plot;
            if (plot == "rate") choices["targetkind"] = target == null ? "overall" : "typed";
            if (target != null) choices["target"] = target.Value;
            return choices;
        }
        (OperationRun run, ParameterBag output) Plot(ParameterBag regression, Dictionary<string, object> choices)
        {
            var (run, output) = Run("PoissonRegressionFunnelPlot", choices, regression);
            return (run, output.ParameterBag);
        }
        IList<ParameterBag> Units(ParameterBag output) => (IList<ParameterBag>)output["*unit"].AsObject;
        ParameterBag First(ParameterBag output, string block) => ((IList<ParameterBag>)output[block].AsObject).FirstOrDefault();
        string Place(ParameterBag output, string unit) => Units(output).Single(u => u["label"].AsString == unit)["flag"].AsString;
        string Notes(ParameterBag output) => string.Join(" | ", ((IList<ParameterBag>)output["*note"].AsObject).Select(b => b["note"].AsString));

        // the same five columns stand side by side in the Example workbook's Regression sheet, after its other columns
        {
            List<string[]> sheet = ExampleSheet("Regression");
            int first = Array.IndexOf(sheet[0], "Hospital");
            double[] Numbers(int column) => sheet.Skip(1).Take(30).Select(row => double.Parse(row[first + column], inv)).ToArray();
            Check(first > 0 && sheet[0].Skip(first).SequenceEqual(new[] { "Hospital", "Infections", "Bed-days", "Surgical", "Intensive care" }) && sheet.Skip(1).Take(30).Select(row => row[first]).SequenceEqual(hospitals)
                && Numbers(1).SequenceEqual(infections) && Numbers(2).SequenceEqual(days) && Numbers(3).SequenceEqual(surgical) && Numbers(4).SequenceEqual(intensive) && sheet.Skip(31).All(row => row.Skip(first).All(string.IsNullOrEmpty)),
                  "the Example workbook has the worked example's hospitals, infections, bed-days and kinds of ward side by side, after its other columns");
        }

        // the worked example, on both plots: ten hospitals with infections and bed-days on three kinds of ward
        ParameterBag regression = Regression(infections, days, surgical, intensive);
        var (rateRun, rates) = Plot(regression, Choices("rate"));
        var (ratioRun, ratios) = Plot(regression, Choices("ratio"));
        FunnelAgainstR("risk-adjusted rates about the overall rate", rateRun, rates, 10, folder, RateFields);
        FunnelAgainstR("observed/expected after a Poisson regression", ratioRun, ratios, 10, folder, RateFields);
        double overall = First(rates, "*time")["overall"].AsDouble;
        Console.WriteLine("      flags: " + string.Join("; ", Units(rates).Select(u => u["label"].AsString + " " + (u["flag"].AsString.Length > 0 ? u["flag"].AsString : "within"))));
        Check(rates["units"].AsInt32 == 10 && rates["eventcount"].AsInt32 == 496 && Math.Abs(rates["expected"].AsDouble - 496) < 1e-6 && First(rates, "*time")["exposuretotal"].AsInt32 == 280600
            && Math.Abs(overall - 1000 * 496.0 / 280600) < 1e-12 && First(rates, "*time")["per"].AsString == " per 1,000" && First(rates, "*time")["exposuretitle"].AsString == "Bed-days"
            && rates["targetused"].AsDouble == overall && rates["targetnote"].AsString == " (overall rate)" && rates["limits"].AsString == "exact Poisson" && rates["plotname"].AsString == "risk-adjusted rate per 1,000 against expected events",
              "the worked example's totals: ten hospitals, 496 infections observed and expected in 280,600 bed-days, 1.77 per 1,000, a rate that is told per 1,000 without a question");
        double Crude(string hospital) => infections.Where((_, i) => hospitals[i] == hospital).Sum() / days.Where((_, i) => hospitals[i] == hospital).Sum();
        Check(Place(rates, "Elm") == "above 99.8% limit" && Place(rates, "Oak") == "below 99.8% limit" && rates["outside95"].AsInt32 == 2 && rates["outside998"].AsInt32 == 2
            && hospitals.Distinct().OrderByDescending(Crude).Take(2).SequenceEqual(new[] { "Elm", "Hazel" }) && Place(rates, "Hazel") == "" && Units(rates).Single(u => u["label"].AsString == "Hazel")["oe"].AsDouble < 1,
              "the worked example's hospitals lie where they were built to lie: Elm above and Oak below the outer limits, and Hazel's high crude rate, the second highest, explained by its large intensive care unit");
        Check(ratios["targetused"].AsDouble == 1 && ratios["targetnote"].AsString == " (observed = expected)" && Units(ratios).Zip(Units(rates)).All(p => p.First["flag"].AsString == p.Second["flag"].AsString
                && new[] { "l95", "u95", "l998", "u998" }.All(f => Math.Abs(p.First[f].AsDouble * overall - p.Second[f].AsDouble) < 1e-12)
                && Math.Abs(p.First["l95"].AsDouble - DirectPoissonLimit(1, p.First["e"].AsDouble, 0.025)) < 1e-9 && Math.Abs(p.First["u998"].AsDouble - DirectPoissonLimit(1, p.First["e"].AsDouble, 0.999)) < 1e-9),
              "a rate is observed/expected times the overall rate, so both plots have the same limits and place every hospital alike");
        foreach ((ParameterBag output, string along, string up) in new[] { (rates, "Expected events", "Risk-adjusted rate per 1,000"), (ratios, "Expected events", "Observed / expected") })
        {
            ChartDefinition chart = (ChartDefinition)output["chart"].AsObject;
            FunnelOptions options = (FunnelOptions)chart.ChartOptions;
            string drawn = string.Concat(RenderNativeChartD(chart).svg.Descendants().Where(e => e.Name.LocalName == "text").Select(e => e.Value + "|"));
            Check(options.X.Length == 10 && options.Kind == FunnelKind.Ratio && options.Proportion == 0 && drawn.Contains(along + "|", StringComparison.Ordinal) && drawn.Contains(up + "|", StringComparison.Ordinal)
                && drawn.Contains("Elm|", StringComparison.Ordinal) && drawn.Contains("Oak|", StringComparison.Ordinal) && !drawn.Contains("Hazel", StringComparison.Ordinal),
                  $"the chart of {up.ToLowerInvariant()} names its axes, labels the two hospitals beyond the outer limits, and no other");
        }

        // a target that is entered, and the allowance for over-dispersion
        {
            var (run, entered) = Plot(regression, Choices("rate", 1.2));
            FunnelAgainstR("risk-adjusted rates about an entered rate", run, entered, 10, folder, RateFields);
            Check(entered["targetused"].AsDouble == 1.2 && entered["targetnote"].AsString == " (entered)" && Units(entered).Zip(Units(rates)).All(p => First(p.First, "*unittime")["rate"].AsDouble == First(p.Second, "*unittime")["rate"].AsDouble && p.First["u95"].AsDouble < p.Second["u95"].AsDouble),
                  "an entered rate moves the limits, not the hospitals");
            foreach ((string plot, double? target) in new (string, double?)[] { ("ratio", null), ("rate", null), ("rate", 1.5) })
            {
                var (overRun, over) = Plot(regression, Choices(plot, target, true));
                string r = FunnelAgainstR($"{plot} with over-dispersion allowed for{(target == null ? "" : ", about an entered rate")}", overRun, over, 10, folder, RateFields);
                ParameterBag od = First(over, "*od");
                Check(Math.Abs(Figure(r, @"phi = ([-0-9.eE]+)") - od["phi"].AsDouble) < 2e-6 && Math.Abs(Figure(r, @"tau squared = ([-0-9.eE]+)") - od["tau2"].AsDouble) < 2e-6 && od["tau2"].AsDouble > 0
                    && od["odscale"].AsString == "square root" && over["limits"].AsString.StartsWith("allowing for over-dispersion", StringComparison.Ordinal),
                      $"{plot}: the over-dispersion factor {od["phi"].AsDouble:F4} and the variance between units {od["tau2"].AsDouble:F6} are R's, on the square root scale");
                if (target == null)
                    Check(Place(over, "Elm") == "above 99.8% limit" && Place(over, "Oak") == "below 99.8% limit" && over["outside95"].AsInt32 == 2,
                          plot + ": the two outlying hospitals are Winsorised before the variance is estimated, so they stand out from the wider limits too");
            }
        }

        // counts without an exposure: the plot of rates is not offered, and the report has no exposure and no rate
        {
            ParameterBag counts = Regression(infections, null, surgical, intensive);
            var (run, output) = Plot(counts, Choices(null));
            FunnelAgainstR("counts without an exposure", run, output, 10, folder, CountFields);
            Check(First(output, "*time") == null && Units(output).All(u => First(u, "*unittime") == null) && output["plotname"].AsString == "observed/expected against expected events" && output["limits"].AsString == "exact Poisson",
                  "without an exposure the plot is of observed/expected");
            string definition = File.ReadAllText(Path.Combine(Metadata("Operations"), "PoissonRegressionFunnelPlot.xml"));
            Check(Regex.IsMatch(definition, @"(?s)<name>plot</name>\s*<prompt>Plot</prompt>\s*<acquire-if-true>=""true""\.Equals\(parameters\[""has-exposure""\]\.AsString\)</acquire-if-true>"),
                  "which plot to draw is asked only of a model with an exposure");
        }

        // The question for a target rate, as the dialog asks it: the engine works out what the rate is per, and the overall rate as the first offer
        {
            string prompt = null;
            double? offered = null;
            Dictionary<string, object> asked = Choices("rate", 1);
            asked["target"] = new Func<ITemplateProcessor, Parameter, ParameterBag, ITemplateHost, ParameterBag>((processor, parameter, context, host) =>
            {
                prompt = parameter.Prompt(processor, context);
                offered = ((DoubleParameter)parameter).DefaultValue(processor, context);
                return new ParameterBag(parameter.Name, FilledParameterFactory.Input(offered ?? -1.0));
            });
            Host reportHost = new(asked);
            ParameterBag typed = ((ITemplateProcessor)new StatsDirect.TemplateProcessing.TemplateProcessor(reportHost)).Execute(Load("PoissonRegressionFunnelPlot"), regression).ParameterBag;
            Console.WriteLine($"      asked for: {prompt}, offered {offered}");
            Check(prompt == "Target rate per 1,000" && offered == 1.768 && typed["targetused"].AsDouble == 1.768, "the target rate is asked for per 1,000, with the overall rate offered first");
            ReportTemplateAndParameters report = (ReportTemplateAndParameters)reportHost.LastReport;
            string html = new StatsDirect.TemplateProcessing.CreoleHtmlReportRenderer().Render(reportHost, report.Template.Content, report.Parameters);
            string keep = Environment.GetEnvironmentVariable("STATSDIRECT_FUNNEL_SVG");
            if (!string.IsNullOrEmpty(keep)) File.WriteAllText(Path.Combine(keep, "report-of-rates.html"), html);
            string text = Regex.Replace(System.Net.WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(html, "<svg.*?</svg>", " ", RegexOptions.Singleline), "<[^>]+>", " ")), @"\s+", " ");
            Console.WriteLine("      report text: " + text.Substring(0, Math.Min(900, text.Length)));
            Check(text.Contains("Poisson regression - funnel plot", StringComparison.Ordinal) && text.Contains("Unit Bed-days Observed Expected Observed/expected Risk-adjusted rate per 1,000 95% limits 99.8% limits", StringComparison.Ordinal)
                && text.Contains("Bed-days = 280600", StringComparison.Ordinal) && hospitals.Distinct().All(h => text.Contains(h, StringComparison.Ordinal)) && !text.Contains("@", StringComparison.Ordinal) && !text.Contains("{", StringComparison.Ordinal),
                  "the report is laid out from the definition's template: the exposure under its own name, the rate per 1,000, a line for each hospital, and no placeholder left unfilled");
            var (_, plain) = Run("PoissonRegressionFunnelPlot", Choices(null), Regression(infections, null, surgical, intensive));
            Host plainHost = new(Choices(null));
            ((ITemplateProcessor)new StatsDirect.TemplateProcessing.TemplateProcessor(plainHost)).Execute(Load("PoissonRegressionFunnelPlot"), Regression(infections, null, surgical, intensive));
            ReportTemplateAndParameters plainReport = (ReportTemplateAndParameters)plainHost.LastReport;
            string plainText = Regex.Replace(System.Net.WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(new StatsDirect.TemplateProcessing.CreoleHtmlReportRenderer().Render(plainHost, plainReport.Template.Content, plainReport.Parameters), "<svg.*?</svg>", " ", RegexOptions.Singleline), "<[^>]+>", " ")), @"\s+", " ");
            Check(plainText.Contains("Unit Observed Expected Observed/expected 95% limits 99.8% limits", StringComparison.Ordinal) && !plainText.Contains("rate", StringComparison.OrdinalIgnoreCase) && !plainText.Contains("@", StringComparison.Ordinal),
                  "without an exposure the report's table has neither its column nor the rate's");
        }

        // what a rate is per: the smallest power of ten that brings the overall rate of the data to at least 1
        foreach ((double events, double time, double per, string words, double first) in new (double, double, double, string, double)[] { (30, 10, 1, "", 3), (20, 20, 1, "", 1), (15, 900, 100, " per 100", 1.667), (15, 1500, 100, " per 100", 1), (21, 9000, 1000, " per 1,000", 2.333),
            (12, 99000, 10000, " per 10,000", 1.212), (3, 250000, 100000, " per 100,000", 1.2), (3, 2500000, 1000000, " per 1,000,000", 1.2), (1, 90000000, 1000000, " per 1,000,000", 0.011), (0, 100, 1, "", 1) })
        {
            ParameterBag data = new();
            data.AddInput("response", OneColumn("events", events, Constant.MISSING, 7));
            data.AddInput("exposure", OneColumn("time", time, 5, Constant.MISSING));
            Check(StatsDirect.Builtins.Regress.FunnelPlotRateUnit(data) == per && StatsDirect.Builtins.Regress.FunnelPlotPer(data) == words && StatsDirect.Builtins.Regress.FunnelPlotOverallRate(data) == first,
                  $"{events} events in {time} of exposure are told{(words.Length == 0 ? " per unit of it" : words)}, and {first} is first offered as the target");
        }

        // rows the model left out, and rows without a unit, are left out and said so; the units keep the unit column's order
        {
            const double M = Constant.MISSING;
            double[] events = (double[])infections.Clone(), time = (double[])days.Clone(), ward = (double[])surgical.Clone();
            string[] names = (string[])hospitals.Clone();
            events[0] = M; time[4] = M; time[8] = 0; ward[12] = M;   // the model cannot use these four rows
            names[0] = "Willow"; names[16] = null;
            var (run, output) = Plot(Regression(events, time, ward, intensive), Choices("rate", null, false, names));
            FunnelAgainstR("with rows left out", run, output, 10, folder, RateFields);
            double used = time.Where((t, i) => i is not (0 or 4 or 8 or 12 or 16)).Sum();
            Console.WriteLine("      notes: " + Notes(output));
            Check(First(output, "*time")["exposuretotal"].AsDouble == used && Units(output)[0]["label"].AsString == "Willow" && Units(output)[1]["label"].AsString == "Alder"
                && Notes(output) == "4 rows were left out because the model could not use them (missing data, or no exposure). | 1 row of the model was left out because it has no unit.",
                  "rows without an event count, an exposure or a predictor, a row of no exposure and a row without a unit are left out and counted");
        }

        // a unit of which hardly any event is expected, and a unit without any event
        {
            var (run, output) = Plot(Regression(new double[] { 0, 40, 25, 1, 0, 60 }, new double[] { 5000, 20000, 15000, 3, 40, 30000 }, new double[] { 0, 1, 0, 1, 0, 1 }), Choices("ratio", null, false, new[] { "None", "B", "C", "Tiny", "Few", "D" }));
            FunnelAgainstR("small units", run, output, 6, folder, RateFields);
            Console.WriteLine("      " + string.Join("; ", Units(output).Select(u => $"{u["label"].AsString} {u["o"].AsObject} of {u["e"].AsDouble:F3} expected {u["flag"].AsString}")));
            Check(Place(output, "None") == "below 95% limit" && Place(output, "Few") == "" && Place(output, "Tiny") == "above 95% limit" && Units(output).All(u => u["l998"].AsDouble >= 0 && u["l95"].AsDouble >= u["l998"].AsDouble && u["u998"].AsDouble >= u["u95"].AsDouble),
                  "no event where 6 were expected is below the 95% limit, one where 0.006 were expected above it, and none where 0.05 were expected within");
            // without an event there, the smallest unit's own limit, of more than 100, would press the others together
            foreach (string kind in new[] { "ratio", "rate" })
            {
                var (quietRun, quiet) = Plot(Regression(new double[] { 0, 40, 25, 0, 0, 60 }, new double[] { 5000, 20000, 15000, 3, 40, 30000 }, new double[] { 0, 1, 0, 1, 0, 1 }), Choices(kind, null, false, new[] { "None", "B", "C", "Tiny", "Few", "D" }));
                FunnelAgainstR("small units without an event, " + kind, quietRun, quiet, 6, folder, RateFields);
                Check(LimitsLeavePlot(quiet), $"after a Poisson regression ({kind}) the limits of the smallest unit leave the plot where they would press the units together, as in R");
            }
        }

        // what the plot refuses, and why
        {
            Dictionary<string, object> weighted = new() { ["grouping"] = "individual", ["has-exposure"] = "true", ["intercept"] = true, ["weights"] = true, ["gamma"] = 0.95, ["response"] = OneColumn("Infections", infections),
                ["exposure"] = OneColumn("Bed-days", days), ["predictors"] = OneColumn("Surgical", surgical), ["weight"] = OneColumn("weight", Enumerable.Repeat(2.0, 30).ToArray()) };
            string Refused(Dictionary<string, object> choices, ParameterBag model = null) => FunnelRefusal(choices, model ?? regression, "PoissonRegressionFunnelPlot");
            string refusal = Refused(Choices("rate"), Run("PoissonRegression", weighted).output.ParameterBag);
            Check(refusal.Contains("counts each event once", StringComparison.Ordinal) && refusal.Contains("without prior weights", StringComparison.Ordinal), "a model fitted with prior weights is refused, with what to do: " + refusal);
            Check((refusal = Refused(Choices("rate", 0.0))).Contains("greater than 0", StringComparison.Ordinal), "a target rate of 0 is refused: " + refusal);
            Check((refusal = Refused(Choices("ratio", null, false, Enumerable.Repeat("Alder", 30).ToArray()))).Contains("at least two units", StringComparison.Ordinal), "one unit alone is refused: " + refusal);
            Check((refusal = Refused(Choices("ratio", null, false, hospitals.Take(20).ToArray()))).Contains("same worksheet rows as the data of the Poisson regression", StringComparison.Ordinal), "a unit column of other rows is refused: " + refusal);
        }
    }

    private static DataFrame OneColumn(string title, params double[] values)
    {
        DataFrame frame = new();
        frame.Variables.Add(Column(title, values));
        return frame;
    }

    // Hospitals whose patients differ much in risk, after a logistic regression (5.4.28).  Limits by the number of cases take every case as of
    // average risk; those of observed/expected follow the events expected.  The report of the risk-adjusted proportions names the hospitals
    // that the two place differently.
    private static void CheckLimitsByRisk(string folder)
    {
        string[] names = { "Lower risk", "Higher risk", "Kerry", "Lorne", "Moray", "Nairn" };
        double[,] cases = { { 900, 100, 5 }, { 10, 25, 85 }, { 300, 200, 50 }, { 280, 220, 60 }, { 310, 180, 45 }, { 290, 210, 55 } }, deaths = { { 27, 13, 3 }, { 1, 5, 47 }, { 5, 19, 18 }, { 6, 22, 23 }, { 6, 18, 17 }, { 6, 20, 21 } };
        List<string> unit = new();
        List<double> n = new(), r = new(), medium = new(), high = new();
        for (int h = 0; h < 6; h++)
            for (int g = 0; g < 3; g++) { unit.Add(names[h]); n.Add(cases[h, g]); r.Add(deaths[h, g]); medium.Add(g == 1 ? 1 : 0); high.Add(g == 2 ? 1 : 0); }
        DataFrame risk = new();
        risk.Variables.Add(Column("medium risk", medium.ToArray()));
        risk.Variables.Add(Column("high risk", high.ToArray()));
        ParameterBag regression = Run("LogisticRegression", new() { ["grouping"] = "grouped", ["intercept"] = true, ["weights"] = false, ["gamma"] = 0.95,
            ["total"] = OneColumn("cases", n.ToArray()), ["response"] = OneColumn("deaths", r.ToArray()), ["predictors"] = risk }).output.ParameterBag;
        IList<ParameterBag>[] both = new[] { "proportion", "ratio" }.Select(plot =>
        {
            var (run, output) = Run("LogisticRegressionFunnelPlot", new() { ["unit"] = FunnelUnits("hospital", unit.ToArray()), ["plot"] = plot, ["targetkind"] = "overall", ["overdispersion"] = false, ["leastcases"] = 1 }, regression);
            FunnelAgainstR("hospitals of different risk, " + plot, run, output.ParameterBag, 6, folder);
            string notes = string.Join(" | ", ((IList<ParameterBag>)output.ParameterBag["*note"].AsObject).Select(b => b["note"].AsString));
            Console.WriteLine("      notes: " + notes);
            Check(plot == "ratio" ? notes.Length == 0 : notes.EndsWith(" place these units differently: Lower risk and Higher risk.", StringComparison.Ordinal),
                  plot == "ratio" ? "observed/expected needs no such note" : "the report of risk-adjusted proportions names the two hospitals that limits by risk place differently");
            return (IList<ParameterBag>)output.ParameterBag["*unit"].AsObject;
        }).ToArray();
        string Moved(int plot, int u) => both[plot][u]["flag"].AsString;
        Check(Moved(0, 0).StartsWith("above", StringComparison.Ordinal) && Moved(1, 0) == "" && Moved(0, 1) == "" && Moved(1, 1).StartsWith("above", StringComparison.Ordinal) && Enumerable.Range(2, 4).All(u => Moved(0, u) == Moved(1, u)),
              "by the number of cases the hospital with patients at lower risk is marked for a chance excess and the one at higher risk escapes; by the events expected it is the other way round");
    }
}

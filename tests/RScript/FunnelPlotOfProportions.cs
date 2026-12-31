using System.Text.Json;
using System.Text.RegularExpressions;
using StatsDirect.Charting;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.R;
using StatsDirect.Templates;

internal static partial class Program
{
    // The funnel plot of crude proportions, a command of the Graphics menu (5.4.25): the units' cases and events from grouped or
    // individual data, the exact limits, the allowance for over-dispersion, what is left out and said so, and what is refused.  Every
    // figure is compared with the recipe run in R.  All data are invented.
    private static void CheckFunnelPlotOfProportions()
    {
        RRecipes.Folder = Metadata("Recipes");
        string folder = Path.Combine(TemporaryRoot, "statsdirect-rscript-checks", "funnel-plot-of-proportions");
        JsonElement example = JsonDocument.Parse(File.ReadAllText(Path.Combine(Metadata("Examples"), "FunnelPlot.json"))).RootElement;
        JsonElement Values(string input) => example.GetProperty("inputs").EnumerateArray().First(i => i.GetProperty("name").GetString() == input).GetProperty("columns")[0].GetProperty("values");
        string[] hospitals = Values("unit").EnumerateArray().Select(v => v.GetString()).ToArray();
        double[] deaths = Values("events").EnumerateArray().Select(v => v.GetDouble()).ToArray(), operations = Values("total").EnumerateArray().Select(v => v.GetDouble()).ToArray();

        // the worked example: 32 rows of eight hospitals, the rows of a hospital added together
        var (_, whole) = Proportions("grouped data, four rows a hospital", Grouped(hospitals, deaths, operations), 8, folder);
        IList<ParameterBag> Units(ParameterBag output) => (IList<ParameterBag>)output["*unit"].AsObject;
        string Notes(ParameterBag output) => string.Join(" | ", ((IList<ParameterBag>)output["*note"].AsObject).Select(b => b["note"].AsString));
        string Place(ParameterBag output, string unit) => Units(output).Single(u => u["label"].AsString == unit)["flag"].AsString;
        string Table(ParameterBag output) => string.Join(";", Units(output).Select(u => string.Join(",", new[] { "label", "n", "o", "p", "l95", "u95", "l998", "u998", "flag" }.Select(f => Convert.ToString(u[f].AsObject, inv)))));
        foreach (ParameterBag unit in Units(whole)) Console.WriteLine($"      {unit["label"].AsString}: {unit["o"].AsObject} of {unit["n"].AsObject} {unit["flag"].AsString}");
        Check(whole["units"].AsInt32 == 8 && whole["cases"].AsInt32 == 2820 && whole["eventcount"].AsInt32 == 285 && whole["targetnote"].AsString == " (overall proportion)" && whole["limits"].AsString == "exact binomial"
            && Place(whole, "Firth") == "above 99.8% limit" && Place(whole, "Holme") == "below 99.8% limit" && Place(whole, "Garth") == "below 95% limit" && Units(whole)[5]["n"].AsInt32 == 600 && Units(whole)[5]["o"].AsInt32 == 102 && Notes(whole).Length == 0,
              "eight hospitals: 285 events of 2820 cases, each hospital's four rows added together, Firth above the outer limits and Holme below them, and nothing to note");

        // the same cases one to a row, as in the records that such a table is made from
        {
            List<string> units = new();
            List<double> outcomes = new();
            for (int i = 0; i < hospitals.Length; i++)
                for (int k = 0; k < operations[i]; k++) { units.Add(hospitals[i]); outcomes.Add(k < deaths[i] ? 1 : 0); }
            var (_, individual) = Proportions("individual data, one row a case", new() { ["grouping"] = "individual", ["targetkind"] = "overall", ["overdispersion"] = false, ["leastcases"] = 1,
                ["unit"] = FunnelUnits("hospital", units.ToArray()), ["outcome"] = Frame("deaths", outcomes.ToArray()) }, 8, folder);
            Check(units.Count == 2820 && Table(individual) == Table(whole) && individual["targetused"].AsDouble == whole["targetused"].AsDouble,
                  "individual data, 2,820 rows of 0 or 1, give every figure that the table of events and totals gives");
        }

        // a target that is entered, and over-dispersion: its factor and variance are FunnelPlotR's for these proportions (FunnelPlot.cs)
        {
            Dictionary<string, object> answers = Grouped(hospitals, deaths, operations);
            answers["targetkind"] = "typed"; answers["target"] = 0.05;
            var (_, entered) = Proportions("about an entered target", answers, 8, folder);
            Check(entered["targetused"].AsDouble == 0.05 && entered["targetnote"].AsString == " (entered)" && entered["overall"].AsDouble == whole["overall"].AsDouble
                && Units(entered).Select(u => u["p"].AsDouble).SequenceEqual(Units(whole).Select(u => u["p"].AsDouble)) && entered["outside95"].AsInt32 > whole["outside95"].AsInt32,
                  "an entered target moves the limits, not the units");
            answers = Grouped(hospitals, deaths, operations);
            answers["overdispersion"] = true;
            var (_, over) = Proportions("allowing for over-dispersion", answers, 8, folder);
            ParameterBag od = ((IList<ParameterBag>)over["*od"].AsObject).Single();
            Check(Math.Abs(od["phi"].AsDouble - 3.6638462904) < 1e-9 && Math.Abs(od["tau2"].AsDouble - 0.0024515419) < 1e-9 && od["odscale"].AsString == "arcsine square root"
                && over["limits"].AsString.StartsWith("allowing for over-dispersion", StringComparison.Ordinal) && over["outside998"].AsInt32 == 0,
                  "the allowance for over-dispersion of the crude proportions is FunnelPlotR's, and no hospital is then beyond the outer limits");

            // units with few cases left off the plot: they stay in every figure, the variance between units among them
            answers["leastcases"] = 200;
            var (_, fewer) = Proportions("allowing for over-dispersion, small units not shown", answers, 8, folder);
            ParameterBag[] small = Units(over).Where(u => u["n"].AsInt32 < 200).ToArray();
            FunnelOptions shown = (FunnelOptions)((ChartDefinition)fewer["chart"].AsObject).ChartOptions, every = (FunnelOptions)((ChartDefinition)over["chart"].AsObject).ChartOptions;
            Check(small.Length > 1 && small.Length < 7 && Table(fewer) == Table(over) && shown.Tau2 == every.Tau2 && shown.Labels.SequenceEqual(every.Labels.Except(small.Select(u => u["label"].AsString))) && every.Labels.Length == 8
                && shown.XAxisTitle == "Number of cases (units with fewer than 200 cases not shown)" && Notes(fewer).StartsWith($"{small.Length} units with fewer than 200 cases are not shown on the plot. They are in the table and in all the calculations.", StringComparison.Ordinal),
                  $"{small.Length} hospitals with fewer than 200 cases are left off the plot and stay in the table, the overall proportion and the variance between units: " + Notes(fewer));
        }

        // A unit is marked only where its own count is beyond the limit: where so many events, or so few, have a probability at the target
        // of no more than the tail area, summed here term by term.  With an allowance for over-dispersion no more than that is marked.
        {
            int results = 0, wrong = 0, byLineOnly = 0;
            double furthest = 0;
            void Compare(FunnelKind kind, double target, double precision, double[] f, double proportion = 0)
            {
                foreach (double tau2 in new[] { 0, 1e-9, 0.003 })
                {
                    FunnelLimits.Limits(kind, target, precision, FunnelLimits.InnerTail, tau2, out double l95, out double u95, proportion);
                    FunnelLimits.Limits(kind, target, precision, FunnelLimits.OuterTail, tau2, out double l998, out double u998, proportion);
                    double few = 0;
                    for (int count = 0; count < f.Length; count++)
                    {
                        double many = kind == FunnelKind.Proportion || proportion > 0 ? f.Skip(count).Sum() : 1 - few, y = count / precision;
                        few += f[count];
                        int byLines = FunnelLimits.Flag(y, l95, u95, l998, u998), place = FunnelLimits.Place(kind, target, precision, y, byLines, proportion);
                        int exact = many <= 0.001 ? 2 : many <= 0.025 ? 1 : few < 0.001 ? -2 : few < 0.025 ? -1 : 0;
                        results++;
                        if (tau2 == 0 ? place != exact : place != 0 && (Math.Sign(place) != Math.Sign(exact) || Math.Abs(place) > Math.Abs(exact))) wrong++;
                        if (place == byLines) continue;
                        byLineOnly++;
                        double line = byLines > 0 ? (Math.Abs(place) == 1 || byLines == 2 ? u998 : u95) : (Math.Abs(place) == 1 || byLines == -2 ? l998 : l95);
                        furthest = Math.Max(furthest, Math.Abs(y - line) * precision);
                    }
                }
            }
            foreach (int n in new[] { 1, 2, 3, 5, 10, 17, 20, 50, 100, 320 })
                foreach (double theta in new[] { 0.004, 0.012, 0.07, 0.31, 0.5, 0.93 })
                    Compare(FunnelKind.Proportion, theta, n, Enumerable.Range(0, n + 1).Select(k => FunnelLimits.BinomialPmf(k, n, theta)).ToArray());
            foreach (double expected in new[] { 0.05, 0.7, 2.5, 17.2, 60.6 })
                Compare(FunnelKind.Ratio, 1, expected, Enumerable.Range(0, 120).Select(k => FunnelLimits.PoissonPmf(k, expected)).ToArray());
            // observed/expected of cases: so many cases as have the expected events at the overall proportion, whole or not
            foreach (double n in new[] { 0.4, 1, 1.5, 3.3, 20.4, 77.7, 320 })
                foreach (double proportion in new[] { 0.012, 0.07, 0.31, 0.6 })
                    Compare(FunnelKind.Ratio, 1, n * proportion, Enumerable.Range(0, (int)Math.Ceiling(n) + 1).Select(k => FunnelLimits.BinomialPmf(k, n, proportion)).ToArray(), proportion);
            Console.WriteLine($"      marks against summed probabilities: {results} results, {wrong} differ; {byLineOnly} are outside a line only, the furthest by {furthest:F3} of an event");
            Check(wrong == 0 && byLineOnly > 0 && furthest < 1, "a unit is marked where so many events, or so few, have a probability of no more than 2.5% or 0.1% at the target, and nowhere else");
        }

        // one row a unit with the units numbered, as a pivot table gives them, with and without the pivot table's own line of totals
        {
            string[] numbers = { "12", "101", "7", "33", "5", "240", "18", "9" };
            double[] n = { 400, 160, 900, 80, 240, 600, 120, 320 }, r = { 35, 13, 86, 11, 19, 102, 4, 15 };
            var (_, table) = Proportions("a table of numbered units", Grouped(numbers, r, n), 8, folder);
            var (_, pivot) = Proportions("with a line of totals", Grouped(numbers.Append("Grand Total").ToArray(), r.Append(285).ToArray(), n.Append(2820).ToArray()), 8, folder);
            Check(Units(table).Select(u => u["label"].AsString).SequenceEqual(numbers) && Place(table, "240") == "above 99.8% limit" && Notes(table).Length == 0,
                  "units known by a number keep it as their name");
            Check(Table(pivot) == Table(table) && pivot["cases"].AsInt32 == 2820 && Notes(pivot) == "The line \"Grand Total\" was left out: it holds the totals of the other lines.",
                  "a pivot table's line of totals is left out of the units, and the report says so");
            var (_, named) = Proportions("a unit named Total Care", Grouped(numbers.Append("Total Care").ToArray(), r.Append(12).ToArray(), n.Append(150).ToArray()), 9, folder);
            var (_, half) = Proportions("a unit with half of the cases", Grouped(new[] { "A", "B", "C" }, new[] { 5.0, 3, 8 }, new[] { 50.0, 30, 80 }), 3, folder);
            Check(named["units"].AsInt32 == 9 && Notes(named).Length == 0 && half["units"].AsInt32 == 3 && Notes(half).Length == 0,
                  "a unit whose name holds the word total, or whose figures happen to be the sum of the others, is a unit all the same");
        }

        // missing values, cases of nought and the blank rows below the data
        {
            string[] names = { "A", "B", null, "C", "D", "E", "F", null, null };
            double M = Constant.MISSING;
            var (_, gaps) = Proportions("with missing values", Grouped(names, new[] { 3, M, 2, 4, 1, 0, 6, M, M }, new[] { 30, 20, 25, 40, M, 0, 50, M, M }), 3, folder);
            Console.WriteLine("      notes: " + Notes(gaps));
            Check(Units(gaps).Select(u => u["label"].AsString).SequenceEqual(new[] { "A", "C", "F" }) && gaps["cases"].AsInt32 == 120 && gaps["eventcount"].AsInt32 == 13
                && Notes(gaps) == "Left out because the number of cases is 0: E. | 1 row was left out because it has no unit. | 1 row was left out because the number of cases is missing. | 1 row was left out because the number of events is missing. Enter 0 where a unit had no events, then draw the plot again.",
                  "a row without a unit, a total or a number of events is left out and counted, a unit of no cases is left out and named, and the blank rows below the data are not rows with something missing");
            var (_, blanks) = Run("FunnelPlot", new() { ["grouping"] = "individual", ["targetkind"] = "overall", ["overdispersion"] = false, ["leastcases"] = 1,
                ["unit"] = FunnelUnits("unit", new[] { "A", "A", "B", "B", "B", null }), ["outcome"] = Frame("died", new[] { 1, 0, M, 0, 1, M }) });
            Check(blanks.ParameterBag["cases"].AsInt32 == 4 && Notes(blanks.ParameterBag) == "1 row was left out because the outcome is missing.", "a case without an outcome is left out and counted");
        }

        // the ends of the scale: a unit in which every case or none has the event lies on the edge of the plot, not outside limits that end there
        {
            var (_, edge) = Proportions("units of one and two cases", Grouped(new[] { "One", "None", "Two", "Big" }, new[] { 1.0, 0, 2, 40 }, new[] { 1.0, 1, 2, 60 }), 4, folder);
            Console.WriteLine("      notes: " + Notes(edge));
            Check(Units(edge).All(u => u["flag"].AsString.Length == 0) && edge["outside95"].AsInt32 == 0 && edge["outside998"].AsInt32 == 0
                && Notes(edge) == "Just outside a line on the plot, but by less than one event, so not counted as outside that limit: One and Two.",
                  "a unit of one or two cases is not marked for events that are no surprise, and the report says that it is outside a line by less than one event");
            Dictionary<string, object> none = Grouped(new[] { "A", "B" }, new[] { 0.0, 0 }, new[] { 200.0, 300 });
            none["targetkind"] = "typed"; none["target"] = 0.04;
            var (_, clear) = Proportions("no events, about an entered target", none, 2, folder);
            Check(clear["overall"].AsDouble == 0 && Place(clear, "B") == "below 99.8% limit", "units without any event can be set against an entered target");
        }

        // the report and the chart
        {
            Host host = new(Grouped(hospitals, deaths, operations));
            ((ITemplateProcessor)new StatsDirect.TemplateProcessing.TemplateProcessor(host)).Execute(Load("FunnelPlot"), new ParameterBag());
            ReportTemplateAndParameters report = (ReportTemplateAndParameters)host.LastReport;
            string html = new StatsDirect.TemplateProcessing.CreoleHtmlReportRenderer().Render(host, report.Template.Content, report.Parameters);
            string text = Regex.Replace(System.Net.WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(html, "<svg.*?</svg>", " ", RegexOptions.Singleline), "<[^>]+>", " ")), @"\s+", " ");
            Console.WriteLine("      report text: " + text.Substring(0, Math.Min(700, text.Length)));
            Check(text.Contains("Funnel plot of proportions", StringComparison.Ordinal) && text.Contains("Units (hospital) = 8", StringComparison.Ordinal) && text.Contains("Limits: exact binomial", StringComparison.Ordinal)
                && hospitals.Distinct().All(h => text.Contains(h, StringComparison.Ordinal)) && text.Contains("not adjusted for differences in risk", StringComparison.Ordinal)
                && !text.Contains("Over-dispersion", StringComparison.Ordinal) && !text.Contains("@", StringComparison.Ordinal) && !text.Contains("{", StringComparison.Ordinal),
                  "the report has its title, a line for each unit, what the limits are and that the proportions are not adjusted, and no placeholder left unfilled");
            ChartDefinition chart = (ChartDefinition)whole["chart"].AsObject;
            FunnelOptions options = (FunnelOptions)chart.ChartOptions;
            var drawn = RenderNativeChartD(chart);
            string keep = Environment.GetEnvironmentVariable("STATSDIRECT_FUNNEL_SVG");
            if (!string.IsNullOrEmpty(keep)) { drawn.svg.Save(Path.Combine(keep, "proportions.svg")); File.WriteAllText(Path.Combine(keep, "proportions.html"), html); }
            string words = string.Join("|", drawn.svg.Descendants().Where(e => e.Name.LocalName == "text").Select(e => e.Value.Trim()));
            Check(chart.ChartType == ChartType.Funnel && options.Title == "Funnel plot of deaths by hospital" && words.Contains("Number of cases", StringComparison.Ordinal) && words.Contains("Proportion", StringComparison.Ordinal)
                && !words.Contains("Risk-adjusted", StringComparison.Ordinal) && words.Contains("99.8%", StringComparison.Ordinal) && new[] { "Firth", "Holme" }.All(h => words.Contains(h, StringComparison.Ordinal)) && !hospitals.Except(new[] { "Firth", "Holme" }).Any(h => words.Contains(h, StringComparison.Ordinal)),
                  "the chart shows the proportions against the numbers of cases, names its limits and names the two hospitals beyond the outer limits, and no other");
        }

        // the worked example of the Help: three columns of the Example workbook's Graphics sheet
        {
            List<string[]> sheet = ExampleSheet("Graphics");   // its rows, a text for each cell
            int first = Array.IndexOf(sheet[0], "Hospital");
            Check(first > 0 && sheet[0].Skip(first).SequenceEqual(new[] { "Hospital", "Deaths", "Operations" }) && sheet[8][first] == "Hospital H" && sheet.Skip(9).All(r => r.Skip(first).All(string.IsNullOrEmpty)),
                  "the Example workbook has the eight hospitals, deaths and operations of the worked example side by side, after its other columns");
            double[] Numbers(int column) => sheet.Skip(1).Take(8).Select(r => double.Parse(r[column], inv)).ToArray();
            Dictionary<string, object> answers = Grouped(sheet.Skip(1).Take(8).Select(r => r[first]).ToArray(), Numbers(first + 1), Numbers(first + 2), "Hospital", "Deaths", "Operations");
            var (_, worked) = Proportions("the worked example", answers, 8, folder);
            foreach (ParameterBag unit in Units(worked))
                Console.WriteLine("      | " + string.Join(" | ", unit["label"].AsString, unit["n"].AsObject, unit["o"].AsObject, Six(unit["p"]), Six(unit["l95"]) + " to " + Six(unit["u95"]), Six(unit["l998"]) + " to " + Six(unit["u998"]), unit["flag"].AsString));
            Check(string.Join("; ", Units(worked).Where(u => u["flag"].AsString.Length > 0).Select(u => u["label"].AsString + " " + u["flag"].AsString)) == "Hospital F above 99.8% limit; Hospital G below 95% limit; Hospital H below 99.8% limit"
                && Six(worked["overall"]) == "0.101064" && worked["outside95"].AsInt32 == 3 && worked["outside998"].AsInt32 == 2 && Notes(worked).Length == 0,
                  "the worked example: Hospital F above the outer limits, Hospital H below them and Hospital G below the inner limits only");
            string keep = Environment.GetEnvironmentVariable("STATSDIRECT_FUNNEL_SVG");
            if (!string.IsNullOrEmpty(keep)) RenderNativeChartD((ChartDefinition)worked["chart"].AsObject).svg.Save(Path.Combine(keep, "worked-example.svg"));
            static string Six(FilledParameter value) => Math.Round(value.AsDouble, 6).ToString("0.######", inv);
        }

        // what is refused, and why
        {
            string Refused(Dictionary<string, object> answers) { try { Run("FunnelPlot", answers); } catch (Exception refusal) { return (refusal.InnerException ?? refusal).Message; } return "(not refused)"; }
            string swapped = Refused(Grouped(new[] { "A", "B", "C" }, new[] { 30.0, 40, 50 }, new[] { 3.0, 4, 5 }));
            Check(swapped.EndsWith("A has 30 events in 3 cases. The number of events cannot be more than the number of cases: check which columns you selected for EVENTS and for TOTAL.", StringComparison.Ordinal), "events and totals the wrong way round are refused, and the message says what to look at: " + swapped);
            string single = Refused(Grouped(new[] { "A", "A" }, new[] { 3.0, 4 }, new[] { 30.0, 40 }));
            Check(single.Contains("at least two units", StringComparison.Ordinal), "one unit is refused: " + single);
            string never = Refused(Grouped(new[] { "A", "B" }, new[] { 0.0, 0 }, new[] { 30.0, 40 }));
            Check(never.Contains("The overall proportion of events is 0", StringComparison.Ordinal) && never.Contains("a target proportion that you enter", StringComparison.Ordinal), "no event at all leaves no limits about the overall proportion, and the message names the way on: " + never);
            Dictionary<string, object> zero = Grouped(new[] { "A", "B" }, new[] { 3.0, 4 }, new[] { 30.0, 40 });
            zero["targetkind"] = "typed"; zero["target"] = 0.0;
            Check(Refused(zero).Contains("greater than 0 and less than 1", StringComparison.Ordinal), "a target of 0 is refused");
            var picker = RunAtPicker("FunnelPlot", new() { ["grouping"] = "individual", ["targetkind"] = "overall", ["overdispersion"] = false, ["leastcases"] = 1, ["unit"] = FunnelUnits("unit", new[] { "A", "A", "B", "B" }), ["outcome"] = Frame("died", new[] { 1.0, 0, 1, 0 }) });
            Check(picker.refusals.Count == 0, "an outcome of 0 and 1 passes the check of the selection");
            var fractions = RunAtPicker("FunnelPlot", Grouped(new[] { "A", "B" }, new[] { 2.5, 4 }, new[] { 30.0, 40 }));
            var described = System.Xml.Linq.XDocument.Load(Path.Combine(Metadata("Operations"), "FunnelPlot.xml")).Descendants().Where(e => e.Name.LocalName == "validators")
                .Select(e => e.Parent.Elements().Where(c => c.Name.LocalName == "validation-fail-message").Select(c => c.Value).FirstOrDefault()).ToArray();
            Check(fractions.refusals.SequenceEqual(new[] { "events: Integer" }) && described.Length == 3 && described.All(m => m != null && m.EndsWith(".", StringComparison.Ordinal)),
                  "a number of events that is not whole is refused as it is selected, and each such refusal has words of its own: " + string.Join(" | ", described));
        }

        static DataFrame Frame(string title, double[] values) { DataFrame frame = new(); frame.Variables.Add(Column(title, values)); return frame; }
        static Dictionary<string, object> Grouped(string[] units, double[] events, double[] total, string unitTitle = "hospital", string eventsTitle = "deaths", string totalTitle = "operations") => new()
        {
            ["grouping"] = "grouped", ["targetkind"] = "overall", ["overdispersion"] = false, ["leastcases"] = 1,
            ["unit"] = FunnelUnits(unitTitle, units), ["events"] = Frame(eventsTitle, events), ["total"] = Frame(totalTitle, total)
        };
    }

    // The cells of a sheet of the Example workbook that StatsDirect installs, read from the file itself: its rows, a text for each cell.
    private static List<string[]> ExampleSheet(string name)
    {
        using System.IO.Compression.ZipArchive book = System.IO.Compression.ZipFile.OpenRead(Workbook);
        System.Xml.Linq.XElement Part(string part) { using Stream s = book.GetEntry("xl/" + part).Open(); return System.Xml.Linq.XElement.Load(s); }
        System.Xml.Linq.XNamespace x = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        string id = Part("workbook.xml").Descendants(x + "sheet").Single(s => (string)s.Attribute("name") == name).Attributes().Single(a => a.Name.LocalName == "id").Value;
        string target = (string)Part("_rels/workbook.xml.rels").Elements().Single(r => (string)r.Attribute("Id") == id).Attribute("Target");
        string[] texts = Part("sharedStrings.xml").Elements(x + "si").Select(si => string.Concat(si.Descendants(x + "t").Select(t => t.Value))).ToArray();
        List<string[]> rows = new();
        foreach (System.Xml.Linq.XElement row in Part(target).Descendants(x + "row"))
        {
            string[] cells = Enumerable.Repeat(string.Empty, 200).ToArray();
            foreach (System.Xml.Linq.XElement cell in row.Elements(x + "c"))
            {
                int column = ((string)cell.Attribute("r")).TakeWhile(char.IsLetter).Aggregate(0, (n, letter) => n * 26 + letter - 'A' + 1) - 1;
                string value = (string)cell.Element(x + "v") ?? string.Empty;
                cells[column] = (string)cell.Attribute("t") == "s" ? texts[int.Parse(value, inv)] : value;
            }
            rows.Add(cells);
        }
        int width = rows.Max(r => Array.FindLastIndex(r, c => c.Length > 0)) + 1;
        return rows.Select(r => r.Take(width).ToArray()).ToList();
    }

    // One run of the command, and its script run in R: every figure of the table of units, the units' names and order, and each unit's
    // place about the limits.
    private static (OperationRun run, ParameterBag output) Proportions(string title, Dictionary<string, object> answers, int expectedUnits, string folder)
    {
        var (run, step) = Run("FunnelPlot", answers);
        ParameterBag output = step.ParameterBag;
        IList<ParameterBag> units = (IList<ParameterBag>)output["*unit"].AsObject;
        RScript script = RScriptWriter.Write(Record(run), null, null);
        string r = RunR(script.Text + "\ncat(\"units on the plot =\", sum(shown), \"\\n\")\n", Path.Combine(folder, Regex.Replace(title.ToLowerInvariant(), "[^a-z0-9]+", "-")));
        string[] lines = r.Replace("\r", "").Split('\n'), fields = { "n", "o", "p", "l95", "u95", "l998", "u998" };
        int head = Array.FindIndex(lines, l => l.StartsWith("unit, cases, events", StringComparison.Ordinal));
        bool same = script.HasRecipe && head > 0 && lines.Skip(head + 1).TakeWhile(l => l.Length > 0 && !l.StartsWith("units on the plot", StringComparison.Ordinal)).Count() == units.Count
            && (int)Figure(r, @"units on the plot = ([0-9]+)") == ((FunnelOptions)((ChartDefinition)output["chart"].AsObject).ChartOptions).X.Length;
        double worst = 0;
        for (int u = 0; same && u < units.Count; u++)
        {
            string label = units[u]["label"].AsString, line = lines[head + 1 + u];
            if (!line.StartsWith(label + " ", StringComparison.Ordinal)) { same = false; Console.WriteLine($"      R's line {u + 1} is not of {label}: {line}"); break; }
            string[] parts = line.Substring(label.Length).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (string.Join(" ", parts.Skip(fields.Length)) != units[u]["flag"].AsString) { same = false; Console.WriteLine($"      {label}: R says '{string.Join(" ", parts.Skip(fields.Length))}', the report '{units[u]["flag"].AsString}'"); }
            for (int f = 0; f < fields.Length; f++) worst = Math.Max(worst, Math.Abs(double.Parse(parts[f], inv) - units[u][fields[f]].AsDouble));
        }
        worst = Math.Max(worst, Math.Max(Math.Abs(Figure(r, @"target = ([-0-9.eE]+)") - output["targetused"].AsDouble), Math.Abs(Figure(r, @"overall proportion = ([-0-9.eE]+)") - output["overall"].AsDouble)));
        Console.WriteLine($"      {title}: {units.Count} units, worst difference from R {worst:E2}; outside 95% {output["outside95"].AsInt32}, outside 99.8% {output["outside998"].AsInt32}");
        Check(units.Count == expectedUnits && same && worst < 2e-6, title + ": every figure of the table, the target, the units' order and each unit's place about the limits are those of the recipe run in R");
        return (run, output);
    }
}

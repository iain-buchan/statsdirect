using System.Text.Json;
using System.Xml.Linq;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;

internal static partial class Program
{
    // Whole columns selected on a sheet whose other columns are longer take in the blank rows below the data.  No observation is in those
    // rows: a report must not count them as observations with missing data, an analysis must not be refused for them, and what it saves to
    // the worksheet must end where the data end.  Every analysis that keeps the rows of its selection (preserve-row-alignment; any other
    // column ends at its last value when it is read) is run on the help's example, or on the data given here, and again with blank rows
    // below.  The two must agree in every figure, text and saved column.
    private static void CheckBlankRowsBelow()
    {
        const int below = 7;
        List<string> failures = new(), left = new();
        List<string> ran = new();

        static string Short(SortedDictionary<string, string> of, string key) => !of.TryGetValue(key, out string s) ? "none" : s.Length > 60 ? s[..60] + "..." : s;
        void Outputs(ParameterBag bag, string at, SortedDictionary<string, string> found)
        {
            foreach (string key in bag.Keys)
            {
                if (bag[key] == null || bag[key].Direction != FilledParameterDirection.Output) continue;
                object value = bag[key].AsObject;
                if (value is DataFrame frame)
                    for (int j = 0; j < frame.Variables.Count; j++)
                        found[at + key + "." + (j + 1)] = frame.Variables[j].Length + " rows: " + (frame.Variables[j] is DoubleVariable { Data: not null } v
                            ? string.Join(" ", v.Data.Take(v.Length).Select(x => x == Constant.MISSING ? "*" : x.ToString("G9", inv))) : "");
                else if (value is IList<ParameterBag> rows)
                {
                    if (rows.Count > 0) found[at + key] = rows.Count + " rows";
                    for (int i = 0; i < rows.Count; i++) Outputs(rows[i], at + key + "[" + (i + 1) + "].", found);
                }
                else if (value is double x) found[at + key] = x == Constant.MISSING ? "*" : x.ToString("G9", inv);
                else if (value is int or long or bool or string && key != "formattedRScript") found[at + key] = Convert.ToString(value, inv);   // LOESS shows its script as it ran, with the rows it was given
            }
        }
        static string Child(XElement e, params string[] names) => e.Elements().FirstOrDefault(c => names.Contains(c.Name.LocalName))?.Value;
        XElement[] Parameters(string op) => XDocument.Load(Path.Combine(Metadata("Operations"), op + ".xml")).Descendants().Where(e => e.Name.LocalName == "parameters").Elements().ToArray();

        // The settings that the dialog would start with, as far as the operation's definition gives them; nothing random and nothing exact
        Dictionary<string, object> Defaults(string op)
        {
            Dictionary<string, object> answers = new();
            foreach (XElement p in Parameters(op))
            {
                string kind = p.Name.LocalName, name = Child(p, "name"), given = Child(p, "default", "default-value")?.Trim() ?? "";
                if (given.StartsWith("=\"", StringComparison.Ordinal) && given.EndsWith("\"", StringComparison.Ordinal)) given = given[2..^1];
                if (kind == "multiple-options")
                {
                    if (!answers.ContainsKey(name ?? "options")) answers[name ?? "options"] = new Dictionary<string, bool>();
                    foreach (XElement option in p.Descendants().Where(e => e.Name.LocalName == "option" && e.Attribute("name") != null))
                        ((Dictionary<string, bool>)answers[name ?? "options"])[option.Attribute("name").Value] = true;
                    continue;
                }
                if (name == null) continue;
                answers[name] = kind switch
                {
                    "frame" or "special" => null,
                    "boolean" => given == "true" && name is not ("doExactP" or "doExact" or "doMonteCarlo"),
                    "integer" => name is "iterations" or "boots" ? 2000 : int.TryParse(given, out int n) ? n : 1,
                    "double" => name == "newy" ? 1500.0 : double.TryParse(given, System.Globalization.NumberStyles.Float, inv, out double d) ? d : 1.0,
                    "confidence-interval" => double.TryParse(given, System.Globalization.NumberStyles.Float, inv, out double level) ? level : 0.95,
                    _ => given,
                };
            }
            return answers;
        }
        DataFrame Frame(string mode, int blank, params (string title, object[] cells)[] columns)
        {
            int pad = mode.EndsWith("+", StringComparison.Ordinal) ? blank : 0;
            DataFrame frame = new();
            foreach ((string title, object[] cells) in columns)
                if (mode.StartsWith("CategoryReplaceMissing", StringComparison.Ordinal))
                {
                    // as the worksheet's reader makes it: a cell without a group keeps its row, and makes no group of its own
                    ClassifierVariable groups = (ClassifierVariable)FunnelUnits(title, cells.Select(c => Convert.ToString(c, inv)).ToArray()).Variables[0];
                    groups.Data = groups.Data.Take(cells.Length).Concat(Enumerable.Repeat(Constant.MISSING, pad)).ToArray();
                    frame.Variables.Add(groups);
                }
                else if (mode.StartsWith("Text", StringComparison.Ordinal) || cells.Any(c => c is string))
                    frame.Variables.Add(new StringVariable(cells.Select(c => Convert.ToString(c, inv)).Concat(Enumerable.Repeat("", pad)).ToArray(), title));
                else
                    frame.Variables.Add(Column(title, cells.Select(c => c == null ? Constant.MISSING : Convert.ToDouble(c, inv)).Concat(Enumerable.Repeat(Constant.MISSING, pad)).ToArray()));
            return frame;
        }
        // How each frame is read: its mode, with a + if it keeps its rows and those below the data. The program's reader leaves these out
        // where the question ends with the data (end-with-data; tests/Learning/FirstRowBlank.cs has these on a worksheet)
        Dictionary<string, string> Modes(string op) => Parameters(op).Where(p => p.Name.LocalName == "frame" && Child(p, "name") != null)
            .GroupBy(p => Child(p, "name")).ToDictionary(g => g.Key, g => Child(g.First(), "mode") + (Child(g.First(), "preserve-row-alignment") == "true" && Child(g.First(), "end-with-data") != "true" ? "+" : ""));

        // Runs an analysis, and one that follows it if there is one, on the data as they are and with the blank rows below
        void Compare(string name, string op, Func<int, Dictionary<string, object>> answers, string followOn = null, Func<int, Dictionary<string, object>> then = null, bool separated = false)
        {
            SortedDictionary<string, string> Results(int blank)
            {
                SortedDictionary<string, string> found = new();
                Dictionary<string, object> all = Defaults(op);
                foreach (var pair in answers(blank)) all[pair.Key] = pair.Value;
                var (_, output) = Run(op, all);
                if (followOn != null)
                {
                    all = Defaults(followOn);
                    if (then != null) foreach (var pair in then(blank)) all[pair.Key] = pair.Value;
                    if (separated)
                    {
                        string message = Models5310Refused(() => Run(followOn, all, output.ParameterBag));
                        Check(message?.Contains("coefficients of V1, V2 may be infinite") == true,
                            $"{name} refuses a separated fit with {blank} blank rows below");
                        found["reason"] = message;
                        return found;
                    }
                    output = Run(followOn, all, output.ParameterBag).output;
                }
                Outputs(output.ParameterBag, "", found);
                return found;
            }
            SortedDictionary<string, string> data, padded;
            try { data = Results(0); }
            catch (Exception ex) { left.Add(name + ": " + ex.Message.Split('\n')[0].Trim()); return; }
            ran.Add(name);
            try { padded = Results(below); }
            catch (Exception ex) { failures.Add(name + ": with blank rows below: " + ex.Message.Split('\n')[0].Trim()); return; }
            string[] differ = data.Keys.Union(padded.Keys).Where(k => data.GetValueOrDefault(k) != padded.GetValueOrDefault(k)).ToArray();
            if (differ.Length > 0) failures.Add($"{name}: {differ.Length} differ: " + string.Join("; ", differ.Take(3).Select(k => $"{k} {Short(data, k)} -> {Short(padded, k)}")));
        }

        // The data of an analysis: those of the help's example or, where the help has no columns of data, made up ones, as many columns as it asks for
        Func<int, Dictionary<string, object>> Data(string op)
        {
            Dictionary<string, string> modes = Modes(op);
            string path = Path.Combine(Metadata("Examples"), op + ".json");
            JsonElement example = File.Exists(path) ? JsonDocument.Parse(File.ReadAllText(path)).RootElement : default;
            bool given = File.Exists(path) && example.TryGetProperty("inputs", out _);
            HashSet<string> integers = Parameters(op).Where(p => p.Name.LocalName == "integer").Select(p => Child(p, "name")).ToHashSet();
            return blank =>
            {
                Dictionary<string, object> answers = new();
                if (given && example.TryGetProperty("settings", out JsonElement settings))
                    foreach (JsonProperty p in settings.EnumerateObject())
                        answers[p.Name] = p.Value.ValueKind switch
                        {
                            JsonValueKind.Number => integers.Contains(p.Name) ? (object)(int)p.Value.GetDouble() : p.Value.GetDouble(),
                            JsonValueKind.String => p.Value.GetString(), JsonValueKind.True => true, JsonValueKind.False => false, _ => null,
                        };
                if (given)
                    foreach (JsonElement input in example.GetProperty("inputs").EnumerateArray())
                    {
                        string name = input.GetProperty("name").GetString();
                        DataFrame frame = Frame(modes.GetValueOrDefault(name, ""), blank, input.GetProperty("columns").EnumerateArray().Select(c => (c.GetProperty("title").GetString(),
                            c.GetProperty("values").EnumerateArray().Select(v => v.ValueKind switch { JsonValueKind.Null => null, JsonValueKind.Number => (object)v.GetDouble(), _ => v.ToString() }).ToArray())).ToArray());
                        if (frame.Variables.Count > 0) answers[name] = frame;
                    }
                else
                    foreach ((XElement p, int k) in Parameters(op).Where(p => p.Name.LocalName == "frame").Select((p, k) => (p, k)))
                    {
                        int columns = int.TryParse(Child(p, "min-columns"), out int least) ? Math.Max(1, least) : 1;
                        answers[Child(p, "name")] = Frame(modes[Child(p, "name")], blank, Enumerable.Range(0, columns).Select(j => ("V" + (k + 1) + (j + 1),
                            Enumerable.Range(0, 12).Select(i => (object)((i * (5.0 + 2 * j) + 3 * k + j) % 13 + 1 + i + (Child(p, "name") is "n" or "sn" ? 40 : 0))).ToArray())).ToArray());
                    }
                return answers;
            };
        }
        bool Keeps(string op) => Modes(op).Values.Any(m => m.EndsWith("+", StringComparison.Ordinal));

        // Each analysis that keeps its rows, and each that follows one of them on its result
        string[] skipped =
        {
            "ContractFrequencies",         // refuses a blank cell; from whole columns below
            "MethodComparisonRegression",  // needs a package that R does not come with
            "LogisticRegressionBootstrap", // another sample each time
            "PairSlopes",                  // refuses more pairs than the worksheet has rows, and there is no worksheet here
            "ExactChiRbyC",                // refuses a blank cell; the program's reader leaves out the rows below, as in tests/Learning/FirstRowBlank.cs
            "GroupSplit", "ChildGrowth",   // likewise on a worksheet, with groups and options that belong to the data
            "GroupExtract",                // asks for its rule in a window of its own, as in tests/DecimalReadings
            "ApplyFunction", "LogisticRegressionFunnelPlot", "PoissonRegressionFunnelPlot",   // below, with data of their own
            // these ask for values to be typed or for one of the model's predictors to be chosen, and take their rows from the fit
            "LogisticRegressionPrediction", "MultipleLinearRegressionPrediction", "MultipleLinearRegressionBestSubset", "PoissonRegressionIRR", "CoxHazardPlots",
        };
        // What follows an analysis is named by itself or by the analysis that suggests it
        Dictionary<string, string> suggestedBy = new();
        XDocument[] definitions = Directory.GetFiles(Metadata("Operations"), "*.xml").OrderBy(n => n, StringComparer.Ordinal).Select(f => XDocument.Load(f)).ToArray();
        foreach (XDocument definition in definitions)
            foreach (XElement next in definition.Descendants().Where(e => e.Name.LocalName == "suggested-operation"))
                if (Child(definition.Root, "name") is "PolynomialRegression") suggestedBy.TryAdd(next.Value, "PolynomialRegression");
        foreach (string op in Directory.GetFiles(Metadata("Operations"), "*.xml").Select(Path.GetFileNameWithoutExtension).OrderBy(n => n, StringComparer.Ordinal))
        {
            if (skipped.Contains(op)) continue;
            string before = XDocument.Load(Path.Combine(Metadata("Operations"), op + ".xml")).Descendants().FirstOrDefault(e => e.Name.LocalName == "prerequisite-operation")?.Value
                ?? (op == "PolynomialRegressionChangeDegree" ? null : suggestedBy.GetValueOrDefault(op));
            if (before == null ? Keeps(op) : Keeps(before) && !skipped.Contains(before))
                if (before == null) Compare(op, op, Data(op)); else Compare(op, before, Data(before), op, Data(op));
        }

        // Rows with a missing value among the data and at their end still count, and what follows the analysis saves one value for each row
        double?[] outcome = { 12, 15, null, 14, 19, 22, 17, 25, 24, 28, 26, 31 }, first = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, null }, second = { 3, 1, 4, 1, 5, 9, 2, 6, 5, 3, 5, 8 };
        double?[] event_ = { 0, 0, 1, 0, 1, null, 0, 1, 1, 0, 1, 1 }, exposure = { 20, 25, 30, 22, 28, 31, 24, 27, 26, 29, 33, 30 };
        string[] unit = { "A", "B", "A", "B", "A", "B", "A", "B", "A", "B", "A", "B" };
        DataFrame Rows(int blank, params double?[][] columns) => Frame("+", blank, columns.Select((c, j) => ("V" + (j + 1), c.Select(v => (object)v).ToArray())).ToArray());
        Dictionary<string, object> Units(int blank) => new() { ["unit"] = Frame("CategoryReplaceMissing+", blank, ("Unit", unit)), ["plot"] = "proportion", ["targetkind"] = "overall" };
        Dictionary<string, object> Linear(int blank) => new() { ["outcome"] = Rows(blank, outcome), ["predictors"] = Rows(blank, first, second) };
        Dictionary<string, object> Logistic(int blank) => new() { ["grouping"] = "individual", ["weights"] = false, ["response"] = Rows(blank, event_), ["predictors"] = Rows(blank, second, exposure) };
        // The original response is exactly separated by V1 > 3. Keep that
        // refusal test and exchange two outcomes for the export controls.
        Dictionary<string, object> MixedLogistic(int blank)
        {
            var answers = Logistic(blank);
            var mixed = (double?[])event_.Clone();
            (mixed[6], mixed[8]) = (mixed[8], mixed[6]);
            answers["response"] = Rows(blank, mixed);
            return answers;
        }
        Dictionary<string, object> Poisson(int blank) => new() { ["response"] = Rows(blank, outcome), ["has-exposure"] = "true", ["exposure"] = Rows(blank, exposure), ["predictors"] = Rows(blank, first) };
        Dictionary<string, object> Cox(int blank) => new() { ["times"] = Rows(blank, outcome), ["events"] = Rows(blank, event_), ["predictors"] = Rows(blank, second) };
        Compare("two way", "TwoWay", blank => new() { ["data"] = Rows(blank, outcome, first, second) });
        Compare("Cochran's Q", "CochranQ", blank => new() { ["data"] = Rows(blank, event_, event_.Reverse().ToArray(), second.Select(v => v > 4 ? 1.0 : (double?)0).ToArray()) });
        Compare("User-defined Function", "ApplyFunction", blank => new() { ["data"] = Rows(blank, outcome, first), ["expression"] = "x1 / (x2 - 1)", ["new_column_name"] = "ratio" });
        Compare("LOESS, saved fits", "LOESS", blank => new() { ["outcome"] = Frame("+", blank, ("y", outcome.Select(v => (object)v).ToArray())), ["predictors"] = Frame("+", blank, ("x", second.Select(v => (object)v).ToArray())),
            ["model"] = "y~x", ["title"] = "LOESS", ["xlab"] = "x", ["ylab"] = "y", ["span"] = 1.0, ["degree"] = 1, ["plotFits"] = false, ["plotFitsAndCi"] = false, ["saveRScript"] = false });
        Compare("multiple regression", "MultipleLinearRegression", Linear);
        Compare("multiple regression, residuals", "MultipleLinearRegression", Linear, "MultipleLinearRegressionResiduals");
        Compare("logistic regression", "LogisticRegression", Logistic);
        Compare("separated logistic regression, individual fits", "LogisticRegression", Logistic, "LogisticRegressionFitToWorksheet", _ => new() { ["row_type"] = "individual" }, separated: true);
        Compare("logistic regression, individual fits", "LogisticRegression", MixedLogistic, "LogisticRegressionFitToWorksheet", _ => new() { ["row_type"] = "individual" });
        Compare("logistic regression, report of individual fits", "LogisticRegression", Logistic, "LogisticRegressionFitToReport", _ => new() { ["row_type"] = "individual" });
        Compare("separated logistic regression, funnel plot", "LogisticRegression", Logistic, "LogisticRegressionFunnelPlot", Units, separated: true);
        Compare("logistic regression, funnel plot", "LogisticRegression", MixedLogistic, "LogisticRegressionFunnelPlot", Units);
        Compare("Poisson regression", "PoissonRegression", Poisson);
        Compare("Poisson regression, fits", "PoissonRegression", Poisson, "PoissonRegressionFitToWorksheet");
        Compare("Poisson regression, funnel plot", "PoissonRegression", Poisson, "PoissonRegressionFunnelPlot", blank => { Dictionary<string, object> choices = Units(blank); choices["plot"] = "rate"; return choices; });
        Compare("Cox regression", "CoxRegression", Cox);
        Compare("Cox regression, residuals", "CoxRegression", Cox, "CoxResiduals", _ => new() { ["save"] = true });
        Compare("Cox regression, baseline", "CoxRegression", Cox, "CoxBaselineToWorksheet");

        // Whole columns, selected as the program selects them, on a sheet where another column is longer. These two analyses refuse a blank
        // cell among their categories or identifiers.
        object[] Cells(string title, params object[] values) => values.Prepend(title).ToArray();
        RecordCells sheet = new(Cells("Time", 0.0, 1.0, 2.0, 0.0, 1.0, 2.0, 0.0, 1.0, 2.0, 0.0, 1.0, 2.0), Cells("Level", 0.0, 3.1, 4.2, 0.0, 2.6, 3.9, 0.0, 3.8, 5.1, 0.0, 2.2, 3.3),
            Cells("Patient", "P1", "P1", "P1", "P2", "P2", "P2", "P3", "P3", "P3", "P4", "P4", "P4"), Cells("Group", "a", "a", "a", "b", "b", "b", "a", "a", "a", "b", "b", "b"),
            Cells("Response", 1.0, 0.0, 1.0, 1.0, 0.0, 0.0, 1.0, 0.0, 1.0, 1.0, 1.0, 0.0));
        Func<ITemplateProcessor, Parameter, ParameterBag, ITemplateHost, ParameterBag> Whole(int column, int blank) => Select539(sheet, 13 + blank, column);
        Compare("time series summary, whole columns", "TimeSeriesSummary", blank => new() { ["times"] = Whole(0, blank), ["observations"] = Whole(1, blank), ["subjectIds"] = Whole(2, blank) });
        Compare("time series summary with groups, whole columns", "TimeSeriesSummary",
            blank => new() { ["times"] = Whole(0, blank), ["observations"] = Whole(1, blank), ["subjectIds"] = Whole(2, blank), ["groups"] = Whole(3, blank) });
        Compare("contract categories, whole column", "ContractFrequencies", blank => new() { ["type"] = "categories", ["categories"] = Whole(2, blank) });
        Compare("contract categories and covariates, whole columns", "ContractFrequencies", blank => new() { ["type"] = "categories-covariates", ["categories"] = Whole(2, blank), ["covariates"] = Whole(3, blank) });
        Compare("contract responses and covariates, whole columns", "ContractFrequencies",
            blank => new() { ["type"] = "response-covariates", ["group"] = "totals-responders", ["responses"] = Whole(4, blank), ["covariates"] = Whole(3, blank) });

        foreach (string f in left) Console.WriteLine("      not run: " + f[..Math.Min(150, f.Length)]);
        foreach (string f in failures) Console.WriteLine("      " + f[..Math.Min(330, f.Length)]);
        Check(failures.Count == 0 && left.Count == 0, $"blank rows below the data change no report ({ran.Count} analyses, {failures.Count} differ, {left.Count} not run)");

        // A record without a response or a prior weight is not in the fit: its row holds missing values, also where another record has the
        // same predictors, and every other record has the fit of its own group.
        double?[] dose = { 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6 }, answer = { 0, 1, 0, null, 1, 0, 0, 1, 1, null, 1, 1 }, prior = { 1, 2, 1, 1, 3, 1, 2, null, 1, 1, 2, 1 };
        foreach (bool weighted in new[] { false, true })
        {
            ParameterBag Fit(int[] records)
            {
                DataFrame Pick(double?[] values) => Rows(0, records.Select(i => values[i]).ToArray());
                Dictionary<string, object> all = Defaults("LogisticRegression");
                all["grouping"] = "individual"; all["weights"] = weighted; all["response"] = Pick(answer); all["predictors"] = Pick(dose);
                if (weighted) all["weight"] = Pick(prior);
                return Run("LogisticRegression", all).output.ParameterBag;
            }
            double[][] Individual(ParameterBag fit)
            {
                Dictionary<string, object> all = Defaults("LogisticRegressionFitToWorksheet"); all["row_type"] = "individual";
                return Run("LogisticRegressionFitToWorksheet", all, fit).output.ParameterBag["fitsDump"].AsDataFrame.Variables.Select(v => ((DoubleVariable)v).Data.Take(v.Length).ToArray()).ToArray();
            }
            int[] every = Enumerable.Range(0, dose.Length).ToArray(), complete = every.Where(i => answer[i] != null && (!weighted || prior[i] != null)).ToArray();
            ParameterBag regression = Fit(every);
            double[][] got = Individual(regression), expected = Individual(Fit(complete));
            Check(got.Length == expected.Length && got.Length > 5 && got.Zip(expected).All(pair => every.All(i => pair.First[i] == (Array.IndexOf(complete, i) is int at && at >= 0 ? pair.Second[at] : Constant.MISSING)))
                && complete.All(i => got.Count(column => column[i] != Constant.MISSING) > 5),
                "the individual rows of a logistic regression" + (weighted ? " with prior weights" : "") + $": {complete.Length} records have their own fits, and the {every.Length - complete.Length} without a response"
                + (weighted ? " or weight" : "") + " have none");
            Dictionary<string, object> asked = Defaults("LogisticRegressionFitToReport"); asked["row_type"] = "individual";
            string[][][] tables = ReportTables("LogisticRegressionFitToReport", asked, regression);
            Check(tables.Length > 2 && tables.Take(3).All(rows => rows.Length == every.Length && every.All(i => rows[i].Skip(rows == tables[0] ? 2 : 1).All(cell => cell == "*" == !complete.Contains(i)))),
                "the report of the individual rows" + (weighted ? " with prior weights" : "") + " has * for every figure of the records without a fit, and figures for the others");
        }

        CheckLeverageOfOne(Defaults, columns => Rows(0, columns));

        // A record with a leverage of 1 has no standardised Pearson residual.
        Dictionary<string, object> lone = Defaults("PoissonRegression");
        lone["has-exposure"] = "false"; lone["response"] = Rows(0, new double?[] { 2, 3, 6, 7, 8, 9, 10, 12, 15, 4 }); lone["predictors"] = Rows(0, new double?[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 1 });
        string[][] pearson = ReportTables("PoissonRegressionFitToReport", Defaults("PoissonRegressionFitToReport"), Run("PoissonRegression", lone).output.ParameterBag)[^2];
        Check(pearson.Length == 10 && Enumerable.Range(0, 10).All(i => pearson[i][^1] == "*" == (i == 9)), "Poisson regression: the record with a leverage of 1 has * for its standardised Pearson residual, and the others have figures");
    }
}

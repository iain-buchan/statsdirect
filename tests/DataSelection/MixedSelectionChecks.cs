using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.UI;
using StatsDirect.Utilities;

// The real mixed predictor reader and dummy transformation, with a deterministic
// host supplying the same reference-category choice as the selection dialog.
internal static class MixedSelectionChecks
{
    internal const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static readonly Type processor = typeof(CellSelection).Assembly.GetType("StatsDirect.UI.CellArrayProcessor");
    internal static readonly MethodInfo ReadMixed = processor.GetMethod("ProcessCellArrayNumericCodingPreserveRows", Flags);
    static readonly Type selector = typeof(CellSelection).Assembly.GetType("StatsDirect.UI.GridSelectionProcessor");
    static readonly MethodInfo getEqual = selector.GetMethod("GetCellEqual", Flags);
    static readonly MethodInfo replay = typeof(CellSelection).Assembly.GetType("StatsDirect.UI.frmSpreadsheetGear").GetMethod("ProcessRecordedColumns", Flags);
    static int checks, failures;
    static void Check(bool ok, string message) { checks++; if (!ok) failures++; Console.WriteLine($"{(ok ? "ok  " : "FAIL")}  mixed predictors: {message}"); }
    static FrameParameter Parameter(string operation, string name) => (FrameParameter)typeof(SequentialSelectionChecks)
        .GetMethod("Parameter", Flags).Invoke(null, new object[] { operation, name });
    static Dictionary<string, Dictionary<string, double>> Gold()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "mixed-selection.tsv");
        if (!File.Exists(path)) path = Path.Combine(Environment.CurrentDirectory, "tests", "DataSelection", "benchmarks", "mixed-selection.tsv");
        var result = new Dictionary<string, Dictionary<string, double>>();
        foreach (string line in File.ReadLines(path).Skip(1))
        {
            string[] f = line.Split('\t'); if (!result.ContainsKey(f[0])) result[f[0]] = new();
            result[f[0]][f[1]] = double.Parse(f[2], CultureInfo.InvariantCulture);
        }
        return result;
    }
    static void Near(double got, double expected, string label) => Check(double.IsFinite(got) &&
        Math.Abs(got - expected) <= 2e-10 * Math.Max(1, Math.Abs(expected)), label + $" ({got:R}; R {expected:R})");
    static (ITemplateHost host, MixedCodingHost options) Host(bool continuous = false)
    {
        var host = DispatchProxy.Create<ITemplateHost, MixedCodingHost>();
        var options = (MixedCodingHost)(object)host; options.Continuous = continuous;
        return (host, options);
    }
    static DataFrame Acquire(MatchedCells cells, (int column, int first, int count)[] ranges, DataFrame outcome, ITemplateHost host)
    {
        var parameter = Parameter("MultipleLinearRegression", "predictors");
        IGrid grid = DispatchProxy.Create<IGrid, MixedGridProxy>();
        var proxy = (MixedGridProxy)(object)grid; proxy.Cells = cells; proxy.Selection = cells.Selection(ranges); proxy.Host = host;
        var argsInfo = getEqual.GetParameters();
        object[] args = { outcome.MaxRows, parameter.SelectionMode, Enum.Parse(argsInfo[2].ParameterType, "GroupIdentifier"), 1, ranges.Length,
            "mixed predictor fixture", null, false, Enum.Parse(argsInfo[8].ParameterType, "Wide"), false, false, false, 21, outcome.Variables[0].Origin, null, 0 };
        using var guard = new MatchedSelectionChecks.UnexpectedDialogGuard();
        var result = (DataFrame)getEqual.Invoke(Activator.CreateInstance(selector, new object[] { grid }), args);
        if (guard.Blocked || proxy.ReadCount != 1 || (bool)args[10] || (bool)args[11])
            throw new InvalidOperationException("Valid mixed acquisition warned, retried, cancelled or pivoted.");
        return result;
    }
    static void Fit(DataFrame outcome, DataFrame predictors, Dictionary<string, double> gold, string label)
    {
        var input = new ParameterBag(); input.AddInput("outcome", outcome); input.AddInput("predictors", predictors); input.AddInput("calculateIntercept", true);
        var context = Regress.RptMultipleLinearRegression(input).ParameterBag["context"].AsObject;
        var coefficients = (double[])context.GetType().GetProperty("B").GetValue(context);
        Near((int)context.GetType().GetProperty("N").GetValue(context), gold["n"], label + " actual multiple-regression complete-case count");
        for (int i = 0; i <= predictors.VariableCount; i++)
            Near(coefficients[i + 1], gold["b" + i], label + " actual multiple-regression coefficient " + i);
    }
    static void ReplayNumeric(MatchedCells cells, (int column, int first, int count) range, IVariable variable, string label)
    {
        var origin = variable.Origin as WorksheetOrigin;
        Check(origin != null && origin.Mode == (DataAcquisitionMode)108, label + " records the continuous decision as numeric108");
        var reread = (DataFrame)replay.Invoke(null, new object[] { cells.Selection(new[] { range }), new List<WorksheetOrigin> { origin }, label });
        Check(((DoubleVariable)reread.Variables[0]).Data.SequenceEqual(((DoubleVariable)variable).Data),
            label + " replays numeric values without repeating a categorical choice");
    }
    static void Snapshot(DataFrame frame, bool entered, string label)
    {
        var bag = new ParameterBag(); bag.AddInput("data", frame);
        object snapshot = typeof(RunRecord).GetMethod("Capture", Flags).Invoke(null, new object[] { bag["data"], "frame", false, true });
        var json = (JsonElement)snapshot.GetType().GetField("Content", Flags).GetValue(snapshot);
        Check(json.GetProperty("kind").GetString() == (entered ? "entered" : "frame"), label + " retains the correct recorded-data contract");
        if (!entered) { Check(json.GetProperty("mode").GetString() == "NumericPreserveRows", label + " persists numeric108 for replay"); return; }
        var columns = json.GetProperty("columns").EnumerateArray().ToArray();
        Check(columns.Length == frame.VariableCount, label + " records every expanded/mixed predictor column");
        for (int c = 0; c < columns.Length; c++)
        {
            var actual = ((DoubleVariable)frame.Variables[c]).Data;
            var held = columns[c].GetProperty("values").EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Null ? Constant.MISSING : v.GetDouble()).ToArray();
            Check(held.SequenceEqual(actual), label + " snapshots all original missing/value positions in predictor " + c);
        }
    }
    static void Model(string name, object[][] raw, Dictionary<string, Dictionary<string, double>> gold,
        bool headers, bool excludeHeaders = false, int[] hidden = null, bool blankNumericHeader = false, bool hideHeader = false)
    {
        hidden ??= Array.Empty<int>();
        object[][] columns = headers ? raw.Select((values, i) => new[] {
            blankNumericHeader && i == 0 ? null : (object)(i == raw.Length - 1 ? "Outcome" : "Predictor " + i)
        }.Concat(values).ToArray()).ToArray() : raw;
        var cells = new MatchedCells(columns, hidden.Select(i => i + (headers ? 1 : 0)).Concat(hideHeader ? new[] { 0 } : Array.Empty<int>()).ToArray());
        int first = headers && excludeHeaders ? 1 : 0, count = columns[0].Length - first;
        var outcomeParameter = Parameter("MultipleLinearRegression", "outcome");
        var outcome = MatchedSelectionChecks.Read(cells.Selection(new[] { (columns.Length - 1, first, count) }), outcomeParameter.SelectionMode, 0, 20);
        var choice = Host();
        var ranges = Enumerable.Range(0, columns.Length - 1).Select(c => (c, first, count)).ToArray();
        var predictors = Acquire(cells, ranges, outcome, choice.host);
        var rows = Enumerable.Range(0, raw[0].Length).Except(hidden).ToArray();
        string label = name + "/headers" + headers + "/excluded" + excludeHeaders + "/blank" + blankNumericHeader + "/hidden-header" + hideHeader;
        bool text = raw.Take(raw.Length - 1).Any(c => c.Any(v => v is string s && s is "A" or "B" or "C"));
        Check(predictors.Variables.All(v => v.Length == rows.Length), label + " retains the full common selected row count");
        Check(choice.options.Requests.Count == (text ? 1 : 0), label + " asks only for actual categorical coding");
        int output = 0;
        for (int c = 0; c < raw.Length - 1; c++)
        {
            bool categorical = raw[c].Any(v => v is string s && s is "A" or "B" or "C");
            if (!categorical)
            {
                var actual = (DoubleVariable)predictors.Variables[output++];
                Check(actual.Data.SequenceEqual(rows.Select(r => MatchedSelectionChecks.Number(raw[c][r]))), label + " keeps numeric predictor " + c + " aligned");
                ReplayNumeric(cells, ranges[c], actual, label + "/numeric" + c);
            }
            else
            {
                var levels = rows.Select(r => raw[c][r]).OfType<string>().Where(s => s is "A" or "B" or "C").Distinct().Order().Skip(1).ToArray();
                foreach (string level in levels)
                {
                    var actual = (DoubleVariable)predictors.Variables[output++];
                    var expected = rows.Select(r => raw[c][r] is string s && s is "A" or "B" or "C" ? s == level ? 1.0 : 0.0 : Constant.MISSING);
                    Check(actual.Data.SequenceEqual(expected), label + " preserves missing categorical rows in dummy " + level);
                    Check(actual.Origin == null, label + " leaves transformed dummy values as recorded snapshots");
                }
                Check(!choice.options.Requests[0].AllowUserToTreatAsContinuous, label + " does not offer continuous numbers for textual labels");
            }
        }
        Check(output == predictors.VariableCount, label + " returns exactly the required predictor columns");
        Fit(outcome, predictors, gold[name], label);
        Snapshot(predictors, text, label);
    }
    static void NumericChoices()
    {
        var repeated = new object[] { 1.0,2.0,3.0,null,1.0,2.0,3.0,1.0,2.0,3.0,null };
        var cells = new MatchedCells(new[] { repeated });
        var choice = Host(true);
        var continuous = (DataFrame)ReadMixed.Invoke(null, new object[] { cells.Selection(new[] { (0,0,repeated.Length) }), repeated.Length, false, false, 1, choice.host, null, null });
        Check(choice.options.Requests.Count == 1 && choice.options.Requests[0].AllowUserToTreatAsContinuous, "repeated numeric categories retain the user's continuous option");
        Check(((DoubleVariable)continuous.Variables[0]).Data.SequenceEqual(repeated.Select(MatchedSelectionChecks.Number)), "continuous numeric choice preserves every original missing position");
        ReplayNumeric(cells, (0,0,repeated.Length), continuous.Variables[0], "explicit continuous choice");
        Snapshot(continuous, false, "explicit continuous choice");
        choice = Host();
        var coded = (DataFrame)ReadMixed.Invoke(null, new object[] { cells.Selection(new[] { (0,0,repeated.Length) }), repeated.Length, false, false, 1, choice.host, null, null });
        Check(coded.VariableCount == 2 && coded.Variables.All(v => ((DoubleVariable)v).Data[3] == Constant.MISSING && ((DoubleVariable)v).Data[10] == Constant.MISSING),
            "numeric category dummy choice propagates missing rows to every dummy");
        Snapshot(coded, true, "explicit numeric dummy choice");
        foreach (object[] values in new[] {
            new object[] { null,1.0,2.0,3.0,4.0,null,null,null },
            new object[] { null,0.0,1.0,0.0,1.0,null },
            new object[] { null,1.25,2.5,3.75,null },
            new object[] { null,null,null } })
        {
            var numericCells = new MatchedCells(new[] { values });
            using var guard = new MatchedSelectionChecks.UnexpectedDialogGuard();
            var frame = MatchedSelectionChecks.Read(numericCells.Selection(new[] { (0,0,values.Length) }), (DataAcquisitionMode)109, values.Length, 1);
            Check(!guard.Blocked && frame.VariableCount == 1 && ((DoubleVariable)frame.Variables[0]).Data.SequenceEqual(values.Select(MatchedSelectionChecks.Number)),
                "distinct, binary, continuous and wholly missing typed columns do not acquire artificial categories");
        }
        var legacy = new MatchedCells(new[] { new object[] { "Header","A","B",null,"B","A" } });
        var categories = (ClassifierVariable)MatchedSelectionChecks.Read(legacy.Selection(new[] { (0,0,6) }), DataAcquisitionMode.NumericCodingTextToCategories, 5, 1).Variables[0];
        Check(categories.Data[2] == Constant.MISSING, "legacy shared classifier keeps a missing position rather than category zero");
        var dummy = Sheet.ToDummyVariables(Host().host, categories, true);
        Check(((DoubleVariable)dummy.Variables[0]).Data[2] == Constant.MISSING, "shared dummy transformation propagates a marked missing category");
    }
    static void UnprovenHeader()
    {
        var columns = new[] { new object[] { null,null,"A","B","A","B","C" } };
        var cells = new MatchedCells(columns);
        foreach (var reference in new WorksheetOrigin[] { null,
            new("matched-fixture.xlsx", "OtherSheet", 1, 0, 7, (DataAcquisitionMode)108, true, false, 1),
            new("matched-fixture.xlsx", "Sheet1", 1, 2, 7, (DataAcquisitionMode)108, true, false, 1) })
            CheckRowCount(cells.Selection(new[] { (0, 0, 7) }), 6, "column A provides 7 data rows", reference);
    }

    static void CheckRowCount(CellSelection selection, int requiredRows, string diagnostic, WorksheetOrigin reference = null)
    {
        var choice = Host();
        Exception rejection = null;
        try { ReadMixed.Invoke(null, new object[] { selection, requiredRows, false, false, 1, choice.host, reference, null }); }
        catch (TargetInvocationException ex) { rejection = ex.InnerException; }
        Check(rejection?.GetType().Name == "WorksheetPredictorRowCountException"
            && rejection.Message.Contains(diagnostic, StringComparison.Ordinal)
            && rejection.Message.Contains($"must provide {requiredRows} data rows", StringComparison.Ordinal),
            diagnostic + $" and reports the required {requiredRows} rows");
        Check(choice.options.Requests.Count == 0, diagnostic + " before any dummy-variable prompt");
    }

    static void PredictorRowCounts()
    {
        object[][] columns = Enumerable.Repeat(Array.Empty<object>(), 27).ToArray();
        columns[0] = new object[] { "Binary 1" }.Concat(Enumerable.Range(0, 385).Select(i => (object)(double)(i % 2))).ToArray();
        columns[1] = new object[] { "Category" }.Concat(Enumerable.Range(0, 385).Select(i => (object)(i % 2 == 0 ? "North" : "South"))).ToArray();
        columns[2] = new object[] { "Binary 2" }.Concat(Enumerable.Range(0, 385).Select(i => (object)(double)(i / 2 % 2))).ToArray();
        columns[26] = new object[] { "Excluded text", "Other" };
        var cells = new MatchedCells(columns);
        CheckRowCount(cells.Selection(new[] { (0, 1, 385), (2, 1, 1) }), 385, "column C provides 1 data row");
        CheckRowCount(cells.Selection(new[] { (26, 1, 1), (0, 1, 385) }), 385, "column AA provides 1 data row");
        CheckRowCount(cells.Selection(new[] { (1, 0, 386), (26, 1, 1) }), 385, "column AA provides 1 data row");

        var filtered = new MatchedCells(columns, 1);
        CheckRowCount(filtered.Selection(new[] { (0, 0, 386), (26, 1, 1) }), 384, "column AA provides 0 data rows");
        foreach (var (sheet, rows) in new[] { (cells, 385), (filtered, 384) })
        {
            var choice = Host();
            var selection = sheet.Selection(new[] { (0, 0, 386), (2, 0, 386) });
            var frame = (DataFrame)ReadMixed.Invoke(null, new object[] { selection, rows, false, false, 1, choice.host, null, null });
            Check(frame.VariableCount == 2 && frame.MinRows == rows && frame.MaxRows == rows && choice.options.Requests.Count == 0,
                $"non-adjacent binary predictors accept {rows} visible rows with titles");
        }
    }

    static void CheckRows(MatchedCells cells, (int column, int first, int count)[] ranges, WorksheetOrigin reference, int requiredRows, string expected, string label)
    {
        var choice = Host();
        Exception rejection = null;
        try { ReadMixed.Invoke(null, new object[] { cells.Selection(ranges), requiredRows, false, false, 1, choice.host, reference, null }); }
        catch (TargetInvocationException ex) { rejection = ex.InnerException; }
        bool refused = rejection?.GetType().Name == "WorksheetPredictorRowsException";
        Check(refused && rejection.Message == "Error: " + expected + "\r\n\r\nSelect matching row ranges, checking their first and last rows and any blank or hidden rows.",
            label + " is refused: " + expected + (rejection == null ? " [it was accepted]" : refused ? "" : " [" + rejection.GetType().Name + ": " + rejection.Message + "]"));
        Check(choice.options.Requests.Count == 0, label + " is refused before any dummy-variable prompt");
    }

    static DataFrame AcceptRows(MatchedCells cells, (int column, int first, int count)[] ranges, WorksheetOrigin reference, int requiredRows, string label)
    {
        var choice = Host();
        DataFrame frame = null;
        try { frame = (DataFrame)ReadMixed.Invoke(null, new object[] { cells.Selection(ranges), requiredRows, false, false, 1, choice.host, reference, null }); }
        catch (TargetInvocationException ex) { Check(false, label + " is accepted [" + ex.InnerException?.Message + "]"); return null; }
        Check(frame != null && frame.MinRows == requiredRows && frame.MaxRows == requiredRows, label + $" is accepted with {requiredRows} rows");
        return frame;
    }

    // A predictor range one row out can pass the count with every value beside the wrong outcome: the heading read as data in a
    // range that stops a row short, a first value read as the heading in a range a row too long, or numbers a row lower. Where the
    // worksheet rows of both are known, each predictor must cover the rows of the selection it is matched to.
    static void PredictorRows()
    {
        var columns = new[] {
            new object[] { "Group","A","B","A","B","C","A","B" },
            new object[] { "Dose",1.5,2.5,3.5,4.5,5.5,6.5,7.5 },
            new object[] { "Outcome",3.0,7.0,12.0,5.0,8.0,14.0 } };
        const string required = "Each predictor column must provide data from rows 2 to 7.";
        foreach (int[] hidden in new[] { Array.Empty<int>(), new[] { 3 } })
        {
            var cells = new MatchedCells(columns, hidden);
            string sheet = hidden.Length == 0 ? "" : " (row 4 hidden)";
            var outcome = MatchedSelectionChecks.Read(cells.Selection(new[] { (2, 0, 7) }), Parameter("MultipleLinearRegression", "outcome").SelectionMode, 0, 20);
            var reference = (WorksheetOrigin)outcome.Variables[0].Origin;
            int rows = outcome.MaxRows;
            CheckRows(cells, new[] { (0, 0, 6) }, reference, rows, "column A provides data from rows 1 to 6. " + required,
                "a heading read as data in a range a row short" + sheet);
            CheckRows(cells, new[] { (0, 1, 7) }, reference, rows, "column A provides data from rows 3 to 8 (row 2 was read as its heading). " + required,
                "a first value read as the heading in a range a row too long" + sheet);
            CheckRows(cells, new[] { (1, 2, 6) }, reference, rows, "column B provides data from rows 3 to 8. " + required,
                "numbers a row lower" + sheet);
            CheckRows(cells, new[] { (1, 0, 7), (0, 0, 6) }, reference, rows, "column A provides data from rows 1 to 6. " + required,
                "a second predictor a row out" + sheet);
            var aligned = AcceptRows(cells, new[] { (0, 0, 7), (1, 0, 7) }, reference, rows, "predictors with headings in the outcome's rows" + sheet);
            var dose = Enumerable.Range(1, 6).Except(hidden).Select(r => (double)columns[1][r]).ToArray();
            Check(aligned?.Variables.OfType<DoubleVariable>().Any(v => v.Data.SequenceEqual(dose)) == true, "the aligned numeric predictor keeps the outcome's rows" + sheet);
            AcceptRows(cells, new[] { (0, 1, 6), (1, 1, 6) }, reference, rows, "predictors without headings in the outcome's rows" + sheet);
            // Matched sets are packed to the visible rows, so their rows are found again on the sheet the predictor is read from.
            var sets = MatchedSelectionChecks.Read(cells.Selection(new[] { (0, 0, 7) }), DataAcquisitionMode.CategoryCombineAllColumns, 0, 21);
            var setRows = (WorksheetOrigin)sets.Variables[0].Origin;
            AcceptRows(cells, new[] { (1, 0, 7) }, setRows, sets.MaxRows, "a predictor in the rows of matched sets" + sheet);
            CheckRows(cells, new[] { (1, 2, 6) }, setRows, sets.MaxRows, "column B provides data from rows 3 to 8. " + required,
                "numbers a row lower than matched sets" + sheet);
        }

        var plain = new MatchedCells(columns);
        AcceptRows(plain, new[] { (1, 0, 7) }, new WorksheetOrigin("matched-fixture.xlsx", "OtherSheet", 4, 0, 7, (DataAcquisitionMode)108, true, false, 1), 6,
            "a predictor in the rows of an outcome on another sheet");
        CheckRows(plain, new[] { (1, 0, 7) }, new WorksheetOrigin("other.xlsx", "Sheet1", 0, 9, 7, (DataAcquisitionMode)108, true, false, 1), 6,
            "column B provides data from rows 2 to 7 (row 1 was read as its heading). Each predictor column must provide data from rows 11 to 16.",
            "a predictor in other rows than an outcome in another workbook");
        var hiddenElsewhere = new WorksheetOrigin("matched-fixture.xlsx", "OtherSheet", 4, 0, 7, (DataAcquisitionMode)108, true, true, 1) { DataRowIndices = new[] { 1, 2, 3, 5, 6 } };
        CheckRows(new MatchedCells(columns, 3), new[] { (1, 0, 7) }, hiddenElsewhere, 5,
            "column B provides data from rows 2 to 7 (row 1 was read as its heading). Each predictor column must provide data from rows 2 to 7, with the same rows hidden.",
            "a predictor with other rows hidden than the outcome");
        // Where the rows of the outcome cannot be known, the count alone decides, as before.
        AcceptRows(plain, new[] { (1, 0, 7) }, new WorksheetOrigin("matched-fixture.xlsx", "Sheet1", 2, 5, 7, (DataAcquisitionMode)108, true, true, 1), 6,
            "a predictor matched to a filtered outcome whose rows were not mapped");
        AcceptRows(new MatchedCells(columns, 3), new[] { (1, 2, 6) }, new WorksheetOrigin("matched-fixture.xlsx", "OtherSheet", 0, 0, 7, DataAcquisitionMode.CategoryCombineAllColumns, true, true, 1), 5,
            "a predictor matched to matched sets with hidden rows on another sheet");
        AcceptRows(plain, new[] { (1, 0, 7) }, new WorksheetOrigin("matched-fixture.xlsx", "Sheet1", 2, 9, 7, (DataAcquisitionMode)108, true, false, 1) { WasPadded = true }, 6,
            "a predictor matched to a padded outcome");
    }

    static readonly MethodInfo mismatchedRows = selector.GetMethod("MismatchedRowsMessage", Flags);
    static readonly MethodInfo matchesRows = selector.GetMethod("MatchesWorksheetRows", Flags);

    static void PairedRows(string expected, DataFrame frame, int requiredRows, WorksheetOrigin reference, MatchedCells cells, string label)
    {
        string message = (string)mismatchedRows.Invoke(null, new object[] { frame, requiredRows, reference, cells });
        string want = expected == null ? null : "Error: " + expected + "\r\n\r\nSelect matching row ranges, checking their first and last rows and any blank or hidden rows.";
        Check(message == want, label + (expected == null ? " is accepted" : " is refused: " + expected) + (message == want ? "" : " [" + (message ?? "it was accepted") + "]"));
    }

    static string Root() => (string)typeof(SequentialSelectionChecks).GetMethod("Root", Flags).Invoke(null, null);
    // By the templates of 5.4.16: 145 selections of 68 analyses must have the length of an earlier selection (144 of 67 from
    // 5.3.36, and the unit column of the funnel plot that follows a logistic regression, matched to the regression's outcome).
    const int MatchedSelections = 148, MatchedAnalyses = 69;

    // A selection that a template matches to an earlier one (it must have that selection's length) must come from the worksheet
    // rows of that selection: x for y, weights, exposure, events or deaths for times, totals, strata, groups, case-control
    // indicators, the counts of each study of a meta-analysis, the labels of plotted values. Every such selection of every
    // template is checked here, so that none can be left out; the predictors that may be coded are checked as they are read.
    static void PairedColumnRows()
    {
        XNamespace ns = "http://www.statsdirect.com/schemas/Operation.xsd";
        var serializer = new System.Xml.Serialization.XmlSerializer(typeof(FrameParameter), new System.Xml.Serialization.XmlRootAttribute("frame") { Namespace = ns.NamespaceName });
        var matched = new List<string>();
        var coded = new List<string>();
        var wrong = new List<string>();
        foreach (string file in Directory.GetFiles(Path.Combine(Root(), "StatsDirectUI", "Assets", "Operations"), "*.xml").OrderBy(f => f, StringComparer.Ordinal))
            foreach (var frame in XDocument.Load(file).Descendants(ns + "frame"))
            {
                string name = Path.GetFileNameWithoutExtension(file) + " " + (string)frame.Element(ns + "name");
                FrameParameter parameter;
                using (var reader = frame.CreateReader()) parameter = (FrameParameter)serializer.Deserialize(reader);
                bool matches = (bool)matchesRows.Invoke(null, new object[] { parameter });
                bool sameLengthAs = frame.Elements(ns + "same-length-as").Any();
                bool codedPredictors = sameLengthAs && (string)frame.Element(ns + "mode") == "NumericCodingTextToDummies"
                    && (string)frame.Element(ns + "preserve-row-alignment") == "true";
                if (matches != (sameLengthAs && !codedPredictors)) wrong.Add(name);
                if (codedPredictors) coded.Add(name);
                else if (sameLengthAs) matched.Add(name);
            }
        Check(wrong.Count == 0, "paired rows: every selection that a template matches to an earlier one must come from its rows, and no other selection" + (wrong.Count == 0 ? "" : " [" + string.Join(", ", wrong) + "]"));
        int analyses = matched.Select(m => m.Split(' ')[0]).Distinct().Count();
        Check(matched.Count == MatchedSelections && analyses == MatchedAnalyses,
            $"paired rows: the templates match {MatchedSelections} selections of {MatchedAnalyses} analyses to an earlier selection [{matched.Count} of {analyses}]");
        Check(coded.OrderBy(c => c, StringComparer.Ordinal).SequenceEqual(new[] { "ConditionalLogisticRegression predictors", "CoxRegression predictors",
            "LogisticRegression predictors", "MultipleLinearRegression predictors", "PoissonRegression predictors" }),
            "paired rows: the predictors of the five regressions are checked as they are read, not again afterwards [" + string.Join(", ", coded) + "]");
        foreach (string expected in new[] { "MultipleLinearRegression weights", "LogisticRegression weight", "PoissonRegression exposure", "CoxRegression events",
            "CoxRegression strata", "ConditionalLogisticRegression case-control", "SimpleLinearRegression x", "PolynomialRegression x", "Crossover group1placebo",
            "MetaCorrelation n", "TimeSeriesSummary subjectIds", "KaplanMeier deaths", "KaplanMeier groups", "LogRank deaths", "ScatterPlot Xnew",
            "PetoMeta xr", "Mantel strata", "Probit responders", "Crosstabs c2", "BarPlot labels", "LogisticRegressionFunnelPlot unit", "PoissonRegressionFunnelPlot unit",
            "FunnelPlot events", "FunnelPlot total", "FunnelPlot outcome" })
            Check(matched.Contains(expected), $"paired rows: {expected} must come from the rows it is matched to");
        Check(!matched.Contains("MultipleLinearRegression outcome") && !matched.Contains("SimpleLinearRegression y") && !matched.Contains("KaplanMeier times"),
            "paired rows: the first selection of an analysis is matched to nothing");

        var columns = new[] {
            new object[] { "Group","A","B","A","B","C","A","B" },
            new object[] { "Dose",1.5,2.5,3.5,4.5,5.5,6.5,7.5 },
            new object[] { "Outcome",3.0,7.0,12.0,5.0,8.0,14.0 } };
        const string required = "Each selected column must provide data from rows 2 to 7.";
        var numeric = (DataAcquisitionMode)108;
        var category = DataAcquisitionMode.CategoryCombineAllColumns;
        foreach (int[] hidden in new[] { Array.Empty<int>(), new[] { 3 } })
        {
            var cells = new MatchedCells(columns, hidden);
            string sheet = hidden.Length == 0 ? "" : " (row 4 hidden)";
            var outcome = MatchedSelectionChecks.Read(cells.Selection(new[] { (2, 0, 7) }), numeric, 0, 20);
            var reference = (WorksheetOrigin)outcome.Variables[0].Origin;
            int rows = outcome.MaxRows;
            DataFrame Column(int column, int first, int count, DataAcquisitionMode mode) => MatchedSelectionChecks.Read(cells.Selection(new[] { (column, first, count) }), mode, rows, 22);
            PairedRows(null, Column(1, 0, 7, numeric), rows, reference, cells, "paired rows: weights with a heading in the outcome's rows" + sheet);
            PairedRows("column B provides data from rows 3 to 8. " + required, Column(1, 2, 6, numeric), rows, reference, cells, "paired rows: weights a row lower" + sheet);
            PairedRows(null, Column(0, 0, 7, category), rows, reference, cells, "paired rows: strata with a heading in the outcome's rows" + sheet);
            // Matched sets as the reference, as for the case-control column of conditional logistic regression.
            var sets = MatchedSelectionChecks.Read(cells.Selection(new[] { (0, 0, 7) }), category, 0, 21);
            var setRows = (WorksheetOrigin)sets.Variables[0].Origin;
            PairedRows(null, Column(1, 0, 7, numeric), sets.MaxRows, setRows, cells, "paired rows: a case-control column in the rows of matched sets" + sheet);
            PairedRows("column B provides data from rows 3 to 8. " + required, Column(1, 2, 6, numeric), sets.MaxRows, setRows, cells,
                "paired rows: a case-control column a row lower than matched sets" + sheet);
        }

        var plain = new MatchedCells(columns);
        var plainOutcome = (WorksheetOrigin)MatchedSelectionChecks.Read(plain.Selection(new[] { (2, 0, 7) }), numeric, 0, 20).Variables[0].Origin;
        PairedRows("column A provides data from rows 3 to 8. " + required, MatchedSelectionChecks.Read(plain.Selection(new[] { (0, 2, 6) }), category, 6, 22), 6,
            plainOutcome, plain, "paired rows: strata a row lower");
        PairedRows("column A provides data from rows 3 to 8 (row 2 was read as its heading). " + required, MatchedSelectionChecks.Read(plain.Selection(new[] { (0, 1, 7) }), category, 6, 22), 6,
            plainOutcome, plain, "paired rows: strata with a first value read as the heading");
        var weights = MatchedSelectionChecks.Read(plain.Selection(new[] { (1, 0, 7) }), numeric, 6, 22);
        PairedRows("column B provides data from rows 2 to 7 (row 1 was read as its heading). Each selected column must provide data from rows 11 to 16.", weights, 6,
            new WorksheetOrigin("other.xlsx", "Sheet1", 0, 9, 7, numeric, true, false, 1), plain, "paired rows: weights in other rows than an outcome in another workbook");
        // Where the rows of the reference cannot be known, the count alone decides, as before.
        var lower = MatchedSelectionChecks.Read(plain.Selection(new[] { (1, 2, 6) }), numeric, 6, 22);
        PairedRows(null, lower, 6, new WorksheetOrigin("matched-fixture.xlsx", "Sheet1", 2, 5, 7, numeric, true, true, 1), plain,
            "paired rows: weights matched to a filtered outcome whose rows were not mapped");
        PairedRows(null, lower, 6, new WorksheetOrigin("matched-fixture.xlsx", "Sheet1", 2, 9, 7, numeric, true, false, 1) { WasPadded = true }, plain,
            "paired rows: weights matched to a padded outcome");
        PairedRows(null, lower, 6, null, plain, "paired rows: weights matched to typed data");
        var hiddenFourth = new MatchedCells(columns, 3);
        PairedRows(null, MatchedSelectionChecks.Read(hiddenFourth.Selection(new[] { (1, 2, 6) }), numeric, 5, 22), 5,
            new WorksheetOrigin("matched-fixture.xlsx", "OtherSheet", 0, 0, 7, category, true, true, 1), hiddenFourth,
            "paired rows: a case-control column matched to matched sets with hidden rows on another sheet");

        // The selections read without keeping rows aligned (deaths for times, the counts of a meta-analysis, labels, groups).
        // The numeric reader records its first data row, whether the heading was selected, found above the selection or absent.
        var legacy = DataAcquisitionMode.NumericReplaceMissing;
        DataFrame Legacy(MatchedCells cells, int column, int first, int count, DataAcquisitionMode mode, int hint) =>
            MatchedSelectionChecks.Read(cells.Selection(new[] { (column, first, count) }), mode, hint, 22);
        var times = MatchedSelectionChecks.Read(plain.Selection(new[] { (2, 0, 7) }), legacy, 0, 20);
        var timesRows = (WorksheetOrigin)times.Variables[0].Origin;
        Check(times.MaxRows == 6 && timesRows.FirstDataRow == 1, "paired rows: a column read without row alignment records its first data row below a selected heading");
        PairedRows(null, Legacy(plain, 1, 0, 7, legacy, 6), 6, timesRows, plain, "paired rows: deaths with a heading in the rows of the times");
        PairedRows(null, Legacy(plain, 1, 1, 6, legacy, 6), 6, timesRows, plain, "paired rows: deaths selected below their heading in the rows of the times");
        PairedRows("column B provides data from rows 3 to 8. " + required, Legacy(plain, 1, 2, 6, legacy, 6), 6, timesRows, plain, "paired rows: deaths a row lower than the times");
        // Times selected below their heading with a blank cell after the last value: their rows are still 2 to 7.
        var below = MatchedSelectionChecks.Read(plain.Selection(new[] { (2, 1, 7) }), legacy, 0, 20);
        var belowRows = (WorksheetOrigin)below.Variables[0].Origin;
        Check(below.MaxRows == 6 && belowRows.FirstDataRow == 1, "paired rows: times selected below their heading with a blank cell after them start at row 2");
        PairedRows(null, Legacy(plain, 1, 0, 7, legacy, 6), 6, belowRows, plain, "paired rows: deaths with a heading matched to times selected below theirs with a blank cell after them");
        PairedRows("column B provides data from rows 3 to 8. " + required, Legacy(plain, 1, 2, 6, legacy, 6), 6, belowRows, plain,
            "paired rows: deaths a row lower than times selected below their heading");
        PairedRows(null, Legacy(plain, 0, 1, 6, DataAcquisitionMode.Text, 6), 6, timesRows, plain, "paired rows: labels in the rows of the values");
        PairedRows("column A provides data from rows 3 to 8. " + required, Legacy(plain, 0, 2, 6, DataAcquisitionMode.Text, 6), 6, timesRows, plain,
            "paired rows: labels a row lower than the values");
        PairedRows(null, Legacy(plain, 0, 0, 7, DataAcquisitionMode.CategoryReplaceMissing, 6), 6, timesRows, plain, "paired rows: groups with a heading in the rows of the times");
        PairedRows("column A provides data from rows 3 to 8 (row 2 was read as its heading). " + required,
            Legacy(plain, 0, 1, 7, DataAcquisitionMode.CategoryReplaceMissing, 6), 6, timesRows, plain, "paired rows: groups with a first value read as the heading");
        // Where the rows cannot be known, the count alone decides: a hidden row, or an origin without its first data row.
        var hiddenTimes = MatchedSelectionChecks.Read(hiddenFourth.Selection(new[] { (2, 0, 7) }), legacy, 0, 20);
        PairedRows(null, Legacy(hiddenFourth, 1, 2, 6, legacy, 5), hiddenTimes.MaxRows, (WorksheetOrigin)hiddenTimes.Variables[0].Origin, hiddenFourth,
            "paired rows: deaths matched to times with a row hidden");
        PairedRows(null, Legacy(plain, 1, 2, 6, legacy, 6), 6, new WorksheetOrigin("matched-fixture.xlsx", "Sheet1", 2, 1, 7, legacy, true, false, 1), plain,
            "paired rows: deaths matched to times whose first data row was not recorded");
    }
    internal static int Run()
    {
        checks = failures = 0;
        try
        {
            foreach (string operation in new[] { "MultipleLinearRegression", "LogisticRegression", "PoissonRegression", "CoxRegression", "ConditionalLogisticRegression" })
                Check(Parameter(operation, "predictors").SelectionMode == (DataAcquisitionMode)109, operation + " opts into aligned mixed predictors without changing the legacy XML mode");
            Check(Parameter("CoxRegression", "strata").SelectionMode == DataAcquisitionMode.CategoryCombineAllColumns &&
                Parameter("ConditionalLogisticRegression", "stratum").SelectionMode == DataAcquisitionMode.CategoryCombineAllColumns,
                "single-column Cox and conditional strata preserve blank positions");
            var gold = Gold();
            var numeric = new[] { new object[] { null,1.0,2.0,3.0,4.0 }, new object[] { 10.0,40.0,20.0,90.0,null } };
            foreach (bool headers in new[] { false, true })
                Model("numeric-edge", numeric, gold, headers);
            Model("numeric-edge", numeric, gold, true, true);
            Model("numeric-edge", numeric, gold, true, blankNumericHeader: true);
            Model("numeric-edge", numeric, gold, true, hideHeader: true);
            var binary = new[] { new object[] { "A","B",null,"B","A" }, new object[] { 1.0,2.0,20.0,2.0,1.0 } };
            Model("categorical-binary", binary, gold, true);
            Model("categorical-binary", binary, gold, true, true);
            Model("categorical-binary", binary, gold, true, blankNumericHeader: true);
            var firstMissing = new[] { new object[] { null,"A","B","A","B","C" }, new object[] { 999.0,3.0,8.0,4.0,6.0,11.0 } };
            Model("categorical-firstna", firstMissing, gold, true, blankNumericHeader: true);
            Model("categorical-firstna", firstMissing, gold, false);
            Model("categorical-firstna", firstMissing, gold, true, blankNumericHeader: true, hideHeader: true);
            var categorical = new object[] { "A","B","C","A",null,"B","C","A","B" };
            var y = new object[] { 3.0,7.0,12.0,5.0,999.0,8.0,14.0,4.0,6.0 };
            Model("categorical-three", new[] { categorical,y }, gold, true);
            foreach (object missing in new object[] { "*",".","NA","N/A","NaN","NULL","MISSING","* (missing)" })
            {
                var marker = (object[])categorical.Clone(); marker[4] = missing;
                Model("categorical-three", new[] { marker,y }, gold, true);
            }
            var z = new object[] { 1.1,2.5,1.7,3.3,4.1,6.2,5.3,7.4,8.6 };
            Model("mixed-design", new[] { z,categorical,y }, gold, true);
            Model("mixed-design", new[] { z,categorical,y }, gold, true, blankNumericHeader: true);
            Model("mixed-hidden", new[] { z,categorical,y }, gold, true, hidden: new[] { 1 });
            NumericChoices();
            UnprovenHeader();
            PredictorRowCounts();
            PredictorRows();
            PairedColumnRows();
        }
        catch (Exception ex) { Check(false, "unexpected exception: " + ex); }
        Console.WriteLine($"MIXED SELECTION: {checks} checks, {failures} failures");
        return failures;
    }
}

public class MixedGridProxy : MatchedGridProxy
{
    internal ITemplateHost Host;
    protected override object Invoke(MethodInfo method, object[] arguments)
    {
        if (method.Name == "GetCellArray" && (int)(DataAcquisitionMode)arguments[1] == 109)
        {
            ReadCount++; arguments[8] = arguments[9] = false;
            return MixedSelectionChecks.ReadMixed.Invoke(null, new object[] { Selection, (int)arguments[0], false, false, (int)arguments[10], Host, arguments[11], arguments[12] });
        }
        return base.Invoke(method, arguments);
    }
}

public class MixedCodingHost : DispatchProxy
{
    internal bool Continuous;
    internal readonly List<DummyOptions> Requests = new();
    protected override object Invoke(MethodInfo method, object[] arguments)
    {
        if (method.Name == "Amend")
        {
            var options = (DummyOptions)arguments[0]; Requests.Add(options);
            options.JDrop = 0; options.TreatAsContinuous = Continuous;
            return new ParameterBag();
        }
        throw new InvalidOperationException("Unexpected mixed predictor host call: " + method.Name);
    }
}

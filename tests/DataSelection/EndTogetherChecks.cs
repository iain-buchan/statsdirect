using System.Reflection;
using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.TemplateProcessing;
using StatsDirect.Templates;
using StatsDirect.UI;
using StatsDirect.Utilities;

// Selections that are matched by row need not end at the same row where the cells below are empty: one of them can be a whole column, or can
// have been dragged past its last value (5.4.22). Each case answers the requests of one analysis in turn, as the user would, through the
// program's own request, reader and checks. A longer first selection, longer predictors and a heading among the cells were refused.
internal static class EndTogetherChecks
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static readonly Type selector = typeof(CellSelection).Assembly.GetType("StatsDirect.UI.GridSelectionProcessor"), reader = typeof(CellSelection).Assembly.GetType("StatsDirect.UI.CellArrayProcessor");
    internal static readonly MethodInfo Read = reader.GetMethod("ProcessCellArrayWithReference", Any), Rows = reader.GetMethod("WorksheetDataRows", Any);
    static readonly ITemplateHost host = (ITemplateHost)typeof(SdApplication).GetProperty("SoleInstance", Any).GetValue(null);
    static int checks, failures;

    static string Offer(object[][] columns, int[] hidden, string operation, params (string Parameter, (int column, int first, int count)[] Ranges)[] requests)
    {
        var cells = new MatchedCells(columns, hidden);
        var processor = new TemplateProcessor(host);
        var bag = new ParameterBag();
        using var guard = new MatchedSelectionChecks.UnexpectedDialogGuard();
        foreach (var (name, ranges) in requests)
        {
            IGrid grid = DispatchProxy.Create<IGrid, RequestedGrid>();
            var proxy = (RequestedGrid)(object)grid;
            proxy.Cells = cells; proxy.Selection = cells.Selection(ranges);
            ParameterBag filled;
            try { filled = (ParameterBag)selector.GetMethod("FillFrameParameter", Any).Invoke(Activator.CreateInstance(selector, new object[] { grid }), new object[] { SequentialSelectionChecks.Parameter(operation, name), processor, bag }); }
            catch (TargetInvocationException error) when (error.GetBaseException() is TemplateOperationCancelledException) { return (guard.Blocked ? "refused at " : "cancelled at ") + name; }
            if (guard.Blocked) return "asked about " + name;
            foreach (var pair in filled.Pairs) bag.AddInput(pair.Key, pair.Value.AsDataFrame);
        }
        var found = new List<string>();
        foreach (var (name, _) in requests)
            foreach (IVariable variable in bag[name].AsDataFrame.Variables)
            {
                var origin = (WorksheetOrigin)variable.Origin;
                var rows = (int[])Rows.Invoke(null, new object[] { origin, variable.Length, cells, origin });
                string text = rows == null ? variable.Length + " at unknown rows" : Numbers(rows);
                if (rows != null && variable is DoubleVariable numbers && !numbers.Data.SequenceEqual(rows.Select(row => MatchedSelectionChecks.Number(origin.Column < columns.Length && row < columns[origin.Column].Length ? columns[origin.Column][row] : null))))
                    text += " with other values";
                found.Add(text);
            }
        return string.Join(", ", found);
    }

    // The groups that the program makes of selections of identifiers and data, each answered in turn
    static string Groups(string method, object[][] columns, (int column, int first, int count)[][] answers)
    {
        var cells = new MatchedCells(columns);
        IGrid grid = DispatchProxy.Create<IGrid, RequestedGrid>();
        var proxy = (RequestedGrid)(object)grid;
        proxy.Cells = cells;
        foreach (var answer in answers) proxy.Answers.Enqueue(cells.Selection(answer));
        var call = selector.GetMethod(method, Any);
        var values = call.GetParameters().Select(parameter => parameter.ParameterType.IsByRef ? null
            : parameter.Name == "repeats" ? answers.Length : parameter.ParameterType == typeof(Frame2DParameter) ? Activator.CreateInstance(typeof(Frame2DParameter), true)
            : parameter.Name is "minimumColumns" or "min" ? 2 : parameter.Name is "maximumColumns" or "max" ? 20 : parameter.Name == "neq" ? -1
            : parameter.ParameterType == typeof(DataAcquisitionMode) ? DataAcquisitionMode.NumericPreserveRows
            : parameter.ParameterType == typeof(DataAcquisitionMode2D) ? DataAcquisitionMode2D.GroupThenBlock
            : parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType) : null).ToArray();
        using var guard = new MatchedSelectionChecks.UnexpectedDialogGuard();
        object result;
        try { result = call.Invoke(Activator.CreateInstance(selector, new object[] { grid }), values); }
        catch (TargetInvocationException error) when (error.GetBaseException() is TemplateOperationCancelledException) { result = null; }
        if (guard.Blocked || result == null) return "refused after " + proxy.ReadCount + " selections";
        if (result is GroupedCovarianceData covariance) return CovarianceColumnsChecks.Pairs(covariance);
        var variables = result is DataFrame frame ? frame.Variables : ((DataFrame2D)result).Variables.SelectMany(list => list);
        return string.Join(" | ", variables.Where(variable => variable != null).Select(variable => variable.Title + ": " + string.Join(" ", ((DoubleVariable)variable).Data)));
    }

    static string Numbers(int[] rows)
    {
        var parts = new List<string>();
        for (int i = 0, from = 0; i < rows.Length; i++)
            if (i + 1 == rows.Length || rows[i + 1] != rows[i] + 1) { parts.Add(from == i ? $"{rows[i]}" : $"{rows[from]}-{rows[i]}"); from = i + 1; }
        return string.Join("+", parts);
    }

    internal static int Run()
    {
        checks = failures = 0;
        object[] Column(string heading, int values, params (int Row, object Value)[] changes)
        {
            var cells = new object[12];
            cells[0] = heading;
            for (int row = 1; row <= values; row++) cells[row] = (double)((row * 7 + heading[0]) % 11 + row);
            foreach (var (row, value) in changes) cells[row] = value;
            return cells;
        }
        void Case(string what, string expected, object[][] columns, string operation, string[] names, params (int column, int first, int count)[][] ranges) => Hidden(what, expected, columns, Array.Empty<int>(), operation, names, ranges);
        void Hidden(string what, string expected, object[][] columns, int[] hidden, string operation, string[] names, params (int column, int first, int count)[][] ranges)
        {
            string found;
            try { found = Offer(columns, hidden, operation, names.Zip(ranges, (name, range) => (name, range)).ToArray()); }
            catch (Exception error) { found = error.GetBaseException().GetType().Name + ": " + error.GetBaseException().Message; }
            checks++; if (found != expected) failures++;
            Console.WriteLine($"{(found == expected ? "ok  " : "FAIL")}  ends: {what}" + (found == expected ? "" : $": {found}; wanted {expected}"));
        }
        (int, int, int)[] At(int column, int first, int count) => new[] { (column, first, count) };

        object[][] plain = { Column("Outcome", 6), Column("Predictor", 6), Column("Other", 6), Column("Long", 11) };
        string[] pair = { "y", "x" };
        const string line = "SimpleLinearRegression", six = "1-6, 1-6";
        // Two selections of numbers; row 0 has the headings, the values are in rows 1 to 6
        Case("both exact", six, plain, line, pair, At(0, 0, 7), At(1, 0, 7));
        Case("the second goes further, with headings", six, plain, line, pair, At(0, 0, 7), At(1, 0, 11));
        Case("the first goes further, with headings", six, plain, line, pair, At(0, 0, 11), At(1, 0, 7));
        Case("the second goes further, without headings", six, plain, line, pair, At(0, 1, 6), At(1, 1, 10));
        Case("the first goes further, without headings", six, plain, line, pair, At(0, 1, 10), At(1, 1, 6));
        Case("the second goes further, a heading in the first alone", six, plain, line, pair, At(0, 0, 7), At(1, 1, 10));
        Case("the second goes further, a heading in the second alone", six, plain, line, pair, At(0, 1, 6), At(1, 0, 11));
        Case("the first goes further, a heading in the first alone", six, plain, line, pair, At(0, 0, 11), At(1, 1, 6));
        Case("the first goes further, a heading in the second alone", six, plain, line, pair, At(0, 1, 10), At(1, 0, 7));
        Case("both go further, the second furthest", "1-8, 1-8", plain, line, pair, At(0, 0, 9), At(1, 0, 11));
        Case("both go further, the first furthest", "1-8, 1-8", plain, line, pair, At(0, 0, 11), At(1, 0, 9));
        // The heading is an empty cell
        object[][] unnamed = { plain[0], Column("Predictor", 6, (0, null)) };
        Case("the second goes further, under an empty heading", six, unnamed, line, pair, At(0, 0, 7), At(1, 0, 11));
        Case("the first goes further, the second has an empty heading", six, unnamed, line, pair, At(0, 0, 11), At(1, 0, 7));
        // A blank among the data keeps its row
        object[][] blanks = { Column("Outcome", 6, (6, null)), Column("Predictor", 6, (6, null), (2, null)) };
        Case("the first goes further and its last value is missing", six, blanks[..1].Append(plain[1]).ToArray(), line, pair, At(0, 0, 11), At(1, 0, 7));
        Case("the second goes further and its last value is missing", six, plain[..1].Append(blanks[1]).ToArray(), line, pair, At(0, 0, 7), At(1, 0, 11));
        // What stands below is not empty
        foreach (var (what, value) in new (string, object)[] { ("a value", 3.0), ("a typed missing marker", "*"), ("a word", "total") })
        {
            Case("the first goes further, over " + what, "refused at x", new[] { Column("Outcome", 6, (9, value)), plain[1] }, line, pair, At(0, 0, 11), At(1, 0, 7));
            Case("the second goes further, over " + what, "refused at x", new[] { plain[0], Column("Predictor", 6, (9, value)) }, line, pair, At(0, 0, 7), At(1, 0, 11));
        }
        // Another start is refused as before, whichever goes further
        Case("the second starts lower and goes further", "refused at x", plain, line, pair, At(0, 0, 7), At(1, 3, 8));
        Case("the second starts lower and ends higher", "refused at x", plain, line, pair, At(0, 0, 11), At(1, 3, 4));
        // Hidden rows are left out of both
        Hidden("the first goes further, with a hidden row", "1-2+4-6, 1-2+4-6", plain, new[] { 3 }, line, pair, At(0, 0, 11), At(1, 0, 7));
        Hidden("the second goes further, with a hidden row", "1-2+4-6, 1-2+4-6", plain, new[] { 3 }, line, pair, At(0, 0, 7), At(1, 0, 11));

        // Predictors, one or several, that can be coded
        const string model = "MultipleLinearRegression";
        string[] fit = { "outcome", "predictors" };
        Case("a predictor goes further than the outcome", six, plain, model, fit, At(0, 0, 7), At(1, 0, 11));
        Case("the outcome goes further than the predictor", six, plain, model, fit, At(0, 0, 11), At(1, 0, 7));
        Case("the outcome goes further than two predictors", "1-6, 1-6, 1-6", plain, model, fit, At(0, 0, 11), new[] { (1, 0, 7), (2, 0, 7) });
        Case("one of two predictors goes further", "1-6, 1-6, 1-6", plain, model, fit, At(0, 0, 7), new[] { (1, 0, 7), (2, 0, 11) });
        Case("the outcome and one of two predictors go further", "1-6, 1-6, 1-6", plain, model, fit, At(0, 0, 11), new[] { (1, 0, 7), (2, 0, 9) });
        Case("without headings a predictor goes further", six, plain, model, fit, At(0, 1, 6), At(1, 1, 10));
        Case("a predictor goes further, over more values", "refused at predictors", plain, model, fit, At(0, 0, 7), At(3, 0, 11));
        Case("the outcome has more values than the predictor", "refused at predictors", plain, model, fit, At(3, 0, 12), At(1, 0, 7));

        // Three selections in turn: the one that is matched last can end both of those before it
        object[][] times = { Column("Time", 6), Column("Event", 6, Enumerable.Range(1, 6).Select(row => (row, (object)(double)(row % 2))).ToArray()), Column("Age", 6) };
        object[][] events = { times[0], times[1].Select((cell, row) => row == 8 ? 1.0 : cell).ToArray(), times[2] };
        const string cox = "CoxRegression", all = "1-6, 1-6, 1-6";
        string[] three = { "times", "events", "predictors" };
        Case("times and events go further than the predictor", all, times, cox, three, At(0, 0, 11), At(1, 0, 11), At(2, 0, 7));
        Case("times go further than events and the predictor", all, times, cox, three, At(0, 0, 11), At(1, 0, 7), At(2, 0, 7));
        Case("times and the predictor go further than events", all, times, cox, three, At(0, 0, 11), At(1, 0, 7), At(2, 0, 9));
        Case("each ends earlier than the one before", all, times, cox, three, At(0, 0, 11), At(1, 0, 9), At(2, 0, 7));
        Case("an event below the last age", "refused at predictors", events, cox, three, At(0, 0, 11), At(1, 0, 11), At(2, 0, 7));

        // Categories and labels beside numbers
        object[][] matched = { Column("Set", 6, Enumerable.Range(1, 6).Select(row => (row, (object)("set " + (row + 1) / 2))).ToArray()), Column("Case", 6, Enumerable.Range(1, 6).Select(row => (row, (object)(double)(row % 2))).ToArray()), Column("Dose", 6) };
        string[] conditional = { "stratum", "case-control", "predictors" };
        Case("the sets go further than the cases", all, matched, "ConditionalLogisticRegression", conditional, At(0, 0, 11), At(1, 0, 7), At(2, 0, 7));
        Case("the cases go further than the sets", all, matched, "ConditionalLogisticRegression", conditional, At(0, 0, 7), At(1, 0, 11), At(2, 0, 7));
        Case("the predictor goes further than the sets", all, matched, "ConditionalLogisticRegression", conditional, At(0, 0, 7), At(1, 0, 7), At(2, 0, 11));

        // Data chosen by one or more columns of identifiers, and an outcome for its predictor: the same data as from exact selections, whichever go further
        object[] Labels(string heading, params string[] labels) => new object[] { heading }.Concat(labels).Concat(new object[12 - labels.Length - 1]).ToArray();
        object[][] grouped = { Labels("Treatment", "a", "a", "a", "b", "b", "b", "c", "c", "c"), Labels("Block", "p", "q", "r", "p", "q", "r", "p", "q", "r"), Column("Value", 9) };
        object[][] measured = new[] { grouped[0] }.Concat(Enumerable.Range(1, 6).Select(c => new object[] { "M" + c }.Concat(Enumerable.Range(1, 9).Select(i => (object)(double)(10 * c + i * i % 7))).Concat(new object[2]).ToArray())).ToArray();
        foreach (var (method, data, answers) in new[]
        {
            ("Gidx1", grouped, new[] { new[] { 0 }, new[] { 2 } }), ("Gidx2", grouped, new[] { new[] { 0 }, new[] { 1 }, new[] { 2 } }), ("Gidx3", grouped, new[] { new[] { 0 }, new[] { 1 }, new[] { 2 } }),
            ("Gidxyr", measured, new[] { new[] { 0 }, new[] { 1, 2 }, new[] { 3 } }),            // the groups, two replicates of Y, and X
            ("ReadRepeats", measured, new[] { new[] { 1, 2 }, new[] { 3, 4 }, new[] { 5, 6 } })   // two treatments in each of three repeats
        })
        {
            string Chosen(int first, params int[] rows)
            {
                try { return Groups(method, data, answers.Zip(rows, (columns, row) => columns.Select(column => (column, first, row)).ToArray()).ToArray()); }
                catch (Exception error) { return error.GetBaseException().GetType().Name + ": " + error.GetBaseException().Message; }
            }
            foreach (int first in new[] { 0, 1 })
            {
                string exact = Chosen(first, answers.Select(_ => 10 - first).ToArray());
                foreach (int[] rows in answers.Length == 2 ? new[] { new[] { 12, 10 }, new[] { 10, 12 }, new[] { 12, 11 } } : new[] { new[] { 12, 10, 10 }, new[] { 10, 12, 10 }, new[] { 10, 10, 12 }, new[] { 12, 12, 10 }, new[] { 12, 11, 10 } })
                {
                    string found = Chosen(first, rows.Select(row => row - first).ToArray());
                    bool same = found == exact && exact.Length > 20 && !exact.Contains("refused") && !exact.Contains("Exception");
                    checks++; if (!same) failures++;
                    Console.WriteLine($"{(same ? "ok  " : "FAIL")}  ends: {method} with {string.Join(", ", rows)} rows{(first == 0 ? "" : " below the headings")} has the data of 10 each" + (same ? "" : $": {found}; exact {exact}"));
                }
            }
        }
        Console.WriteLine($"ENDING TOGETHER: {checks} checks, {failures} failures");
        return failures;
    }
}

// DispatchProxy's generated subclass needs a public, non-sealed base type.
public class RequestedGrid : MatchedGridProxy
{
    internal readonly Queue<CellSelection> Answers = new();
    protected override object Invoke(MethodInfo method, object[] arguments)
    {
        if (method.Name == "ClearSelection") { return null; }
        if (method.Name != "GetCellArray") return base.Invoke(method, arguments);
        bool more = Answers.Count > 0;
        if (more) Selection = Answers.Dequeue();
        arguments[8] = !more && ReadCount > 0; arguments[9] = false;   // asked again after the last answer, the user cancels
        if (ReadCount++ > 0 && !more) return null;
        try { return EndTogetherChecks.Read.Invoke(null, new object[] { Selection, arguments[1], arguments[0], false, false, arguments[10], "fixture", arguments[11], arguments[12] }); }
        catch (TargetInvocationException error) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.GetBaseException()).Throw(); throw; }
    }
}

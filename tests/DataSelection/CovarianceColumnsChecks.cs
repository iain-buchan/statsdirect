using System.Reflection;
using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.TemplateProcessing;
using StatsDirect.Templates;
using StatsDirect.UI;
using StatsDirect.Utilities;

// The grouped covariance selected from the worksheet, through the whole of its own selection: the grid is a stand-in that hands out one
// listed selection after another, or cancels, or changes between groups by column and by identifier. The question about Y replicates is
// blocked by the dialog guard, which answers No; Yes is given to the selection by columns directly.
internal static class CovarianceColumnsChecks
{
    const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static readonly Assembly program = typeof(CellSelection).Assembly;
    static readonly Type selector = program.GetType("StatsDirect.UI.GridSelectionProcessor");
    static readonly MethodInfo fill = selector.GetMethod("FillGroupedCovarianceParameter", flags);
    static readonly MethodInfo fromColumns = selector.GetMethod("CovarianceFromColumns", flags);
    static readonly object application = program.GetType("StatsDirect.UI.SdApplication").GetProperty("SoleInstance", flags).GetValue(null);
    static readonly SDPreferences preferences = DispatchProxy.Create<SDPreferences, CovariancePreferences>();
    static int checks, failures;
    static void Check(bool ok, string text) { checks++; if (!ok) failures++; Console.WriteLine($"{(ok ? "ok  " : "FAIL")}  covariance selection: {text}"); }

    // Two groups in separate columns. Each has a blank X and a blank Y on different rows, so that both columns hold the same number of values.
    static readonly object[] x1 = { "X1", 1.0, 2.0, null, 4.0, 5.0, 6.0 }, y1 = { "Y1", 2.0, 3.0, 5.0, 7.0, null, 12.0 };
    static readonly object[] x2 = { "X2", 1.0, 2.0, 3.0, 4.0, null, 6.0 }, y2 = { "Y2", 1.0, null, 4.0, 5.0, 6.0, 9.0 };
    const string pairs = "1,2 2,3 4,7 6,12 | 1,1 3,4 4,5 6,9";

    static CovarianceGridProxy Grid(object[][] columns, bool byIdentifier, params object[] answers)
    {
        IGrid grid = DispatchProxy.Create<IGrid, CovarianceGridProxy>();
        var proxy = (CovarianceGridProxy)(object)grid;
        proxy.Cells = new MatchedCells(columns);
        foreach (object answer in answers) proxy.Answers.Enqueue(answer);
        proxy.Preferences = preferences;
        preferences.SelectGroupsByIdentifier = byIdentifier;
        return proxy;
    }

    // The data the program acquires, or the exception that ended the selection
    static (GroupedCovarianceData data, Exception end) Select(CovarianceGridProxy grid)
    {
        using var guard = new MatchedSelectionChecks.UnexpectedDialogGuard();
        try
        {
            var processor = new TemplateProcessor((ITemplateHost)application);
            return ((GroupedCovarianceData)fill.Invoke(Activator.CreateInstance(selector, new object[] { grid }), new object[] { processor }), null);
        }
        catch (TargetInvocationException ex) { return (null, ex.InnerException); }
    }

    internal static string Pairs(GroupedCovarianceData data) => data == null ? "no data" : string.Join(" | ", Enumerable.Range(1, data.k).Select(g =>
        string.Join(" ", Enumerable.Range(1, data.nxi[g]).Where(j => data.ny[g, j] > 0).Select(j => data.xt[g, j] + "," + string.Join("/", Enumerable.Range(1, data.ny[g, j]).Select(r => data.y[g, j, r]))))));

    static void Near(double got, double expected, string label) =>
        Check(Math.Abs(got - expected) <= 1e-10 * Math.Max(1, Math.Abs(expected)), label + $" ({got:R}; R {expected:R})");

    // In R, with g, x and y the groups and the values above and d their complete rows:
    //   separate <- lm(y ~ g * x, d); common <- lm(y ~ g + x, d); groups <- lm(y ~ g, d)
    //   deviance(groups) - deviance(common); deviance(common) - deviance(separate); deviance(separate); separate$df.residual
    //   coef(lm(y ~ x, d, subset = g == "a"))[["x"]]; coef(lm(y ~ x, d, subset = g == "b"))[["x"]]
    static void MatchesR(GroupedCovarianceData data, string label)
    {
        if (data == null) { Check(false, label + ": no data to analyse"); return; }
        ParameterBag bag = new();
        bag.AddInput("gcd", data);
        bag.AddInput("mx0-prompted", RegressRpt.RptGroupedCovariancePreprocess(bag).ParameterBag["mx0"].AsDouble);
        ParameterBag o = RegressRpt.RptGroupedCovariance(bag).ParameterBag;
        Near(o["com_ssq"].AsDouble, 91.90090090090091, label + ": sum of squares for the common slope");
        Near(o["bet_ssq"].AsDouble, 1.442971328564549, label + ": sum of squares between the slopes");
        Near(o["res_ssq"].AsDouble, 1.406127770534551, label + ": residual sum of squares");
        Near(o["res_df"].AsDouble, 4, label + ": residual degrees of freedom");
        ParameterBag slope = ((System.Collections.IEnumerable)o["*slope"].AsObject).Cast<ParameterBag>().First();
        Near(slope["res1"].AsDouble, 2.033898305084746, label + ": slope of the first group");
        Near(slope["res2"].AsDouble, 1.576923076923077, label + ": slope of the second group");
    }

    static void Selected(string label, CovarianceGridProxy grid, string expected)
    {
        var (data, end) = Select(grid);
        Check(end == null && Pairs(data) == expected && grid.Answers.Count == 0, label + ": " + (end == null ? Pairs(data) : end.GetType().Name + " " + end.Message)
            + (grid.Answers.Count == 0 ? "" : $", {grid.Answers.Count} selections not asked for") + (end == null && Pairs(data) == expected ? "" : " (expected " + expected + ")"));
        if (data == null || Pairs(data) != expected) return;
        bool totals = Enumerable.Range(1, data.k).All(g => data.cx[g].Rows == data.nxi[g] && data.cx[g].Sum == Enumerable.Range(1, data.nxi[g]).Sum(j => data.xt[g, j]));
        double[] x = Enumerable.Range(1, data.k).SelectMany(g => Enumerable.Range(1, data.nxi[g]).Select(j => data.xt[g, j])).ToArray();
        double[] y = Enumerable.Range(1, data.k).SelectMany(g => Enumerable.Range(1, data.nxi[g]).SelectMany(j => Enumerable.Range(1, data.ny[g, j]).Select(r => data.y[g, j, r]))).ToArray();
        Check(totals && data.minMax.MinX == x.Min() && data.minMax.MaxX == x.Max() && data.minMax.MinY == y.Min() && data.minMax.MaxY == y.Max(),
            label + ": counts, sums and the ends of the chart's axes come from the values used");
    }

    static void Cancelled(string label, CovarianceGridProxy grid, string expectedPrompts)
    {
        var (data, end) = Select(grid);
        string prompts = string.Join(", ", grid.Prompts);
        Check(end is TemplateOperationCancelledException { ShouldShowError: false } && prompts == expectedPrompts && grid.Answers.Count == 0, label + ": "
            + (end is TemplateOperationCancelledException ? "the analysis ends" : end == null ? "the analysis went on with " + Pairs(data) : end.Message) + "; asked for " + prompts);
    }

    static object Columns(int first, int count, params int[] columns) => columns.Select(c => (c, first, count)).ToArray();

    internal static int Run()
    {
        checks = failures = 0;
        FieldInfo held = application.GetType().GetField("preferences", flags);
        object before = held.GetValue(application);
        held.SetValue(application, preferences);
        try
        {
            object[][] sheet = { x1, y1, x2, y2 };
            var whole = Grid(sheet, false, Columns(0, 7, 0, 2), Columns(0, 7, 1), Columns(0, 7, 3));
            var (data, end) = Select(whole);
            Check(end == null && Pairs(data) == pairs, "blanks on different rows of X and Y do not shift the pairs: " + (end?.Message ?? Pairs(data)));
            MatchesR(data, "separate columns");
            foreach (var (dx, dy) in new[] { (1e10, 0d), (0d, 1e10), (1e12, -1e12) })
            {
                var shifted = sheet.Select((col, k) => col.Select(v =>
                    v is double number ? (object)(number + (k % 2 == 0 ? dx : dy)) : v).ToArray()).ToArray();
                var (again, issue) = Select(Grid(shifted, false, Columns(0, 7, 0, 2), Columns(0, 7, 1), Columns(0, 7, 3)));
                Check(issue == null, "grouped covariance with shifted origins still reads the paired columns");
                MatchesR(again, $"origins shifted by {dx}, {dy}");
            }
            Selected("columns selected with their headings", Grid(sheet, false, Columns(0, 7, 0, 2), Columns(0, 7, 1), Columns(0, 7, 3)), pairs);
            Selected("columns selected without their headings", Grid(sheet, false, Columns(1, 6, 0, 2), Columns(1, 6, 1), Columns(1, 6, 3)), pairs);
            Selected("X with its heading and Y without", Grid(sheet, false, Columns(0, 7, 0, 2), Columns(1, 6, 1), Columns(1, 6, 3)), pairs);
            Selected("whole columns with blank rows below the data", Grid(sheet, false, Columns(0, 12, 0, 2), Columns(0, 12, 1), Columns(0, 12, 3)), pairs);
            object[] complete = { "Y1", 2.0, 3.0, 5.0, 7.0, 9.0, 12.0 };
            Selected("a blank in X alone leaves its row out", Grid(new[] { x1, complete, x2, y2 }, false, Columns(0, 7, 0, 2), Columns(0, 7, 1), Columns(0, 7, 3)), "1,2 2,3 4,7 5,9 6,12 | 1,1 3,4 4,5 6,9");
            Selected("a blank in Y alone leaves its row out", Grid(new[] { new object[] { "X1", 1.0, 2.0, 3.0, 4.0, 5.0, 6.0 }, y1, x2, y2 }, false, Columns(0, 7, 0, 2), Columns(0, 7, 1), Columns(0, 7, 3)), "1,2 2,3 3,5 4,7 6,12 | 1,1 3,4 4,5 6,9");
            Selected("groups of different sizes", Grid(new[] { new object[] { "X1", 1.0, 2.0, 4.0 }, new object[] { "Y1", 2.0, 3.0, 7.0 }, x2, y2 }, false, Columns(0, 7, 0, 2), Columns(0, 7, 1), Columns(0, 7, 3)), "1,2 2,3 4,7 | 1,1 3,4 4,5 6,9");
            Selected("a heading left empty above one X column", Grid(new[] { new object[] { null }.Concat(x1.Skip(1)).ToArray(), y1, x2, y2 }, false, Columns(0, 7, 0, 2), Columns(0, 7, 1), Columns(0, 7, 3)), pairs);
            Selected("a Y column with too few rows is asked for again", Grid(sheet, false, Columns(0, 7, 0, 2), Columns(1, 5, 1), Columns(0, 7, 1), Columns(0, 7, 3)), pairs);
            Selected("a Y column one row out is asked for again", Grid(sheet, false, Columns(0, 7, 0, 2), Columns(2, 6, 1), Columns(0, 7, 1), Columns(0, 7, 3)), pairs);
            object[] never = { "Y1", null, null, 5.0, null, 9.0, null };
            Selected("a Y column with no value beside an X value is asked for again", Grid(new[] { new object[] { "X1", 1.0, 2.0, null, 4.0, null, 6.0 }, never, x2, y2, new object[] { "Y1", 2.0, 3.0, 5.0, 7.0, null, 12.0 } }, false,
                Columns(0, 7, 0, 2), Columns(0, 7, 1), Columns(0, 7, 4), Columns(0, 7, 3)), pairs);
            Selected("an X column without numbers is asked for again", Grid(new[] { x1, y1, x2, y2, new object[] { "Note", "a", "b", "c", "d", "e", "f" } }, false,
                Columns(0, 7, 0, 4), Columns(0, 7, 0, 2), Columns(0, 7, 1), Columns(0, 7, 3)), pairs);

            Cancelled("Cancel at X", Grid(sheet, false, "cancel"), "PREDICTOR");
            Cancelled("Cancel at the first Y", Grid(sheet, false, Columns(0, 7, 0, 2), "cancel"), "PREDICTOR, OUTCOME");
            Cancelled("Cancel at the second Y", Grid(sheet, false, Columns(0, 7, 0, 2), Columns(0, 7, 1), "cancel"), "PREDICTOR, OUTCOME, OUTCOME");

            // the same values below one another, with the group beside them
            object[][] rows = { new object[] { "Group" }.Concat(Enumerable.Repeat((object)"a", 6)).Concat(Enumerable.Repeat((object)"b", 6)).ToArray(), x1.Concat(x2.Skip(1)).ToArray(), y1.Concat(y2.Skip(1)).ToArray() };
            var (byRow, stopped) = Select(Grid(rows, true, Columns(0, 13, 0), Columns(0, 13, 2), Columns(0, 13, 1)));
            Check(stopped == null && Pairs(byRow) == pairs, "groups by identifier give the same pairs: " + (stopped?.Message ?? Pairs(byRow)));
            MatchesR(byRow, "groups by identifier");
            Cancelled("groups by identifier: Cancel at the identifiers", Grid(rows, true, "cancel"), "IDENTIFIERS");
            Cancelled("groups by identifier: Cancel at Y", Grid(rows, true, Columns(0, 13, 0), "cancel"), "IDENTIFIERS, REPLICATES");
            Cancelled("groups by identifier: Cancel at X", Grid(rows, true, Columns(0, 13, 0), Columns(0, 13, 2), "cancel"), "IDENTIFIERS, REPLICATES, HORIZONTAL");
            Cancelled("a change to groups by column at the identifiers asks for X in columns", Grid(rows, true, "change", "cancel"), "IDENTIFIERS, PREDICTOR");
            Cancelled("a change to groups by column at Y asks for X in columns", Grid(rows, true, Columns(0, 13, 0), "change", "cancel"), "IDENTIFIERS, REPLICATES, PREDICTOR");
            Cancelled("a change to groups by identifier at X asks for the identifiers", Grid(sheet, false, "change", "cancel"), "PREDICTOR, IDENTIFIERS");

            if (fromColumns == null)
                Check(false, "the program has no CovarianceFromColumns");
            else
            {
                // one column of Y replicates for each X value: the blank X has none, and a blank replicate is left out of its level
                object[][] replicated = { new object[] { "X1", 1.0, null, 3.0 }, new object[] { "X2", 2.0, 4.0, 5.0 }, new object[] { "Y11", 2.0, null, 4.0 }, new object[] { "Y13", 6.0, 7.0, 8.0 },
                    new object[] { "Y22", 1.0, 2.0, null }, new object[] { "Y24", 3.0, 5.0, 4.0 }, new object[] { "Y25", null, 6.0, null } };
                var grid = Grid(replicated, false, Columns(0, 4, 0, 1), Columns(0, 4, 2, 3), Columns(0, 4, 4, 5, 6));
                object[] arguments = { (Func<bool?>)(() => true), null };
                var levels = (GroupedCovarianceData)fromColumns.Invoke(Activator.CreateInstance(selector, new object[] { grid }), arguments);
                Check(Pairs(levels) == "1,2/4 3,6/7/8 | 2,1/2 4,3/5/4 5,6" && levels.maxreps == 3 && !(bool)arguments[1], "Y replicates: a blank X has no level and a blank replicate is left out: " + Pairs(levels));
                var again = Grid(replicated.Append(new object[] { "Y12", null, null, null }).ToArray(), false, Columns(0, 4, 0, 1), Columns(0, 4, 2, 7), Columns(0, 4, 2, 3), Columns(0, 4, 4, 5, 6));
                GroupedCovarianceData repeated;
                using (new MatchedSelectionChecks.UnexpectedDialogGuard())
                    repeated = (GroupedCovarianceData)fromColumns.Invoke(Activator.CreateInstance(selector, new object[] { again }), new object[] { (Func<bool?>)(() => true), null });
                Check(Pairs(repeated) == Pairs(levels) && again.Answers.Count == 0, "Y replicates: a selection with an empty column is asked for again");
                object[] asked = { (Func<bool?>)(() => true), null };
                var ended = fromColumns.Invoke(Activator.CreateInstance(selector, new object[] { Grid(replicated, false, Columns(0, 4, 0, 1), Columns(0, 4, 2, 3), "cancel") }), asked);
                Check(ended == null && !(bool)asked[1], "Y replicates: Cancel at the second group gives no data");
            }
        }
        catch (Exception ex) { Check(false, "unexpected exception: " + ex); }
        finally { held.SetValue(application, before); }
        Console.WriteLine($"GROUPED COVARIANCE SELECTION: {checks} checks, {failures} failures");
        return failures;
    }
}

public class CovarianceGridProxy : MatchedGridProxy
{
    internal readonly Queue<object> Answers = new();
    internal readonly List<string> Prompts = new();
    internal SDPreferences Preferences;
    protected override object Invoke(MethodInfo method, object[] arguments)
    {
        if (method.Name == "ClearSelection") return null;
        if (method.Name != "GetCellArray") return base.Invoke(method, arguments);
        string prompt = (string)arguments[4];
        Prompts.Add(new[] { "IDENTIFIERS", "HORIZONTAL", "PREDICTOR (x", "REPLICATES", "OUTCOME" }.FirstOrDefault(prompt.Contains)?.Replace(" (x", "") ?? prompt);
        if (Answers.Count == 0) throw new InvalidOperationException("one more selection was asked for: " + prompt);
        object answer = Answers.Dequeue();
        if (answer is string action)
        {
            arguments[8] = action == "cancel"; arguments[9] = action == "change";
            if (action == "change") Preferences.SelectGroupsByIdentifier = !Preferences.SelectGroupsByIdentifier;
            return null;
        }
        Selection = Cells.Selection(((int, int, int)[])answer);
        return base.Invoke(method, arguments);
    }
}

public class CovariancePreferences : DispatchProxy
{
    bool byIdentifier;
    protected override object Invoke(MethodInfo method, object[] arguments)
    {
        switch (method.Name)
        {
            case "get_SelectGroupsByIdentifier": return byIdentifier;
            case "set_SelectGroupsByIdentifier": byIdentifier = (bool)arguments[0]; return null;
            case "get_CanDefaultConfidenceInterval": return true;
            case "get_DefaultConfidenceInterval": return 0.95;
            case "get_ShouldUseColour": return false;   // the chart of the analysis
            default: throw new InvalidOperationException("Unexpected preference in a covariance selection: " + method.Name);
        }
    }
}

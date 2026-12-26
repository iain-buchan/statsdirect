using System.Globalization;
using System.Text.RegularExpressions;
using StatsDirect.Data;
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
        Models539Verify(folder, operation + "-infinite", host.LastRun, "b <- unname(coef(fit)['Dose'])\nstopifnot(abs(b - " + dose(output.ParameterBag).ToString("R", inv) + ") < 1e-6)\n");
    }
}

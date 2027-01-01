using System.Text.Json;
using System.Text.RegularExpressions;
using StatsDirect.R;

internal static partial class Program
{
    // No residual df. The intercept has no partial r, and each slope must
    // explicitly show unavailable partial r, t and P in the right columns.
    private static bool UnavailableRegressionTests(string output, int slopes)
    {
        var rows = Regex.Matches(output, @"(?m)^.+ b(\d+) = [-+0-9.eE]+ +(\* +)?\* +P = \* *\r?$");
        return rows.Count == slopes + 1 &&
               rows.Select((row, i) => row.Groups[1].Value == i.ToString(inv) &&
                                       row.Groups[2].Success == (i > 0)).All(matches => matches);
    }

    // Check the actual generated reports. The numerical checks in the model,
    // option and worked-example suites compare their figures independently.
    private static void CheckFollowOnTables()
    {
        RRecipes.Folder = Metadata("Recipes");
        foreach (var (operation, message) in new[]
        {
            ("LogisticRegressionBootstrap", "The intervals below are Wald intervals"),
            ("Bonferroni", "See the StatsDirect report for the multiple comparisons"),
            ("CiMeanY", "See the StatsDirect report for interpolated values"),
            ("KruskalSimulateExactP", "See the StatsDirect report for the simulated exact P value"),
            ("EqualityOfVariance", "See the StatsDirect report for the equality of variance tests")
        })
        {
            using var example = JsonDocument.Parse(File.ReadAllText(Path.Combine(Metadata("Examples"), operation + ".json")));
            using var record = JsonDocument.Parse(RecordOf(example.RootElement));
            var script = RScriptWriter.Write(record.RootElement, null, null);
            string output = RunR(script.Text, Path.Combine(TemporaryRoot, "follow-on-scope", operation));
            Check(output.TrimStart().StartsWith("Parent ") && output.Contains(message),
                operation + " labels a parent replay before printing any results");
        }
        const string anova = "Source of variation  Sum of squares  DF  Mean square";
        const string coefficients = "Parameter  Coefficient  Partial r  t  P";
        const string components = "Component  Eigenvalue  Proportion  Cumulative";
        const string dropped = "Variable dropped  Alpha  Change";
        void Verify(string operation, params string[] headings)
        {
            using JsonDocument example = JsonDocument.Parse(File.ReadAllText(Path.Combine(Metadata("Examples"), operation + ".json")));
            using JsonDocument record = JsonDocument.Parse(RecordOf(example.RootElement));
            RScript script = RScriptWriter.Write(record.RootElement, null, null);
            Check(script.HasRecipe && !script.DataUnavailable, operation + " generated a report recipe");
            string[] lines = RunR(script.Text, Path.Combine(TemporaryRoot, "follow-on-tables", operation))
                .Replace("\r", "").Split('\n');
            int from = 0;
            foreach (string heading in headings)
            {
                string[] fields = heading.Split("  ");
                int index = Array.FindIndex(lines, from, line => Regex.Split(line.Trim(), " {2,}").SequenceEqual(fields));
                Check(index >= 0 && index + 1 < lines.Length, operation + " prints " + heading);
                if (index < 0 || index + 1 >= lines.Length) return;
                string header = lines[index], row = lines[index + 1];
                // Examples here use ASCII. Right-aligned fields finish immediately
                // before the two spaces separating them from the next field.
                bool aligned = row.Length == header.Length && !row.Contains('\t');
                int end = fields[0].Length;
                foreach (string field in fields.Skip(1))
                {
                    end = header.IndexOf(field, end, StringComparison.Ordinal) + field.Length;
                    if (field == "Partial r" && row.Contains("b0 = ")) continue; // No partial r for the intercept.
                    aligned &= end <= row.Length && row[end - 1] != ' ' &&
                               (end == row.Length || row.AsSpan(end).StartsWith("  "));
                }
                Check(aligned, operation + " aligns the first data row with " + heading);
                from = index + 2;
            }
        }
        Verify("LogisticRegressionModel", "Parameter  Odds Ratio  95% CI  Z Value  P (>|Z|)",
            "Parameter  Coefficient  Standard Error  Z Value  P (>|Z|)");
        Verify("ConditionalLogisticRegression", "Label  Parameter estimate  Standard error  z  P",
            "Label  Odds ratio  95% confidence interval");
        Verify("CoxHazardRatios", "Parameter  Coefficient  z  P", "Parameter  Hazard Ratio  95% CI",
            "Parameter  Coefficient  Standard Error", "Time  Survival probability  Cumulative hazard");
        Verify("MultipleLinearRegressionAnova", coefficients, anova);
        Verify("MultipleLinearRegressionBestSubset", coefficients, anova, coefficients, anova);
        Verify("PolynomialRegression", coefficients, anova);
        Verify("OneWay", anova);
        Verify("TwoWayNested", anova);
        Verify("LatinSquare", anova);
        Verify("Cronbach", components, dropped, dropped);
        Verify("PCRCovariance", components, dropped, dropped);
        Verify("KruskalWallisMulti", "Comparison  |q|  P", "Comparison  Absolute difference  Critical difference  P");
    }
}

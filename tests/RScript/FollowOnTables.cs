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
        // A change of units must not make an effect vanish or collapse its limits.
        foreach (var (operation, terms) in new (string, string[])[]
        {
            ("CoxHazardRatios", [@"^stage +9\.61\d+e-09 +3\.856\d+e-09", @"^stage +1\.000000009\d+ +1\.000000002\d+ to 1\.000000017\d+"]),
            ("LogisticRegressionModel", [@"^smoking +-6\.77\d+e-10 +2\.78\d+e-09", @"^smoking +0\.999999999\d+ +0\.999999993\d+ to 1\.000000004\d+"]),
            ("ConditionalLogisticRegression", [@"^black +1\.000000005\d+ +0\.999999993\d+ to 1\.000000017\d+"]),
            ("MultipleLinearRegressionAnova", [@"^x1 +b1 = 2\.363\d+e-07", @"^outcome = .+ \+ 2\.363\d+e-07 x1 -0\.714675 x2"]),
            ("PolynomialRegression", [@"^x +b1 = 2\.398\d+e-08", @"^x\^2 +b2 = -4\.500\d+e-20", @"^y = .+ \+2\.398\d+e-08 x -4\.500\d+e-20 x\^2"])
        })
        {
            using var example = JsonDocument.Parse(File.ReadAllText(Path.Combine(Metadata("Examples"), operation + ".json")));
            using var record = JsonDocument.Parse(RecordOf(example.RootElement));
            string script = RScriptWriter.Write(record.RootElement, null, null).Text;
            string predictor = operation == "PolynomialRegression" ? "size" : "predictors[[1]]";
            int start = script.IndexOf("sd_text <- function", StringComparison.Ordinal);
            if (operation is "LogisticRegressionModel" or "ConditionalLogisticRegression" or "MultipleLinearRegressionAnova")
            {
                // Retain the worksheet names for fitting. Escape only the displayed equation and warnings.
                const string labels = "names(predictors)[1] <- 'Dose\\tA\\nB'\n" +
                                      "predictors[['Copy\\tC\\nD']] <- predictors[[1]]\n";
                string named = RunR(script.Insert(start, labels), Path.Combine(TemporaryRoot, "multiline-report", operation));
                string[] rows = named.Replace("\r", "").Split('\n');
                if (operation == "LogisticRegressionModel")
                    Check(rows.Any(row => row.StartsWith("logit =") && row.Contains(@"Dose\tA\nB") && row.Contains("snoring")),
                        "a multiline predictor stays on the logistic equation line");
                Check(rows.Any(row => row.Contains(@"Copy\tC\nD") && row.Contains("drop")),
                    operation + " keeps the whole predictor name in the dropped-variable warning");
            }
            string scaled = script.Insert(start, $"{predictor} <- {predictor} * 1e8\n");
            string result = RunR(scaled, Path.Combine(TemporaryRoot, "scaled-report", operation));
            foreach (string term in terms)
                Check(Regex.IsMatch(result, term, RegexOptions.Multiline), operation + " retains the rescaled effect in " + term);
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
            if (operation == "LogisticRegressionModel")
                Check(lines.Any(line => Regex.IsMatch(line, @"^\(Intercept\) +n/a +n/a +-6\.253967 +P < 0\.0001")),
                    "the logistic intercept has a Wald test and no odds ratio");
            if (operation == "PolynomialRegression")
                Check(lines.Contains("Outcome (y): kwh") && lines.Contains("Predictor (x): size"),
                    "polynomial report identifies the recorded axes");
            if (operation == "MultipleLinearRegressionAnova")
                Check(lines.Any(line => line.StartsWith("outcome = ") && !line.Contains("+ -") && line.Contains("-0.")),
                    "the multiple regression equation prints a negative slope with one sign");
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

using StatsDirect.Data;
using StatsDirect.R;
using StatsDirect.Templates;

internal static partial class Program
{
    // Check the actual report script, including the text seen when the run is opened in R.
    private static void CheckPerfectFits()
    {
        RRecipes.Folder = Metadata("Recipes");
        int column = 1;
        DataFrame Sheet(params (string title, double[] values)[] columns)
        {
            DataFrame result = SheetFrame(Workbook, "Fitted", column, 1, columns);
            column += columns.Length;
            return result;
        }
        string Printed(OperationRun run, string label)
        {
            RScript script = RScriptWriter.Write(Record(run), null, null);
            Check(script.HasRecipe && !script.DataUnavailable, label + " uses the generated script");
            return RunR(script.Text, Path.Combine(TemporaryRoot, "perfect-fits", label));
        }

        // 10a. The first predictor explains the outcome exactly. The last is aliased.
        double[] series = Enumerable.Range(0, 16).Select(i => 8.0 + i * 3).ToArray();
        var (linear, _) = Run("MultipleLinearRegression", new()
        {
            ["ci"] = .95, ["calculateIntercept"] = true, ["useWeights"] = true,
            ["outcome"] = Sheet(("Y", series)),
            ["weights"] = Sheet(("W", [5, 9, 6, 10, 1, 12, 9, 9, 4, 8, 7, 5, 5, 12, 11, 3])),
            ["predictors"] = Sheet(("X", series.Reverse().ToArray()),
                ("Z", [16, 20, 17, 21, 12, 23, 20, 20, 15, 19, 18, 16, 16, 23, 22, 14]),
                ("V", [8, 11, 8, 8, 4, 12, 11, 4, 6, 4, 11, 7, 11, 5, 8, 11]),
                ("Alias", series.Select(v => v - 7).ToArray()))
        });
        string r = Printed(linear, "10a");
        Check(r.Contains("b0 = 61  t = *") && r.Contains("b1 = -1  r = *  t = *") &&
              r.Contains("b2 = 0  r = *  t = *  P = *") && r.Contains("R2 = 100%") &&
              r.Contains("Durbin-Watson test statistic = *") && !r.Contains("t value"),
              "10a no finite t statistics from rounding of a perfect weighted regression");

        // 10b. The fitted mean count is 11. Changing just one count must restore the dispersion.
        foreach (int last in new[] { 11, 12 })
        {
            var (poisson, _) = Run("PoissonRegression", new()
            {
                ["gamma"] = .95, ["intercept"] = false, ["has-exposure"] = "false", ["weights"] = true,
                ["response"] = Sheet(("Count", Enumerable.Repeat(11.0, 15).Append((double)last).ToArray())),
                ["weight"] = Sheet(("W", Enumerable.Repeat(38.0, 16).ToArray())),
                ["predictors"] = Sheet(("X", Enumerable.Repeat(76.0, 16).ToArray()))
            });
            r = Printed(poisson, "10b-" + last);
            Check(last == 11 ? r.Contains("Deviance with all covariates = 0 ") && r.Contains("Scaled Deviance goodness of fit = *")
                              : r.Contains("Deviance with all covariates = 3.138874") && !r.Contains("Scaled Deviance goodness of fit = *"),
                  "10b Poisson scaled deviance with last count " + last);
        }

        // 10c. A change in one reading restores the finite variance ratio.
        foreach (int last in new[] { 4, 5 })
        {
            var (oneWay, _) = Run("OneWay", new() { ["data"] = Sheet(("A", [3, 3]), ("B", [4, last])) });
            r = Printed(oneWay, "10c-" + last);
            Check(last == 4 ? r.Contains("Within Groups 0 2 0") && r.Contains("F (variance ratio) = Infinity")
                            : r.Contains("Within Groups 0.5 2 0.25") && r.Contains("F (variance ratio) = 9 "),
                  "10c one-way analysis with final reading " + last);
        }

        // 10d. There is no corrected variation for the predictor to explain.
        var (flat, _) = Run("MultipleLinearRegression", new()
        {
            ["ci"] = .95, ["calculateIntercept"] = true, ["useWeights"] = true,
            ["outcome"] = Sheet(("Y", Enumerable.Repeat(.3, 16).ToArray())),
            ["weights"] = Sheet(("W", Enumerable.Repeat(3.0, 16).ToArray())),
            ["predictors"] = Sheet(("X", Enumerable.Range(1, 16).Select(i => i / 5.0).ToArray()))
        });
        r = Printed(flat, "10d");
        Check(r.Contains("Multiple correlation coefficient (R) = *") && r.Contains("R2 = *%") &&
              r.Contains("Ra2 = *%") && r.Contains("F = *") && r.Contains("Root MSE = 0"),
              "10d multiple R is undefined when the outcome is constant");
    }
}

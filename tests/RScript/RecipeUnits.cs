internal static partial class Program
{
    /// <summary>
    /// The R code gives the same answers in other units and from other origins, as the program does. Each of these R files, which stand beside the checks of
    /// the same analyses in the program, runs a recipe on data with a large number added or in a very large or small unit, and fails if an answer changes.
    /// </summary>
    private static void CheckRecipeUnits()
    {
        string recipes = Metadata("Recipes").Replace('\\', '/').TrimEnd('/') + "/recipes", tests = Path.GetFullPath(Path.Combine(Metadata("Examples"), "..", ".."));
        Parallel.ForEach(new[] { ("DataSelection/CovarianceScale.R", "/grouped-covariance.R"), ("Crosstabs/ScoreStability.R", "/crosstabs-cmh.R"), ("Nonparametric/GiniScale.R", "/gini.R"),
            ("Agreement/UniversalScale.R", "/universal-agreement.R"), ("RegressionUnits/regression.R", "") }, new ParallelOptions { MaxDegreeOfParallelism = 3 }, file =>
        {
            string output = RunR($"commandArgs <- function(trailingOnly = FALSE) \"{recipes}{file.Item2}\"\n" + File.ReadAllText(Path.Combine(tests, file.Item1)) + "\ncat('UNITS_OK\\n')\n",
                Path.Combine(TemporaryRoot, "units-" + Path.GetFileNameWithoutExtension(file.Item1)));
            lock (inv) Check(output.TrimEnd().EndsWith("UNITS_OK", StringComparison.Ordinal), $"tests/{file.Item1}: the R code gives the same answers in other units and from other origins");
        });
    }
}

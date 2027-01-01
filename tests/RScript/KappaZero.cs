using StatsDirect.R;

internal static partial class Program
{
    private static void CheckKappaZero(string folder)
    {
        RRecipes.Folder = Metadata("Recipes");
        foreach (bool screen in new[] { false, true })
        foreach (bool fixedWeight in new[] { true, false })
        {
            // The third column is empty. The first two weights depend on the second rater alone.
            var weights = fixedWeight
                ? SheetFrame(Workbook, "Weights", 0, 0, ("A", [4, 4, 4]), ("B", [8, 8, 8]), ("C", [2, 3, 1]))
                : SheetFrame(Workbook, "Weights", 0, 0, ("A", [1, 0, 0]), ("B", [0, 1, 0]), ("C", [0, 0, 1]));
            var pairs = new RecordCells(new object[] { "First", "A", "B", "C", "B", "A", "A", "A" },
                new object[] { "Second", "A", "B", "B", "B", "B", "B", "B" });
            var (run, _) = screen
                ? Run("KappaScreen", new()
                {
                    ["responsesCrosstab"] = SheetFrame(Workbook, "Ratings", 0, 0, ("A", [1, 0, 0]), ("B", [3, 2, 1]), ("C", [0, 0, 0])),
                    ["ci"] = .95, ["method"] = "3", ["weights"] = weights, ["doExactP"] = false
                })
                : Run("Kappa", new() { ["responses"] = Select539(pairs, 8, 0, 1), ["ci"] = .95, ["method"] = "3", ["weights"] = weights });
            string label = (screen ? "table" : "responses") + (fixedWeight ? "-fixed" : "-identity");
            string output = Replay539(run, fixedWeight
                ? "stopifnot(kappaw == 0, sew == 0, is.na(se0w))"
                : "stopifnot(abs(kappaw - 5/33) < 1e-14, abs(se0w - se0) < 1e-14, abs(sew - se) < 1e-14, sew > 0)",
                Path.Combine(folder, label), setup: "options(warn=2)\n");
            if (fixedWeight)
                Check(output.Contains("Kappa = 0 (se_0 = *, se = 0)") && output.Contains("95% confidence interval for kappa = 0 to 0")
                    && output.Contains("z (for kw = 0) = *   P = *"), label + " has a zero interval and no test of weighted agreement");
        }
    }
}

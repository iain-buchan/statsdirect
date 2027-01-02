using System.Text.Json.Nodes;
using StatsDirect.R;
using StatsDirect.Templates;
using StatsDirect.Utilities;

internal static partial class Program
{
    private static void CheckRegressionReplay()
    {
        RRecipes.Folder = Metadata("Recipes");
        string folder = Path.Combine(TemporaryRoot, "regression-replay");
        Directory.CreateDirectory(folder);
        double[] y = { 2.1, 3.9, 6.2, 7.8, 10.1, 12.2, 13.8, 16.1 };
        double[] a = { 1.1, 2.3, 3.2, 4.4, 5.1, 6.3, 7.2, 8.4 };
        double[] b = { 3.5, 5.2, 1.1, 4.7, 2.3, 6.6, 1.8, 3.4 };
        const string dw = "sum(diff(residuals(fit))^2)/sum(residuals(fit)^2)";

        // Independent least squares on the integer tenths gives F, regression and residual df,
        // residual sum of squares and Durbin-Watson in worksheet order.
        double[] full = { 762.5128954015131, 2, 5, .5483404299738429, 2.40795911973346 };
        double[] reduced = { 1499.1659088809736, 1, 6, .6688764302059506, 3.145032740251565 };
        string Fit(double[] reference) => Models539Equal("summary(fit)$fstatistic, sum(residuals(fit)^2), " + dw, reference, 1e-10);

        OperationRun Anova(string label, ParameterBag model, double[] reference)
        {
            var (run, output) = Run("MultipleLinearRegressionAnova", new() { ["ci"] = .95 }, model);
            double[] actual = new[] { "f", "reg_df", "res_df", "res_sum", "dw" }.Select(key => Models539Number(output.ParameterBag, key)).ToArray();
            Check(actual.Zip(reference).All(pair => Close(pair.First, pair.Second, 1e-10)), label + " retains the right native model");
            Models539Verify(folder, label, run, Fit(reference));
            return run;
        }

        ParameterBag SelectModel(string label, ParameterBag parent, bool[] forced, bool[] candidates, bool[] chosen, double cp)
        {
            var (run, output) = Run("MultipleLinearRegressionBestSubset", new()
            {
                ["selectedPredictors"] = forced, ["selector"] = "minimumMallows"
            }, parent);
            ParameterBag selected = output.ParameterBag;
            Check(!ReferenceEquals(parent["context"].AsObject, selected["context"].AsObject)
                && ((bool[])selected["subsetCandidates"].AsObject).SequenceEqual(candidates)
                && ((bool[])selected["subsetSelection"].AsObject).SequenceEqual(chosen),
                label + " retains predictor positions in a separate context");
            Check(Close(Models539Number(selected, "cp"), cp, 1e-10), label + " uses the candidate model's residual mean square");
            Models539Verify(folder, label, run, Models539Equal("best$cp, best$f", new[] { cp, reduced[0] }, 1e-10));
            return selected;
        }

        // Repeat with A second, required, and indistinguishable by title from B.
        foreach (bool reversed in new[] { false, true })
        {
            string label = reversed ? "required-second" : "minimum-cp";
            var sheet = reversed ? Models539Sheet(("Y", y), ("Same", b), ("Same", a)) : Models539Sheet(("Y", y), ("A", a), ("B", b));
            var (_, original) = Models539Linear(sheet, 0, -1, new[] { 1, 2 }, true);
            bool[] onlyA = { !reversed, reversed };
            var selected = SelectModel(label, original, new[] { false, reversed }, new[] { true, true }, onlyA, 2.0990982393716395);
            var nested = SelectModel(label + "-nested", selected, new[] { true }, onlyA, onlyA, 2);
            Anova(label + "-nested-anova", nested, reduced);
            var selectedAnova = Anova(label + "-anova", selected, reduced);
            var (residualRun, residualOutput) = Run("MultipleLinearRegressionResiduals", new() { ["options"] = new Dictionary<string, bool>() }, selected);
            var rows = Models539Block(residualOutput.ParameterBag, "yfit");
            Check(rows.Count == y.Length, label + " returns one residual per observation");
            Models539Verify(folder, label + "-residuals", residualRun, Fit(reduced)
                + Models539Equal("residuals(fit)", rows.Select(row => Models539Number(row, "res")), 1e-10)
                + Models539Equal("fitted(fit)", rows.Select(row => Models539Number(row, "fit_y")), 1e-10));
            Anova(label + "-original", original, full);

            // Earlier first selections recorded the required positions and criterion but no masks.
            JsonNode legacy = JsonNode.Parse(selectedAnova.Record);
            var parameters = legacy["parameters"].AsObject();
            Check(parameters.Remove("subsetCandidates") && parameters.Remove("subsetSelection"), label + " records both masks for follow-ons");
            selectedAnova.Record = legacy.ToJsonString();
            Models539Verify(folder, label + "-legacy", selectedAnova, Fit(reduced));
        }

        // The two observations at X=8 have different outcomes. Reverse only those two.
        // Exact projection on 1, X, X^2 gives the same RSS but different successive differences.
        double[] x = Enumerable.Range(1, 18).Select(i => (double)i).ToArray();
        x[8] = 8;
        double[] response = { 2, 0, 2, 4, 6, 4, 2, 3, 10, 11, 8, 5, 8, 13, 10, 10, 12, 12 };
        foreach (bool reverseTie in new[] { false, true })
        {
            if (reverseTie) (response[7], response[8]) = (response[8], response[7]);
            var sheet = Models539Sheet(("X", x), ("Y", response));
            var (_, polynomial) = Run("PolynomialRegression", new()
            {
                ["degree"] = "2", ["x"] = Models539Select(sheet, 0), ["y"] = Models539Select(sheet, 1)
            });
            var (run, anova) = Run("MultipleLinearRegressionAnova", new() { ["ci"] = .95 }, polynomial.ParameterBag);
            double expected = reverseTie ? 2.836890864480196 : 1.684742166047153;
            string label = reverseTie ? "polynomial-tie-reversed" : "polynomial-tie";
            Check(Close(Models539Number(anova.ParameterBag, "dw"), expected, 1e-10), label + " preserves tied order for Durbin-Watson");
            Models539Verify(folder, label, run, Models539Equal(dw, new[] { expected }, 1e-10));
        }

        var linear = Models539Sheet(("X", a), ("Y", y));
        var (_, parent) = Run("LinearizedEstimates", new() { ["model"] = "0", ["x"] = Models539Select(linear, 0), ["y"] = Models539Select(linear, 1) });
        var (interpolation, _) = Run("LinearizedEstimateInterpolation", new() { ["newx"] = 2.5 }, parent.ParameterBag);
        string replay = Models539Verify(folder, "interpolation", interpolation,
            Models539Equal("linearized_result", new[] { "a", "b", "r", "ste" }.Select(k => Models539Number(parent.ParameterBag, k))));
        Check(replay.Contains("Parent regression only. See the StatsDirect report for interpolated values"), "interpolation identifies the scope of the replay");
    }
}

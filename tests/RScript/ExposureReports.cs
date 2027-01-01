using StatsDirect.Builtins;
using StatsDirect.Numerics;
using StatsDirect.R;
using StatsDirect.Templates;
using StatsDirect.Utilities;

internal static partial class Program
{
    static void CheckExposureReports()
    {
        RRecipes.Folder = Metadata("Recipes");
        string folder = Path.Combine(TemporaryRoot, "exposure-reports");
        Directory.CreateDirectory(folder);
        static (OperationRun run, ParameterBag result) Fit(double[] y, double[] t, double[] x)
        {
            var sheet = Models539Sheet(("Events", y), ("Time", t), ("Dose", x));
            var (run, output) = Run("PoissonRegression", new()
            {
                ["response"] = Models539Select(sheet, 0), ["exposure"] = Models539Select(sheet, 1),
                ["predictors"] = Models539Select(sheet, 2), ["weight"] = null, ["gamma"] = .95,
                ["grouping"] = "individual", ["intercept"] = false, ["weights"] = false, ["has-exposure"] = "true"
            });
            return (run, output.ParameterBag);
        }

        // The first observation has a fixed mean. The other three give the
        // exact slope and SE independently of that exposure or row order.
        foreach (bool reverse in new[] { false, true })
        foreach (bool large in new[] { false, true })
        {
            double[] y = large ? new double[] { 1, 23, 1, 1 } : new double[] { 1, 1, 1, 1 };
            double[] t = large ? new double[] { 1e32, 30, 1, 1 } : new double[] { 1e8, 7, 1, 1 };
            double[] x = { 0, 1, 1, 1 };
            if (reverse) { Array.Reverse(y); Array.Reverse(t); Array.Reverse(x); }
            var (run, result) = Fit(y, t, x);
            var model = Run("PoissonRegressionModel", new(), result).output.ParameterBag;
            var term = Models539Block(model, "unscaled").Single();
            double coefficient = large ? Math.Log(25.0 / 32) : -Math.Log(3);
            double se = large ? .2 : 1 / Math.Sqrt(3);
            string label = $"fixed-{large}-{reverse}";
            Check(Close(Models539Number(term, "coef"), coefficient, 1e-8) && Close(Models539Number(term, "err"), se, 1e-8)
                  && Math.Abs(Models539Number(term, "coef") / Models539Number(term, "err")) < 1.96, label + " preserves a nonsignificant slope");
            // R's glm implementation can vary. An inaccurate fit or a stale
            // standard error must never be printed as reliable.
            string text = Models539Verify(folder, label, run, $"""
                expected <- {coefficient.ToString("R", inv)}
                expected_se <- {se.ToString("R", inv)}
                accurate <- abs(coef(fit)[1] - expected) < 1e-6 && abs(summary(fit)$coefficients[1,2]/expected_se - 1) < 1e-4
                stopifnot(accurate || !is.null(sd_caution))
                if (!accurate) cat("NEEDS_CAUTION\n")
                """);
            Check(!text.Contains("NEEDS_CAUTION") || text.Contains("Do not rely on these R results"), label + " warns on unreliable R inference");
        }

        // A high predictor on a zero-count row drives its expected count
        // below the range of a double. The remaining observations still
        // give a finite rate of 6/60 and a Pearson statistic of one.
        foreach (double last in new[] { 305.0, 310.0, 450.0 })
        {
            var (_, zero) = Fit(new double[] { 1, 2, 3, 0 }, new double[] { 20, 20, 20, 1 }, new double[] { 1, 1, 1, last });
            var model = Run("PoissonRegressionModel", new(), zero).output.ParameterBag;
            var diagnostic = Run("PoissonRegressionFitToReport", new(), zero).output.ParameterBag;
            double count = Models539Number(Models539Block(diagnostic, "events").Last(), "fit");
            Check(Close(Models539Number(Models539Block(model, "unscaled").Single(), "coef"), -Math.Log(10), 1e-8)
                  && Close(Models539Number(model, "x2_pearson"), 1, 1e-8)
                  && Close(Models539Number(model, "ll"), 6 * Math.Log(2) - 6 - Math.Log(12), 1e-8),
                  $"zero-event row at {last} preserves the fitted rate, likelihood and goodness of fit");
            var tail = Models539Block(diagnostic, "pearson").Last();
            Check((last == 450 ? count == 0 : Math.Abs(count / Math.Pow(10, -last) - 1) < 1e-6)
                  && Models539Number(tail, "res") == count && double.IsFinite(Models539Number(tail, "sres"))
                  && Math.Abs(Models539Number(tail, "sres")) < 1e-145,
                  $"zero-event row at {last} retains representable tiny means and finite residuals");
        }

        var ones = Enumerable.Repeat(1.0, 4).ToArray();
        var (_, overflow) = Fit(ones, Enumerable.Repeat(Math.Exp(500), 4).ToArray(), new double[] { 1, 1, 1, -1 });
        var report = Run("PoissonRegressionFitToReport", new(), overflow).output.ParameterBag;
        var terms = Models539Block(report, "pearson");
        Check(terms.Count == 4 && terms.All(row => double.IsFinite(Models539Number(row, "res")) && Models539Number(row, "res") > 1e216),
            "Pearson contributions stay finite even when squaring the count would overflow");

        var (_, unstable) = Fit(ones, new double[] { 1, 1e150, 1, 1 }, new double[] { 0, 1, 1, 1 });
        Check(unstable.ContainsKey("poissonFitWarning"), "iteration limit is recorded");
        var failedSlope = Models539Block(unstable, "pred").Single();
        Check(new[] { "res", "irr", "lci", "uci", "p", "z" }.All(key => Models539Number(failedSlope, key) == Constant.MISSING),
            "unconverged fit does not present the final iterate as an estimate or a Wald test");
        foreach (string operation in new[] { "PoissonRegressionModel", "PoissonRegressionFitToReport" })
        {
            var follow = Run(operation, new(), unstable).output.ParameterBag;
            Check(Models539Block(follow, "poissonWarnings").Single()["warning"].AsString.Contains("converge"),
                operation + " retains the fit warning");
        }
        bool blocked = false;
        try { Regress.GridPoissonRegressionFit(unstable); }
        catch (TemplateOperationCancelledException error) { blocked = error.Message.Contains("not saved"); }
        Check(blocked, "unconverged fitted counts and residuals cannot be saved as observations");
    }
}

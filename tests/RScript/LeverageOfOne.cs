using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.R;
using StatsDirect.Templates;

internal static partial class Program
{
    /// <summary>
    /// A record that alone has a category is fitted exactly, whatever its value is: its leverage is 1. It has no standardised residual and no figure that
    /// comes from the fit without it, and rounding must not make one. The figures of the other records are R's.
    /// </summary>
    private static void CheckLeverageOfOne(Func<string, Dictionary<string, object>> defaults, Func<double?[][], DataFrame> rows)
    {
        RRecipes.Folder = Metadata("Recipes");
        double?[] outcome = { 4.1, 5.3, 6.2, 6.9, 8.4, 8.8, 10.1, 11.5, 11.9, 13.2, 14.6, 21.7 }, lone = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1 }, counts = { 2, 3, 6, 7, 8, 9, 10, 12, 15, 14, 19, 4 },
            trials = { 20, 22, 25, 24, 21, 26, 23, 27, 25, 24, 28, 20 };
        double[] shape = { 1, 4, 2, 6, 3, 9, 7, 5, 12, 8, 11, 10 };
        string R(IEnumerable<double?> values) => "c(" + string.Join(", ", values.Select(v => v.Value.ToString("R", inv))) + ")";
        double[][] Listed(ParameterBag output, string list, params string[] names) => names.Select(n => output[list].AsParameterBagList.Select(b => b[n].AsDouble).ToArray()).ToArray();
        foreach ((string scale, Func<double, double> at) in new (string, Func<double, double>)[] { ("small whole numbers", v => v), ("years", v => 2010 + v), ("large numbers", v => 1e6 + 137.3 * v), ("dates as numbers", v => 20260000 + 100 * v), ("small numbers", v => 1e-5 * v) })
        {
            double?[] x = shape.Select(v => (double?)at(v)).ToArray();
            Dictionary<string, object> asked = defaults("MultipleLinearRegression");
            asked["outcome"] = rows(new[] { outcome }); asked["predictors"] = rows(new[] { x, lone }); asked["calculateIntercept"] = true; asked["useWeights"] = false;
            ParameterBag residuals = Run("MultipleLinearRegressionResiduals", defaults("MultipleLinearRegressionResiduals"), Run("MultipleLinearRegression", asked).output.ParameterBag).output.ParameterBag;
            double[][] linear = Listed(residuals, "*studentised", "stu", "cook").Concat(Listed(residuals, "*jackknife", "jack", "dfit")).ToArray();
            string marks = string.Concat(new[] { ("*studentised", "index_star"), ("*studentised", "hi_star"), ("*jackknife", "index_star"), ("*jackknife", "jack_star") }.Select(m => residuals[m.Item1].AsParameterBagList.Last()[m.Item2].AsString));

            asked = defaults("PoissonRegression"); asked["has-exposure"] = "false"; asked["response"] = rows(new[] { counts }); asked["predictors"] = rows(new[] { x, lone });
            double[][] poisson = Listed(Run("PoissonRegressionFitToReport", defaults("PoissonRegressionFitToReport"), Run("PoissonRegression", asked).output.ParameterBag).output.ParameterBag, "*pearson", "sres", "lev");

            asked = defaults("LogisticRegression"); asked["grouping"] = "grouped"; asked["weights"] = false; asked["total"] = rows(new[] { trials }); asked["response"] = rows(new[] { counts }); asked["predictors"] = rows(new[] { x, lone });
            Dictionary<string, object> grouped = defaults("LogisticRegressionFitToReport"); grouped["row_type"] = "grouped";
            double[][] logistic = Listed(Run("LogisticRegressionFitToReport", grouped, Run("LogisticRegression", asked).output.ParameterBag).output.ParameterBag["*grouped"].AsParameterBagList.Single(), "*predictorValues", "spres", "deltac", "deltabar", "deltadev", "deltachi", "lev");
            Console.WriteLine($"      {scale}: 1 - leverage of the lone record: linear {1 - Listed(residuals, "*studentised", "hi")[0][^1]:G3}, Poisson {1 - poisson[1][^1]:G3}, logistic {1 - logistic[5][^1]:G3}");

            string output = RunR($$"""
                y <- {{R(outcome)}}; x <- {{R(x)}}; lone <- {{R(lone)}}; counts <- {{R(counts)}}; trials <- {{R(trials)}}
                show <- function(name, v) cat(name, ": ", paste(ifelse(is.finite(v), format(v, digits = 17, trim = TRUE), "none"), collapse = " "), "\n", sep = "")
                fit <- lm(y ~ x + lone); show("stu", rstandard(fit)); show("cook", cooks.distance(fit)); show("jack", rstudent(fit)); show("dfit", dffits(fit))
                control <- glm.control(epsilon = 1e-14, maxit = 100)
                std <- function(fit) { h <- hatvalues(fit); h[h > 1 - 1e-10] <- 1; list(h = h, p = residuals(fit, "pearson"), d = residuals(fit, "deviance")) }
                f <- std(glm(counts ~ x + lone, poisson, control = control)); show("sres", ifelse(f$h == 1, NaN, f$p / sqrt(1 - f$h)))
                f <- std(glm(cbind(counts, trials - counts) ~ x + lone, binomial, control = control)); o <- function(v) ifelse(f$h == 1, NaN, v); bar <- f$p^2 * f$h / (1 - f$h)
                show("spres", o(f$p / sqrt(1 - f$h))); show("deltac", o(bar)); show("deltabar", o(bar / (1 - f$h))); show("deltadev", o(f$d^2 + bar)); show("deltachi", o(bar / f$h))
                fit <- glm(cbind(counts, trials - counts) ~ x + lone, binomial)
                # The preceding fit has converged. The application writer normally supplies this flag.
                stopifnot(fit$converged)
                sd_unstable <- FALSE

                """ + RRecipes.Recipe("logistic-regression-diagnostic-plots.R") + "\nd <- cbind(delta_beta, delta_beta_std, delta_deviance, delta_chi_square)\ncat('ALONE', all(is.na(d[12, ])), all(is.finite(d[-12, ])), '\\n')\n",
                Path.Combine(TemporaryRoot, "leverage-" + scale.Replace(' ', '-')));
            Check(output.Contains("ALONE TRUE TRUE", StringComparison.Ordinal), $"a record that alone has a category, {scale}: the R code of the diagnostic plots leaves out that record alone");
            double[] FromR(string name) => output.Split('\n').Single(l => l.StartsWith(name + ": ", StringComparison.Ordinal))[(name.Length + 2)..].Trim().Split(' ').Select(v => v == "none" ? Constant.MISSING : double.Parse(v, inv)).ToArray();
            string[] names = { "stu", "cook", "jack", "dfit", "sres", "spres", "deltac", "deltabar", "deltadev", "deltachi" };
            double[][] mine = linear.Append(poisson[0]).Concat(logistic.Take(5)).ToArray();
            string differs = string.Join("; ", names.Select((n, k) => (n, k)).Where(p => { double[] r = FromR(p.n); return r.Length != 12 || r[^1] != Constant.MISSING || mine[p.k][^1] != Constant.MISSING || !Enumerable.Range(0, 11).All(i => Close(mine[p.k][i], r[i], 1e-5)); })
                .Select(p => p.n + " " + string.Join(" ", mine[p.k].Select(v => v == Constant.MISSING ? "none" : v.ToString("G6", inv))) + " | R " + string.Join(" ", FromR(p.n).Select(v => v == Constant.MISSING ? "none" : v.ToString("G6", inv)))));
            Check(differs == "" && marks == "", $"a record that alone has a category, {scale}: no residual that needs the fit without it, and no mark; the other records have R's figures, in linear, Poisson and logistic regression" + (differs == "" ? "" : ": " + differs));
        }
    }
}

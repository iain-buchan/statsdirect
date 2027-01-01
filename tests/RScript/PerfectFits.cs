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
        string Printed(OperationRun run, string label, string assertions = "")
        {
            RScript script = RScriptWriter.Write(Record(run), null, null);
            Check(script.HasRecipe && !script.DataUnavailable, label + " uses the generated script");
            return RunR(script.Text + "\n" + assertions, Path.Combine(TemporaryRoot, "perfect-fits", label));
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
        static string Unpad(string report) => System.Text.RegularExpressions.Regex.Replace(report, " +", " ");
        Check(Unpad(r).Contains("b0 = 61 * P < 0.0001") && Unpad(r).Contains("b1 = -1 * * P < 0.0001") &&
              Unpad(r).Contains("b2 = 0 * * P = *") && r.Contains("R2 = 100%") &&
              r.Contains("Durbin-Watson test statistic = *") && !r.Contains("t value"),
              "10a no finite t statistics from rounding of a perfect weighted regression");

        // 10b. The fitted mean count is 11. Changing just one count must restore the dispersion.
        foreach (int last in new[] { 11, 12 })
        {
            var (_, poissonResult) = Run("PoissonRegression", new()
            {
                ["gamma"] = .95, ["intercept"] = false, ["has-exposure"] = "false", ["weights"] = true,
                ["response"] = Sheet(("Count", Enumerable.Repeat(11.0, 15).Append((double)last).ToArray())),
                ["weight"] = Sheet(("W", Enumerable.Repeat(38.0, 16).ToArray())),
                ["predictors"] = Sheet(("X", Enumerable.Repeat(76.0, 16).ToArray()))
            });
            var (poisson, _) = Run("PoissonRegressionModel", new(), poissonResult.ParameterBag);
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
            Check(last == 4 ? Unpad(r).Contains("Within Groups 0 2 0") && r.Contains("F (variance ratio) = Infinity")
                            : Unpad(r).Contains("Within Groups 0.5 2 0.25") && r.Contains("F (variance ratio) = 9 "),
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

        // Four unit changes per group. The difference is 1/8, SS between = 1/2,
        // SS within = 15/2. Check the estimates and the selected data as well as P.
        foreach (double level in new[] { 1e14, -1e14 })
        {
            double[] up = Enumerable.Range(0, 64).Select(i => level + (i < 4 ? 1 : 0)).ToArray();
            double[] down = Enumerable.Range(0, 64).Select(i => level - (i < 4 ? 1 : 0)).ToArray();
            double[] flatGroup = Enumerable.Repeat(level, 64).ToArray();
            string sign = level > 0 ? "positive" : "negative";
            string reference = $$"""
                base_value <- {{level.ToString("R", inv)}}
                w <- c(rep(1, 4), rep(0, 60))
                near <- function(x,y) max(abs(x-y)) < 1e-12
                p <- .00442696005570184
                """ + "\n";
            var (unpaired, _) = Run("TUnpaired", new() { ["data"] = Sheet(("Up", up), ("Down", down)), ["gamma"] = .95 });
            r = Printed(unpaired, "10e-" + sign, reference + """
                stopifnot(all(high == base_value + w), all(low == base_value - w), delta == .125)
                for (result in list(equal, unequal))
                  stopifnot(near(result$p.value,p), all(result$estimate == base_value + c(.0625,-.0625)),
                            near(result$conf.int, .125 + c(-1,1) * qt(.975,126) * sqrt(7.5 / 126 / 32)))
                """);
            Check(r.Contains("Mean of Up = ") && r.Contains("Mean of Down = ") && r.Contains("Welch Two Sample t-test"),
                $"10e unpaired t tests at {level}");

            foreach (bool reverse in new[] { false, true })
            {
                var (oneWay, _) = Run("OneWay", new() { ["data"] = Sheet(("A", reverse ? down : up), ("B", reverse ? up : down)) });
                r = Printed(oneWay, "10f-" + sign + reverse, reference + $$"""
                    stopifnot(all(worms == base_value + {{(reverse ? "-1" : "1")}} * c(w,-w)),
                              all(model.response(model.frame(fit)) == worms), near(a$"Sum Sq",c(.5,7.5)),
                              near(a$"F value"[1],8.4), near(a$"Pr(>F)"[1],p))
                    """);
                Check(r.Contains("F (variance ratio) = 8.4 ") && Unpad(r).Contains("Within Groups 7.5 126 "),
                    $"10f one way ANOVA at {level}, reverse {reverse}");
            }

            for (int sequence = 0; sequence < 3; sequence++)
            {
                var (cross, _) = Run("Crossover", new()
                {
                    ["gamma"] = .95, ["group1drug"] = Sheet(("Drug 1", up)), ["group1placebo"] = Sheet(("Placebo 1", flatGroup)),
                    ["group2drug"] = Sheet(("Drug 2", sequence == 0 ? up : flatGroup)),
                    ["group2placebo"] = Sheet(("Placebo 2", sequence == 0 ? flatGroup : sequence == 1 ? up : down)),
                    ["group1baseline"] = null, ["group2baseline"] = null
                });
                r = Printed(cross, "10g-" + sign + sequence, reference + $$"""
                    b <- {{(sequence == 2 ? "-1" : "1")}}
                    stopifnot(all(drug1 == base_value + w), all(placebo1 == base_value),
                              all((drug2 - base_value) + (placebo2 - base_value) == b * w),
                              all(r$estimate == 2 * base_value + .0625 * c(1,b)),
                              near(r$p.value, if (b < 0) p else 1))
                    """);
                Check(r.Contains(sequence == 1 ? "effect magnitude = 0 " : "effect magnitude = 0.0625 ") &&
                      r.Contains(sequence == 2 ? "sum 1 - sum 2 = 0.125 " : "sum 1 - sum 2 = 0 "),
                    $"10g crossover at {level}, sequence {sequence}");
            }

            // Separation can exceed sqrt(eps) times the baseline while
            // each group's spread is small enough to trigger t.test's guard.
            double[] distant = up.Select(z => z + 2e6).ToArray();
            var (twoLevels, _) = Run("TUnpaired", new() { ["data"] = Sheet(("Up", up), ("Distant", distant)), ["gamma"] = .95 });
            Printed(twoLevels, "10j-t-" + sign, reference + """
                stopifnot(delta == -2e6, all(high == base_value + w), all(low == base_value + 2e6 + w))
                for (result in list(equal, unequal))
                  stopifnot(near(result$stderr, sqrt(7.5 / 126 / 32)), result$statistic < -4e7,
                            all(result$estimate == base_value + c(.0625, 2e6 + .0625)))
                """);
            var (levels, _) = Run("OneWay", new() { ["data"] = Sheet(("Up", up), ("Distant", distant)) });
            string table = Printed(levels, "10j-f-" + sign, reference + """
                stopifnot(abs(a$"Sum Sq"[2] - 7.5) < 1e-6, all(model.response(model.frame(fit)) == worms))
                """);
            string[] within = table.Split('\n').Single(s => s.TrimStart().StartsWith("Residuals ", StringComparison.Ordinal))
                .Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            Check(Math.Abs(double.Parse(within[2], inv) - 7.5) < .0001 &&
                  Math.Abs(double.Parse(within[3], inv) - 7.5 / 126) < .00001,
                  $"10j printed one-way ANOVA preserves the within-group sum and mean squares at {level}");
            var (interaction, _) = Run("Crossover", new()
            {
                ["gamma"] = .95, ["group1drug"] = Sheet(("Drug 1", up)), ["group1placebo"] = Sheet(("Placebo 1", flatGroup)),
                ["group2drug"] = Sheet(("Drug 2", distant)), ["group2placebo"] = Sheet(("Placebo 2", Enumerable.Repeat(level + 2e6, 64).ToArray())),
                ["group1baseline"] = null, ["group2baseline"] = null
            });
            Printed(interaction, "10j-cross-" + sign, reference + """
                stopifnot(near(r$stderr, sqrt(7.5 / 126 / 32)), r$statistic < -9e7,
                          all(r$estimate == 2 * base_value + c(.0625,4e6 + .0625)))
                """);

            double[] left = Enumerable.Range(0, 64).Select(i => level + (i % 2 == 0 ? -1 : 1)).ToArray();
            double[] right = Enumerable.Range(0, 64).Select(i => level + (i % 2 == 0 ? -1 : i < 12 ? 2 : 1)).ToArray();
            var (shifted, _) = Run("OneWay", new() { ["data"] = Sheet(("L", left), ("M", right)) });
            Printed(shifted, "10h-" + sign, reference + """
                stopifnot(near(a$"F value"[1], oneway.test((worms-base_value) ~ group, var.equal=TRUE)$statistic))
                distances <- unlist(lapply(groups, function(v) abs(v-median(v))))
                w50 <- oneway.test(distances ~ group, var.equal=TRUE)
                stopifnot(near(w50$statistic,189/29), near(w50$p.value,.0118763982874492))
                """);
        }

        // A perturbation of the fifth response leaves (1 - leverage[5]) times
        // its square as RSS. The exact leverages here are 17/165 and 37/165.
        double[] x = Enumerable.Range(1, 10).Select(i => (double)i).ToArray();
        // Keep the same response and express the predictor in larger units.
        // The slope may not be an exactly representable binary fraction.
        foreach (double unit in new[] { Math.ScaleB(1, 30), 3e9, 1e15 })
        {
            double[] scaled = x.Select(v => v * unit).ToArray();
            double[] perturbed = x.Select(v => 1e14 * v + (v == 5 ? .5 : 0)).ToArray();
            var (line, _) = Run("MultipleLinearRegression", new()
            {
                ["ci"] = .95, ["calculateIntercept"] = true, ["useWeights"] = false,
                ["outcome"] = Sheet(("Y", perturbed)), ["predictors"] = Sheet(("X", scaled))
            });
            var (curve, _) = Run("PolynomialRegression", new() { ["x"] = Sheet(("X", scaled)), ["y"] = Sheet(("Y", perturbed)), ["degree"] = "2" });
            string output = Printed(line, $"10k-line-{unit}", "stopifnot(!perfect, abs(ssres - 37/165) < 1e-12)");
            string[] residuals = output.Split('\n').Single(s => s.TrimStart().StartsWith("Residuals ", StringComparison.Ordinal))
                .Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            Check(Math.Abs(double.Parse(residuals[2], inv) - 37d / 165) < 1e-5 &&
                  Math.Abs(double.Parse(residuals[3], inv) - 37d / 1320) < 1e-5,
                  $"10k printed ANOVA preserves the residual sum and mean squares at {unit}");
            Printed(curve, $"10k-curve-{unit}", "stopifnot(!perfect, abs(ssres - 32/165) < 1e-12)");
        }

        int trial = 0;
        foreach ((double slope, double baseline, double delta) in new[] {
            (1e13, 0d, 1d), (-1e13, 0d, 1d), (1e14, 0d, .5), (1e14, 0d, 1d), (1e14, 0d, 2d), (3d, 1e12, 1d) })
        {
            trial++;
            double[] y = x.Select(v => baseline + slope * v + (v == 5 ? delta : 0)).ToArray();
            var (multiple, _) = Run("MultipleLinearRegression", new()
            {
                ["ci"] = .95, ["calculateIntercept"] = true, ["useWeights"] = false,
                ["outcome"] = Sheet(("Y", y)), ["predictors"] = Sheet(("X", x))
            });
            var (quadratic, _) = Run("PolynomialRegression", new() { ["x"] = Sheet(("X", x)), ["y"] = Sheet(("Y", y)), ["degree"] = "2" });
            foreach (var (run, numerator) in new[] { (multiple, 148), (quadratic, 128) })
            {
                string label = $"10i-{trial}-{numerator}";
                r = Printed(run, label, $$"""
                    expected <- {{delta.ToString("R", inv)}}^2 * {{numerator}} / 165
                    stopifnot(!perfect, abs(deviance(fit) - expected) < 1e-12, abs(ssres - expected) < 1e-12)
                    """);
                Check(Unpad(r).Contains("Residual " + (delta * delta * numerator / 165).ToString("0.######", inv) + " "),
                    $"{label} small residual under a large signal");
            }
        }
    }
}

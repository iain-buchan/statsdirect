using System.Text.Json;
using System.Text.RegularExpressions;
using StatsDirect.R;

internal static partial class Program
{
    private static void CheckPolynomialRank()
    {
        RRecipes.Folder = Metadata("Recipes");
        int[] y = { -10, 9, -2, 9, 13, 7, 22, 30, -1, 32 };

        string Replay(string label, Array x, string assertions, string degree = "2", Array response = null)
        {
            var example = JsonSerializer.SerializeToElement(new
            {
                operation = "PolynomialRegression",
                inputs = new[]
                {
                    new { name = "y", columns = new[] { new { title = "Y", values = response ?? y } } },
                    new { name = "x", columns = new[] { new { title = "X", values = x } } }
                },
                settings = new { degree }
            });
            using var record = JsonDocument.Parse(RecordOf(example));
            var script = RScriptWriter.Write(record.RootElement, null, null);
            Check(script.HasRecipe && !script.DataUnavailable, label + " exports a complete polynomial regression");
            string output = RunR(script.Text + "\n" + assertions + "\ncat('POLYNOMIAL_RANK_OK\\n')\n",
                Path.Combine(TemporaryRoot, "polynomial-rank", label));
            Check(output.Contains("POLYNOMIAL_RANK_OK"), label + " finishes the polynomial replay");
            return Regex.Replace(output, @"[ \t]+", " ");
        }

        // For i = 1,...,10 the columns 1, u = 2i - 11 and u^2 - 33 are orthogonal.
        // Their exact coefficients are 109/10, 167/110 and -53/1056 regardless of the origin of x.
        foreach (int origin in new[] { 0, 1000000, -1000000 })
        {
            string label = "quadratic-" + origin.ToString(inv);
            string output = Replay(label, Enumerable.Range(origin + 1, 10).ToArray(), """
                u <- 2*(1:10) - 11
                expected <- 109/10 + (167/110)*u - (53/1056)*(u^2 - 33)
                test <- summary(fit)$fstatistic
                stopifnot(fit$rank == 3, max(abs(fitted(fit) - expected)) < 1e-8,
                          abs(deviance(fit) - 609187/660) < 1e-8,
                          length(test) == 3, test[2] == 2, test[3] == 7,
                          abs(test[1] - 3612329/1218374) < 1e-10,
                          abs(pf(test[1], 2, 7, lower.tail = FALSE) - .116755468880315) < 1e-10)
                """);
            Check(output.Contains("Residual 923.010606 7 ") && output.Contains("F = 2.964877 P = 0.1168")
                && !output.Contains("dropped from the model"), label + " keeps both powers and reports the correct ANOVA");
        }

        // Ordinary calendar years once lost the higher powers and reported the
        // linear test. The degree-five residual sum is exact on these integers.
        string years = Replay("years", Enumerable.Range(2000, 10).ToArray(), """
            stopifnot(fit$rank == 6, df.residual(fit) == 4,
                      abs(deviance(fit) - 1124056/2145) < 1e-8)
            """, "5");
        Check(years.Contains("P = 0.2939") && !years.Contains("dropped from the model"),
            "degree five on calendar years retains all the requested powers");

        // A cubic on three replicated levels reduces to a quadratic. If a straight
        // line already fits, back-transformation must not magnify a QR residual.
        foreach (var (origin, step) in new[] { (1999d, 1d), (46000d, Math.ScaleB(1, -24)) })
        {
            double[] levels = { 1, 1, 2, 2, 3, 3 };
            string exact = Replay("reduced-line-" + origin.ToString(inv), levels.Select(i => origin + step * i).ToArray(), """
                stopifnot(perfect, powers == 2, terms == 2, nrow(s) == 3,
                          s[3, 1] == 0, is.na(s[3, 4]), abs(s[2, 1] * diff(range(size)) - .25) < 1e-12)
                """, "3", levels.Select(i => i / 8).ToArray());
            Check(exact.Contains("dropped from the model"), "a redundant cubic does not create a significant quadratic term");
        }

        // Two distinct levels really do identify just an intercept and a slope.
        foreach (int origin in new[] { 0, 1999 })
        {
            string reduced = Replay("two-levels-" + origin.ToString(inv),
                Enumerable.Range(0, 10).Select(i => origin + 1 + i % 2).ToArray(), """
                stopifnot(fit$rank == 2, df.residual(fit) == 8, abs(deviance(fit) - 1282.4) < 1e-8)
                """);
            Check(reduced.Contains("dropped from the model") && reduced.Contains("Residual 1282.4 8 "),
                "a quadratic on two levels still reports the alias and uses the reduced residual degrees of freedom");
        }
    }
}

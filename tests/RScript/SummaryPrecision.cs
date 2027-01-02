using System.Text;
using System.Text.Json;
using StatsDirect.R;

internal static partial class Program
{
    private static void CheckSummaryPrecision()
    {
        RRecipes.Folder = Metadata("Recipes");
        var replay = new StringBuilder();
        int cases = 0;
        void Case(string operation, double[] values, string check, double[] weights = null)
        {
            object[] inputs = weights == null
                ? [new { name = "data", columns = new[] { new { title = "Observed", values } } }]
                : [new { name = "data", columns = new[] { new { title = "Observed", values } } },
                   new { name = "weights", columns = new[] { new { title = "Weight", values = weights } } }];
            var example = JsonSerializer.SerializeToElement(new { operation, inputs, settings = new { gamma = .95 } });
            using JsonDocument record = JsonDocument.Parse(RecordOf(example));
            var script = RScriptWriter.Write(record.RootElement, null, null);
            Check(script.HasRecipe && script.Text.Contains("sd_summary <- function"), operation + " includes the numerical summary helper");
            replay.AppendLine("local({")
                  .AppendLine("printed <- capture.output({").AppendLine(script.Text).AppendLine("})")
                  .AppendLine("stopifnot(length(printed) > 0)")
                  .AppendLine(operation == "QuickSummary"
                      ? "a <- stats$mean; s <- stats$sd; med <- q[3]; shown <- function(label) as.numeric(sub(paste0('^',label,' +'), '', grep(paste0('^',label,' +'), printed, value=TRUE)))"
                      : "z <- summary_results[[1]]; a <- z['mean']; s <- z['sd']; med <- z['median']; shown <- function(label) as.numeric(summary_table[label,1L])")
                  .AppendLine(check)
                  .AppendLine("cat('SUMMARY_VERIFIED\\n')").AppendLine("})");
            cases++;
        }

        foreach (string operation in new[] { "QuickSummary", "UnivariateSummary", "UnivariateSummaryToWorksheetOnly", "WeightedUnivariateSummary" })
        {
            bool weighted = operation == "WeightedUnivariateSummary";
            void Sample(double[] x, string check) => Case(operation, x, check, weighted ? Enumerable.Repeat(1d, x.Length).ToArray() : null);
            foreach (double[] x in new[] { new[] { 1e16, 1, -1e16 }, new[] { 1e16, -1e16, 1 }, new[] { 1d, -1e16, 1e16 } })
                Sample(x, "stopifnot(a==1/3, med==1, s==1e16, abs(shown('Mean')-1/3)<5e-7)" +
                    (weighted ? "" : "\nstopifnot(shown('Sum')==1)"));

            // A single binary step between two values, so their exact centre cannot be stored.
            Sample([1, Math.BitIncrement(1.0)], """
                stopifnot(abs(s/(2^-52/sqrt(2))-1) < 1e-14,
                    abs(shown("Standard deviation")/s-1) < 1e-12, shown("Maximum")>shown("Minimum"))
                """);
            Sample([9.00000000000001, 9], """
                stopifnot(a==9+3*2^-49, med==a, abs(s/(6*2^-49/sqrt(2))-1) < 1e-14,
                    shown("Maximum")>shown("Mean"), shown("Mean")>shown("Minimum"))
                """);
            Sample([Math.ScaleB(1, -54), Math.ScaleB(1, -55), Math.ScaleB(1, -56)], """
                stopifnot(a==7*2^-56/3, med==2^-55, abs(s/(sqrt(7/3)*2^-56)-1)<1e-14,
                    abs(shown("Mean")/a-1)<1e-12, shown("Standard deviation")>0, shown("Median")==med)
                """);
            Sample([1e308, 1e308], "stopifnot(a==1e308, med==1e308, s==0)");
            double reading = Math.ScaleB(-167, -61);
            Sample([reading, Math.BitDecrement(reading)], "stopifnot(s > 0, abs(s / (2^-106 / sqrt(2)) - 1) < 1e-14)");
            Sample([reading, Math.ScaleB(128, -61), Math.ScaleB(39, -61)], "stopifnot(a == 0)");
            Sample([36.4, 36.9, 37.1], "stopifnot(abs(a-36.8)<1e-12, abs(s-sqrt(.13))<1e-12, med==36.9)");
        }

        Case("WeightedUnivariateSummary", [.3, .3], "stopifnot(a == .3, s == 0)", [.1, 1.3]);
        Case("WeightedUnivariateSummary", [1, 2], "stopifnot(weight[1] == 167 * 2^-61)", [Math.ScaleB(167, -61), 1]);

        // Normalise the weights to n. The raw weighted total is exactly two
        // even though the product of the third observation and its weight rounds.
        Case("WeightedUnivariateSummary", [1e16, 1, -3333333333333333d],
            "stopifnot(a==2/5, z['sum']==5)", [1, 1, 3]);
        Case("WeightedUnivariateSummary", [1e14, 1e14 + .25, 1e14 + .5, -100],
            "stopifnot(z['n']==3, z['sum']==4, med==1e14+.25, abs(s-sqrt(3/64))<1e-14)", [1, 2, 1, 0]);
        string output = RunR(replay.ToString(), Path.Combine(TemporaryRoot, "summary-precision"));
        Check(output.Split("SUMMARY_VERIFIED").Length == cases + 1, $"All {cases} generated summary scripts retained the expected statistics");
    }
}

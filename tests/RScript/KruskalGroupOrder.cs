using System.Text.Json;
using System.Text.RegularExpressions;
using StatsDirect.R;

internal static partial class Program
{
    private static void CheckKruskalGroupOrder()
    {
        RRecipes.Folder = Metadata("Recipes");
        string probe = $$"""
            {{RRecipes.Recipe("report-table.R")}}
            run_kw <- function(yield, sided = "2") {
              confidence <- .95
              printed <- capture.output({
                {{RRecipes.Recipe("kruskal-wallis.R")}}
              })
              list(t = Tadj, n = ni, groups = as.integer(g), means = as.numeric(meanrank),
                   pairs = pairs, labels = labels, comparisons = comparison_labels,
                   differences = as.numeric(differences), p = probabilities,
                   output = trimws(gsub("[[:space:]]+", " ", printed)))
            }
            verify <- function(samples, titles, sided = "2") {
              reference <- kruskal.test(unname(samples))
              result <- run_kw(samples, sided)
              usable <- lapply(samples, function(x) x[!is.na(x)])
              n <- unname(lengths(usable))
              scores <- rank(unlist(usable, use.names = FALSE))
              means <- vapply(seq_along(n), function(j) mean(scores[cumsum(n)[j] - seq_len(n[j]) + 1L]), numeric(1))
              left <- c(1L, 1L, 2L)
              right <- c(2L, 3L, 3L)
              signs <- if (sided == "2") "vs" else ifelse(means[left] > means[right], ">", "<")
              stopifnot(abs(result$t - reference$statistic) < 1e-11,
                        identical(unname(result$n), n),
                        identical(result$groups, rep(seq_along(n), n)),
                        max(abs(result$means - means)) < 1e-12,
                        identical(result$pairs, rbind(left, right, deparse.level = 0L)),
                        identical(result$labels, titles),
                        identical(result$comparisons, paste(titles[left], signs, titles[right])),
                        max(abs(result$differences - abs(means[left] - means[right]))) < 5.1e-7,
                        all(startsWith(tail(result$output, 3L), paste0(result$comparisons, " "))))
              heading <- which(result$output == "Group Mean rank")
              stopifnot(length(heading) == 1L,
                        all(result$output[heading + 1:3] == paste(titles, round(means, 2))))
              if (sided == "2") {
                header <- which(result$output == "Comparison |q| P")
                stopifnot(length(header) == 1L,
                          all(startsWith(result$output[header + 1:3], paste(titles[left], "vs", titles[right], ""))))
              } else stopifnot(!any(grepl("Critical q", result$output)))
              result
            }
            samples <- list(Z = c(1,2), A = c(5,6,7), M = 10:13)
            fit <- verify(samples, names(samples))
            stopifnot(abs(fit$t - 7) < 1e-12,
                      identical(fit$means, c(1.5,4,7.5)),
                      all(as.numeric(sub("^P = ", "", fit$p)) == c(.0498,.0008,.0064)))
            invisible(verify(samples[c(3,1,2)], c("M","Z","A"), "1"))
            invisible(verify(setNames(samples, c("Dose","Dose","A")), c("Dose [1]","Dose [2]","A")))
            invisible(verify(unname(samples), paste("Group", 1:3)))
            invisible(verify(setNames(samples, c("",NA,"M")), c("Group 1","Group 2","M")))
            tied <- verify(list(Z = c(5,NA,7), A = c(4,5,6,NA,7), M = c(2,3,5)), names(samples))
            stopifnot("Groups = 3 df = 2 Total observations = 9" %in% fit$output,
                      "T = 7.000000 P = 0.0302" %in% fit$output,
                      !any(startsWith(fit$output, "Adjusted for ties:")),
                      sum(startsWith(tied$output, "T = ")) == 1L,
                      sum(startsWith(tied$output, "Adjusted for ties: T = ")) == 1L)
            for (empty in list(numeric(), c(NA_real_, NA_real_))) {
              bad <- list(Z = 1:3, A = empty, M = 5:7)
              stopifnot(inherits(try(kruskal.test(bad), silent = TRUE), "try-error"),
                        inherits(try(run_kw(bad), silent = TRUE), "try-error"))
            }
            stopifnot(inherits(try(run_kw(list(c(4,4), c(4,4))), silent = TRUE), "try-error"))
            singletons <- run_kw(list(1, 2, 3))
            stopifnot(all(singletons$p == "P = *"))
            large <- run_kw(list(seq_len(48000), seq_len(48000) + 1))
            stopifnot(!any(grepl("NaN|NA|[|]q[|] = [*]", large$output)),
                      !any(grepl("P = [*]", large$output)))
            cat("group order verified")
            """;
        Check(RunR(probe, Path.Combine(TemporaryRoot, "kruskal-order")).Contains("group order verified"),
            "Kruskal-Wallis keeps group sizes, ranks, labels and comparisons in selected column order");

        // Real records can have other names for the kept columns. The frame
        // supplies the display titles, including repeated or untitled columns.
        void VerifyRecord(string operation, string[] raw, string[] displayed, bool held, bool tied)
        {
            double?[][] samples = tied
                ? [[5, null, 7], [4, 5, 6, null, 7], [2, 3, 5]] : [[1, 2], [5, 6, 7], [10, 11, 12, 13]];
            var columns = raw.Select((title, i) => new { title, column = i + 1, values = held ? null : samples[i] }).ToArray();
            var record = JsonSerializer.SerializeToElement(new
            {
                version = 1, operation, rootOperation = "Kruskal", title = "Kruskal-Wallis", run = "2026-10-11T03:00:00+01:00",
                inputs = new[] { new { name = "data", kind = held ? "frame" : "entered", columns,
                    inherited = operation == "KruskalSimulateExactP" } },
                parameters = new { sided = "2", confidence = .95 },
                data = held ? new { data = new { first = samples[0], second = samples[1], third = samples[2] } } : null
            });
            var script = RScriptWriter.Write(record, null, null);
            Check(script.HasRecipe && !script.DataUnavailable, operation + " writes a complete saved-record script");
            string output = RunR(script.Text + """

                expected <- kruskal.test(unname(yield))
                stopifnot(abs(Tadj - expected$statistic) < 1e-11,
                          identical(names(meanrank), labels))
                """, Path.Combine(TemporaryRoot, "kruskal-record", operation));
            string[] lines = output.Replace("\r", "").Split('\n');
            int first = Array.FindIndex(lines, line => Regex.IsMatch(line, @"^Group +Mean rank *$")) + 1;
            string[] ranks = tied ? ["6.75", "5.88", "2.67"] : ["1.5", "4", "7.5"];
            Check(first > 0 && displayed.Select((title, i) =>
                Regex.IsMatch(lines[first + i], "^" + Regex.Escape(title) + " {2,}" + Regex.Escape(ranks[i]) + " *$")).All(x => x),
                operation + " reports each selected label beside its own mean rank");
            foreach (var (a,b) in new[] { (0,1), (0,2), (1,2) })
                Check(lines.Count(line => line.StartsWith(displayed[a] + " vs " + displayed[b] + "  ", StringComparison.Ordinal)) == 2,
                    operation + " keeps the same selected columns in both comparisons " + a + "/" + b);
        }
        string[] names = ["Z \"dose\" 9", "A+B / day", "1st (mg)"];
        VerifyRecord("Kruskal", names, names, false, false);
        VerifyRecord("KruskalWallisMulti", ["", "Dose", "Dose"], ["Group 1", "Dose [2]", "Dose [3]"], false, true);
        VerifyRecord("KruskalSimulateExactP", ["", "Dose", "Dose"], ["Group 1", "Dose [2]", "Dose [3]"], true, false);

        // These exact integers survive the worksheet acquisition. R's table()
        // gives them all one printed label. Only the deliberate repeat is a tie.
        foreach (bool repeat in new[] { false, true })
        {
            const double start = 1e15;
            var data = new StatsDirect.Data.DataFrame();
            data.Variables.Add(Column("Left", [start + 1, start + 2]));
            data.Variables.Add(Column("Right", [start + (repeat ? 2 : 3), start + 4]));
            var (run, output) = Run("Kruskal", new() { ["data"] = data });
            Check(Math.Abs(output.ParameterBag["t"].AsDouble - (repeat ? 1.35 : 2.4)) < 1e-12,
                "acquired Kruskal observations retain exact integer ranks");
            if (repeat)
            {
                var tied = (IList<StatsDirect.Templates.ParameterBag>)output.ParameterBag["*ties"].AsObject;
                Check(Math.Abs(tied.Single()["t_ties"].AsDouble - 1.5) < 1e-12, "native adjustment uses only the real tie");
            }
            var script = RScriptWriter.Write(Record(run), null, null);
            string result = RunR(script.Text + $$"""

                offsets <- c(1, 2, {{(repeat ? 2 : 3)}}, 4)
                expected <- kruskal.test(offsets, g)
                stopifnot(all(y - 1e15 == offsets), identical(r, rank(offsets)),
                          abs(standard$p.value - expected$p.value) < 1e-13,
                          abs(Tadj - expected$statistic) < 1e-12,
                          is.finite(q), abs(q^2 - {{(repeat ? "3" : "4.8")}}) < 1e-12)
                cat("exact ties verified")
                """, Path.Combine(TemporaryRoot, repeat ? "kruskal-large-tie" : "kruskal-large-untied"));
            Check(result.Contains("exact ties verified"), "R uses exactly the observed ties, even for large readings");
        }
    }

    // Use the independent worked example's T values and ranks, printing
    // both probabilities at the report's precision alongside k, df and N.
    private static string KruskalWorkedReference(string script)
    {
        const string original = """
            cat(sprintf("T = %.6f   Adjusted for ties: T = %.6f   P = %.3g\n",
                        T0, Tadj, pchisq(Tadj, k - 1, lower.tail = FALSE)))
            """;
        const string report = """
            cat("Groups =", nlevels(g), "df =", nlevels(g) - 1, "Total observations =", length(y), "\n")
            for (statistic in c(T0, Tadj))
              cat(sprintf("%.6f", statistic), pv(pchisq(statistic, nlevels(g) - 1, lower.tail = FALSE)), "\n")
            """;
        string block = original.Replace("\r", "");
        Check(script.Contains(block), "the independent example contains both Kruskal test statistics");
        return script.Replace(block, report);
    }

    // The worked reference prints only the four mean ranks. Verify their
    // group labels in order, then remove those labels alone before Figures().
    private static string KruskalWorkedFigures(string output)
    {
        const string row = @"(?m)^Method ([1-4]) +([0-9]+(?:\.[0-9]+)?) *(?=\r?$)";
        Check(Regex.Matches(output, row).Select(m => m.Groups[1].Value).SequenceEqual(new[] { "1", "2", "3", "4" }),
            "worked mean ranks show Method 1 through Method 4 in the selected order");
        Check(Regex.IsMatch(output, @"(?m)^Groups = 4 +df = 3 +Total observations = 34\r?\nT = \S+ +P < 0\.0001\r?\nAdjusted for ties: T = \S+ +P < 0\.0001\r?$"),
            "the worked example labels the group and observation counts and both P bounds");
        return Regex.Replace(output, row, "$2");
    }
}

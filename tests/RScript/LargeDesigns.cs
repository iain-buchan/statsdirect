using System.Text;
using StatsDirect.Data;
using StatsDirect.R;
using StatsDirect.Templates;

internal static partial class Program
{
    // Work from the actual report records and exercise the same script writer as Continue in R.
    private static void CheckLargeDesigns()
    {
        RRecipes.Folder = Metadata("Recipes");
        string folder = Path.Combine(TemporaryRoot, "large-designs");
        var scripts = new StringBuilder();
        void Script(string code, string assertion) =>
            scripts.Append("local({\n").Append(code).Append('\n').Append(assertion).Append("\n})\n");
        void Execute(string label)
        {
            string output = RunR(scripts.Append("\ncat('LARGE_DESIGNS_OK\\n')\n").ToString(), Path.Combine(folder, label));
            Check(output.Contains("LARGE_DESIGNS_OK"), label + " comparisons with the generated scripts");
            scripts.Clear();
        }

        // Exact two-sided power computed independently by integration over chi-squared quantiles.
        // At the stated minimum the power reaches the target and at one fewer it does not.
        scripts.AppendLine("""
            exact_power <- function(n, m, d, alpha) {
              controls <- max(1, ceiling(round(m * n, 9)))
              df <- if (m == 0) n - 1 else n + controls - 2
              effect <- if (m == 0) d * sqrt(n) else d / sqrt(1/n + 1/controls)
              crit <- qt(alpha/2, df, lower.tail=FALSE)
              conditional <- function(z) {
                q <- ifelse(z > 0, qchisq(pnorm(-z), df, lower.tail=FALSE), qchisq(pnorm(z), df))
                cut <- crit * sqrt(q/df)
                (pnorm(effect-cut) + pnorm(-effect-cut)) * dnorm(z)
              }
              integrate(conditional, -8.3, 8.3, rel.tol=1e-12)$value
            }
            """);
        foreach ((double d, double m, int expected) in new (double, double, int)[] {
            (.0001, 1, 1569772103), (.0001, .7, 1906151839), (.0001, 2.2, 1141652439),
            (.0001, 0, 784886053), (-.0003, .7, 211794650), (.001, 1, 15697722),
            (1.25, .7, 13), (-1.25, 0, 8), (20, 1, 2), (.0001, .1, int.MaxValue)
        })
        {
            var answers = new Dictionary<string, object> { ["d"] = d, ["sd"] = 1d, ["p"] = .8, ["a"] = .05 };
            if (m != 0) answers["m"] = m;
            var (run, output) = Run(m == 0 ? "SizePaired" : "SizeUnPaired", answers);
            double n = output.ParameterBag["size"].AsDouble;
            Check(n == expected && output.ParameterBag.ContainsKey("*sample_size_warn") == (expected == int.MaxValue),
                $"t design for d={d} m={m} gives {expected}, got {n}");
            string code = RScriptWriter.Write(Record(run), null, null).Text;
            string size = m == 0 ? "n" : "size_unpaired(delta, sd, m, power, alpha)";
            Script(code, $$"""
                proposed <- {{size}}
                stopifnot(proposed == {{expected}})
                pw <- function(k) exact_power(k, {{m.ToString("R", inv)}}, abs(delta), alpha)
                if (proposed < .Machine$integer.max) {
                  stopifnot(pw(proposed) >= .8, proposed == 2 || pw(proposed-1) < .8)
                } else stopifnot(pw(proposed) < .8)
                """);
        }
        Execute("sample-sizes");

        // Independent enumeration of every assignment of the labels on small data.
        // In the no-reference case keep the cross-moments from shared observers.
        scripts.AppendLine("""
            enumerate <- function(x, ref=NULL) {
              n <- dim(x)[1]
              b <- dim(x)[2]
              choices <- as.matrix(expand.grid(rep(list(seq_len(n)), n)))
              perm <- choices[apply(choices, 1, function(a) !anyDuplicated(a)), , drop=FALSE]
              ways <- as.matrix(expand.grid(rep(list(seq_len(nrow(perm))), b-1)))
              ds <- apply(ways, 1, function(index) {
                a <- x
                for (r in 2:b) a[,r,] <- x[perm[index[r-1],],r,]
                pairs <- if (is.null(ref)) combn(b,2) else rbind(ref,setdiff(1:b,ref))
                d <- apply(pairs, 2, function(rs)
                  mean(vapply(seq_len(n), function(i) sqrt(sum((a[i,rs[1],]-a[i,rs[2],])^2)), 0)))
                if (is.null(ref)) mean(d) else sum(d)
              })
              mu <- mean(ds)
              v <- mean((ds - mu)^2)
              c(mu, v, mean((ds-mu)^3) / v^1.5)
            }
            """);
        foreach (var (n, b, dim) in new[] { (2,5,1), (3,3,1), (3,4,1), (4,3,2), (10,3,2), (20,4,1) })
        foreach (bool standard in new[] { false, true })
        {
            string[] labels = { "Zulu", "Alpha", "Bravo", "Echo", "Golf" };
            var indices = Enumerable.Range(0, n*b*dim).ToArray();
            var scores = new DataFrame();
            scores.Variables.Add(Column("Measure", indices.Select(k => Math.Round(Math.Cos(1.2*k) + k%4 + Math.Sin(.5*k), 3)).ToArray()));
            var (run, output) = Run("UniversalAgreement", new() {
                ["data"] = scores, ["raters"] = FunnelUnits("Rater", indices.Select(k => labels[k/n%b]).ToArray()),
                ["objects"] = FunnelUnits("Person", indices.Select(k => "Case " + k%n).ToArray()),
                ["categories"] = dim == 1 ? null : FunnelUnits("Dimension", indices.Select(k => "Dim " + k/n/b).ToArray()),
                ["reference"] = standard ? Enumerable.Range(0,b).Select(k => k == 0).ToArray() : null
            });
            string code = RScriptWriter.Write(Record(run), null, null).Text;
            // Fail before allocating a factorial-size grid if a previous recipe is substituted.
            Check(!code.Contains("perms(n)") && (!standard || code.Contains("reference_name <- \"Alpha\"")),
                $"{n} objects, {b} observers, {dim} dimensions, standard {standard}, bounded script and correct reference");
            var keys = new[] { "delta","edel","vardel","skewdel","R","p" };
            string expected = string.Join(",", keys.Select(key => output.ParameterBag[key].AsDouble.ToString("R", inv)));
            string result = standard ? "standard" : "overall";
            Script(code, $$"""
                z <- {{result}}
                stopifnot(max(abs(z - c({{expected}}))) < 1e-8)
                if (n <= 4) {
                  oracle <- enumerate(x, {{(standard ? "2" : "NULL")}})
                  stopifnot(max(abs(z[2:4] - oracle*c(unit,unit^2,1))) < 1e-10)
                }
                """);
        }
        Execute("universal-agreement");

        // Independently sum the individual deviations from the risk-set mean score at each
        // death time. The variance contribution is w² d(n-d)/n times the sample variance.
        // Check pooled, separate and combined strata under a shift of all three scores.
        IEnumerable<double> Trends(ParameterBag bag)
        {
            foreach (var pair in bag)
                if (pair.Key == "trend" || pair.Key == "strata_trend")
                    yield return pair.Value.AsDouble;
                else if (pair.Value?.AsObject is IList<ParameterBag> list)
                    foreach (var inner in list)
                        foreach (double value in Trends(inner)) yield return value;
        }
        DataFrame Series(string name, double[] values)
        {
            var frame = new DataFrame();
            frame.Variables.Add(Column(name, values));
            return frame;
        }
        var rows = Enumerable.Range(0,27).ToArray();
        double[] ordinary = { .42083298290285764, .00349895031490552, .667938345146373, .531927186907922 };
        foreach ((string method, double[] weighted) in new[] {
            ("1", new[] { .012492384765683, .068181818181818, .031524710179622, .071341743810040 }),
            ("2", new[] { .015629360870779, .068181818181818, .024631631495533, .057248799394189 }),
            ("3", new[] { .090009913234338, .010821320226768, .177382991200385, .188046975641027 })
        })
        foreach (double offset in new[] { 0d, 1e10 })
        {
            var (run, output) = Run("LogRank", new() {
                ["gid"] = FunnelUnits("Group",rows.Select(j => "ABC"[j%3].ToString()).ToArray()),
                ["times"] = Series("Times",rows.Select(j => 1d+(j*7)%17).ToArray()),
                ["deaths"] = Series("Codes",rows.Select(j => j%4==0 ? 0d : j%7==0 ? 2d : 1d).ToArray()),
                ["strata"] = FunnelUnits("Site",rows.Select(j => j%5==0 ? "North" : "South").ToArray()),
                ["gamma"] = .9, ["wt_method"] = method,
                ["group_scores"] = Series("Scores",new[] { 1+offset, 2+offset, 5+offset })
            });
            // The native stratified report omits the pooled figures that R also shows.
            double[] expected = ordinary.Skip(1).Concat(weighted.Skip(1)).Order().ToArray();
            double[] reported = Trends(output.ParameterBag).Order().ToArray();
            Check(reported.Length == 6 && reported.Zip(expected).All(z => Math.Abs(z.First-z.Second)<1e-9),
                $"trend method {method}, shift {offset}, values {string.Join(", ", reported)}");
            string code = RScriptWriter.Write(Record(run), null, null).Text;
            string reference = string.Join(",", ordinary.Concat(weighted).Order().Select(v => v.ToString("R",inv)));
            Script("lines <- capture.output({\n"+code+"\n})", $$"""
                shown <- grep("^Chi-square for trend =", lines, value=TRUE)
                values <- as.numeric(sub("^Chi-square for trend = +([^ ]+).*", "\\1", shown))
                stopifnot(length(values)==8, max(abs(sort(values) - c({{reference}}))) < 5.1e-7)
                """);
        }
        Execute("log-rank");
    }
}

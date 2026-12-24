using StatsDirect.Charting;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.R;
using StatsDirect.Templates;
using StatsDirect.Utilities;

internal static partial class Program
{
    // Blank cells, missing or extra scores and tables too large for the exact test.  A report has a rule for each, and the script must
    // follow it.  Every run here is made twice, with the unusual data and with the data prepared by hand by the report's rule: the two
    // reports must agree, which proves the rule, and the two scripts must print the same.
    private static void CheckUnusualData()
    {
        RRecipes.Folder = Metadata("Recipes");
        string root = Path.Combine(TemporaryRoot, "statsdirect-rscript-checks", "unusual-data");
        const double blank = Constant.MISSING;
        List<string> failures = new();
        int runs = 0;
        DataFrame Values(params double[][] columns)
        {
            DataFrame frame = new();
            for (int j = 0; j < columns.Length; j++) frame.Variables.Add(Column("V" + (j + 1), columns[j]));
            return frame;
        }
        DataFrame Labels(params string[] labels) => new() { Variables = { new StringVariable(labels, "labels") } };
        DataFrame Categories(params string[] labels) => FunnelUnits("groups", labels);
        // every number of a report, by name and place; its charts and texts are left out
        void Figures(ParameterBag bag, string at, SortedDictionary<string, double> found)
        {
            foreach (string key in bag.Keys)
            {
                if (bag[key] == null || bag[key].Direction != FilledParameterDirection.Output) continue;
                object value = bag[key].AsObject;
                if (value is IList<ParameterBag> rows) for (int i = 0; i < rows.Count; i++) Figures(rows[i], at + key + "[" + (i + 1) + "].", found);
                else if (value is double or int or long) found[at + key] = Convert.ToDouble(value, inv);
            }
        }
        string Printed(OperationRun run, string name)
        {
            RScript script = RScriptWriter.Write(Record(run), null, null);
            if (!script.HasRecipe) throw new Exception("no recipe");
            return RunR(script.Text, Path.Combine(root, name)).Replace("\r", "");
        }
        void Same(string name, string op, Dictionary<string, object> unusual, Dictionary<string, object> prepared, Func<string, string> ignore = null)
        {
            runs++;
            try
            {
                var (run, output) = Run(op, unusual);
                var (reference, expected) = Run(op, prepared);
                SortedDictionary<string, double> a = new(), b = new();
                Figures(output.ParameterBag, "", a);
                Figures(expected.ParameterBag, "", b);
                string[] differ = a.Keys.Union(b.Keys).Where(k => !a.TryGetValue(k, out double x) || !b.TryGetValue(k, out double y) || !(x == y || Math.Abs(x - y) <= 1e-9 * Math.Max(1, Math.Abs(y)))).ToArray();
                if (a.Count == 0 || differ.Length > 0) failures.Add($"{name}: the two reports differ, so the rule is not the report's: {string.Join(", ", differ.Take(4).Select(k => $"{k} {(a.TryGetValue(k, out double x) ? x.ToString(inv) : "-")} v {(b.TryGetValue(k, out double y) ? y.ToString(inv) : "-")}"))}");
                string wanted = Printed(reference, name + "-prepared"), printed = Printed(run, name);
                if (ignore != null) { wanted = ignore(wanted); printed = ignore(printed); }
                if (printed == wanted) return;
                string[] ours = printed.Split('\n'), theirs = wanted.Split('\n');
                int line = 0;
                while (line < ours.Length && line < theirs.Length && ours[line] == theirs[line]) line++;
                failures.Add($"{name}: the script prints \"{(line < ours.Length ? ours[line] : "(end)")}\", not \"{(line < theirs.Length ? theirs[line] : "(end)")}\"");
            }
            catch (Exception ex) { failures.Add(name + ": " + ex.Message.Replace("\r", "").Replace("\n", " | ")); }
        }
        // A line the script must print, with the text of the report where the report has text
        void Prints(string name, string op, Dictionary<string, object> answers, Func<ParameterBag, string, string> fault)
        {
            runs++;
            try
            {
                var (run, output) = Run(op, answers);
                string wrong = fault(output.ParameterBag, Printed(run, name));
                if (wrong != null) failures.Add(name + ": " + wrong);
            }
            catch (Exception ex) { failures.Add(name + ": " + ex.Message.Replace("\r", "").Replace("\n", " | ")); }
        }

        // Log-rank: a record with a blank group, time, outcome or stratum is left out, and the groups keep the numbers of their first record
        string[] stage = { "IV", "III", "III", "IV", "III", "IV", "IV", "III", "IV", "III", "IV", "III", "IV", "III", "IV", "III" };
        double[] time = { 4, 6, 19, 6, 32, 10, 11, 42, 13, 43, 17, 94, 20, 126, 21, 169 }, dead = { 1, 1, 1, 1, 1, 1, 0, 0, 1, 1, 1, 0, 1, 1, 0, 0 };
        string[] site = { "N", "S", "N", "S", "S", "N", "S", "N", "N", "S", "S", "N", "N", "S", "S", "N" };
        Dictionary<string, object> LogRank(string[] g, double[] t, double[] d, string[] s) => new()
        {
            ["gid"] = Categories(g), ["times"] = Values(t), ["deaths"] = Values(d), ["strata"] = s == null ? null : Categories(s), ["gamma"] = 0.95, ["wt_method"] = "1",
        };
        T[] Without<T>(T[] values, params int[] rows) => values.Where((_, i) => !rows.Contains(i)).ToArray();
        T[] With<T>(T[] values, params (int row, T value)[] changes) { T[] copy = (T[])values.Clone(); foreach ((int row, T value) in changes) copy[row] = value; return copy; }
        Same("log-rank, blanks", "LogRank", LogRank(With(stage, (3, null)), With(time, (6, blank)), With(dead, (9, blank)), null),
            LogRank(Without(stage, 3, 6, 9), Without(time, 3, 6, 9), Without(dead, 3, 6, 9), null));
        Same("log-rank, strata with blanks", "LogRank", LogRank(stage, With(time, (6, blank)), dead, With(site, (2, null))),
            LogRank(Without(stage, 2, 6), Without(time, 2, 6), Without(dead, 2, 6), Without(site, 2, 6)));
        string[] codes = stage.Select(g => g == "IV" ? "2" : "1").ToArray(), order = stage.Select(g => g == "IV" ? "1" : "2").ToArray();
        Same("log-rank, group 2 first", "LogRank", LogRank(codes, time, dead, null), LogRank(order, time, dead, null));
        Same("log-rank, groups 5 and 9", "LogRank", LogRank(codes.Select(g => g == "2" ? "9" : "5").ToArray(), time, dead, null), LogRank(order, time, dead, null));
        Same("log-rank, two deaths in a record", "LogRank", LogRank(stage, time, With(dead, (3, 2)), null),
            LogRank(stage.Append("IV").ToArray(), time.Append(6).ToArray(), dead.Append(1).ToArray(), null));

        // Rates: a stratum with a blank is left out, and the others keep their labels
        double[] events = { 7, 9, 11, 14, 21 }, person = { 1100, 1000, 1300, 900, 800 }, reference = { 400, 420, 430, 380, 300 };
        string[] ages = { "0-19", "20-39", "40-59", "60-79", "80+" };
        Dictionary<string, object> Direct(double[] y, double[] n, double[] r, string[] labels) => new()
        {
            ["cco"] = .95, ["idxn"] = Values(y), ["times"] = Values(n), ["refn"] = Values(r), ["strata"] = labels == null ? null : Labels(labels), ["nunit"] = "1000",
        };
        Same("direct standardization, blanks", "RateDirect", Direct(With(events, (1, blank)), person, With(reference, (3, blank)), ages),
            Direct(Without(events, 1, 3), Without(person, 1, 3), Without(reference, 1, 3), Without(ages, 1, 3)));
        Same("direct standardization, a blank without labels", "RateDirect", Direct(events, With(person, (1, blank)), reference, null),
            Direct(Without(events, 1), Without(person, 1), Without(reference, 1), new[] { "stratum 1", "stratum 3", "stratum 4", "stratum 5" }));
        double[] others = { 8, 11, 9, 12, 16 }, otherPerson = { 1000, 900, 1200, 850, 700 };
        Dictionary<string, object> Compared(double[] a, double[] pt1, double[] b, double[] pt2, double[] r, string[] labels) => new()
        {
            ["cco"] = .95, ["a"] = Values(a), ["pt1"] = Values(pt1), ["b"] = Values(b), ["pt2"] = Values(pt2), ["ref"] = Values(r), ["strata"] = labels == null ? null : Labels(labels), ["nunit"] = "1000", ["model"] = "poisson",
        };
        Same("standardized rates, blanks", "Stdrr", Compared(events, With(person, (0, blank)), With(others, (2, blank)), otherPerson, reference, ages),
            Compared(Without(events, 0, 2), Without(person, 0, 2), Without(others, 0, 2), Without(otherPerson, 0, 2), Without(reference, 0, 2), Without(ages, 0, 2)));

        // Cuzick: the groups are scored 1, 2, 3 ... where no score is given, and scores beyond the last group are not used
        double[][] groups = { new double[] { 0, 0, 1, 1, 2, 2, 4, 9 }, new double[] { 0, 0, 5, 7, 8, 11 }, new double[] { 2, 3, 6, 9, 10, 21 }, new double[] { 0, 3, 5, 6, 56, 100 } };
        Dictionary<string, object> Cuzick(double[] scores) => new() { ["data"] = Values(groups), ["scores"] = scores == null ? null : Values(scores) };
        Same("Cuzick, no scores", "Cuzick", Cuzick(null), Cuzick(new double[] { 1, 2, 3, 4 }));
        Same("Cuzick, two scores for four groups", "Cuzick", Cuzick(new double[] { 1.5, 5 }), Cuzick(new double[] { 1.5, 5, 3, 4 }));
        Same("Cuzick, six scores for four groups", "Cuzick", Cuzick(new double[] { 1, 3, 4, 8, 9, 12 }), Cuzick(new double[] { 1, 3, 4, 8 }));

        // Preference allocation: a blank choice stands for the subject's first choice again; a subject without a first choice still gets a place
        double[] places = { 2, 1, 2, 3, 5 }, first = { 3, 3, 5, 3, 5, 5, 2, 4, 3, 1 }, second = { 5, 4, 1, 1, 3, 4, 3, 1, 5, 3 }, third = { 1, 2, 3, 4, 1, 3, 5, 5, 1, 5 };
        Dictionary<string, object> Allocation(double[] c1, double[] c2, double[] c3) => new() { ["seed"] = 27, ["capacities"] = Values(places), ["preferences"] = Values(c1, c2, c3) };
        Same("preference allocation, blank choices", "Preferences", Allocation(first, With(second, (3, blank)), With(third, (0, blank), (3, blank))),
            Allocation(first, With(second, (3, first[3])), With(third, (0, first[0]), (3, first[3]))));
        Prints("preference allocation, a blank first choice", "Preferences", Allocation(With(first, (0, blank)), With(second, (0, blank)), third), (bag, printed) =>
        {
            int[] given = printed.Split('\n').Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(f => f.Length == 3 && f.Take(2).All(v => int.TryParse(v, out int _))).Select(f => int.Parse(f[1], inv)).ToArray();
            if (given.Length != first.Length) return given.Length + " subjects have a group, not " + first.Length;
            if (Enumerable.Range(1, places.Length).Any(g => given.Count(v => v == g) > places[g - 1])) return "a group has more subjects than places";
            string seed = printed.Split('\n').FirstOrDefault(l => l.StartsWith("Randomized", StringComparison.Ordinal))?.TrimEnd();
            return seed == "Randomized with seed: 27" ? null : "the run had the seed 27; the script prints: " + seed;
        });

        // Crosstabs: a record with a blank in either classifier is left out of the table
        string[] row = { "0", "1", "1", "0", "1", "0", "0", "0", "1", "1", "0", "1" }, column = { "0", "1", "2", "2", "2", "1", "0", "1", "2", "0", "2", "1" };
        Dictionary<string, object> Table(string[] c1, string[] c2) => new()
        {
            ["c1"] = Categories(c1), ["c2"] = Categories(c2), ["c3"] = null, ["cco"] = .95, ["doExact"] = true, ["show_pc"] = true, ["xp"] = true, ["cs"] = true, ["xs"] = false,
            ["specify_scores"] = false, ["doMonteCarlo"] = false, ["study_type"] = "0",
        };
        Same("crosstabs, blanks", "Crosstabs", Table(With(row, (4, null)), With(column, (7, null))), Table(Without(row, 4, 7), Without(column, 4, 7)));

        // The exact test of a table: not made unless it was asked for, and the report's words where it cannot be
        double[][] large = { new double[] { 17, 26, 13, 21, 44 }, new double[] { 29, 35, 41, 26, 31 }, new double[] { 38, 25, 34, 14, 25 }, new double[] { 21, 32, 45, 23, 36 }, new double[] { 19, 23, 31, 37, 28 }, new double[] { 31, 22, 27, 35, 20 } };
        double[][] small = { new double[] { 17, 6, 3, 1 }, new double[] { 9, 5, 5, 2 }, new double[] { 8, 1, 4, 5 } };
        Dictionary<string, object> Counts(double[][] table, bool exact) => new()
        {
            ["data"] = Values(table), ["cco"] = .95, ["doExact"] = exact, ["show_pc"] = false, ["xp"] = true, ["cs"] = true, ["xs"] = false, ["specify_scores"] = false, ["doMonteCarlo"] = false,
        };
        string Exact(ParameterBag bag, string printed)
        {
            object value = bag["p2"].AsObject;
            string report = value is double p ? (p < 0.0001 ? "P < 0.0001" : "P = " + p.ToString("0.####", inv)) : Convert.ToString(value, inv);
            if (bag["lb"].AsObject is string note && note.Length > 0) report += " " + note;
            string line = printed.Split('\n').FirstOrDefault(l => l.StartsWith("Fisher-Freeman-Halton exact", StringComparison.Ordinal));
            if (line?.TrimEnd() != "Fisher-Freeman-Halton exact " + report) return $"the script prints \"{line}\"; the report \"{report}\"";
            return printed.Contains("Kendall tau-b", StringComparison.Ordinal) ? null : "the script stops after the exact test";
        }
        Prints("r by c, the exact test asked for", "ExactChiRbyC", Counts(small, true), Exact);
        Prints("r by c, the exact test not asked for", "ExactChiRbyC", Counts(small, false), Exact);
        Prints("r by c, a large table and the exact test not asked for", "ExactChiRbyC", Counts(large, false), Exact);
        // too large for any search; too large for the full search, which leaves the hybrid approximation; and a search of a few seconds
        double[][] middle = { new double[] { 17, 6, 3, 1, 4 }, new double[] { 9, 5, 5, 2, 3 }, new double[] { 8, 1, 4, 5, 6 }, new double[] { 4, 7, 2, 6, 5 } };
        double[][] hybrid = { new double[] { 30, 25, 40, 20 }, new double[] { 12, 18, 22, 9 }, new double[] { 14, 17, 8, 21 }, new double[] { 25, 11, 19, 16 } };
        Prints("r by c, a table too large for the exact test", "ExactChiRbyC", Counts(large, true), Exact);
        Prints("r by c, a table for the hybrid approximation", "ExactChiRbyC", Counts(hybrid, true), Exact);
        Prints("r by c, a table of middle size", "ExactChiRbyC", Counts(middle, true), Exact);
        // an empty column and a blank cell
        double[][] empty = { small[0], new double[] { 0, 0, 0, 0 }, small[2] };
        Prints("r by c, an empty column", "ExactChiRbyC", Counts(empty, true), Exact);
        // every figure of the report: the empty column takes no part, and the third column keeps its score of 3
        Prints("r by c, the figures with an empty column and an empty row", "ExactChiRbyC", Counts(new[] { new double[] { 17, 6, 0, 3, 1 }, new double[] { 0, 0, 0, 0, 0 }, new double[] { 8, 1, 0, 4, 5 }, new double[] { 2, 6, 0, 3, 7 } }, false), (bag, printed) =>
        {
            foreach ((string line, string keys) in new[] { ("Chi-square =", "chio dfo po"), ("G-square =", "g2 dfo pog2"), ("Chi-square for equality of mean column scores =", "chie dfe pe"), ("Sample correlation (r) =", "r"), ("Cramer's V =", "cramer") })
            {
                string figures = printed.Split('\n').FirstOrDefault(l => l.StartsWith(line, StringComparison.Ordinal));
                double[] ours = figures == null ? null : System.Text.RegularExpressions.Regex.Matches(figures.Substring(line.Length), "-?\\d+(?:\\.\\d+)?").Select(m => double.Parse(m.Value, inv)).ToArray();
                string[] names = keys.Split(' ').Where(bag.ContainsKey).ToArray();
                if (names.Length != keys.Split(' ').Length) return "the report has no " + string.Join(" or ", keys.Split(' ').Except(names)) + ": " + string.Join(" ", bag.Keys);
                double[] report = names.Select(name => Convert.ToDouble(bag[name].AsObject, inv)).ToArray();
                if (ours?.Length != report.Length || ours.Where((v, i) => Math.Abs(v - report[i]) > (names[i].StartsWith("p", StringComparison.Ordinal) ? 1.01e-4 : 1.01e-6) * Math.Max(1, report[i])).Any())
                    return $"{line} script {(ours == null ? "none" : string.Join(" ", ours.Select(v => v.ToString(inv))))}; report {string.Join(" ", report.Select(v => v.ToString("0.######", inv)))}";
            }
            return null;
        });

        // the text histogram of two columns, one with a blank: the script counts the report's bins, the highest first, and puts each column under its own name
        double[] waiting = { 3, 5, 4.5, 8, 12.25, 7, 6.5, 9, 4, 5.5, 6, 7.75, Constant.MISSING, 10, 5 }, weight = Enumerable.Range(0, 15).Select(i => 60 + i * i % 37 + i / 4d).ToArray();
        ChartDefinition chart = null;
        var (textRun, _) = Run("HistogramPlotText", new() { ["data"] = SheetFrame(Workbook, "Text histogram", 0, 0, ("Waiting time", waiting), ("Weight", weight)) }, amend: f =>
        {
            chart = (ChartDefinition)f;
            _ = chart.ScaleParameters;
        });
        chart.IsAscii = true;
        using (IChartRenderer renderer = ChartRendererFactory.ChartRendererFor(chart, (ICanvasFactory)Activator.CreateInstance(typeof(ChartDefinition).Assembly.GetType("StatsDirect.Charting.SvgCanvasFactory", true), true)))
        {
            renderer.Plot(null, false);
            string report = renderer.GetAscii().Replace("\r", ""), script = RunR(RScriptWriter.Write(Record(textRun), null, null).Text, Path.Combine(root, "text-histogram")).Replace("\r", "");
            // the count, the mid-point and whether there is a bar, of each bin, with the titles
            string[] Lines(string text) => System.Text.RegularExpressions.Regex.Matches(text, @"^ *(Distribution of .*?) *$|^ *(\d+)[ |]+(-?\d+(?:\.\d+)?) *([=:*]?)[=*]* *$", System.Text.RegularExpressions.RegexOptions.Multiline)
                .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value + " at " + double.Parse(m.Groups[3].Value, inv).ToString("G6", inv) + (m.Groups[4].Length > 0 ? " with a bar" : "")).ToArray();
            runs++;
            if (Lines(report).Length < 8 || !Lines(report).SequenceEqual(Lines(script))) failures.Add("the text histogram: report " + string.Join("; ", Lines(report)) + " script " + string.Join("; ", Lines(script)) + "\n" + report + "\n" + script);
        }

        foreach (string f in failures) Console.WriteLine("      " + f);
        Check(failures.Count == 0, $"{runs} runs with blanks, missing or extra scores and large tables follow the rules of their reports in R");
    }
}

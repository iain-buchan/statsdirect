using System.Globalization;
using System.Text.Json;
using StatsDirect.R;
using StatsDirect.Templates;
using StatsDirect.UI;

// The script behind Continue in R, written from a report's record and run in R.  No workbook, window or user profile is opened:
// the worksheet's columns are given to the writer as it reads them, with awkward values in them.
internal static partial class Program
{
    /// <summary>MatchIt's pairs for the teaching data with linear terms, as recorded in fixtures/matching-reference.txt
    /// (matching.test.cjs compares that file with MatchIt run afresh): pairs of indexes into the 614 people, treated then control.</summary>
    private static int[][] ReferencePairs(string order, bool caliper)
    {
        var lines = File.ReadAllLines(Path.Combine(fixtures, "matching-reference.txt"));
        int at = Array.IndexOf(lines, "case\tlinear," + order + "," + (caliper ? "0.2" : "0"));
        if (at < 0) throw new System.IO.InvalidDataException("fixtures/matching-reference.txt has no case for " + order + (caliper ? " with a caliper" : ""));
        int[] Row(string key) => lines.Skip(at + 1).TakeWhile(line => !line.StartsWith("case\t", StringComparison.Ordinal))
            .Single(line => line.StartsWith(key + "\t", StringComparison.Ordinal)).Split('\t')[1].Split(',').Select(int.Parse).ToArray();
        int[] treated = Row("treated"), control = Row("control");
        if (treated.Length != control.Length) throw new System.IO.InvalidDataException("fixtures/matching-reference.txt: unequal pair lists");
        return treated.Zip(control, (i, j) => new[] { i, j }).ToArray();
    }

    private static void Writer()
    {
        var csv = People();
        var names = new[] { "Age (training)", "Education", "Race", "Married", "No diploma", "1974", "1975" };
        foreach ((bool include, bool binary) in new[] { (true, false), (false, false), (true, true) })
        {
            // Text from a worksheet is data and never code, whatever it holds.
            const string quoted = "Chris\n\" ; stop('bad code') ; #";
            var frame = new FrameValues();
            for (int j = 1; j <= (include ? 9 : 8); j++)
            {
                object At(string[] r) => j switch
                {
                    1 => r[1] == "1" ? 0.00000001 : 0.000001,
                    4 => r[4] == "black" ? quoted : r[4] == "white" ? "NA" : "  hispan  ",
                    5 => r[5] == "1" ? 1e20 : -1e-7,
                    9 when binary => double.Parse(r[9], CultureInfo.InvariantCulture) > 0 ? "Event" : "No event",
                    _ => double.Parse(r[j], CultureInfo.InvariantCulture)
                };
                var values = csv.Select(At).ToList();
                // A different gap in each input column: those two rows are not part of the analysis and must not reach R.
                values.Insert(0, j == 1 ? null : "EXCLUDED_OBSERVATION");
                values.Insert(41, j == 2 ? null : "EXCLUDED_OBSERVATION");
                frame.Columns.Add(new ColumnValues { Title = "Column " + j, Values = values.ToArray() });
            }
            var vars = names.Select((name, i) => new
            {
                letter = ((char)('B' + i)).ToString(),
                name = i == 2 ? quoted : name,
                kind = i is 2 or 3 or 4 ? "factor" : "linear",
                levels = i switch
                {
                    2 => new[] { quoted, "NA", "hispan" },
                    3 => new[] { "-1e-7", "100000000000000000000" },
                    4 => new[] { "0", "1" },
                    _ => null
                }
            }).ToArray();
            int[] rows = Enumerable.Range(2, 616).Where(i => i != 2 && i != 43).ToArray();
            var settings = new
            {
                exposure = "A", treated = "1e-8", control = "0.000001", outcome = "I", binary,
                @event = binary ? "Event" : "", id = "J", vars, target = "ATT",
                interaction = (int[])null, includeEffect = include, rows
            };
            var record = JsonSerializer.SerializeToElement(new
            {
                // A record names no code of its own: whatever its recipe field says, only the installed recipe is used.
                operation = PropensityRecord.Operation, recipe = "stop('bad code')", parameters = settings,
                inputs = new[] { new
                {
                    kind = "frame", name = "study", path = "Teaching", file = "Teaching", sheet = "Regression",
                    mode = PropensityRecord.Mode,
                    columns = frame.Columns.Select((c, i) => new
                    {
                        title = c.Title, column = i + 1, rows = new[] { 1, 617 }, hasTitle = true, hash = RunRecord.Hash(c.Values)
                    })
                }}
            });
            string kind = include ? binary ? "binary outcome" : "continuous outcome" : "design only";
            Check(RRecipes.Find(record)?.File == "Propensity.analysis.R", kind + ": the installed recipe is found for the record");
            var script = RScriptWriter.Write(record, "Title\nstop('bad code')", p => frame);
            Check(script.HasRecipe && !script.DataUnavailable, kind + ": a script is written (" + script.Detail + ")");
            Check(!script.Text.Contains("EXCLUDED_OBSERVATION"), kind + ": rows outside the analysis are left out of the script");
            Check(script.Text.Contains("\n  outcome = c(") == include, kind + ": the outcome is in the script only when the result was released");
            Check(RScriptWriter.Write(record, "Title", null).DataUnavailable, kind + ": without the worksheet there is no script with data");
            frame.Columns[0].Changed = true;
            Check(RScriptWriter.Write(record, "Title", p => frame).DataUnavailable, kind + ": a column marked as changed is refused");
            frame.Columns[0].Changed = false;
            object kept = frame.Columns[0].Values[23];
            frame.Columns[0].Values[23] = "different";
            Check(RScriptWriter.Write(record, "Title", p => frame).DataUnavailable, kind + ": a column whose values differ from the record is refused");
            frame.Columns[0].Values[23] = kept;
            string output = RunR(script.Text + "\n" +
                "stopifnot(nrow(d)==614, sum(d$treated)==185, d$row[1]==3, d$row[42]==45, d$row[614]==617, abs(diagnostics[2,2]-99.8154)<.0001)\n" +
                (include && !binary ? "stopifnot(abs(difference - 1214.07122329) < 1e-6, abs(se - 798.15462783)<1e-6)\n" : "") +
                (!include ? "stopifnot(!exists('effect'), !('outcome' %in% names(d)))\n" : "") +
                (binary ? "stopifnot(abs(difference)<1, is.finite(se), se>0)\n" : ""));
            Check(output.Contains("99.8154"), kind + ": the script runs in R and gives the weights and the estimate of the guide");
            if (include && !binary)
            {
                var edited = script.Text.Replace("# 1. Check the study population", "spec <- rev(spec[-6L])\n# 1. Check the study population");
                RunR(edited + "\nstopifnot(abs(difference-995.53543174)<1e-6, keys[1]=='x7'," +
                    "balance$label[1]=='1975', abs(balance$t0[1]-mean(d$x7[a]))<1e-8)");
                Check(true, "after dropping 1974 and reversing the terms, the label and values still refer to 1975");
            }
        }
    }

    private static void Pairs()
    {
        var csv = People();
        var names = new[] { "Age (training)", "Education", "Race\nstop(1L)#", "Married", "No diploma", "1974", "1975" };
        foreach (int mode in Enumerable.Range(0, 4))
        foreach ((bool include, bool binary) in new[] { (false, false), (true, false), (true, true) })
        {
            string order = mode < 2 ? "largest" : "data";
            double? caliper = mode % 2 == 1 ? .2 : null;
            var pairs = ReferencePairs(order, caliper.HasValue);
            var frame = new FrameValues();
            for (int j = 1; j <= (include ? 9 : 8); j++)
            {
                object Cell(string[] r) => j switch
                {
                    4 => r[4],
                    9 when binary => double.Parse(r[9], CultureInfo.InvariantCulture) > 0 ? "Event" : "No event",
                    _ => double.Parse(r[j], CultureInfo.InvariantCulture)
                };
                var values = csv.Select(Cell).ToList();
                values.Insert(0, j == 1 ? null : "EXCLUDED_OBSERVATION");
                values.Insert(41, j == 2 ? null : "EXCLUDED_OBSERVATION");
                frame.Columns.Add(new ColumnValues { Title = "C" + j, Values = values.ToArray() });
            }
            var vars = names.Select((name, i) => new
            {
                letter = ((char)('B' + i)).ToString(), name,
                kind = i is 2 or 3 or 4 ? "factor" : "linear",
                levels = i == 2 ? new[] { "black", "hispan", "white" } : i == 3 || i == 4 ? new[] { "0", "1" } : null
            }).ToArray();
            var rows = Enumerable.Range(2, 616).Where(i => i != 2 && i != 43).ToArray();
            var settings = new PropensityRecord.Plan("A", "1", "0", "I", binary, binary ? "Event" : "", "J",
                vars.Select(v => new PropensityRecord.Term(v.letter, v.name, v.kind, v.levels)).ToArray(),
                "ATT", null, include, rows, new PropensityRecord.Matching(order, caliper, pairs));
            RScript Write(PropensityRecord.Plan plan)
            {
                var record = JsonSerializer.SerializeToElement(new
                {
                    operation = PropensityRecord.Operation, recipe = "stop('ignored')", parameters = plan,
                    inputs = new[] { new
                    {
                        kind = "frame", name = "study", path = "Teaching", file = "Teaching", sheet = "Regression",
                        mode = PropensityRecord.Mode,
                        columns = frame.Columns.Select((c, i) => new
                        {
                            title = c.Title, column = i + 1, rows = new[] { 1, 617 }, hasTitle = true, hash = RunRecord.Hash(c.Values)
                        })
                    }}
                });
                return RScriptWriter.Write(record, "Title", p => frame);
            }
            string kind = order + (caliper.HasValue ? ", caliper 0.2, " : ", no caliper, ") +
                (include ? binary ? "binary outcome" : "continuous outcome" : "design only");
            var script = Write(settings);
            Check(script.HasRecipe && !script.DataUnavailable, kind + ": a script is written");
            Check(!script.Text.Contains("EXCLUDED_OBSERVATION"), kind + ": rows outside the analysis are left out of the script");
            Check(script.Text.Contains("\n  outcome = c(") == include, kind + ": the outcome is in the script only when the result was released");
            Check(script.Text.Contains("matching <- list(order = \"" + order + "\", caliper = " + (caliper.HasValue ? "0.2" : "NULL") + ")"),
                kind + ": the order and the caliper can be edited in the script");
            // The script matches afresh in R, and must arrive at the pairs of the report, which are MatchIt's.
            const string scriptCheck = """
                stopifnot(identical(fittedPairs,selected),nrow(d)==614, nrow(matched_pairs)==length(tr),
                          length(tr) == if(is.null(matching$caliper)) 185 else length(reportedMatch$treated),
                          d$row[1]==3, d$row[42]==45, d$row[614]==617,
                          all(matched_pairs$treated_row==d$row[tr]),all(matched_pairs$control_row==d$row[co]))
                if(includeEffect) {
                  ref <- t.test(y[tr], y[co], paired=TRUE)
                  stopifnot(max(abs(as.numeric(effect[3:6])-c(ref$estimate,ref$stderr,ref$conf.int)))<1e-8)
                } else stopifnot(!exists("effect"), !("outcome" %in% names(d)))
                """;
            var text = RunR(script.Text + "\n" + scriptCheck);
            Check(text.Contains("Matched pairs") && text.Contains("Paired ") == include,
                kind + ": the script runs in R, matches the same " + pairs.Length + " pairs and gives the paired result");
            var m = settings.matching;
            int refused = 0;
            void Refuse(PropensityRecord.Matching match)
            {
                if (!Write(settings with { matching = match }).DataUnavailable) throw new InvalidOperationException(kind + ": an invalid matching plan was accepted (" + refused + ")");
                refused++;
            }
            if (!Write(settings with { target = "ATO" }).DataUnavailable) throw new InvalidOperationException(kind + ": matching for another population was accepted");
            Refuse(m with { order = "pwn()" });
            Refuse(m with { caliper = -1.0 });
            Refuse(m with { pairs = new[] { pairs[0], pairs[0] } });
            Refuse(m with { pairs = new[] { pairs[1], pairs[0] } });
            Refuse(m with { pairs = new[] { new[] { 0, 1 }, new[] { 1, 2 } } });
            Refuse(m with { pairs = new[] { new[] { 0, 1 }, new[] { 2, 3 } } });
            Refuse(m with { pairs = new[] { new[] { 0, 900 }, new[] { 2, 3 } } });
            Check(refused == 7, kind + ": a record with another population, an unknown order, a negative caliper or pairs that are repeated, out of order, " +
                "of the wrong groups or out of range is refused");
            Check(Write(settings with { matching = m with { pairs = new[] { pairs[0] } } }).DataUnavailable == include,
                kind + ": one pair is a design and not enough for a result");
            if (mode == 0 && include && !binary)
            {
                // A user who edits the order and the caliper in the script gets the match for those choices.
                var edited = script.Text.Replace("matching <- list(order = \"largest\", caliper = NULL)",
                                               "matching <- list(order = \"data\", caliper = 0.2)");
                Check(edited != script.Text, "the editable matching line is in the script");
                RunR(edited + "\nstopifnot(identical(fittedPairs,selected), length(tr)<185)");
                Check(true, "an edited order and caliper give the match for those choices in R");
                var refit = script.Text.Replace("# 1. Check the study population", "d$x1[1] <- 27\n# 1. Check the study population");
                RunR(refit + "\nstopifnot(abs(difference-729.35735595)<1e-6, identical(fittedPairs,selected)," +
                    "sum(matched_pairs$control_row != reportedMatch$control)==93L)");
                Check(true, "editing age recomputes 93 changed controls against the reviewed worksheet rows");
            }
        }
    }
}

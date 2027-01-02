using System.Text;
using StatsDirect.Data;
using StatsDirect.R;
using StatsDirect.Templates;

internal static partial class Program
{
    private static void DecimalTargets(DataFrame frame, int column, Dictionary<int, double> targets) =>
        typeof(DoubleVariable).GetField("DecimalCalculations", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.SetValue(frame.Variables[column], targets);

    private static void CheckWilcoxonPrecision()
    {
        RRecipes.Folder = Metadata("Recipes");
        var replay = new StringBuilder();
        int cases = 0;

        // Supply the intended signed differences independently of the subtraction.
        // Count every assignment of signs to the mid-ranks for these small samples.
        void Verify(string label, double[] first, double[] second, double[] expected, bool calculated = false, bool checkGaps = false)
        {
            var frame = new DataFrame();
            frame.Variables.Add(Column("First", first));
            if (second != null) frame.Variables.Add(Column("Second", second));
            if (calculated) DecimalTargets(frame, 0, new() { [0] = 6.7 });
            var (run, output) = Run("Wilcoxon", new() { ["data"] = frame, ["gamma"] = .95 });
            ParameterBag bag = output.ParameterBag;
            double[] nz = expected.Where(v => v != 0).ToArray();
            double[] size = nz.Select(Math.Abs).ToArray();
            double[] ranks = size.Select(v => size.Count(t => t < v) + (1 + size.Count(t => t == v)) / 2.0).ToArray();
            double w = ranks.Where((_, i) => nz[i] > 0).Sum();
            double[] all = Enumerable.Range(0, 1 << nz.Length)
                .Select(mask => ranks.Where((_, i) => (mask & (1 << i)) != 0).Sum()).ToArray();
            double lower = all.Count(v => v <= w) / (double)all.Length;
            double upper = all.Count(v => v >= w) / (double)all.Length;
            double two = Math.Min(1, 2 * Math.Min(lower, upper));
            double Number(ParameterBag b, string key) => Convert.ToDouble(b[key].AsObject, inv);
            double observed = double.Parse(bag["sum"].AsString.Split('=').Last(), inv);
            Check(Number(bag, "non_0") == nz.Length && observed == w &&
                  Math.Abs(Number(bag, "p_l") - lower) < 1e-13 && Math.Abs(Number(bag, "p_u") - upper) < 1e-13 &&
                  Math.Abs(Number(bag, "p_2") - two) < 1e-13, $"Signed ranks {label}: {nz.Length} ranked, W+ = {w}, P = {two}");

            // At 95%, K is 1 for six pairs and 3 for seven. The interval includes all
            // original differences, including those set aside for the sign test.
            var record = Record(run);
            var columns = record.GetProperty("inputs").EnumerateArray()
                .Single(v => v.GetProperty("name").GetString() == "data").GetProperty("columns");
            double[] Read(int i) => columns[i].GetProperty("values").EnumerateArray().Select(v => v.GetDouble()).ToArray();
            double[] x = Read(0), y = second == null ? null : Read(1);
            Check(record.GetProperty("originalMeasurements").GetBoolean(), "New signed ranks record source precision");
            if (calculated) Check(x[0] == 6.7 && y[0] == 6.7, "The computed mean and the reading agree");
            else Check(x.SequenceEqual(first) && (second == null || y.SequenceEqual(second)), "Supplied observations survive acquisition");
            double[] raw = x.Select((v, i) => v - (y?[i] ?? 0)).ToArray();
            if (checkGaps) Check(raw.SequenceEqual(expected), $"Signed ranks {label}: recorded differences after acquisition");
            double[] averages = raw.SelectMany((v, i) => raw.Skip(i).Select(u => (v + u) / 2)).Order().ToArray();
            int k = raw.Length == 6 ? 1 : 3;
            double median = (averages[(averages.Length - 1) / 2] + averages[averages.Length / 2]) / 2;
            double[] limits = { averages[k - 1], median, averages[^k] };
            var interval = ((IList<ParameterBag>)bag["*conf"].AsObject)[0];
            bool Same(double a, double b) => a == b || Math.Abs(a - b) <= Math.Abs(b) * 2e-15;
            Check(Same(Number(interval, "from"), limits[0]) && Same(Number(interval, "med_diff"), limits[1]) &&
                  Same(Number(interval, "to"), limits[2]), $"Signed ranks {label}: Walsh median and limits");

            var script = RScriptWriter.Write(record, null, null);
            string Vec(params double[] v) => RScriptWriter.Vector(v.Cast<object>().ToArray());
            replay.AppendLine("local({").AppendLine(script.Text)
                .AppendLine($"stopifnot(all(first=={Vec(x)}), all(d=={Vec(raw)}))")
                .AppendLine(y == null ? "stopifnot(is.null(second))" : $"stopifnot(all(second=={Vec(y)}))")
                .AppendLine($"stopifnot(length(nz)=={nz.Length}, all(r=={Vec(ranks)}), Tplus=={Vec(w)}, K=={k},")
                .AppendLine($"          lower=={Vec(lower)}, upper=={Vec(upper)})")
                .AppendLine($"expected <- {Vec(limits)}")
                .AppendLine("stopifnot(all(abs(c(a[K], median(a), rev(a)[K]) - expected) <= 2e-15 * abs(expected)))")
                .AppendLine("cat('SIGNED_RANKS_VERIFIED\\n')").AppendLine("})");
            cases++;
        }

        void Shift(string label, double origin, double[] delta, bool reverse = false)
        {
            double[] first = delta.Select(d => origin + d).ToArray(), second = Enumerable.Repeat(origin, delta.Length).ToArray();
            if (reverse) Verify(label, second, first, delta.Select(v => -v).ToArray());
            else Verify(label, first, second, delta);
        }
        double[] six = { .25, 1, 2, 3, 4, 5 };
        Shift("positive origin", 1e14, six);
        Shift("negative origin", -1e14, six);
        Shift("reversed", 1e14, six, true);
        Shift("whole numbers", 4e14, new double[] { 1, 4, 8, 12, 16, 20 });
        Shift("adjacent integers", 1e15, new double[] { 1, -2, 3, 4, 5, 6 });
        Shift("different ranks", 1e14, new double[] { .25, -.5, 1, 2, 3, 4 });
        Shift("serial days", 46000, new double[] { Math.ScaleB(1, -33), 1, 2, 3, 4, 5 });
        Shift("large readings", 1e6, new double[] { Math.ScaleB(22, -33), 1, 2, 3, 4, 5 });
        Verify("whole difference on fractional coordinates", [.25, 1e15 + .125, 1.25, 2, 3, 4, 5],
            [0, 1e15 + 1.125, 0, 0, 0, 0, 0], [.25, -1, 1.25, 2, 3, 4, 5], checkGaps: true);
        // Selection is the point at which an analysis can still be stopped
        // before a different pair is recorded as equal or loses its sign.
        foreach ((double origin, double gap) in new[] { (9d, 9.00000000000001 - 9), (46000d, Math.ScaleB(8, -37)),
            (1e14, .125), (1e13, .015625), (1e14, .25), (1e15, 1d), (9d, 0d), (6.7, (6.6 + 6.8) / 2 - 6.7), (6.7, (6.8 + 6.6) / 2 - 6.7) })
        foreach (bool reverse in new[] { false, true })
        {
            double[] a = [origin + gap, 1, 2, 3, 4, 5], b = [origin, 0, 0, 0, 0, 0];
            var selected = SheetFrame(Workbook, "Pairs", 0, 0, ("First", reverse ? b : a), ("Second", reverse ? a : b));
            if (origin == 6.7) DecimalTargets(selected, reverse ? 1 : 0, new() { [0] = 6.7 });
            bool review = origin == 9 && gap != 0, equal = origin == 6.7 || gap == 0;
            bool stopped = false;
            StepOutput output = null;
            try { output = Run("Wilcoxon", new() { ["data"] = selected, ["gamma"] = .95 }).output; }
            catch (Exception ex) when (ex.Message.Contains("Check the precision of the original pair")) { stopped = true; }
            Check(stopped == review && (review ? a[0] == origin + gap && b[0] == origin :
                output.ParameterBag["p_2"].AsDouble == (equal ? .0625 : .03125)),
                $"Worksheet {origin:R} with gap {gap:R}, reverse {reverse} checks signs before testing");
        }
        // Means of two readings, in both columns or beside one reading, and the same
        // readings as whole numbers. Equal pairs are left out and never stop the test.
        var draw = new Random(20270102);
        for (int table = 0; table < 40; table++)
        {
            const int n = 30;
            double[] before = new double[n], after = new double[n], whole1 = new double[n], whole2 = new double[n];
            int equalPairs = 0;
            for (int i = 0; i < n; i++)
            {
                int level = draw.Next(65, 85), a1 = level + draw.Next(-2, 3), a2 = table % 2 == 0 ? level + draw.Next(-2, 3) : a1,
                    b1 = level + draw.Next(-3, 2), b2 = level + draw.Next(-3, 2);
                before[i] = table % 2 == 0 ? (a1 / 10.0 + a2 / 10.0) / 2 : a1 / 10.0;
                after[i] = (b1 / 10.0 + b2 / 10.0) / 2;
                whole1[i] = a1 + a2; whole2[i] = b1 + b2;
                if (whole1[i] == whole2[i]) equalPairs++;
            }
            ParameterBag Ranks(double[] first, double[] second)
            {
                var frame = SheetFrame(Workbook, "Means", 0, 0, ("Before", first), ("After", second));
                if (first == before)
                {
                    if (table % 2 == 0) DecimalTargets(frame, 0, Enumerable.Range(0, n).ToDictionary(i => i, i => whole1[i] / 20.0));
                    DecimalTargets(frame, 1, Enumerable.Range(0, n).ToDictionary(i => i, i => whole2[i] / 20.0));
                }
                return Run("Wilcoxon", new() { ["data"] = frame, ["gamma"] = .95 }).output.ParameterBag;
            }
            ParameterBag decimals = Ranks(before, after), wholes = Ranks(whole1, whole2);
            Check(Convert.ToDouble(decimals["non_0"].AsObject) == n - equalPairs && Convert.ToDouble(wholes["non_0"].AsObject) == n - equalPairs &&
                decimals["p_2"].AsDouble == wholes["p_2"].AsDouble,
                $"Means of two readings, worksheet {table}: {equalPairs} equal pairs left out, same P as whole numbers");
        }
        Verify("mean of two beside one reading", new[] { (6.6 + 6.8) / 2, 8, 9, 10, 11, 12 }, new[] { 6.7, 7, 7, 7, 7, 7 },
            new double[] { 0, 1, 2, 3, 4, 5 }, calculated: true);
        Verify("clock pair retains the measurement", new[] { 46000 + Math.ScaleB(9, -37), 46001, 46002, 46003, 46004, 46005 },
            Enumerable.Repeat(46000d, 6).ToArray(), new double[] { Math.ScaleB(9, -37), 1, 2, 3, 4, 5 }, checkGaps: true);
        // Use an origin where acquisition preserves each binary step to check the rank boundary itself.
        foreach (int steps in new[] { 7, 8, 9 })
        {
            double small = Math.ScaleB(steps, -6);
            Verify($"{steps} binary steps", new[] { 1e14 + small, 1e14 + 1, 1e14 + 2, 1e14 + 3, 1e14 + 4, 1e14 + 5 },
                Enumerable.Repeat(1e14, 6).ToArray(), new[] { small, 1, 2, 3, 4, 5 }, checkGaps: true);
        }
        foreach (double gap in new[] { 0, 1e-11, 1e-10, 1e-9, 1e-8 })
        {
            double[] raw = { 1, -2, 2 + gap, 3, 4, 5, 6 };
            Verify($"one column, gap {gap}", raw.ToArray(), null, raw, checkGaps: true);
            Verify($"vs zero, gap {gap}", raw.ToArray(), new double[7], raw, checkGaps: true);
        }
        foreach (double scale in new[] { .125, 1, 1024 })
        foreach (double gap in new[] { 1e-10, 1e-11, Math.ScaleB(1, -36), Math.ScaleB(1, -48) })
        {
            // The established tie key can recognise 2 in a supplied
            // difference, but the recorded reading and Walsh values stay raw.
            double[] input = new double[] { 1, -2, 2 + gap, 3, 4, 5, 6 }.Select(v => v * scale).ToArray();
            double[] ranked = input.ToArray();
            if (gap == Math.ScaleB(1, -48) || (gap == Math.ScaleB(1, -36) && scale != 1024))
                ranked[2] = 2 * scale;
            string label = $"scale {scale}, gap {gap}";
            Verify("single " + label, input.ToArray(), null, ranked);
            Verify("paired " + label, input.ToArray(), new double[7], ranked);
            Verify("reverse " + label, new double[7], input.ToArray(), ranked.Select(v => -v).ToArray());
        }
        Verify("decimal tie", new[] { .4, .2, 1, 2, 3, 4, 5 }, new[] { .3, .3, 0, 0, 0, 0, 0 },
            new[] { .1, -.1, 1, 2, 3, 4, 5 });

        foreach (int exponent in new[] { -33, -34, -54, -58 })
        foreach (double unit in new[] { 1.0, 1e-10 })
        foreach (int sign in new[] { 1, -1 })
        {
            double[] exact = [sign * Math.ScaleB(1, exponent), unit, 2 * unit, 3 * unit, 4 * unit, 5 * unit];
            double[] ranked = exact.ToArray();
            string label = $"retained sign {sign} × 2^{exponent}, unit {unit}";
            Verify(label, exact.ToArray(), null, ranked, checkGaps: true);
            Verify(label + " paired", exact.ToArray(), new double[6], ranked, checkGaps: true);
            Verify(label + " reverse", new double[6], exact.ToArray(), ranked.Select(x => -x).ToArray(), checkGaps: true);
        }

        // A computed cancellation and a real reading can have the same
        // magnitude. Save and reopen the unmodified readings and the decision.
        foreach (var (count, route) in new[] { (1, 0), (1, 1), (1, -1), (161, 0) })
        foreach (int sign in new[] { 1, -1 })
        {
            double small = sign * Math.ScaleB(1, -33);
            double[] readings = [small, StatsDirect.Numerics.Constant.MISSING, .. Enumerable.Repeat(small, count), 1, 2, 3, 4, 5];
            var variable = Column("Differences", readings.ToArray());
            typeof(DoubleVariable).GetField("PossibleCancellations", System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic).SetValue(variable, Enumerable.Range(2, count).ToDictionary(i => i, _ => true));
            var zeros = Column("Reference", new double[readings.Length]);
            var input = new DataFrame(route < 0 ? zeros : variable);
            if (route != 0) input.Variables.Add(route < 0 ? variable : zeros);
            var (run, output) = Run("Wilcoxon", new() { ["data"] = input, ["gamma"] = .95 });
            var saved = Record(run);
            using var restored = System.Text.Json.JsonDocument.Parse(saved.GetRawText());
            var script = RScriptWriter.Write(restored.RootElement, null, null);
            double expectedP = sign > 0 ? .03125 : .0625;
            Check(Convert.ToInt32(output.ParameterBag["non_0"].AsObject) == 6 &&
                output.ParameterBag["p_2"].AsDouble == expectedP &&
                saved.GetProperty("values").GetProperty("wilcoxonZeroCount").GetInt32() == count,
                $"Only formula remainders lose their signs, including across chunks ({count}, {sign}, {route})");
            string rawName = route < 0 ? "second" : "first";
            replay.AppendLine("local({").AppendLine(script.Text)
                .AppendLine($"raw <- {rawName}")
                .AppendLine($"stopifnot(raw[1]=={sign}*2^-33, is.na(raw[2]), all(raw[3:{count + 2}]==raw[1]),")
                .AppendLine($"  d[1]=={(route < 0 ? -1 : 1)}*raw[1], all(d[2:{count + 1}]==0), length(nz)==6, 2*min(lower,upper)=={expectedP.ToString(inv)})")
                .AppendLine("cat('SIGNED_RANKS_VERIFIED\n')").AppendLine("})");
            cases++;
            if (count == 161 && sign == 1)
            {
                var partial = System.Text.Json.Nodes.JsonNode.Parse(saved.GetRawText());
                partial["values"].AsObject().Remove("wilcoxonRows160");
                var incomplete = RScriptWriter.Write(System.Text.Json.JsonSerializer.SerializeToElement(partial), null, null);
                replay.AppendLine("stopifnot(inherits(try(local({").AppendLine(incomplete.Text)
                    .AppendLine("}), silent=TRUE),'try-error'))");
            }
        }
        // A long worksheet is read again on replay. Its old positions must
        // never silently suppress fresh observations following an edit.
        var longColumn = Enumerable.Range(0, 5010).Select(i => (double)i + 1).ToArray();
        longColumn[0] = Math.ScaleB(1, -33);
        var sheet = SheetFrame(Workbook, "Signs", 0, 0, ("Difference", longColumn));
        typeof(DoubleVariable).GetField("PossibleCancellations", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic).SetValue(sheet.Variables[0], new Dictionary<int, bool> { [0] = true });
        var pointer = Record(Run("Wilcoxon", new() { ["data"] = sheet, ["gamma"] = .95 }).run);
        var current = longColumn.Cast<object>().ToArray();
        current[0] = 1.0;
        var changed = RScriptWriter.Write(pointer, null, location =>
        {
            Check(location.SignedRanks, "The worksheet reader knows to preserve the supplied signs before checking the values");
            return new FrameValues { Columns = { new ColumnValues { Title = "Difference", Changed = true, Values = current } } };
        });
        Check(changed.Text.Contains("Run signed ranks again"), "Changed referenced data cannot inherit formula zeroes");
        string text = RunR(replay.ToString(), Path.Combine(TemporaryRoot, "wilcoxon-precision"));
        Check(text.Split("SIGNED_RANKS_VERIFIED").Length == cases + 1, $"All {cases} signed-rank scripts reproduce ranks, exact tails and Walsh limits");
    }
}

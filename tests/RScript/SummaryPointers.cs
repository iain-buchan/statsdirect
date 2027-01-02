using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using StatsDirect.R;
using StatsDirect.Templates;

internal static partial class Program
{
    private static void CheckSummaryPointers()
    {
        RRecipes.Folder = Metadata("Recipes");
        double[] source = [52.3 - 52.1, 1, 2, 3], used = [.2, 1, 2, 3], tiny = [Math.ScaleB(1, -54), 1, 2, 3];
        var frame = SheetFrame(Workbook, "Summaries", 0, 0, ("Recovered", source.ToArray()), ("Original", tiny.ToArray()));
        DecimalTargets(frame, 0, new() { [0] = .2 });
        var (run, _) = Run("UnivariateSummary", new()
        {
            ["data"] = frame, ["gamma"] = .95, ["report-centile-type"] = "1",
            ["report-udca"] = .05, ["report-udcb"] = .95, ["output-to-frame"] = false
        });
        JsonElement record = Record(run);
        JsonElement input = record.GetProperty("inputs").EnumerateArray().Single(i => i.GetProperty("name").GetString() == "data");
        string Hash(double[] a) => RunRecord.Hash(a.Cast<object>());
        var pointer = FramePointer.FromRun(input, record);
        Check(pointer.OriginalMeasurements && pointer.Columns[0].SummaryDecimals && !pointer.Columns[1].SummaryDecimals,
            "Only the column whose decimals were recovered is marked on the summary pointer");
        Check(pointer.Columns[0].Hash == Hash(source) && Hash(source) != Hash(used) && pointer.Columns[1].Hash == Hash(tiny),
            "Both summary pointers identify the exact source, including the digits lost on recovery");
        var held = record.GetProperty("data").GetProperty("data");
        Check(held.GetProperty("Recovered")[0].GetDouble() == source[0] && held.GetProperty("Original")[0].GetDouble() == tiny[0],
            "A small summary holds both original worksheet measurements");

        foreach (bool calculated in new[] { false, true })
        {
            var pair = SheetFrame(Workbook, "Ambiguity", 0, 0, ("Readings", new double[] { 16.1 - 15.1, 32.2 - 31.2 }));
            if (calculated) DecimalTargets(pair, 0, new() { [0] = 1, [1] = 1 });
            var host = new Host(new()
            {
                ["data"] = pair, ["gamma"] = .95, ["report-centile-type"] = "1",
                ["report-udca"] = .05, ["report-udcb"] = .95, ["output-to-frame"] = false
            });
            ITemplateProcessor processor = new StatsDirect.TemplateProcessing.TemplateProcessor(host);
            processor.Execute(Load("UnivariateSummary"), new ParameterBag());
            Check(host.Notices.Any(m => m.Contains("constant column")) == calculated,
                "Only confirmed decimal arithmetic that removes the spread triggers the warning");
        }

        var batch = new StringBuilder();
        void Replay(RScript script, double[] expected, bool changed, string label)
        {
            Check(script.HasRecipe && !script.DataUnavailable &&
                script.Text.Contains("\"Recovered\" has changed") == changed && !script.Text.Contains("\"Original\" has changed"),
                label + " warns only about changed measurements");
            string Vector(double[] x) => RScriptWriter.Vector(x.Cast<object>().ToArray());
            batch.AppendLine("local({").AppendLine(script.Text)
                .AppendLine($"stopifnot(all(samples[[1]] == {Vector(expected)}), all(samples[[2]] == {Vector(tiny)}))")
                .AppendLine("cat('POINTER_OK\\n')").AppendLine("})");
        }
        Replay(RScriptWriter.Write(record, null, _ => throw new Exception("Embedded run read its source")), used, false, "Embedded summary");

        // An identical reading from a different source in the same column
        // must survive both the embedded and workbook-backed replay paths.
        double[] same = [source[0], source[0], 2, 3];
        var mixed = SheetFrame(Workbook, "Summaries", 0, 0, ("Recovered", same.ToArray()), ("Original", tiny.ToArray()));
        DecimalTargets(mixed, 0, new() { [1] = .2 });
        var (mixedRun, _) = Run("UnivariateSummary", new()
        {
            ["data"] = mixed, ["gamma"] = .95, ["report-centile-type"] = "1",
            ["report-udca"] = .05, ["report-udcb"] = .95, ["output-to-frame"] = false
        });
        JsonElement mixedRecord = Record(mixedRun);
        double[] subset = [same[0], .2, 2, 3];
        var embedded = RScriptWriter.Write(mixedRecord, null, null);
        Check(embedded.Text.Contains("verified decimal calculations"), "Decimal recovery is identified in the script");
        Replay(embedded, subset, false, "Mixed source positions in embedded summary");

        // Remove the snapshot, as in a larger record. Hash the reopened workbook
        // independently before the writer applies the recorded decimal choice.
        JsonObject saved = JsonNode.Parse(record.GetRawText()).AsObject();
        saved.Remove("data");
        RScript Reopen(double[] first, bool original = true)
        {
            using var reopened = JsonDocument.Parse(saved.ToJsonString());
            return RScriptWriter.Write(reopened.RootElement, null, p =>
            {
                Check(p.OriginalMeasurements == original, "The reopened summary carries its own acquisition rule");
                var result = new FrameValues();
                foreach (double[] x in new[] { first, tiny })
                {
                    var column = p.Columns[result.Columns.Count];
                    result.Columns.Add(new ColumnValues { Title = column.Title, Values = x.Cast<object>().ToArray(), Changed = column.Hash != Hash(x) });
                }
                return result;
            });
        }
        var old = saved;
        saved = JsonNode.Parse(mixedRecord.GetRawText()).AsObject();
        saved.Remove("data");
        Replay(Reopen(same), subset, false, "Mixed source positions in reopened summary");
        saved = old;
        Replay(Reopen(source), used, false, "Reopened original summary");
        Replay(Reopen(used), used, true, "Worksheet replaced by the former settled values");
        double[] altered = [Math.BitIncrement(source[0]), 1, 2, 3];
        Check((double)RunRecord.Settled([altered.Cast<object>().ToArray()])[0][0] == .2,
            "The altered input would have matched after settling");
        Replay(Reopen(altered), altered, true, "One binary step of genuine change");

        // Older records may identify either the original or the settled column.
        // Neither should be interpreted as a new original-measurements request.
        saved.Remove("originalMeasurements");
        var col = saved["inputs"].AsArray().Single(i => i["name"].GetValue<string>() == "data")["columns"][0].AsObject();
        col.Remove("summaryDecimals");
        Replay(Reopen(source, false), source, false, "Legacy exact pointer");
        col["hash"] = Hash(used);
        Replay(Reopen(source, false), used, false, "Legacy settled pointer");
        Replay(Reopen(tiny, false), tiny, true, "Legacy pointer with a new nonzero reading");
        string result = RunR(batch.ToString(), Path.Combine(TemporaryRoot, "summary-pointers"));
        Check(result.Split("POINTER_OK").Length == 10, "All nine summary records replay the verified values in R");
    }
}

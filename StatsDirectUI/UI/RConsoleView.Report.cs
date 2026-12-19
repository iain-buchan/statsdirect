#nullable enable
using StatsDirect.R;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace StatsDirect.UI;

internal sealed partial class RConsoleView
{
    private sealed class ReportRun(uint commandId, int number, string origin)
    {
        internal uint CommandId { get; } = commandId;
        internal int Number { get; } = number;
        internal string Origin { get; } = origin;
        internal string Preview { get; set; } = "";
        internal string? Status { get; set; }
        internal bool ReplayOmitted { get; set; }
        internal bool UnattributedChart { get; set; }
        internal object Choice => new { commandId = CommandId, number = Number, origin = Origin, preview = Preview };
    }

    private readonly Dictionary<uint, ReportRun> reportRuns = new();
    private int reportRunNumber;
    private ReportRun? activeReportRun;

    private JsonElement TrackReportRun(JsonElement item, string? type)
    {
        if (type is "commandAccepted" or "commandFinished" or "inputEcho"
            && item.TryGetProperty("commandId", out var command) && command.ValueKind == JsonValueKind.Number
            && command.TryGetUInt32(out uint id))
        {
            if (type == "commandAccepted")
            {
                activeReportRun = new ReportRun(id, ++reportRunNumber, item.GetProperty("origin").GetString() ?? "console");
                reportRuns.Add(id, activeReportRun);
                // No earlier run can still have an event in the 500-event replay.
                if (reportRuns.Count > 500) reportRuns.Remove(reportRuns.Keys.Min());
            }
            else if (reportRuns.TryGetValue(id, out var run))
            {
                if (type == "commandFinished")
                    return FinishReportRun(item, run, item.GetProperty("status").GetString() ?? "error");
                string source = item.GetProperty("text").GetString() ?? "";
                var firstLine = source.AsSpan().TrimStart();
                int end = firstLine.IndexOfAny('\r', '\n');
                if (end >= 0) firstLine = firstLine[..end].TrimEnd();
                int length = Math.Min(45, firstLine.Length);
                if (length > 0 && char.IsHighSurrogate(firstLine[length - 1])) length--;
                run.Preview = firstLine[..length].ToString() + (length < firstLine.Length ? "…" : "");
            }
        }
        else if (type == "plot" && activeReportRun != null && !item.TryGetProperty("commandId", out _))
            activeReportRun.UnattributedChart = true;
        else if (activeReportRun is { } stopped && (type == "exited" ||
                 type == "state" && item.GetProperty("state").ValueEquals("stopped"u8)))
            return FinishReportRun(item, stopped, "stopped");
        return item;
    }

    private JsonElement FinishReportRun(JsonElement item, ReportRun run, string status)
    {
        run.Status = status;
        if (ReferenceEquals(activeReportRun, run)) activeReportRun = null;
        var fields = item.Deserialize<Dictionary<string, JsonElement>>()!;
        fields["reportRun"] = JsonSerializer.SerializeToElement(run.Choice);
        return JsonSerializer.SerializeToElement(fields);
    }

    private void NoteReportReplayOmission(JsonElement dropped)
    {
        if (dropped.GetProperty("type").GetString() is "output" or "plot"
            && dropped.TryGetProperty("commandId", out var command)
            && command.ValueKind == JsonValueKind.Number && command.TryGetUInt32(out uint id)
            && reportRuns.TryGetValue(id, out var run))
            run.ReplayOmitted = true;
    }

    internal async Task<string> ReportOutputAsync(uint commandId, string scriptTitle)
    {
        if (NativeState is not ("ready" or "stopped"))
            throw new InvalidOperationException("Wait for R to finish before adding its output to a report.");
        if (!reportRuns.TryGetValue(commandId, out var run) || run.Status == null)
            throw new InvalidOperationException("Choose a completed R run to add to the report.");
        string sourceSession = sessionId;
        long sourceGeneration = generation;
        string json = await ExecuteAsync("window.StatsDirectRConsole.reportOutput(" + commandId.ToString(CultureInfo.InvariantCulture) + ")");
        if (closing || sourceSession != sessionId || sourceGeneration != generation || NativeState is not ("ready" or "stopped"))
            throw new InvalidOperationException("The R session changed. Choose the run again.");

        using var transcript = JsonDocument.Parse(json);
        var result = new StringBuilder();
        var text = new StringBuilder();

        void FlushText()
        {
            if (text.Length == 0) return;
            string output = text.ToString().TrimEnd();
            if (output.Length > 0) result.Append("<pre>").Append(WebUtility.HtmlEncode(output)).Append("</pre>");
            text.Clear();
        }

        foreach (var entry in transcript.RootElement.GetProperty("entries").EnumerateArray())
        {
            switch (entry.GetProperty("kind").GetString())
            {
                case "output":
                    text.Append(entry.GetProperty("text").GetString());
                    break;
                case "plot" when entry.GetProperty("hasPreview").GetBoolean():
                    FlushText();
                    var plot = FindPlot(entry.GetProperty("plotId").GetString()!, entry.GetProperty("revision").GetInt64());
                    string label = WebUtility.HtmlEncode(entry.GetProperty("label").GetString() ?? "R chart");
                    string source = plot.GetProperty("preview").GetString()!;
                    const string svgPrefix = "data:image/svg+xml;base64,";
                    const string pngPrefix = "data:image/png;base64,";
                    if (source.StartsWith(svgPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        string svg = Encoding.UTF8.GetString(Convert.FromBase64String(source[svgPrefix.Length..]));
                        var vector = RResultsParser.VectorPicture(ScriptOutputView.Sanitised(svg));
                        result.Append(vector.Svg);
                    }
                    else if (source.StartsWith(pngPrefix, StringComparison.Ordinal))
                    {
                        result.Append("<img alt=\"").Append(label).Append("\" src=\"").Append(source).Append("\" />");
                    }
                    break;
            }
            if ((long)result.Length + text.Length > 16 * 1024 * 1024)
                throw new InvalidOperationException("This R output is too large to add at once. Clear the console and rerun the part you want to keep.");
        }

        FlushText();
        if (result.Length == 0) throw new InvalidOperationException("The chosen R run has no output left in the console.");
        var heading = new StringBuilder("<h2>R output</h2><p>");
        heading.Append(WebUtility.HtmlEncode(scriptTitle)).Append(" · Run ").Append(run.Number);
        heading.Append(run.Origin switch { "script" => " (script)", "continueInR" => " (Continue in R)", _ => " (console command)" });
        heading.Append("</p>");
        if (run.Status != "ok")
            heading.Append(run.Status switch
            {
                "interrupted" => "<p>This R run was interrupted.</p>",
                "stopped" => "<p>The R session stopped during this run.</p>",
                _ => "<p>This R run ended with an error.</p>"
            });
        if (run.UnattributedChart || transcript.RootElement.GetProperty("omitted").GetBoolean())
            heading.Append("<p>Some output or charts from this run are unavailable in the console.</p>");
        return result.Insert(0, heading.ToString()).ToString();
    }
}

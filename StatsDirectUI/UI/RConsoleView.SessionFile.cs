#nullable enable
using StatsDirect.R.Interactive;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StatsDirect.UI;

// What the Console holds, for an R session file (RSessionFile), and a saved session's Console shown again.
internal sealed partial class RConsoleView
{
    // Events the session has raised wait in a queue for the window's next tick; what is saved, or asked about, is all of them
    private void ApplyQueuedSessionEvents()
    {
        while (true)
        {
            int waiting;
            lock (sessionEvents) waiting = sessionEvents.Count;
            if (waiting == 0 || closing || IsDisposed) return;
            DrainSessionEvents(SessionEventBatchSize);
            lock (sessionEvents) if (sessionEvents.Count >= waiting) return;
        }
    }

    /// <summary>Whether R has shown anything in this window: a command, output or a chart.</summary>
    internal bool HasOutput
    {
        get
        {
            ApplyQueuedSessionEvents();
            return history.Any(item => item.GetProperty("type").GetString() is "inputEcho" or "output" or "plot");
        }
    }

    /// <summary>What the Console shows, in order: commands, the text R wrote, notices, and each chart once, as it last was.</summary>
    internal IReadOnlyList<RSessionFile.Entry> SessionEntries()
    {
        ApplyQueuedSessionEvents();
        var entries = new List<RSessionFile.Entry>();
        foreach (var item in history)
        {
            long? run = item.TryGetProperty("commandId", out var command) && command.ValueKind == JsonValueKind.Number ? command.GetInt64() : null;
            string text = String(item, "text") ?? "";
            switch (item.GetProperty("type").GetString())
            {
                case "inputEcho":
                    entries.Add(new("input", text, Prompt: String(item, "prompt") ?? "> ", Run: run));
                    break;
                case "output":
                    if (text.Length == 0) break;
                    string stream = String(item, "stream") == "stderr" ? "stderr" : "stdout";
                    if (entries.Count > 0 && entries[^1] is { Type: "output" } last && last.Stream == stream && last.Run == run)
                        entries[^1] = last with { Text = last.Text + text };
                    else
                        entries.Add(new("output", text, Stream: stream, Run: run));
                    break;
                case "notice":
                    if (text.Length > 0) entries.Add(new("notice", text));
                    break;
                case "plot":
                    string? id = String(item, "plotId"), path = String(item, "path");
                    if (id == null || path == null || !latestPlots.TryGetValue(id, out var latest)
                        || latest.GetProperty("revision").GetInt64() != item.GetProperty("revision").GetInt64()
                        || !IsSessionChart(path) || !File.Exists(path)) break;
                    entries.Add(new("chart", Chart: path, Mime: String(item, "mime") ?? "image/svg+xml", Label: String(item, "label") ?? "", Run: run));
                    break;
            }
        }
        return entries;
    }

    private static string? String(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>
    /// Shows a saved session's Console in this window's R, which has started and is idle, followed by a notice.  Nothing is run: the
    /// commands are shown as they were, with what they wrote.  Each chart is copied into this session's output folder, so that it
    /// opens, copies and goes into a report as a chart drawn here does, and is only ever shown as a picture.
    /// </summary>
    internal void ShowSavedSession(IReadOnlyList<RSessionFile.Entry> entries, string notice)
    {
        var session = Session ?? throw new InvalidOperationException("R has not started.");
        var runs = new List<RestoredRun>();
        List<RestoredItem>? items = null;
        long previews = 12L * 1024 * 1024;
        int charts = 0;
        string batch = Guid.NewGuid().ToString("N");
        foreach (var entry in entries)
        {
            if (entry.Type == "input")
            {
                runs.Add(new(entry.Text, entry.Prompt ?? "> ", items = new()));
                continue;
            }
            if (items == null) runs.Add(new(null, "", items = new()));
            switch (entry.Type)
            {
                case "output": items.Add(new("output", entry.Text, entry.Stream == "stderr" ? "stderr" : "stdout")); break;
                case "notice": items.Add(new("notice", entry.Text)); break;
                case "chart":
                    if (entry.Chart == null || !File.Exists(entry.Chart)) break;
                    bool png = entry.Mime == "image/png";
                    string mime = png ? "image/png" : "image/svg+xml";
                    string copy = Path.Combine(session.OutputDirectory,
                        "saved-" + batch + "-" + (++charts).ToString("0000", CultureInfo.InvariantCulture) + (png ? ".png" : ".svg"));
                    Directory.CreateDirectory(session.OutputDirectory);
                    File.Copy(entry.Chart, copy);
                    long bytes = new FileInfo(copy).Length;
                    string? preview = null;
                    // The window keeps a bounded replay; a chart beyond it still opens from its file
                    if (bytes <= previews) { previews -= bytes; preview = "data:" + mime + ";base64," + Convert.ToBase64String(File.ReadAllBytes(copy)); }
                    items.Add(new("chart", Path: copy, Mime: mime, Label: string.IsNullOrWhiteSpace(entry.Label) ? null : entry.Label, Preview: preview));
                    break;
            }
        }
        session.PublishRestored(runs);
        session.PublishNotice(notice);
    }
}

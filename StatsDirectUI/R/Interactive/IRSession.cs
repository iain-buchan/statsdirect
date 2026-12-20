#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.R.Interactive;

/// <summary>The generations of every session in this process, in one sequence.  The page orders sessions by generation alone, whichever
/// session they come from, so a session replacing another (the Rscript runner after a worker that could not start, a fresh session after
/// Restart) must announce a generation above the last one the page saw, or the page keeps the dead session and ignores the new one.</summary>
internal static class RSessionGenerations
{
    private static long last;

    internal static long Next() => Interlocked.Increment(ref last);
}

/// <summary>What the R script window's console holds: a session that raises the page's events (session, state, commandAccepted, inputEcho,
/// output, commandFinished, inputRequested, plot, notice, exited) whether R is the persistent worker or each command is a fresh Rscript run.
/// The host chooses the implementation for the installed R and treats both alike.</summary>
public interface IRSession : IDisposable
{
    event Action<JsonElement>? Event;

    /// <summary>True when objects persist between commands, as in the worker's interactive R; false for the Rscript runner.</summary>
    bool PersistentWorkspace { get; }

    /// <summary>The R this session runs, for the window to show: "R 4.6.2", or "R 4.1.3 through Rscript".</summary>
    string RDescription { get; }

    /// <summary>Private to this session, separate from the working directory of the user's scripts.</summary>
    string OutputDirectory { get; }

    Task StartAsync();
    Task SubmitAsync(string source, string origin = "console");
    Task ReplyAsync(long requestId, string text);
    Task InterruptAsync();

    /// <summary>Starts the session afresh in a new generation, announced by a session event: the page waits for one after it asks to restart.</summary>
    Task RestartAsync();
    Task StopAsync();
    void PublishState();
    void PublishNotice(string text);

    /// <summary>Runs R code that the console does not show, for saving and loading the workspace of an R session file.  True when it ran
    /// without an error; false when it failed, or when this session keeps no workspace between commands.</summary>
    Task<bool> RunQuietlyAsync(string source);

    /// <summary>Shows the commands and output of a saved R session as earlier output of this session.  Nothing is run.</summary>
    void PublishRestored(IReadOnlyList<RestoredRun> runs);
}

/// <summary>One piece of a saved session's output: text R wrote ("output"), a notice ("notice") or a chart file that already lies in this
/// session's output folder ("chart").</summary>
public sealed record RestoredItem(string Type, string Text = "", string Stream = "stdout", string? Path = null, string? Mime = null, string? Label = null, string? Preview = null);

/// <summary>A command of a saved session with what it showed.  Source is null for output that belongs to no command.</summary>
public sealed record RestoredRun(string? Source, string Prompt, IReadOnlyList<RestoredItem> Items);

internal static class RestoredOutput
{
    /// <summary>The page's events for saved runs: each command is accepted, echoed, shows its output and charts, and finishes, as when it
    /// ran, so that its output can still be added to a report.  The origin "restored" keeps it out of the Script and of the command recall.</summary>
    internal static void Publish(IReadOnlyList<RestoredRun> runs, Func<uint> nextCommand, string sessionId, long generation, Action<string, Dictionary<string, object?>> emit)
    {
        int charts = 0;
        foreach (var run in runs)
        {
            uint id = nextCommand();
            if (run.Source != null)
            {
                emit("commandAccepted", new() { ["commandId"] = id, ["origin"] = "restored" });
                emit("inputEcho", new() { ["commandId"] = id, ["text"] = run.Source, ["prompt"] = run.Prompt, ["origin"] = "restored" });
            }
            foreach (var item in run.Items)
            {
                if (item.Type == "output") emit("output", new() { ["stream"] = item.Stream, ["text"] = item.Text, ["commandId"] = run.Source == null ? null : id });
                else if (item.Type == "notice") emit("notice", new() { ["text"] = item.Text });
                else if (item.Type == "chart" && item.Path != null)
                    emit("plot", new() { ["commandId"] = id, ["plotId"] = $"{sessionId}-{generation}-restored-{++charts}", ["revision"] = 1, ["mime"] = item.Mime ?? "image/svg+xml",
                        ["preview"] = item.Preview, ["uri"] = new Uri(item.Path).AbsoluteUri, ["path"] = item.Path, ["label"] = item.Label ?? "R plot " + charts });
            }
            if (run.Source != null) emit("commandFinished", new() { ["commandId"] = id, ["status"] = "ok" });
        }
    }
}

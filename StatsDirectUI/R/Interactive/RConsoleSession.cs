#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StatsDirect.R.Interactive;

/// <summary>Persistent console adapter. R runs in a native child; neither the WebView nor this process loads R.dll.</summary>
public sealed class RConsoleSession : IRSession
{
    private readonly string helper, rHome, workingDirectory;
    private readonly object sync = new();
    private readonly SemaphoreSlim writes = new(1, 1);
    private readonly SemaphoreSlim lifecycle = new(1, 1);
    private readonly string sessionId = Guid.NewGuid().ToString("N");
    private Process? process;
    private long generation, seq;
    private uint nextCommand;
    private long? requestId;
    private long nextInputToken;
    private uint nativeRequestId;
    private int requestMaxBytes = 4094;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private string state = "stopped", requestKind = "input";
    private string currentPrompt = "";
    private string rDescription = "R";
    private Command? active;
    private bool disposed, configured;
    private TaskCompletionSource? started;
    private string plotIndex = "";
    private long plotIndexLines, nextFilePlot;

    private sealed record Command(uint Id, string Source, string Origin, string? Internal = null)
    {
        public string? Status { get; set; }
        public Command? Parent { get; init; }
        public ROutputFiles.Before? FilesBefore { get; init; }
    }

    public event Action<JsonElement>? Event;

    public bool PersistentWorkspace => true;

    /// <summary>"R 4.6.2" once the worker has reported its R; "R" before that.</summary>
    public string RDescription { get { lock (sync) return rDescription; } }

    public void PublishNotice(string text)
    {
        long current; lock (sync) current = generation;
        Emit(current, "notice", new() { ["text"] = text });
    }

    private TaskCompletionSource<bool>? quiet;

    public async Task<bool> RunQuietlyAsync(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        ValidateText(source, 8 * 1024 * 1024 - 5);
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Command command;
        long current;
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (state != "ready" || active != null) throw new InvalidOperationException("R is busy or is waiting for an answer. Finish or stop that command first.");
            current = generation; quiet = done;
            command = active = new(++nextCommand, source, "internal", "quiet");
            state = "busy"; requestId = null;
        }
        Emit(current, "state", new() { ["state"] = "busy", ["prompt"] = "" });
        try { await SendAsync(1, command.Id, source, current); }
        catch (Exception error) { TransportFailed(current, error); throw; }
        return await done.Task;
    }

    // A quiet command that can no longer finish (R stopped, restarted or lost) has failed.
    private void EndQuiet(bool succeeded)
    {
        TaskCompletionSource<bool>? done;
        lock (sync) { done = quiet; quiet = null; }
        done?.TrySetResult(succeeded);
    }

    public void PublishRestored(IReadOnlyList<RestoredRun> runs)
    {
        long current;
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (state != "ready" || active != null) throw new InvalidOperationException("R is busy or is waiting for an answer. Finish or stop that command first.");
            current = generation;
        }
        RestoredOutput.Publish(runs, () => { lock (sync) return ++nextCommand; }, sessionId, current, (type, fields) => Emit(current, type, fields));
        PublishState();
    }

    public void PublishState()
    {
        lock (sync)
        {
            string visibleState = state == "stopping" ? "interrupting" : state;
            Emit(generation, "state", new() { ["state"] = visibleState, ["prompt"] = currentPrompt });
            if (requestId is long id)
                Emit(generation, "inputRequested", new() { ["requestId"] = id.ToString(System.Globalization.CultureInfo.InvariantCulture), ["prompt"] = currentPrompt, ["kind"] = requestKind, ["addToHistory"] = requestKind == "continuation", ["maxBytes"] = requestMaxBytes });
        }
    }

    /// <summary>The oldest R series the worker takes, such as "4.2", which it reports to --version; null when it cannot say.</summary>
    public static async Task<string?> CompiledRSeriesAsync(string nativeHelper, CancellationToken cancellation = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            cancellation.ThrowIfCancellationRequested();
            using var query = Process.Start(new ProcessStartInfo(nativeHelper, "--version") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
            if (query == null) return null;
            try
            {
                // Bound both stdout and exit. Waiting for EOF before starting the clock could freeze the R window.
                var output = new char[32];
                int count = await query.StandardOutput.ReadBlockAsync(output.AsMemory(), timeout.Token).AsTask().WaitAsync(timeout.Token).ConfigureAwait(false);
                if (count == output.Length) return null;
                await query.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                string series = new string(output, 0, count).Trim();
                return query.ExitCode == 0 && Regex.IsMatch(series, @"^\d+\.\d+$") ? series : null;
            }
            finally
            {
                if (!query.HasExited)
                {
                    query.Kill(entireProcessTree: true);
                    await query.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { return null; }
        catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception or AggregateException) { return null; }
    }

    public RConsoleSession(string nativeHelper, string rHome, string workingDirectory)
    {
        helper = Path.GetFullPath(nativeHelper);
        this.rHome = Path.GetFullPath(rHome);
        this.workingDirectory = Path.GetFullPath(workingDirectory);
        // The session's files go when its window closes, or when StatsDirect closes if they could not go then.
        OutputDirectory = RHousekeeping.CreateFolder(RHousekeeping.DataFolderPrefix);
    }

    /// <summary>R's own temporary folder lies inside this one, which goes when the session ends, even if R had to be stopped by force.</summary>
    private RTempFolder? temp;

    public async Task StartAsync()
    {
        await lifecycle.WaitAsync();
        try { await StartCoreAsync(); }
        finally { lifecycle.Release(); }
    }

    private async Task StartCoreAsync()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (process is { HasExited: false }) return;
        if (!File.Exists(helper)) throw new FileNotFoundException("The native R console helper is missing. Reinstall StatsDirect to restore it.", helper);
        Directory.CreateDirectory(workingDirectory);
        long current;
        lock (sync)
        {
            // From the counter every session shares, so that this session outranks on the page any session it replaces.
            current = generation = RSessionGenerations.Next(); seq = 0; requestId = null; active = null;
            configured = false; state = "busy"; plotIndexLines = 0;
            plotIndex = Path.Combine(OutputDirectory, $"console-plots-{sessionId}-{current}.tsv");
            started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        Emit(current, "session", new() { ["script"] = "", ["capabilities"] = new { plotMimes = new[] { "image/svg+xml", "image/png", "application/pdf" }, consoleInput = true, rawStdin = false, help = true, ai = false, openPlot = true, copyPlot = true, persistentWorkspace = true } });
        Emit(current, "state", new() { ["state"] = "busy", ["prompt"] = "Starting R…" });
        var info = new ProcessStartInfo(helper)
        {
            WorkingDirectory = workingDirectory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        info.ArgumentList.Add("--r-home"); info.ArgumentList.Add(rHome);
        info.ArgumentList.Add("--working-directory"); info.ArgumentList.Add(workingDirectory);
        // R's Windows UTF-8 locale must be selected by R, not inherited as an unsupported Unix locale.
        info.Environment.Remove("LC_ALL"); info.Environment.Remove("LC_CTYPE");
        (temp ??= new RTempFolder()).Give(info);
        var child = new Process { StartInfo = info };
        bool launched = false;
        try
        {
            launched = child.Start();
            if (!launched) throw new IOException("The R console helper could not start.");
            process = child;
            // Reading and decoding completed chart files must not capture the
            // WinForms synchronization context of the caller starting R.
            _ = Task.Run(() => ReadEventsAsync(child, current));
            _ = Task.Run(() => ReadRawOutputAsync(child, current));
            await started!.Task.WaitAsync(TimeSpan.FromSeconds(25));
        }
        catch
        {
            if (launched && !child.HasExited) child.Kill(entireProcessTree: true);
            child.Dispose(); process = null;
            // No reader ran, so nothing else turns the session from busy to stopped: the page would show R running for ever
            bool resetHere;
            lock (sync)
            {
                resetHere = generation == current && !disposed && state != "stopped";
                if (resetHere) { state = "stopped"; active = null; requestId = null; currentPrompt = "Restart R to continue."; }
            }
            if (resetHere) Emit(current, "state", new() { ["state"] = "stopped", ["prompt"] = "Restart R to continue." });
            throw;
        }
    }

    public async Task SubmitAsync(string source, string origin = "console")
    {
        ArgumentNullException.ThrowIfNull(source);
        ValidateText(source, 8 * 1024 * 1024 - 5);
        Command command;
        long current;
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (state != "ready" || active != null) throw new InvalidOperationException("R is busy or is waiting for an answer. Finish or stop that command first.");
            current = generation;
            command = active = new(++nextCommand, source, origin) { FilesBefore = ROutputFiles.Begin(workingDirectory, OutputDirectory, source) };
            state = "busy"; requestId = null;
        }
        Emit(current, "commandAccepted", new() { ["commandId"] = command.Id, ["origin"] = origin });
        Emit(current, "inputEcho", new() { ["commandId"] = command.Id, ["text"] = source, ["prompt"] = "> ", ["origin"] = origin });
        Emit(current, "state", new() { ["state"] = "busy", ["prompt"] = "" });
        try { await SendAsync(1, command.Id, source, current); }
        catch (Exception error) { TransportFailed(current, error); throw; }
    }

    public async Task ReplyAsync(long requestId, string text)
    {
        long current;
        uint nativeId;
        string kind, prompt;
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (this.requestId != requestId || state is not ("input" or "continuation"))
                throw new InvalidOperationException("That input request has expired. Use the current R prompt.");
            ValidateText(text, requestKind == "continuation" ? 8 * 1024 * 1024 - 5 : requestMaxBytes);
            if (requestKind != "continuation" && (text.Contains('\n') || text.Contains('\r')))
                throw new ArgumentException("An answer to this R prompt must be one line.", nameof(text));
            nativeId = nativeRequestId; kind = requestKind; prompt = currentPrompt;
            current = generation; this.requestId = null; state = "busy";
        }
        // the answer is echoed after its question, as a console shows "Your name? Iain": the question reaches R only through the prompt
        Emit(current, "inputEcho", new() { ["text"] = text, ["prompt"] = kind == "continuation" ? "+ " : prompt, ["origin"] = kind == "continuation" ? "console" : "input" });
        Emit(current, "state", new() { ["state"] = "busy", ["prompt"] = "" });
        try { await SendAsync(2, nativeId, text, current); }
        catch (Exception error) { TransportFailed(current, error); throw; }
    }

    public async Task InterruptAsync()
    {
        long current;
        lock (sync)
        {
            if (state is "ready" or "stopped" || active == null) return;
            current = generation; state = "stopping"; requestId = null;
        }
        // No empty line or EOF is delivered to R. The helper wakes its callback and unwinds on the R thread.
        Emit(current, "state", new() { ["state"] = "interrupting", ["prompt"] = "Stopping…" });   // as PublishState shows this state: Stop stays disabled until R unwinds
        try { await SendAsync(3, null, null, current); }
        catch (Exception error) { TransportFailed(current, error); throw; }
    }

    public async Task RestartAsync()
    {
        await lifecycle.WaitAsync();
        try { await StopCoreAsync(); await StartCoreAsync(); }
        finally { lifecycle.Release(); }
    }

    /// <summary>Asks the worker to stop and waits briefly, so that R ends its session and removes its temporary folder, before the window closes.</summary>
    public async Task StopAsync()
    {
        await lifecycle.WaitAsync();
        try { await StopCoreAsync(); }
        finally { lifecycle.Release(); }
    }

    private async Task SendAsync(byte opcode, uint? id, string? text, long current)
    {
        byte[] source = text == null ? [] : Utf8.GetBytes(text);
        int payload = 1 + (id.HasValue ? 4 : 0) + source.Length;
        if (payload > 8 * 1024 * 1024) throw new ArgumentException("The console command exceeds the 8 MB limit.");
        byte[] frame = new byte[4 + payload];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)payload); frame[4] = opcode;
        if (id.HasValue) BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(5), id.Value);
        source.CopyTo(frame.AsSpan(id.HasValue ? 9 : 5));
        await writes.WaitAsync();
        try
        {
            Process? child;
            lock (sync) { if (current != generation || disposed) return; child = process; }
            if (child == null || child.HasExited) throw new IOException("The R session has stopped. Restart it to continue.");
            await child.StandardInput.BaseStream.WriteAsync(frame);
            await child.StandardInput.BaseStream.FlushAsync();
        }
        finally { writes.Release(); }
    }

    private async Task ReadEventsAsync(Process child, long current)
    {
        try
        {
            while (await child.StandardOutput.ReadLineAsync() is string line)
            {
                if (line.Length == 0) continue;
                using var json = JsonDocument.Parse(line);
                await HandleAsync(json.RootElement, current);
            }
            await child.WaitForExitAsync();
            lock (sync)
            {
                if (generation != current) return;
                state = "stopped"; requestId = null;
                started?.TrySetException(new IOException($"The native R helper exited ({child.ExitCode})."));
            }
            EndQuiet(false);
            Emit(current, "exited", new() { ["exitCode"] = child.ExitCode });
            Emit(current, "state", new() { ["state"] = "stopped", ["prompt"] = "Restart R to continue." });
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            lock (sync) { if (current != generation || disposed) return; started?.TrySetException(error); state = "stopped"; }
            EndQuiet(false);
            Emit(current, "notice", new() { ["text"] = "R console connection failed: " + error.Message });
            Emit(current, "exited", new() { ["error"] = error.Message });
        }
    }

    private async Task ReadRawOutputAsync(Process child, long current)
    {
        char[] buffer = new char[4096];
        try
        {
            int count;
            while ((count = await child.StandardError.ReadAsync(buffer)) > 0)
                Emit(current, "output", new() { ["stream"] = "stderr", ["text"] = new string(buffer, 0, count), ["native"] = true });
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException) { }
    }

    private async Task HandleAsync(JsonElement item, long current)
    {
        lock (sync) if (current != generation || disposed) return;
        string type = item.GetProperty("type").GetString() ?? "";
        string Text(string name, string fallback = "") => item.TryGetProperty(name, out var value) ? value.GetString() ?? fallback : fallback;
        switch (type)
        {
            case "ready":
                lock (sync) rDescription = "R " + Text("rVersion");
                Emit(current, "notice", new() { ["text"] = "R " + Text("rVersion") + " — interactive session." });
                break;
            case "output":
                Command? outputCommand; lock (sync) outputCommand = active;
                if (outputCommand?.Internal == null)
                    Emit(current, "output", new() { ["stream"] = Text("stream", "stdout"), ["text"] = Text("text"), ["commandId"] = outputCommand?.Id });
                break;
            case "busy": break; // Busy(false) can precede a nested ReadConsole, so it is not completion.
            case "completed":
                lock (sync) { if (current != generation || disposed) return; if (active != null) active.Status = Text("status", "error"); requestId = null; }
                break;
            case "error": Emit(current, "notice", new() { ["text"] = Text("message") }); break;
            case "prompt":
                string kind = Text("kind");
                if (kind == "top") { await AtTopPromptAsync(current, Text("text", "> ")); break; }
                long id;
                string inputState = kind == "continuation" ? "continuation" : "input";
                lock (sync)
                {
                    if (current != generation || disposed) return;
                    id = ++nextInputToken; requestId = id;
                    nativeRequestId = item.GetProperty("requestId").GetUInt32();
                    requestMaxBytes = item.TryGetProperty("maxBytes", out var max) ? max.GetInt32() : 4094;
                    requestKind = kind; state = inputState; currentPrompt = Text("text");
                }
                Emit(current, "state", new() { ["state"] = inputState, ["prompt"] = Text("text") });
                Emit(current, "inputRequested", new() { ["requestId"] = id.ToString(System.Globalization.CultureInfo.InvariantCulture), ["prompt"] = Text("text"), ["kind"] = kind, ["addToHistory"] = kind == "continuation", ["maxBytes"] = requestMaxBytes });
                break;
        }
    }

    private async Task AtTopPromptAsync(long current, string prompt)
    {
        Command? previous;
        bool needsSetup;
        lock (sync) { if (current != generation || disposed) return; previous = active; requestId = null; needsSetup = !configured; }
        if (needsSetup)
        {
            if (previous?.Internal == "setup")
            {
                if (previous.Status != "ok") throw new IOException("R console graphics setup failed.");
                lock (sync) { if (current != generation || disposed) return; configured = true; }
            }
            else
            {
                await InternalAsync(Bootstrap(), "setup", null, current);
                return;
            }
        }
        else if (previous is { Internal: null, Status: not null })
        {
            await InternalAsync("invisible(try(base::getOption('.statsdirect.console')$snapshot(), silent=TRUE))", "snapshot", previous, current);
            return;
        }
        var budget = new ROutputFiles.PreviewBudget();
        if (previous?.Internal == "snapshot")
        {
            await ReadPlotsAsync(current, previous.Parent!.Id, budget);
            previous = previous.Parent;
        }
        if (previous is { Internal: null }) await ReadFilesAsync(previous, current, budget);
        lock (sync) { if (current != generation || disposed) return; active = null; state = "ready"; currentPrompt = prompt; }
        if (previous is { Internal: null })
            Emit(current, "commandFinished", new() { ["commandId"] = previous.Id, ["status"] = previous.Status ?? "error" });
        Emit(current, "state", new() { ["state"] = "ready", ["prompt"] = prompt });
        if (previous?.Internal == "quiet") EndQuiet(previous.Status == "ok");
        lock (sync) { if (current == generation && !disposed) started?.TrySetResult(); }
    }

    private async Task InternalAsync(string source, string purpose, Command? parent, long current)
    {
        Command command;
        lock (sync) { if (current != generation || disposed) return; command = active = new(++nextCommand, source, "internal", purpose) { Parent = parent }; state = "busy"; }
        await SendAsync(1, command.Id, source, current);
    }

    private string Bootstrap()
    {
        string Q(string value) => JsonSerializer.Serialize(value.Replace('\\', '/'));
        string folder = Q(OutputDirectory), index = Q(plotIndex), prefix = Q($"console-{sessionId}-{generation}");
        // A small display-list snapshot keeps the active device open: abline()/title() still update the current plot.
        // Hooks capture a completed page before plot.new/grid.newpage starts the next one.
        return $$"""
        local({
          s <- new.env(parent=baseenv()); s$serial <- 0L; s$revision <- 0L; s$capturing <- FALSE
          s$pages <- new.env(parent=emptyenv()); s$owned <- new.env(parent=emptyenv())
          s$folder <- {{folder}}; s$index <- {{index}}; s$prefix <- {{prefix}}
          # Preserve the package library used by the earlier StatsDirect R script runner.
          libdir <- file.path({{Q(workingDirectory)}}, 'Lib')
          dir.create(libdir, recursive=TRUE, showWarnings=FALSE)
          .libPaths(c(libdir, .libPaths()))
          s$snapshot <- function() {
            previous <- grDevices::dev.cur(); key <- as.character(previous)
            page <- s$pages[[key]]
            if (s$capturing || !isTRUE(s$owned[[key]]) || is.null(page)) return(invisible(NULL))
            p <- grDevices::recordPlot()
            # Cairo reports some exact point sizes just below their value; avoid truncating a point on replay.
            size <- round(grDevices::dev.size('in'), 12L)
            # Explicit file devices without a display list remain file outputs, not blank console previews.
            if (is.null(p[[1L]])) return(invisible(NULL))
            if (identical(p, page$lastPlot)) return(invisible(NULL))
            candidate <- s$revision + 1L
            path <- file.path(s$folder, sprintf('%s-plot-%d-rev-%d.svg', s$prefix, page$id, candidate))
            s$capturing <- TRUE; snapshotDevice <- NA_integer_
            on.exit({if(snapshotDevice %in% grDevices::dev.list()) grDevices::dev.off(snapshotDevice); if(previous %in% grDevices::dev.list()) grDevices::dev.set(previous); s$capturing <- FALSE}, add=TRUE)
            grDevices::svg(path, width=size[1L], height=size[2L]); snapshotDevice <- grDevices::dev.cur()
            grDevices::replayPlot(p); grDevices::dev.off(snapshotDevice); grDevices::dev.set(previous)
            page$lastPlot <- p
            # par() and similar calls change the recording without drawing. A picture equal to the page's last one is not a new chart.
            drawn <- unname(tools::md5sum(path))
            if (!is.na(drawn) && identical(drawn, page$lastDrawn)) {
              unlink(path); s$pages[[key]] <- page
              return(invisible(NULL))
            }
            s$revision <- candidate; page$lastDrawn <- drawn
            cat(page$id, s$revision, path, sep='\t', file=s$index, append=TRUE); cat('\n', file=s$index, append=TRUE)
            s$pages[[key]] <- page
            invisible(NULL)
          }
          begin <- function() if(!s$capturing) {
            key <- as.character(grDevices::dev.cur())
            if(isTRUE(s$owned[[key]])) {
              s$serial <- s$serial + 1L
              s$pages[[key]] <- list(id=s$serial, lastPlot=NULL)
            }
          }
          before <- function() if(!s$capturing) s$snapshot()
          # plot.new also starts each panel within mfrow/layout. par('page') distinguishes a new page.
          s$newBasePage <- FALSE
          beforeBase <- function() if(!s$capturing) {
            s$newBasePage <- graphics::par('page')
            if(s$newBasePage) s$snapshot()
          }
          beginBase <- function() if(!s$capturing && isTRUE(s$newBasePage)) begin()
          setHook('before.plot.new', beforeBase, 'append'); setHook('plot.new', beginBase, 'append')
          setHook('before.grid.newpage', before, 'append'); setHook('grid.newpage', begin, 'append')
          # R's dev.off closes its display list immediately; graphics.off calls that
          # same function in the namespace. Trace both public bindings before close.
          s$beforeClose <- function(which) {
            if(s$capturing || length(which) != 1L || is.na(which)) return(invisible(NULL))
            which <- as.integer(which); previous <- grDevices::dev.cur()
            if(!which %in% grDevices::dev.list()) return(invisible(NULL))
            on.exit(if(previous %in% grDevices::dev.list()) grDevices::dev.set(previous), add=TRUE)
            if(which != previous) grDevices::dev.set(which)
            s$snapshot()
          }
          s$afterClose <- function(which) {
            invisible(try(base::getOption('.statsdirect.files')$closed(which), silent=TRUE))
            if(s$capturing || length(which) != 1L || is.na(which) || which %in% grDevices::dev.list()) return(invisible(NULL))
            key <- as.character(as.integer(which))
            if(exists(key, s$pages, inherits=FALSE)) rm(list=key, envir=s$pages)
            if(exists(key, s$owned, inherits=FALSE)) rm(list=key, envir=s$owned)
            invisible(NULL)
          }
          n <- 0L
          device <- function() {
            n <<- n + 1L
            args <- mget(as.character(names(as.list(match.call())[-1L])), envir=environment(), inherits=FALSE)
            owned <- !'filename' %in% names(args)
            if(owned) args$filename <- file.path(s$folder, sprintf('%s-device-%d-%%03d.svg', s$prefix, n))
            do.call(grDevices::svg, args)
            if(owned) {
              s$owned[[as.character(grDevices::dev.cur())]] <- TRUE
              grDevices::dev.control(displaylist='enable')
            }
            invisible(NULL)
          }
          formals(device) <- formals(grDevices::svg); options(device=device)
          # Keep frontend state outside the user's workspace: rm(list=ls(all.names=TRUE)) is safe.
          options(.statsdirect.console=s)
          {{RNamedCharts.Hooks(workingDirectory, OutputDirectory, native: true)}}
          beforeClose <- quote(invisible(try(base::getOption('.statsdirect.console')$beforeClose(which), silent=TRUE)))
          afterClose <- quote(invisible(try(base::getOption('.statsdirect.console')$afterClose(which), silent=TRUE)))
          for(where in list(asNamespace('grDevices'), as.environment('package:grDevices')))
            trace('dev.off', tracer=beforeClose, exit=afterClose, where=where, print=FALSE)
        }, envir=new.env(parent=baseenv()))
        """;
    }

    private async Task ReadPlotsAsync(long current, uint commandId, ROutputFiles.PreviewBudget budget)
    {
        string index; long consumed;
        lock (sync) { if (current != generation || disposed) return; index = plotIndex; consumed = plotIndexLines; }
        if (!File.Exists(index)) return;
        string[] lines = await File.ReadAllLinesAsync(index);
        lock (sync) if (current != generation || disposed) return;
        foreach (string line in lines.Skip((int)consumed))
        {
            string[] parts = line.Split('\t');
            if (parts.Length != 3 || !long.TryParse(parts[0], out long serial) || !long.TryParse(parts[1], out long revision)) continue;
            string path = Path.GetFullPath(parts[2]);
            if (!path.StartsWith(OutputDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) continue;
            string? preview = await budget.ReadAsync(path, "image/svg+xml");
            if (preview == null) Emit(current, "notice", new() { ["text"] = "This chart exceeds the preview limit. Use Open chart to view its original SVG." });
            Emit(current, "plot", new() { ["commandId"] = commandId, ["plotId"] = $"{sessionId}-{current}-{serial}", ["revision"] = revision, ["mime"] = "image/svg+xml", ["preview"] = preview, ["uri"] = new Uri(path).AbsoluteUri, ["path"] = path, ["label"] = "R plot " + serial });
        }
        lock (sync) { if (current == generation && !disposed) plotIndexLines = lines.Length; }
    }

    // Named file-device charts and other written files are found by ROutputFiles, shared with the Rscript runner, separately from the
    // console's active-device snapshots: auto-device files can still be open/incomplete, and belong only to the snapshot mechanism.
    private async Task ReadFilesAsync(Command command, long current, ROutputFiles.PreviewBudget budget)
    {
        if (command.FilesBefore == null) return;
        foreach (var (type, fields) in await ROutputFiles.ChangedAsync(workingDirectory, OutputDirectory, command.FilesBefore, command.Id, budget, sessionId, current, () => ++nextFilePlot, () => { lock (sync) return current == generation && !disposed; }))
        {
            Emit(current, type, fields);
        }
    }

    private static void ValidateText(string text, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Contains('\0')) throw new ArgumentException("R console input cannot contain a NUL character.", nameof(text));
        if (Utf8.GetByteCount(text) > maxBytes) throw new ArgumentException($"This R input exceeds the {maxBytes:N0}-byte limit. Shorten it and try again.", nameof(text));
    }

    private void TransportFailed(long current, Exception error)
    {
        lock (sync) { if (current != generation || disposed) return; state = "stopped"; active = null; requestId = null; }
        EndQuiet(false);
        Emit(current, "notice", new() { ["text"] = "The R connection failed. Restart R to continue. " + error.Message });
        Emit(current, "state", new() { ["state"] = "stopped", ["prompt"] = "Restart R to continue." });
    }

    private void Emit(long current, string type, Dictionary<string, object?>? fields = null)
    {
        lock (sync)
        {
            if (current != generation || disposed) return;
            fields ??= new(); fields["protocolVersion"] = 1; fields["type"] = type;
            fields["sessionId"] = sessionId; fields["generation"] = current;
            fields["seq"] = type == "session" ? 0 : ++seq;
            Event?.Invoke(JsonSerializer.SerializeToElement(fields));
        }
    }

    private async Task StopCoreAsync()
    {
        Process? child; long current;
        lock (sync) { child = process; current = generation; requestId = null; }
        EndQuiet(false);
        if (child == null) return;
        try
        {
            if (!child.HasExited)
            {
                await SendAsync(4, null, null, current);
                try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)); }
                catch (TimeoutException) { child.Kill(entireProcessTree: true); await child.WaitForExitAsync(); }
            }
        }
        catch (Exception error) when (error is IOException or InvalidOperationException) { }
        finally { child.Dispose(); process = null; }
    }

    public void Dispose()
    {
        if (disposed) return;
        Process? child;
        lock (sync) { child = process; }
        // The worker is asked to stop first, by the end of its input, so that R ends its session and removes its temporary
        // folder; a worker still busy after two seconds is killed, as before.  Stop above never kills a persistent workspace.
        if (child is { HasExited: false })
        {
            try { child.StandardInput.Close(); } catch (Exception error) when (error is IOException or InvalidOperationException or ObjectDisposedException) { }
            // A killed R is given a moment to go, so that its temporary folder can be removed with the session's files.
            try { if (!child.WaitForExit(2000)) { child.Kill(entireProcessTree: true); child.WaitForExit(2000); } } catch (InvalidOperationException) { }
        }
        lock (sync) { disposed = true; generation++; requestId = null; }
        EndQuiet(false);
        child?.Dispose(); process = null;
        RHousekeeping.DeleteFolder(OutputDirectory);
        temp?.Dispose();
    }

    public string OutputDirectory { get; }
}

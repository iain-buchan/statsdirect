#nullable enable
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using StatsDirect.Configuration;
using StatsDirect.R;
using StatsDirect.R.Interactive;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StatsDirect.UI;

/// <summary>The R document's browser and persistent, separately hosted R workspace.</summary>
internal sealed partial class RConsoleView : UserControl
{
    private const string Origin = "https://rconsole.statsdirect.invalid";
    private const int TranscriptCharacterLimit = 200000;
    private const int SessionEventBatchSize = 512;
    private const int SessionOutputChunkLimit = 16 * 1024;
    private const int SessionOutputDrainLimit = 48 * 1024;
    private const int BrowserBatchCharacterLimit = 512 * 1024;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal WebView2 Browser { get; private set; } = new WebReports.DocumentBrowser { Dock = DockStyle.Fill };
    private TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim startingR = new(1, 1);
    private readonly CancellationTokenSource endingR = new();
    private Task<string?>? checkingR;
    private readonly List<JsonElement> history = new();
    private readonly List<string> commandHistory = new();
    private readonly Dictionary<string, JsonElement> plots = new();
    private readonly Dictionary<string, JsonElement> latestPlots = new();
    private readonly HashSet<string> outputFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly StringBuilder transcript = new();
    private readonly LinkedList<QueuedSessionEvent> sessionEvents = new();
    private readonly Queue<LinkedListNode<QueuedSessionEvent>> queuedFallbackOutput = new();
    private long? fallbackGeneration;
    private int queuedFallbackOutputCharacters;
    private readonly System.Windows.Forms.Timer sessionEventTimer = new() { Interval = 30 };
    private readonly LinkLabel displayFailure = new() { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8), Visible = false, Text = "The R display stopped. Reload display (your R workspace is retained)." };
    private JsonElement sessionEnvelope;
    private string sessionId = Guid.NewGuid().ToString("N"), script = "";
    private long generation, offlineSeq, historySize, commandHistorySize;
    private bool browserFailed, recovering;
    private bool startingPage, pageReady, closing;
    private bool addingOutputToReport;
    private bool sessionEventDrainPending, transcriptOmitted;
    internal IRSession? Session { get; private set; }
    /// <summary>A command has begun, with where it came from: "console", "script" (the Script, run), "continueInR", "input" (an answer
    /// to R) or "restored" (shown again from a saved session, not run).</summary>
    internal event Action<string>? CommandEchoed;
    internal Task Ready => ready.Task;
    internal bool FindUnavailable => closing || Ready.IsFaulted || Ready.IsCanceled || Ready.IsCompletedSuccessfully && !pageReady;
    internal string NativeState { get; private set; } = "ready";
    internal IReadOnlyList<JsonElement> History => history;
    internal string Transcript => transcript.ToString();
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string WorkingDirectory { get; set; } = SDConfiguration.MyStatsDirectRFolder;
    internal bool HasSelection { get; private set; }
    internal bool Editable { get; private set; } = true;
    internal bool CanUndo { get; private set; }
    internal bool CanRedo { get; private set; }
    internal string SelectedText { get; private set; } = "";
    internal event Action? ScriptChanged;
    internal event Action? SaveRequested;
    internal new event Action? HelpRequested;
    internal event Action? AIRequested;
    internal event Action? OpenInRRequested;
    internal event Action? MoreRequested;
    internal event Func<uint, Task>? AddOutputToReportRequested;
    internal event Action<string>? CommandRequested;
    internal event Action<string>? Notice;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action<string>? PlotOpener { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string Script
    {
        get => script;
        set
        {
            if (script == value) return;
            script = value ?? "";
            if (pageReady) _ = ExecuteAsync("window.StatsDirectRHost.setScript(" + JsonSerializer.Serialize(script) + ")");
        }
    }

    internal RConsoleView()
    {
        Controls.Add(Browser);
        Controls.Add(displayFailure);
        displayFailure.LinkClicked += async (_, _) => { try { await RecoverDisplayAsync(); } catch (Exception ex) { Notice?.Invoke(ex.Message); } };
        sessionEventTimer.Tick += (_, _) => DrainSessionEvents(SessionEventBatchSize);
        sessionEnvelope = JsonSerializer.SerializeToElement(new { protocolVersion = 1, type = "session", sessionId, generation = 0, seq = 0 });
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!startingPage) { startingPage = true; _ = InitializePageAsync(); }
    }

    private async Task InitializePageAsync()
    {
        try
        {
            string profile = Path.Combine(StatsDirect.Configuration.SDConfiguration.LocalDataFolder, "RConsole", "WebView2");
            var environment = await CoreWebView2Environment.CreateAsync(null, profile);
            if (closing) return;
            await Browser.EnsureCoreWebView2Async(environment);
            if (closing) return;
            var core = Browser.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.SetVirtualHostNameToFolderMapping(new Uri(Origin).Host, Path.Combine(AppContext.BaseDirectory, "RConsole"), CoreWebView2HostResourceAccessKind.DenyCors);
            core.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith(Origin + "/", StringComparison.Ordinal);
            // A page that fails to load faults Ready, so Run and Continue in R fail at once rather than waiting for ever, and shows the reload link
            core.NavigationCompleted += (_, e) =>
            {
                if (e.IsSuccess || closing || pageReady || e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
                FailPage("The R console page could not load: " + e.WebErrorStatus);
            };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.WebMessageReceived += async (_, e) => await ReceiveAsync(e);
            core.ContextMenuRequested += ContextMenuRequested;
            core.ProcessFailed += (_, e) =>
            {
                pageReady = false;
                browserFailed |= e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited;
                displayFailure.Visible = true; displayFailure.BringToFront();
                Notice?.Invoke("The R display stopped. Reload display to return to the same R workspace.");
            };
            await core.AddScriptToExecuteOnDocumentCreatedAsync("""
                window.chrome.webview.addEventListener('message', ({data}) => {
                    const console = window.StatsDirectRConsole;
                    if (Array.isArray(data)) {
                        for (const event of data) console?.receive(event);
                    } else console?.receive(data);
                });
                """);
            await core.AddScriptToExecuteOnDocumentCreatedAsync(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "RConsole", "windows-host.js")));
            core.Navigate(Origin + "/index.html");
        }
        catch (Exception ex)
        {
            ready.TrySetException(ex);
            var failure = new Label { Dock = DockStyle.Fill, Text = "The R display could not open: " + ex.Message, Padding = new Padding(12), ForeColor = Color.DarkRed };
            Controls.Add(failure); failure.BringToFront();
        }
    }

    private void FailPage(string message)
    {
        ready.TrySetException(new IOException(message));
        _ = ready.Task.Exception;   // observed here: the callers that await Ready get it as their own
        displayFailure.Text = message + " Reload display (your R workspace is retained).";
        displayFailure.Visible = true; displayFailure.BringToFront();
        Notice?.Invoke(message);
    }

    /// <summary>The newest installed 64-bit R of at least the given series, such as "4.2", the oldest the worker takes; null when none is.</summary>
    internal static RVersion? ConsoleRVersion(string minimum)
    {
        string[] parts = minimum.Split('.');
        int major = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), minor = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
        RVersion? preferred = null;
        foreach (RVersion candidate in RController.CheckR())
            if (candidate.IsX64 && (candidate.MajorVersion > major || candidate.MajorVersion == major && candidate.MinorVersion >= minor) && candidate.CompareTo(preferred) > 0)
                preferred = candidate;
        return preferred;
    }

    /// <summary>Asks the worker to stop, as closing the window does before the window goes, so that R ends its session tidily.</summary>
    internal async Task ShutdownAsync()
    {
        if (Session == null) return;
        try { await Session.StopAsync().WaitAsync(TimeSpan.FromSeconds(4)); }
        catch (Exception error) when (error is TimeoutException or IOException or InvalidOperationException or ObjectDisposedException) { }
    }

    internal bool NeedsExitPreparation => !closing && !endingR.IsCancellationRequested && (Session != null || startingR.CurrentCount == 0);

    // FormClosed exits the process before WinForms disposes the MDI children. Quiesce
    // the session first, but only after every document has accepted application exit.
    internal async Task PrepareForApplicationExitAsync()
    {
        endingR.Cancel();
        if (checkingR != null)
        {
            try { await checkingR; }
            catch (OperationCanceledException) when (endingR.IsCancellationRequested) { }
        }
        var session = Session;
        if (session == null) return;
        session.Event -= OnSessionEvent;
        // Dispose closes the worker input with a two-second grace period, or kills
        // the fallback Rscript tree immediately. Keep those waits off the UI thread.
        await Task.Run(session.Dispose).WaitAsync(TimeSpan.FromSeconds(5));
    }

    internal async Task StartAsync()
    {
        await Ready;
        await startingR.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(closing, this);
            endingR.Token.ThrowIfCancellationRequested();
            bool newSession = Session == null;
            if (Session == null)
            {
                string helper = Path.Combine(AppContext.BaseDirectory, "StatsDirect.RConsole.Native.exe");
                if (!File.Exists(helper)) throw new FileNotFoundException("The R console component is missing. Repair or reinstall StatsDirect; your script has been retained.", helper);
                // The worker takes any 64-bit R from the minimum it states, and the newest such R installed runs the console; an installed R
                // the worker does not take, older or 32-bit, runs each command through its Rscript instead, as the window did before the
                // console, with a notice; with no R at all the Set up R dialog offers the current R
                // (STATSDIRECT_R_CONSOLE_MINIMUM is the checks' hook: a minimum above any installed R exercises the Rscript fallback)
                string? minimum = Environment.GetEnvironmentVariable("STATSDIRECT_R_CONSOLE_MINIMUM");
                if (minimum == null)
                {
                    checkingR = RConsoleSession.CompiledRSeriesAsync(helper, endingR.Token);
                    try { minimum = await checkingR ?? RInstallation.MinimumSeries; }
                    finally { checkingR = null; }
                }
                endingR.Token.ThrowIfCancellationRequested();
                RVersion? version = ConsoleRVersion(minimum), any = RController.PreferredRVersion();
                while (any == null)
                {
                    if (!RController.UserMightHaveInstalledR())
                        throw new OperationCanceledException("R was not installed. The script has been retained.");
                    version = ConsoleRVersion(minimum); any = RController.PreferredRVersion();
                }
                RController.HousekeepOnce(WorkingDirectory);   // what earlier sessions left, unless StatsDirect's start has swept already
                string setup = "More > Set up R installs R " + RInstallation.Version + " beside the R you have.";
                Session = version != null
                    ? new RConsoleSession(helper, version.InstallPath, WorkingDirectory)
                    : new RScriptSession(Path.Combine(any.BinPath, "Rscript.exe"), any.VersionString + (any.IsX64 ? "" : " (32-bit)"), WorkingDirectory,
                        "The interactive console needs 64-bit R " + minimum + " or later. " + setup);
                Session.Event += OnSessionEvent;
                if (version != null)
                {
                    try { await Session.StartAsync(); }
                    catch (Exception error) when (error is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception)
                    {
                        // The worker could not start with this R, or Windows could not run the worker at all: rather than leave the window without R,
                        // each command runs through this R's Rscript, the notice says why, and Restart R tries the console again
                        endingR.Token.ThrowIfCancellationRequested();
                        Session.Event -= OnSessionEvent; Session.Dispose();
                        Session = new RScriptSession(Path.Combine(version.BinPath, "Rscript.exe"), version.VersionString, WorkingDirectory,
                            "The interactive console could not start (" + error.Message.TrimEnd('.') + "). Restart R tries it again.");
                        Session.Event += OnSessionEvent;
                    }
                }
            }
            endingR.Token.ThrowIfCancellationRequested();
            await Session.StartAsync();
            // The first prompt and startup notice should be ready when Start
            // returns, including the synchronous Rscript fallback start.
            if (newSession) DrainSessionEvents(SessionEventBatchSize);
        }
        finally { startingR.Release(); }
    }

    internal async Task SubmitAsync(string source, string origin = "console")
    {
        await StartAsync();
        endingR.Token.ThrowIfCancellationRequested();
        await Session!.SubmitAsync(source, origin);
    }
    internal Task InterruptAsync() => Session?.InterruptAsync() ?? Task.CompletedTask;
    internal async Task RestartAsync()
    {
        await GetScriptAsync();
        endingR.Token.ThrowIfCancellationRequested();
        // From the Rscript fallback, Restart R chooses the session afresh: the console when it can start now, which an R installed meanwhile allows
        if (Session is RScriptSession runner)
        {
            await startingR.WaitAsync();
            try { runner.Event -= OnSessionEvent; runner.Dispose(); Session = null; }
            finally { startingR.Release(); }
        }
        if (Session == null) await StartAsync(); else await Session.RestartAsync();
    }
    internal async Task<string> GetScriptAsync()
    {
        if (!pageReady || closing) return script;
        string? source = JsonSerializer.Deserialize<string>(await ExecuteAsync("window.StatsDirectRConsole.snapshot().script").WaitAsync(TimeSpan.FromSeconds(10)));
        UpdateScript(source ?? script);
        return script;
    }
    internal async Task<string> ExecuteAsync(string code)
    {
        await Ready;
        if (closing) return "null";
        return await Browser.CoreWebView2.ExecuteScriptAsync(code);
    }
    internal Task SetModeAsync(string mode) => ExecuteAsync("window.StatsDirectRConsole.setMode(" + JsonSerializer.Serialize(mode) + ")");
    internal void FocusInput() { if (pageReady) _ = ExecuteAsync("window.StatsDirectRHost.focus()"); }

    private async Task ReceiveAsync(CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (closing || !e.Source.StartsWith(Origin + "/", StringComparison.Ordinal)) return;
        try
        {
            using var message = JsonDocument.Parse(e.WebMessageAsJson);
            var item = message.RootElement;
            string Text(string key) => item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
            string channel = Text("channel"), action = Text("action");
            if (channel == "statsdirect-r-host")
            {
                if (action == "more") MoreRequested?.Invoke();
                else if (action == "addOutputToReport" && AddOutputToReportRequested is { } append
                    && Text("sessionId") == sessionId && item.TryGetProperty("generation", out var reportGeneration)
                    && reportGeneration.ValueKind == JsonValueKind.Number && reportGeneration.TryGetInt64(out long requestedGeneration)
                    && requestedGeneration == generation && item.TryGetProperty("commandId", out var command)
                    && command.ValueKind == JsonValueKind.Number && command.TryGetUInt32(out uint commandId))
                {
                    if (addingOutputToReport) return;
                    addingOutputToReport = true;
                    try { await append(commandId); }
                    finally
                    {
                        addingOutputToReport = false;
                        if (pageReady && !closing)
                            Browser.CoreWebView2.PostWebMessageAsJson("""{"type":"reportAddFinished"}""");
                    }
                }
                else if (action is "save" or "find" or "replace" or "print" or "help") CommandRequested?.Invoke(action);
                else if (action == "editorState")
                {
                    bool Flag(string key) => item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True;
                    HasSelection = Flag("hasSelection"); Editable = Flag("editable");
                    CanUndo = Flag("canUndo"); CanRedo = Flag("canRedo"); SelectedText = Text("selectedText");
                }
                return;
            }
            if (channel != "statsdirect-r-console") return;
            if (action == "ready")
            {
                pageReady = true;
                displayFailure.Visible = false;
                SendSession();
                if (ready.Task.IsFaulted) ready = new(TaskCreationOptions.RunContinuationsAsynchronously);   // a page that failed to load and loaded after all, by the browser's own reload
                ready.TrySetResult();
                return;
            }
            if (Text("sessionId") != sessionId || !item.TryGetProperty("generation", out var gen) || gen.GetInt64() != generation) return;
            switch (action)
            {
                case "submit": await SubmitAsync(Text("source"), Text("origin")); break;
                case "inputReply":
                    if (Session == null) throw new InvalidOperationException("R has no pending question.");
                    await Session.ReplyAsync(long.Parse(Text("requestId"), System.Globalization.CultureInfo.InvariantCulture), Text("text")); break;
                case "interrupt": await InterruptAsync(); break;
                case "restart": await RestartAsync(); break;
                case "scriptChanged": UpdateScript(Text("source")); break;
                case "saveScript": UpdateScript(Text("source")); SaveRequested?.Invoke(); break;
                case "help": HelpRequested?.Invoke(); break;
                case "ai": await GetScriptAsync(); AIRequested?.Invoke(); break;
                case "openInR": OpenInRRequested?.Invoke(); break;
                case "openFile": OpenOutputFile(Text("path")); break;
                case "openPlot": OpenPlot(Text("plotId"), item.GetProperty("revision").GetInt64()); break;
                case "copyPlot": await CopyPlotAsync(Text("plotId"), item.GetProperty("revision").GetInt64()); break;
            }
        }
        catch (Exception ex)
        {
            if (closing || endingR.IsCancellationRequested) return;
            ReportNotice(ex.Message); Session?.PublishState(); if (Session == null) SendOfflineState();
        }
    }

    private void UpdateScript(string value)
    {
        if (script == value) return;
        script = value;
        ScriptChanged?.Invoke();
    }
    // Session generations are unique across both R engines. Keep the two
    // streams, command boundaries and native diagnostic output distinct.
    private readonly record struct OutputIdentity(long Generation, uint? CommandId, bool StandardError, bool Native)
    {
        internal static OutputIdentity From(JsonElement item) => new(
            item.GetProperty("generation").GetInt64(),
            item.TryGetProperty("commandId", out var command) && command.ValueKind == JsonValueKind.Number ? command.GetUInt32() : null,
            item.GetProperty("stream").ValueEquals("stderr"u8),
            item.TryGetProperty("native", out var native) && native.ValueKind == JsonValueKind.True);
    }

    private sealed class QueuedSessionEvent(JsonElement item, string? text = null, OutputIdentity identity = default)
    {
        private readonly OutputIdentity outputIdentity = identity;
        private readonly JsonElement original = item.Clone();
        private StringBuilder? combined;
        private long lastSequence;
        private int textStart;

        internal bool IsOutput => text != null;
        internal bool OutputOmitted { get; set; }
        private int BufferedLength => combined?.Length ?? text?.Length ?? 0;
        internal int TextLength => BufferedLength - textStart;

        internal bool IsFromSameRun(QueuedSessionEvent other) =>
            outputIdentity.Generation == other.outputIdentity.Generation && outputIdentity.CommandId == other.outputIdentity.CommandId;

        internal bool TryAppend(string chunk, OutputIdentity next, long sequence)
        {
            if (string.IsNullOrEmpty(text) || next != outputIdentity || chunk.Length > SessionOutputChunkLimit - BufferedLength) return false;
            combined ??= new StringBuilder(text);
            combined.Append(chunk);
            lastSequence = sequence;
            return true;
        }

        internal int TrimPrefix(int characters)
        {
            int start = textStart + characters;
            char At(int index) => combined == null ? text![index] : combined[index];
            if (char.IsHighSurrogate(At(start - 1)) && char.IsLowSurrogate(At(start))) start++;
            int removed = start - textStart;
            textStart = start;
            OutputOmitted = true;
            return removed;
        }

        internal QueuedSessionEvent AsOmissionMarker() => new(ToJson(omitText: true), string.Empty, outputIdentity);

        internal JsonElement ToJson(bool omitText = false)
        {
            if (!omitText && combined == null && textStart == 0 && !OutputOmitted) return original;
            var fields = original.Deserialize<Dictionary<string, JsonElement>>()!;
            if (omitText)
                fields["text"] = JsonSerializer.SerializeToElement(string.Empty);
            else if (combined != null || textStart != 0)
                fields["text"] = JsonSerializer.SerializeToElement(combined?.ToString(textStart, TextLength) ?? text![textStart..]);
            // The browser requires increasing sequence numbers and allows gaps.
            if (combined != null) fields["seq"] = JsonSerializer.SerializeToElement(lastSequence);
            if (omitText || OutputOmitted) fields["outputOmitted"] = JsonSerializer.SerializeToElement(true);
            return JsonSerializer.SerializeToElement(fields);
        }
    }

    private void OnSessionEvent(JsonElement item)
    {
        lock (sessionEvents)
        {
            if (closing || IsDisposed) return;
            // Combine adjacent writes before the UI sees them. Other events are
            // ordering boundaries, including UI-originated state notices.
            var type = item.GetProperty("type");
            if (type.ValueEquals("output"u8))
            {
                string text = item.GetProperty("text").GetString() ?? "";
                var identity = OutputIdentity.From(item);
                bool boundOutput = identity.Generation == fallbackGeneration;
                if (boundOutput && text.Length == 0) return;
                if (sessionEvents.Last?.Value.TryAppend(text, identity, item.GetProperty("seq").GetInt64()) != true)
                {
                    var node = sessionEvents.AddLast(new QueuedSessionEvent(item, text, identity));
                    if (boundOutput) queuedFallbackOutput.Enqueue(node);
                }
                if (boundOutput)
                {
                    queuedFallbackOutputCharacters += text.Length;
                    TrimQueuedFallbackOutput();
                }
            }
            else
            {
                if (type.ValueEquals("session"u8))
                    fallbackGeneration = item.TryGetProperty("capabilities", out var capabilities)
                        && capabilities.ValueKind == JsonValueKind.Object
                        && capabilities.TryGetProperty("persistentWorkspace", out var persistent)
                        && persistent.ValueKind == JsonValueKind.False
                        ? item.GetProperty("generation").GetInt64() : null;
                sessionEvents.AddLast(new QueuedSessionEvent(item));
            }
            if (sessionEventDrainPending) return;
            sessionEventDrainPending = true;
        }
        // One dispatch starts the pump. A timer lets Windows process input and
        // paint between batches, even when R is writing thousands of chunks.
        try { BeginInvoke(new Action(() => { if (!closing) sessionEventTimer.Start(); })); }
        catch (InvalidOperationException) when (closing || IsDisposed) { }
    }

    private void TrimQueuedFallbackOutput()
    {
        // The oldest output beyond the visible text budget cannot reach the
        // final transcript. An index of output nodes keeps this independent of
        // control events, which stay in the main queue in their original order.
        while (queuedFallbackOutputCharacters > TranscriptCharacterLimit)
        {
            var oldest = queuedFallbackOutput.Peek();
            var entry = oldest.Value;
            int excess = queuedFallbackOutputCharacters - TranscriptCharacterLimit;
            if (entry.TextLength > excess)
            {
                queuedFallbackOutputCharacters -= entry.TrimPrefix(excess);
                if (entry.TextLength > 0) break;
            }
            else queuedFallbackOutputCharacters -= entry.TextLength;

            queuedFallbackOutput.Dequeue();
            if (queuedFallbackOutput.TryPeek(out var next) && entry.IsFromSameRun(next.Value))
            {
                sessionEvents.Remove(oldest);
                next.Value.OutputOmitted = true;
            }
            else
            {
                // Keep one text-free event if this run has no queued text left.
                // The next run's output has its own independent omission state.
                oldest.Value = entry.AsOmissionMarker();
            }
        }
    }

    private void DrainSessionEvents(int limit, bool discardOutput = false)
    {
        List<QueuedSessionEvent> batch;
        lock (sessionEvents)
        {
            int count = Math.Min(sessionEvents.Count, limit);
            batch = new List<QueuedSessionEvent>(Math.Min(count, SessionEventBatchSize));
            int textLength = 0;
            for (int i = 0; i < count; i++)
            {
                var node = sessionEvents.First!;
                var next = node.Value;
                // Bound the text work per UI tick as well as the number of events.
                if (!discardOutput && textLength > 0 && next.TextLength > SessionOutputDrainLimit - textLength) break;
                sessionEvents.RemoveFirst();
                if (queuedFallbackOutput.TryPeek(out var fallback) && fallback == node)
                {
                    queuedFallbackOutput.Dequeue();
                    queuedFallbackOutputCharacters -= next.TextLength;
                }
                if (discardOutput && next.IsOutput) continue;
                batch.Add(next);
                textLength += next.TextLength;
            }
            if (sessionEvents.Count == 0)
            {
                sessionEventTimer.Stop();
                sessionEventDrainPending = false;
            }
        }
        var delivery = new List<string>(batch.Count);
        int characters = 0;
        foreach (var item in batch) ApplySessionEvent(item.ToJson(), delivery, ref characters);
        SendEventBatch(delivery, ref characters);
    }

    private void SendEventBatch(List<string> delivery, ref int characters)
    {
        if (delivery.Count > 0 && pageReady && !closing)
        {
            string json = delivery.Count == 1 ? delivery[0] : "[" + string.Join(",", delivery) + "]";
            Browser.CoreWebView2.PostWebMessageAsJson(json);
        }
        delivery.Clear();
        characters = 0;
    }

    private void ApplySessionEvent(JsonElement item, List<string> delivery, ref int characters)
    {
        if (closing || IsDisposed) return;
        string? type = item.GetProperty("type").GetString();
        // Native events queued before a restart must not restore an older generation.
        long incoming = item.GetProperty("generation").GetInt64();
        if (incoming < generation) return;
        sessionId = item.GetProperty("sessionId").GetString()!; generation = incoming;
        if (type == "session")
        {
            SendEventBatch(delivery, ref characters);
            CloseChartWindows();
            history.Clear(); historySize = 0; plots.Clear(); latestPlots.Clear(); outputFiles.Clear(); transcript.Clear();
            transcriptOmitted = false;
            reportRuns.Clear();
            reportRunNumber = 0;
            activeReportRun = null;
            sessionEnvelope = item.Clone(); NativeState = "starting";
            if (pageReady) SendSession();
            return;
        }
        if (type == "state") NativeState = item.GetProperty("state").GetString()!;
        if (type == "exited") NativeState = "stopped";
        if (AddOutputToReportRequested != null) item = TrackReportRun(item, type);
        if (type == "inputEcho")
        {
            RememberCommand(item);
            CommandEchoed?.Invoke(item.TryGetProperty("origin", out var from) && from.ValueKind == JsonValueKind.String ? from.GetString()! : "console");
        }
        if (type == "output" && item.TryGetProperty("outputOmitted", out var omitted) && omitted.ValueKind == JsonValueKind.True)
            transcriptOmitted = true;
        if (type == "plot")
        {
            string id = item.GetProperty("plotId").GetString()!;
            // Keep immutable file metadata after a preview scrolls out of the UI;
            // retaining every base64 revision here would grow without a bound.
            var metadata = item.EnumerateObject().Where(p => p.Name != "preview").ToDictionary(p => p.Name, p => p.Value.Clone());
            if (item.TryGetProperty("preview", out var preview) && preview.ValueKind == JsonValueKind.String) metadata["previewKey"] = JsonSerializer.SerializeToElement(PreviewKey(preview.GetString()!));
            var saved = JsonSerializer.SerializeToElement(metadata);
            plots[id + ":" + item.GetProperty("revision").GetInt64()] = saved;
            latestPlots[id] = saved;
        }
        if (type is "inputEcho" or "output" or "notice")
        {
            if (type == "inputEcho") transcript.Append(item.TryGetProperty("prompt", out var prompt) ? prompt.GetString() : "> ");
            if (item.TryGetProperty("text", out var text)) transcript.Append(text.GetString());
            if (type is "inputEcho" or "notice") transcript.AppendLine();
            if (transcript.Length > TranscriptCharacterLimit) transcript.Remove(0, transcript.Length - TranscriptCharacterLimit);
        }
        if (type == "notice" && item.TryGetProperty("filePath", out var filePath)) outputFiles.Add(Path.GetFullPath(filePath.GetString()!));
        string json = item.GetRawText();
        history.Add(item);
        historySize += json.Length;
        // Replay is bounded independently of the R workspace and saved chart files.
        while (history.Count > 500 || history.Count > 1 && historySize > 24 * 1024 * 1024)
        {
            NoteReportReplayOmission(history[0]);
            historySize -= history[0].GetRawText().Length; history.RemoveAt(0);
        }
        if (pageReady)
        {
            // A large chart or source echo already has its own size limit. Send
            // it alone instead of combining it with the rest of the batch.
            if (delivery.Count > 0 && characters + json.Length + delivery.Count + 2 > BrowserBatchCharacterLimit)
                SendEventBatch(delivery, ref characters);
            delivery.Add(json);
            characters += json.Length;
        }
    }
    private void RememberCommand(JsonElement item)
    {
        if (!item.TryGetProperty("origin", out var origin) || origin.GetString() is not ("console" or "script" or "continueInR")
            || !item.TryGetProperty("text", out var text)) return;
        string source = text.GetString() ?? "";
        // Match JavaScript trim's blank test without changing the stored command:
        // U+FEFF is whitespace there; U+0085 is not.
        if (!source.Any(c => c == '\u0085' || !char.IsWhiteSpace(c) && c != '\uFEFF')
            || commandHistory.Count > 0 && commandHistory[^1] == source) return;
        commandHistory.Add(source); commandHistorySize += source.Length;
        // Same limits as the page's recall; keep a single large batch intact.
        while (commandHistory.Count > 1 && (commandHistory.Count > 100 || commandHistorySize > 500000))
        {
            commandHistorySize -= commandHistory[0].Length; commandHistory.RemoveAt(0);
        }
    }
    private void SendSession()
    {
        if (!pageReady || closing) return;
        var envelope = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(sessionEnvelope.GetRawText())!;
        envelope["script"] = JsonSerializer.SerializeToElement(script);
        envelope["addOutputToReport"] = JsonSerializer.SerializeToElement(AddOutputToReportRequested != null);
        // Recall belongs to the document, independently of its clearable output.
        envelope["commandHistory"] = JsonSerializer.SerializeToElement(commandHistory);
        // The session's own capabilities stay, among them whether its workspace persists (the Rscript fallback's does not, and the page's status
        // line says so); this view adds what it provides: help, AI and the chart actions
        var capabilities = envelope.TryGetValue("capabilities", out var stated) && stated.ValueKind == JsonValueKind.Object
            ? JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(stated.GetRawText())! : new Dictionary<string, JsonElement>();
        capabilities["plotMimes"] = JsonSerializer.SerializeToElement(new[] { "image/svg+xml", "image/png", "application/pdf" });
        foreach (var (name, provided) in new[] { ("help", true), ("ai", true), ("consoleInput", true), ("rawStdin", false), ("openPlot", true), ("copyPlot", true) })
            capabilities[name] = JsonSerializer.SerializeToElement(provided);
        capabilities["openInR"] = JsonSerializer.SerializeToElement(OpenInRRequested != null);
        envelope["capabilities"] = JsonSerializer.SerializeToElement(capabilities);
        envelope["events"] = JsonSerializer.SerializeToElement(history);
        if (transcriptOmitted) envelope["outputOmitted"] = JsonSerializer.SerializeToElement(true);
        if (AddOutputToReportRequested != null)
        {
            // A reloaded console must keep the controls disabled until the same append finishes.
            envelope["addingOutput"] = JsonSerializer.SerializeToElement(addingOutputToReport);
            envelope["reportRuns"] = JsonSerializer.SerializeToElement(reportRuns.Values.Where(run => run.Status != null).Select(run => run.Choice));
            envelope["omittedReportRuns"] = JsonSerializer.SerializeToElement(reportRuns.Values.Where(run => run.ReplayOmitted).Select(run => run.CommandId));
        }
        Browser.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(envelope));
        if (Session == null) SendOfflineState();
        else Session.PublishState(); // The latest pending prompt can outlive the bounded replay.
    }
    private void SendOfflineState() => Browser.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { protocolVersion = 1, type = "state", sessionId, generation, seq = ++offlineSeq, state = "ready", prompt = "> " }));
    internal void ReportNotice(string message)
    {
        Notice?.Invoke(message);
        if (closing) return;
        if (Session != null) Session.PublishNotice(message);
        else if (pageReady) OnSessionEvent(JsonSerializer.SerializeToElement(new { protocolVersion = 1, type = "notice", sessionId, generation, seq = ++offlineSeq, text = message }));
    }
    internal async Task ClearOutputAsync()
    {
        // Keep pending command echoes and states in order, but avoid sending
        // queued output to the browser just to clear it immediately afterwards.
        DrainSessionEvents(int.MaxValue, discardOutput: true);
        // Questions are transcript rows too. The R session owns any live request;
        // republish it after clearing rather than replaying historical questions.
        history.RemoveAll(x => x.GetProperty("type").GetString() is "inputRequested" or "inputEcho" or "output" or "notice" or "plot");
        historySize = history.Sum(x => (long)x.GetRawText().Length);
        transcript.Clear();
        transcriptOmitted = false;
        if (activeReportRun is { } running)
        {
            running.ReplayOmitted = true;
            await ExecuteAsync("window.StatsDirectRConsole.clearOutput(" + running.CommandId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")");
        }
        else await ExecuteAsync("window.StatsDirectRConsole.clearOutput()");
        Session?.PublishState();
        // Restore any live question without waiting for the output timer.
        DrainSessionEvents(SessionEventBatchSize);
    }
    internal async Task RecoverDisplayAsync()
    {
        if (recovering) return;
        recovering = true;
        try
        {
            try { await GetScriptAsync(); } catch { /* Renderer failure: retain the last acknowledged source. */ }
            pageReady = false;
            ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
            if (browserFailed)
            {
                Browser.Dispose();
                Browser = new WebReports.DocumentBrowser { Dock = DockStyle.Fill };
                Controls.Add(Browser); Browser.BringToFront(); displayFailure.BringToFront();
                browserFailed = false;
                await InitializePageAsync();
            }
            else Browser.CoreWebView2.Reload();
            await Ready;
        }
        finally { recovering = false; }
    }

    private void OpenOutputFile(string path)
    {
        path = Path.GetFullPath(path);
        string relative = Path.GetRelativePath(Path.GetFullPath(WorkingDirectory), path);
        if (!outputFiles.Contains(path) || Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !File.Exists(path)) throw new InvalidOperationException("That output file is no longer available in this R folder.");
        // A document opens in its program; a file of any other kind, one Windows would run, is shown in its folder instead
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is ".csv" or ".tsv" or ".txt" or ".dat" or ".rds" or ".rdata" or ".rda" or ".json" or ".xml" or ".html" or ".htm" or ".md" or ".xlsx" or ".xls" or ".docx" or ".pdf" or ".r" or ".rmd" or ".log")
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        else Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select,", path }, UseShellExecute = false });   // the path its own argument, quoted when it has spaces
    }
    private static string PreviewKey(string source) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
    private JsonElement PlotMetadata(string id, long? revision)
    {
        if (!(revision.HasValue ? plots.TryGetValue(id + ":" + revision.Value, out var plot) : latestPlots.TryGetValue(id, out plot))) throw new InvalidOperationException("That R chart is no longer available.");
        return plot;
    }
    // The named files belong to the user. All chart actions operate on the
    // immutable private copy held by this session, never a later replacement.
    private bool IsSessionChart(string path) => Session != null &&
        string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Session.OutputDirectory, StringComparison.OrdinalIgnoreCase);

    private JsonElement FindPlot(string id, long? revision)
    {
        var plot = PlotMetadata(id, revision);
        long wantedRevision = plot.GetProperty("revision").GetInt64();
        var visible = history.LastOrDefault(e => e.GetProperty("type").GetString() == "plot" && e.GetProperty("plotId").GetString() == id && e.GetProperty("revision").GetInt64() == wantedRevision);
        if (visible.ValueKind == JsonValueKind.Object && visible.TryGetProperty("preview", out var cached) && cached.ValueKind == JsonValueKind.String) return visible;
        string mime = plot.GetProperty("mime").GetString()!;
        if (mime is not ("image/svg+xml" or "image/png")) return plot;
        var metadata = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(plot.GetRawText())!;
        string path = plot.TryGetProperty("previewPath", out var previewPath) ? previewPath.GetString()! : plot.GetProperty("path").GetString()!;
        var info = new FileInfo(path);
        if (!IsSessionChart(path) || !info.Exists || info.Length > 20 * 1024 * 1024) throw new InvalidOperationException("The chart file is no longer available for copying.");
        metadata["preview"] = JsonSerializer.SerializeToElement("data:" + mime + ";base64," + Convert.ToBase64String(File.ReadAllBytes(path)));
        return JsonSerializer.SerializeToElement(metadata);
    }
    internal void OpenPlot(string id, long? revision)
    {
        var plot = PlotMetadata(id, revision);
        string path = Path.GetFullPath(plot.GetProperty("path").GetString()!);
        bool retained = PlotOpener == null && chartWindows.TryGetValue(id + ":" + plot.GetProperty("revision").GetInt64(), out var existing) && !existing.IsDisposed;
        if (!IsSessionChart(path) || !retained && !File.Exists(path)) throw new InvalidOperationException("The chart is outside this R session's output folder or has been removed.");
        if (PlotOpener is { } opener) { opener(path); return; }
        string mime = plot.GetProperty("mime").GetString()!;
        if (mime == "image/svg+xml" || mime == "image/png" && path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            string title = plot.TryGetProperty("label", out var label) ? label.GetString() ?? "R chart" : "R chart";
            ShowChartWindow(id, plot.GetProperty("revision").GetInt64(), path, mime, title);
        }
        else Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
    private async void ContextMenuRequested(object? sender, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        if (e.ContextMenuTarget.Kind != CoreWebView2ContextMenuTargetKind.Image) return;
        e.Handled = true;
        using var deferral = e.GetDeferral();
        try
        {
            JsonElement target = JsonSerializer.Deserialize<JsonElement>(await ExecuteAsync("window.StatsDirectRHost.contextChartTarget()"));
            if (target.ValueKind != JsonValueKind.Object || !target.TryGetProperty("plotId", out var selectedId)
                || selectedId.ValueKind != JsonValueKind.String || !target.TryGetProperty("revision", out var selectedRevision)
                || !selectedRevision.TryGetInt64(out long revision)) return;
            string id = selectedId.GetString()!;
            ShowChartContextMenu(id, revision, PointToClient(Cursor.Position));
        }
        catch (Exception ex) { ReportNotice(ex.Message); }
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing && !closing)
        {
            lock (sessionEvents)
            {
                closing = true;
                sessionEvents.Clear();
                queuedFallbackOutput.Clear();
                queuedFallbackOutputCharacters = 0;
            }
            endingR.Cancel();
            sessionEventTimer.Dispose();
            CloseChartWindows();
            chartContextMenu?.Dispose();
            if (Session != null) { Session.Event -= OnSessionEvent; Session.Dispose(); }
            ready.TrySetCanceled();
        }
        base.Dispose(disposing);
    }
}

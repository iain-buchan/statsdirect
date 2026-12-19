using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using StatsDirect.UI;
using StatsDirect.UI.Learning;

internal static partial class Program
{
    static async Task TestDesktopReliability(frmMain main)
    {
        await TestFileHandoff();
        await TestUiCallbacks(main);
        TestConcurrentPortfolios(main);
        await TestReportTimeout(main);
    }

    static async Task TestFileHandoff()
    {
        string name = "StatsDirect.Test." + Guid.NewGuid().ToString("N");
        var delivered = new ConcurrentQueue<string>();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var listener = IpcListener.Listen(name, async (path, claim) =>
        {
            if (Path.GetFileName(path) == "late.xlsx") { entered.TrySetResult(); await release.Task; }
            if (claim()) delivered.Enqueue(path);
        });
        Check(listener != null && IpcListener.Listen(name, (_, _) => Task.CompletedTask) == null,
            "second ordinary launch does not throw or take ownership of the file listener");
        var files = Enumerable.Range(1, 3).Select(i => $"file {i} é.xlsx").ToArray();
        await Task.WhenAll(files.Select(path => Task.Run(() =>
        {
            if (!IpcSender.Send(name, path)) delivered.Enqueue(Path.GetFullPath(path));
        })));
        Check(delivered.Order().SequenceEqual(files.Select(p => Path.GetFullPath(p))), "simultaneous opens delivered or opened locally exactly once");
        Check(await Task.Run(() => IpcSender.Send(name, Path.Combine("nested", "..", "relative.xlsx"))) &&
            delivered.Contains(Path.GetFullPath("relative.xlsx")), "file hand-off resolves relative names in the launching process");
        Check(!IpcSender.Send(name, "malformed\0.xlsx"), "invalid path falls back to the ordinary local file-open error");
        var pending = Task.Run(() => IpcSender.Send(name, "late.xlsx", 900));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Check(!await pending, "a busy UI relinquishes a timed out hand-off for local opening");
        release.TrySetResult();
        Check(await Task.Run(() => IpcSender.Send(name, "next.xlsx")) && !delivered.Contains(Path.GetFullPath("late.xlsx")),
            "a late callback cannot repeat an open and the next request works");
        listener.Dispose();
        Check(!await Task.Run(() => IpcSender.Send(name, "closed.xlsx", 300)), "a closing listener leaves the path to the launcher");
    }

    sealed class DelayedUpdate : UpdateChecker
    {
        internal readonly TaskCompletionSource Resolving = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Resolved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Downloading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Downloaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal void Start(StatusChangedEventHandler handler) => StartCheck(new Uri("https://offline.invalid/"), handler);
        protected override Task ResolveAsync(string host, CancellationToken token) { Resolving.TrySetResult(); return Resolved.Task; }
        protected override string Fetch(HttpClient client, Uri uri)
        {
            Downloading.TrySetResult();
            Downloaded.Task.Wait(TimeSpan.FromSeconds(3));
            return "synthetic";
        }
        protected override void PageDownloaded(string text, Exception error, bool cancelled) => UpdateStatus(true, true, false, text);
    }

    sealed class BrokenFind : IFindTarget
    {
        public bool FindUnavailable { get; set; }
        public int Attempts;
        public string SelectedText => "";
        public void FocusContent() { }
        public Task<bool> FindNextAsync(string term, bool matchCase) { Attempts++; return Task.FromException<bool>(new IOException()); }
        public Task<bool> ReplaceSelectionAsync(string term, string replacement, bool matchCase) { Attempts++; throw new ObjectDisposedException("browser"); }
        public Task<int> ReplaceAllAsync(string term, string replacement, bool matchCase) { Attempts++; return Task.FromCanceled<int>(new CancellationToken(true)); }
    }

    static async Task TestUiCallbacks(frmMain main)
    {
        int previous = unhandled;
        using (var host = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new(-16000,-16000), Width = 900 })
        {
            var broken = new BrokenFind();
            var find = new FindBar(broken);
            host.Controls.Add(find);
            host.Show(main);
            find.Open(false);
            var controls = find.Controls.OfType<FlowLayoutPanel>().Single().Controls;
            var boxes = controls.OfType<TextBox>().ToList();
            boxes[0].Text = "sample";
            var buttons = controls.OfType<Button>().Where(b => b.Text != "Close").ToList();
            foreach (var button in buttons) button.PerformClick();
            foreach (var box in boxes)
                typeof(Control).GetMethod("OnKeyDown", Members)!.Invoke(box, [new KeyEventArgs(Keys.Enter)]);
            await Task.Delay(50);
            Check(broken.Attempts == 5 && previous == unhandled, "Find, both replacements and Enter contain browser faults");
            broken.FindUnavailable = true;
            find.Open(false);
            Check(buttons.All(b => !b.Enabled) && boxes.All(b => !b.Enabled), "unavailable display disables Find and Replace");
        }

        var ui = Environment.CurrentManagedThreadId;
        foreach (string stage in new[] { "resolve", "fetch", "active" })
        {
            bool stale = false, done = false, stopped = false;
            using var update = new DelayedUpdate();
            update.Start((_, args) =>
            {
                stale |= stopped || Environment.CurrentManagedThreadId != ui;
                done |= args.IsFinal;
            });
            await update.Resolving.Task.WaitAsync(TimeSpan.FromSeconds(3));
            if (stage == "resolve") { stopped = true; update.StopCheck(); }
            update.Resolved.TrySetResult();
            if (stage != "resolve") await update.Downloading.Task.WaitAsync(TimeSpan.FromSeconds(3));
            if (stage == "fetch") { stopped = true; update.StopCheck(); }
            update.Downloaded.TrySetResult();
            if (stage == "active") await Wait(() => done, "normal asynchronous update reaches the UI");
            await Task.Delay(80);
            Check(!stale && done == !stopped, "no stale or cross-thread status after " + stage);
        }

        var app = SdApplication.SoleInstance;
        bool secondShown = false;
        using var first = new Form { ShowInTaskbar = false };
        using var second = new Form { ShowInTaskbar = false };
        first.Shown += (_, _) =>
        {
            app.ShowOrQueueDialog(second, (_, _) => secondShown = true);
            first.BeginInvoke(first.Close);
        };
        second.Shown += (_, _) => second.BeginInvoke(second.Close);
        app.ShowOrQueueDialog(first, (_, _) => throw new IOException("synthetic callback failure"));
        Check(first.IsDisposed && second.IsDisposed && secondShown && previous == unhandled,
            "failed modal callback releases the queue for the next dialog");

        string local = Path.Combine(root, "diagnostic");
        Directory.CreateDirectory(local);
        string variable = "STATSDIRECT_USER_DATA_ROOT", before = Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable, local);
            SdApplication.WriteToBlackbox("long message", new IOException(new string('x', 1024) + "OLD_MARKER"));
            SdApplication.WriteToBlackbox("short é", new IOException("new"));
            string file = File.ReadAllText(Path.Combine(local, "Blackbox.txt"));
            Check(file.Contains("short é") && !file.Contains("OLD_MARKER"), "shorter diagnostic cannot retain earlier error text");
        }
        finally { Environment.SetEnvironmentVariable(variable, before); }
    }

    static void TestConcurrentPortfolios(frmMain main)
    {
        string folder = Path.Combine(root, "concurrent portfolio");
        using var a = new LearningService(main, folder);
        using var b = new LearningService(main, folder);
        foreach (var session in new[] { a, b })
            typeof(LearningService).GetField("canSave", Members)!.SetValue(session, true);
        JsonObject State(string entry) => new()
            { ["schemaVersion"] = 2, ["id"] = "same", ["conversation"] = new JsonArray(JsonValue.Create(entry)) };
        a.SaveState(State("initial"));
        var loaded = typeof(LearningService).GetMethod("ReadPortfolio", Members)!.Invoke(b, null);
        typeof(LearningService).GetMethod("LoadRContexts", Members)!.Invoke(b, [loaded]);
        foreach (var session in new[] { a, b })
            ((JsonObject)Field(session, "rContexts"))["reply"] = new JsonObject
            {
                ["userMessageID"] = "u", ["rSource"] = session == a ? "sourceA" : "sourceB", ["rData"] = "synthetic"
            };
        a.SaveState(State("editA"));
        bool conflict = false;
        try { b.SaveState(State("editB")); }
        catch (IOException error) { conflict = error is LearningRecordConflictException && error.Message.Contains("saved separately") && !error.Message.Contains(folder); }
        string latest = File.ReadAllText(Path.Combine(folder, "portfolio.json"));
        string copy = File.ReadAllText(Directory.GetFiles(folder, "portfolio-conflict-*.json").Single());
        Check(conflict && latest.Contains("editA") && latest.Contains("sourceA") && !latest.Contains("sourceB") &&
            copy.Contains("editB") && copy.Contains("sourceB") && !copy.Contains("sourceA"),
            "a stale Learning save preserves both conversations and their original replay data without a false acknowledgement");
        var extra = (JsonObject)b.State.DeepClone();
        extra["conversation"].AsArray().Add("moreB");
        try { b.SaveState(extra); throw new Exception("stale repeat acknowledged"); }
        catch (IOException) { }
        string conflictFile = Directory.GetFiles(folder, "portfolio-conflict-*.json").Single();
        var other = State("new portfolio");
        other["id"] = "new";
        try { b.SaveState(other); throw new Exception("other stale portfolio acknowledged"); }
        catch (IOException) { }
        var prior = File.ReadAllText(conflictFile);
        Check(prior.Contains("editB") && prior.Contains("moreB") && prior.Contains("sourceB") &&
            Directory.GetFiles(folder, "portfolio-conflict-*.json").Length == 2 &&
            File.ReadAllText(Path.Combine(folder, "portfolio.json")) == latest,
            "further edits update only their own recovery copy and a new portfolio cannot overwrite it");

        // D4: opening or restoring a record alone changes only its updatedAt, which is not written, so another window's next save is no conflict
        string restoredFolder = Path.Combine(root, "restored portfolio");
        using var c = new LearningService(main, restoredFolder);
        using var d = new LearningService(main, restoredFolder);
        foreach (var session in new[] { c, d })
            typeof(LearningService).GetField("canSave", Members)!.SetValue(session, true);
        c.SaveState(State("initial"));
        string portfolio = Path.Combine(restoredFolder, "portfolio.json");
        byte[] written = File.ReadAllBytes(portfolio);
        typeof(LearningService).GetMethod("LoadRContexts", Members)!.Invoke(d, [typeof(LearningService).GetMethod("ReadPortfolio", Members)!.Invoke(d, null)]);
        var restored = State("initial");
        restored["updatedAt"] = "2026-12-19T12:00:00.000Z";
        c.SaveState(restored);
        bool unchanged = File.ReadAllBytes(portfolio).AsSpan().SequenceEqual(written), accepted = true;
        try { d.SaveState(State("draftD")); }
        catch (IOException) { accepted = false; }
        Check(unchanged && accepted && File.ReadAllText(portfolio).Contains("draftD") && Directory.GetFiles(restoredFolder, "portfolio-conflict-*.json").Length == 0,
            "restoring a learning record alone writes nothing, so another window's next save of it is not a conflict");
    }

    static async Task TestReportTimeout(frmMain main)
    {
        using var report = new frmReportWebView { MdiParent = main };
        report.Show();
        var view = report.LearningReport;
        await view.Ready.WaitAsync(TimeSpan.FromSeconds(30));
        await view.CallAsync("snapshot");
        view.RequestTimeout = TimeSpan.FromMilliseconds(150);
        // Stall this test renderer briefly, while WinForms remains responsive.
        var stall = view.Browser.CoreWebView2.ExecuteScriptAsync("(()=>{let end=performance.now()+1500;while(performance.now()<end){};})()");
        bool timedOut = false;
        try { await view.CallAsync("snapshot"); }
        catch (TimeoutException) { timedOut = true; }
        Check(timedOut && !stall.IsCompleted, "dispatch itself is inside the report request timeout");
        bool prompted = false;
        using var cancel = new System.Windows.Forms.Timer { Interval = 30 };
        cancel.Tick += (_, _) =>
        {
            if (!(bool)Field(main, "waitingForModalMessage")) return;
            prompted = true;
            ((Button)Field(main, "cmdModalMessage3")).PerformClick();
        };
        cancel.Start();
        report.Close();
        report.Close();
        await Wait(() => prompted && report.PendingClose == null, "failed snapshot requires an explicit decision even on a previously clean report", 6000);
        cancel.Stop();
        Check(!report.IsDisposed && report.Dirty, "Cancel preserves a potentially edited report after repeated Close");
        await stall;
        view.RequestTimeout = TimeSpan.FromSeconds(5);
        await view.CallAsync("snapshot");
        Check(!report.IsDisposed, "report recovers after delayed dispatch, late replies do not close it");

        // WindowsShell and rollback paths may dispose an MDI child immediately
        // after Close. A cancelled snapshot then belongs to a vanished window.
        prompted = false;
        cancel.Start();
        report.Close();
        report.Dispose();
        await Task.Delay(150);
        cancel.Stop();
        Check(!prompted && report.IsDisposed, "disposing during a pending close cannot prompt for the discarded report");
    }
}

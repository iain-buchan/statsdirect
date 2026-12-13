using StatsDirect.UI;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

internal static partial class Program
{
    static int checks, unhandled;
    static readonly List<object> evidence = new();
    static readonly List<ConsoleHost> hosts = new();
    static readonly HashSet<int> workerIds = new();
    // A handle of our own on each worker, taken while it runs. Windows gives an ended program's number to the next
    // program that starts, so looking a worker up by number at the end can find a stranger: one that never ends, or
    // one that this account may not open.
    static readonly Dictionary<int, Process> workers = new();
    static readonly string artifacts = Path.GetFullPath(Environment.GetEnvironmentVariable("STATSDIRECT_INTERACTIVE_R_ARTIFACTS") ?? Path.Combine(Path.GetTempPath(), "StatsDirect-integrated-R-" + Guid.NewGuid().ToString("N")));
    static void Check(bool passed, string description)
    {
        evidence.Add(new { description, passed });
        if (!passed) throw new InvalidOperationException(description);
        checks++;
        Console.WriteLine("PASS " + description);
    }
    [STAThread]
    static int Main(string[] args)
    {
        Directory.CreateDirectory(artifacts);
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => { unhandled++; Console.WriteLine("UNHANDLED " + e.Exception); };
        var assembly = typeof(frmMain).Assembly;
        var license = assembly.GetCustomAttributes().Single(a => a.GetType().Name == "SpreadsheetGearLicenseAttribute");
        Assembly.Load("SpreadsheetGear").GetType("SpreadsheetGear.Factory")!.GetMethod("SetSignedLicense")!.Invoke(null, new[] { Get(license, "LicenseString") });
        var appType = assembly.GetType("StatsDirect.UI.SdApplication")!;
        var app = appType.GetProperty("SoleInstance", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        using var main = new frmMain();
        appType.GetProperty("MainWindow", Members)!.SetValue(app, main);
        // Exercise the real document host without startup, settings writes, IPC or update dialogs.
        foreach (var pair in new[] { ("Load", "frmMain_Load"), ("Shown", "frmMain_Shown"), ("FormClosing", "frmMain_FormClosing"), ("FormClosed", "frmMain_FormClosed") })
        {
            var evt = typeof(frmMain).GetEvent(pair.Item1)!;
            evt.RemoveEventHandler(main, typeof(frmMain).GetMethod(pair.Item2, Members)!.CreateDelegate(evt.EventHandlerType!, main));
        }
        main.Location = new Point(-16000, -16000); main.StartPosition = FormStartPosition.Manual;
        main.Size = new Size(2200, 1500); main.ShowInTaskbar = false;
        if (args.Contains("--manual", StringComparer.Ordinal)) return RunManual(main);
        int result = 1; string? failure = null;
        main.Shown += async (_, _) =>
        {
            try
            {
                if (args.Contains("--page-menus", StringComparer.Ordinal)) await CheckMenusOverPage(main, await NewConsole(main), requireAlt: true);
                else if (args.Contains("--stress-output", StringComparer.Ordinal)) await CheckHeavyOutput(main, lines: 200_000);
                else if (args.Contains("--heavy-output", StringComparer.Ordinal)) await CheckHeavyOutput(main);
                else if (args.Contains("--rscript-followups", StringComparer.Ordinal))
                {
                    await CheckRscriptFallback(main);
                    await CheckRscriptOutputBurst(main);
                }
                else await Run(main);
                Check(unhandled == 0, "no exception escapes to the Windows UI thread");
                Console.WriteLine($"PASS {checks} integrated Windows interactive R checks");
                result = 0;
            }
            catch (Exception error) { failure = error.ToString(); Console.WriteLine("FAIL " + failure); }
            finally
            {
                foreach (var host in hosts) await SaveEvidence(host);
                foreach (var child in main.MdiChildren) { child.GetType().GetProperty("Dirty", Members)!.SetValue(child, false); child.Dispose(); }
                main.Close();
            }
        };
        Application.Run(main);
        foreach (int worker in workerIds)
        {
            // A worker without a handle had ended before it was noted.
            bool alive = workers.TryGetValue(worker, out var process) && !process.WaitForExit(5000);
            process?.Dispose();
            evidence.Add(new { description = "window disposal terminates owned native R worker " + worker, passed = !alive });
            if (alive) { result = 1; Console.WriteLine("FAIL owned R worker remains alive: " + worker); }
        }
        File.WriteAllText(Path.Combine(artifacts, "results.json"), JsonSerializer.Serialize(new { passed = result == 0 && unhandled == 0, checks, unhandled, failure, evidence, workerIds }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Evidence: " + artifacts);
        return unhandled > 0 ? 1 : result;
    }
    static int RunManual(frmMain main)
    {
        main.Text = "StatsDirect — R console acceptance";
        main.StartPosition = FormStartPosition.CenterScreen;
        main.Size = new Size(2200, 1500); main.ShowInTaskbar = true;
        int result = 0;
        main.Shown += async (_, _) =>
        {
            try
            {
                var host = await NewConsole(main);
                // This visible fixture deliberately closes without the document's
                // unsaved-source prompt or the real main window's preference writes.
                host.Document.FormClosing -= (FormClosingEventHandler)host.Document.GetType()
                    .GetMethod("frmScript_FormClosing", Members)!.CreateDelegate(typeof(FormClosingEventHandler), host.Document);
                host.Document.FormClosing += (_, _) => Set(host.Document, "Dirty", false);
                main.Text = "StatsDirect — R console acceptance";
                Console.WriteLine("Manual acceptance ready. Close this window when finished; released StatsDirect and preferences are untouched.");
                Console.WriteLine("Owned R output directory: " + Get(host.View, "WorkingDirectory"));
            }
            catch (Exception error) { result = 1; Console.WriteLine("FAIL manual acceptance setup: " + error); main.Close(); }
        };
        try { Application.Run(main); }
        finally { foreach (var child in main.MdiChildren) child.Dispose(); }
        return unhandled > 0 ? 1 : result;
    }
    static async Task<ConsoleHost> NewConsole(frmMain main, bool recordEvents = true)
    {
        var file = (ToolStripMenuItem)Get(main, "fileToolStripMenuItem")!;
        var before = main.MdiChildren.ToHashSet();
        file.DropDownItems["newScriptToolStripMenuItem"]!.PerformClick();
        await Wait(() => main.MdiChildren.Any(c => !before.Contains(c)), "File > New R session did not create a document.");
        var created = main.MdiChildren.Where(c => !before.Contains(c)).ToArray();
        Check(created.Length == 1 && created[0] is frmScript && main.ActiveMdiChild == created[0], "File > New R session opens the actual R script MDI window");
        var host = new ConsoleHost(created.Single(), recordEvents); hosts.Add(host);
        await host.Ready();
        Set(host.View, "WorkingDirectory", Path.Combine(artifacts, "working-" + hosts.Count));
        return host;
    }
    static void RememberWorker(ConsoleHost host)
    {
        if (Get(host.Session, "process") is not Process worker || !workerIds.Add(worker.Id)) return;
        // The session's own handle keeps the number from being given away until the session lets go of it.
        try
        {
            var own = Process.GetProcessById(worker.Id);
            _ = own.SafeHandle;
            workers[worker.Id] = own;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { }
    }
    static async Task SaveEvidence(ConsoleHost host)
    {
        try
        {
            int index = hosts.IndexOf(host) + 1;
            File.WriteAllText(Path.Combine(artifacts, $"console-{index}-events.json"), JsonSerializer.Serialize(host.Events.Select(e => e.EnumerateObject().Where(p => p.Name != "preview").ToDictionary(p => p.Name, p => p.Value)), new JsonSerializerOptions { WriteIndented = true }));
            if (!host.Document.IsDisposed && host.Browser.CoreWebView2 != null)
            {
                await using var stream = File.Create(Path.Combine(artifacts, $"console-{index}.png"));
                await host.Browser.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, stream)
                    .WaitAsync(TimeSpan.FromSeconds(10));
            }
        }
        catch (Exception error) { Console.WriteLine("Evidence note: " + error.Message); }
    }
    static async Task Run(frmMain main)
    {
        var host = await NewConsole(main);
        Check((string)Get(host.Document, "LearningScript")! == "" && !(bool)Get(host.Document, "LearningRunning")! && (string)Get(host.Document, "LearningOutput")! == "",
            "a new R session has blank source and runs no user code automatically");
        Check(Get(host.View, "Session") == null, "opening a blank R session does not launch R before first use");
        // This dispatch targets the primary session only. The normal suite still runs all startup tests.
        if (Environment.GetEnvironmentVariable("STATSDIRECT_PROMPT_DIAG") == null) await CheckStartupHistory(main);
        host.Document.Activate();
        await CheckMoreMenu(main, host);
        await CheckMenusOverPage(main, host);
        await host.Start(); RememberWorker(host);
        await CheckCommandsAndPrompts(host);
        await CheckStopping(host);
        await CheckScriptAndFiles(main, host);
        await CheckPlots(main, host);
        await CheckChartViewer(main);
        host.Document.Activate();
        await CheckScrollFollowing(main);
        host.Document.Activate();
        await CheckDisplayRecovery(host);
        await CheckDomAndWheel(host);
        await CheckClearOutput(host);
        if (Environment.GetEnvironmentVariable("STATSDIRECT_PROMPT_DIAG") == "ordinary")
        {
            for (int index=1;index<=35;index++)
            {
                int mark = await host.Submit("oldAnswer <- readline('OLD_GENERATION> '); oldFollowOn <- TRUE");
                await host.Prompt(mark, "OLD_GENERATION>");
                await host.Snapshot();
                await host.Stop(mark);
                Console.WriteLine($"TRACE ordinary cycle {index} passed");
                await InvokeAsync(host.View, "ClearOutputAsync");
                await InvokeAsync(host.View, "RecoverDisplayAsync");
                await host.WaitBrowserReady();
                await host.TwoFrames();
                await host.Snapshot();
            }
        }
        await CheckRestartAndIsolation(main, host);
        await CheckRscriptFallback(main);
        await CheckRscriptOutputBurst(main);
        await CheckUnrunnableWorkerFallback(main);
        await CheckHeavyOutput(main);
        await CheckClosingAndSaving(main);
    }
}

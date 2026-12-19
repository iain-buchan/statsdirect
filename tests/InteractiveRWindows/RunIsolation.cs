using StatsDirect.R.Interactive;
using StatsDirect.UI;
using System.Diagnostics;
using System.Text.Json;

internal static partial class Program
{
    private static readonly string TestHost = Path.ChangeExtension(typeof(Program).Assembly.Location, ".exe");

    private static async Task CheckRIsolation(frmMain main)
    {
        Type type = typeof(RConsoleSession).Assembly.GetType("StatsDirect.R.Interactive.ROutputFiles+PreviewBudget")!;
        object budget = Activator.CreateInstance(type)!;
        string file = Path.Combine(artifacts, "preview-budget.svg");
        using (var stream = File.Create(file)) stream.SetLength(11 * 1024 * 1024);
        try
        {
            async Task<bool> Preview() => await (Task<string?>)Call(budget, "ReadAsync", file, "image/svg+xml")! != null;
            Check(await Preview() && !await Preview() && File.Exists(file),
                "two charts under 20 MB each share one preview budget without losing the original");
        }
        finally { File.Delete(file); }

        var elapsed = Stopwatch.StartNew();
        string? minimum = await RConsoleSession.CompiledRSeriesAsync(TestHost);
        Check(minimum == null && elapsed.Elapsed < TimeSpan.FromSeconds(18),
            "the version deadline includes waiting for the worker's stdout");
        string? original = Environment.GetEnvironmentVariable("STATSDIRECT_R_CONSOLE_MINIMUM");
        try
        {
            foreach (bool fallback in new[] { false, true })
            {
                Environment.SetEnvironmentVariable("STATSDIRECT_R_CONSOLE_MINIMUM", fallback ? "99.0" : null);
                string mode = fallback ? "Rscript" : "worker";
                await OverlappingRuns(main, mode);
                await CheckApplicationClose(mode);
            }
        }
        finally { Environment.SetEnvironmentVariable("STATSDIRECT_R_CONSOLE_MINIMUM", original); }
    }

    private static async Task OverlappingRuns(frmMain main, string mode)
    {
        string folder = Directory.CreateDirectory(Path.Combine(artifacts, mode + "-shared-" + Guid.NewGuid().ToString("N"))).FullName;
        async Task<ConsoleHost> Open(string title)
        {
            var document = (Form)Call(Get(main, "Learning")!, "OpenScript", "", title, false, true)!;
            var host = new ConsoleHost(document);
            hosts.Add(host);
            Set(host.View, "WorkingDirectory", folder);
            await host.Start();
            RememberWorker(host);
            return host;
        }
        var a = await Open("A");
        var b = await Open("B");
        string testFile = Path.Combine(folder, "same.svg");
        try
        {
            int mark = a.Mark;
            // A remains active until B has closed its file. Release it on a marker rather than a timing guess.
            await InvokeAsync(a.View, "SubmitAsync", "for(i in 1:200) {if (file.exists('done')) break; Sys.sleep(.05)}; cat('A only\\n')", "script");
            await Wait(() => a.Since(mark).Any(e => Kind(e) == "commandAccepted"), "A did not begin.");
            JsonElement[] fromB = await b.Run("dest <- 'same.svg'; grDevices::svg(dest); plot(1:3); invisible(dev.off()); writeLines('yes','done')", origin: "script");
            await a.Finished(mark);
            async Task<string> Report(ConsoleHost host, JsonElement[] events)
            {
                uint id = checked((uint)Number(events.Last(e => Kind(e) == "commandFinished"), "commandId"));
                return await (Task<string>)Call(host.View, "ReportOutputAsync", id, mode)!;
            }
            string reportA = await Report(a, a.Since(mark)), reportB = await Report(b, fromB);
            Check(reportA.Contains("A only") && !reportA.Contains("<svg") && !a.Since(mark).Any(e => Kind(e) == "plot")
                && reportB.Contains("<svg") && fromB.Count(e => Kind(e) == "plot") == 1,
                mode + " attributes a named chart to its producing command alone, in the console and in the report");
            var plot = fromB.Single(e => Kind(e) == "plot");
            string asset = Text(plot, "path");
            Check(Path.GetDirectoryName(asset) != folder && File.ReadAllBytes(testFile).SequenceEqual(File.ReadAllBytes(asset)),
                mode + " keeps the original named output in place and a private copy for the report");

            var same = await b.Run("svg('same.svg'); plot(3:1); invisible(dev.off()); writeLines('changed', 'same.svg')", origin: "script");
            Check(File.ReadAllText(testFile).Trim() == "changed" && (await Report(b, same)).Contains("<svg"),
                mode + " takes the chart at device close, before any later replacement of the named file");
            string lookalike = Path.Combine(folder, "console-" + Get(a.Session, "sessionId") + "-mine.txt");
            File.WriteAllText(lookalike, "keep");
            Set(a.Document, "Dirty", false);
            a.Document.Dispose();
            Check(File.ReadAllText(lookalike) == "keep", mode + " leaves similarly named user files in place");
        }
        finally
        {
            foreach (var host in new[] { a, b })
                if (!host.Document.IsDisposed) { Set(host.Document, "Dirty", false); host.Document.Dispose(); }
        }
    }

    private static async Task CheckApplicationClose(string mode)
    {
        string fixture = Directory.CreateDirectory(Path.Combine(artifacts, "exit-" + mode + "-" + Guid.NewGuid().ToString("N"))).FullName;
        var start = new ProcessStartInfo(TestHost, "--real-r-close") { UseShellExecute = false, CreateNoWindow = true };
        start.Environment["STATSDIRECT_INTERACTIVE_R_ARTIFACTS"] = fixture;
        start.Environment["WEBVIEW2_USER_DATA_FOLDER"] = Path.Combine(fixture, "webview");
        using var child = Process.Start(start)!;
        try
        {
            string ready = Path.Combine(fixture, "ready");
            await Wait(() => child.HasExited || File.Exists(ready), "The child did not run R.", 40000);
            Check(!child.HasExited && File.Exists(ready), mode + " still runs after a veto of parent close");
            using var worker = Process.GetProcessById(int.Parse(File.ReadAllText(Path.Combine(fixture, "pid"))));
            _ = worker.SafeHandle;
            File.WriteAllText(Path.Combine(fixture, "go"), "");
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            Check(child.ExitCode == 0 && worker.HasExited && !File.Exists(Path.Combine(fixture, "late")),
                mode + " terminates before main window exit and cannot write a late result");
        }
        finally { if (!child.HasExited) child.Kill(true); }
    }

    // Runs in a subprocess because frmMain_FormClosed exits the process before MDI child disposal.
    private static async Task CloseBusyRWindow(frmMain main)
    {
        var host = await NewConsole(main);
        Set(host.View, "WorkingDirectory", artifacts);
        await host.Start();
        await InvokeAsync(host.View, "SubmitAsync", "writeLines(as.character(Sys.getpid()), 'pid'); Sys.sleep(20); writeLines('late','late')", "script");
        await Wait(() => File.Exists(Path.Combine(artifacts, "pid")) && host.State == "busy", "The R process did not record its id.");
        Set(host.Document, "Dirty", false);
        bool vetoed = false;
        void Veto(object? sender, FormClosingEventArgs e) { if (!e.Cancel) { e.Cancel = true; vetoed = true; } }
        main.FormClosing += Veto;
        main.Close();
        await Wait(() => vetoed, "Parent never reached final approval.");
        main.FormClosing -= Veto;
        if (host.State != "busy") throw new InvalidOperationException("Vetoed close stopped R.");
        File.WriteAllText(Path.Combine(artifacts, "ready"), "");
        await Wait(() => File.Exists(Path.Combine(artifacts, "go")), "Parent did not observe the worker.");
        main.Close();
        await Task.Delay(TimeSpan.FromSeconds(10));
        throw new TimeoutException("Parent close did not complete.");
    }
}

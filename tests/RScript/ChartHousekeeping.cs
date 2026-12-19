using System.Diagnostics;
using System.Reflection;
using StatsDirect.R;

internal static partial class Program
{
    private static readonly Type Workspace = typeof(RController).Assembly.GetType("StatsDirect.Utilities.TemporaryWorkspace", true)!;

    private static object WorkspaceCall(string method, string arg) =>
        Workspace.GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { arg });

    // Simulate a forced exit by leaving the lease open until the child ends.
    private static void HoldWorkspace()
    {
        string owned = (string)WorkspaceCall("Create", "StatsDirect-R-data-");
        File.WriteAllText(Path.Combine(owned, "active.txt"), "in use");
        Directory.SetCreationTimeUtc(owned, DateTime.UtcNow.AddDays(-100));
        Directory.SetLastWriteTimeUtc(owned, DateTime.UtcNow.AddDays(-100));
        Console.WriteLine(owned);
        Console.ReadLine();
    }

    private static void CheckChartHousekeeping()
    {
        const string prefix = "StatsDirect-R-data-";
        string oldTemp = Environment.GetEnvironmentVariable("TEMP"), oldTmp = Environment.GetEnvironmentVariable("TMP");
        string root = Directory.CreateDirectory(Path.Combine(TemporaryRoot, "lease-check")).FullName;
        string docs = Directory.CreateDirectory(Path.Combine(root, "OneDrive - Example", "Documents", "R")).FullName;
        try
        {
            Environment.SetEnvironmentVariable("TEMP", root);
            Environment.SetEnvironmentVariable("TMP", root);
            string id = Guid.NewGuid().ToString("N");
            string[] names = { $"console-{id}-1-run-7 - Copy.r", $"console-{id}-my analysis.xlsx", $"console-plots-{id}-1.tsv.bak",
                $"script-{id}.r", $"Rplot-{id}-3-001.svg", "analysis.r", "console-notes.txt", "results.txt" };
            foreach (var name in names)
            {
                var path = Path.Combine(docs, name);
                File.WriteAllText(path, "preserve");
                File.SetCreationTimeUtc(path, DateTime.UtcNow.AddDays(-31));
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-31));
            }
            string fake = Directory.CreateDirectory(Path.Combine(root, "StatsDirect.work.v1", prefix + id)).FullName;
            File.WriteAllText(Path.Combine(fake, "my-data.csv"), "mine");
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardInput = true };
            if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
            start.Environment["STATSDIRECT_RSCRIPT_ONLY"] = "lease-owner";
            using var child = Process.Start(start)!;
            try
            {
                var live = child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
                Check(!string.IsNullOrEmpty(live) && live.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(live, "active.txt")),
                    "a second R host has its own live, backdated directory in the scratch profile");
                WorkspaceCall("Sweep", prefix);
                Check(File.Exists(Path.Combine(live, "active.txt")), "a sweep cannot remove another process's active files, whatever the timestamps");
                child.StandardInput.WriteLine("exit");
                Check(child.WaitForExit(10000) && child.ExitCode == 0, "the helper exited without an explicit release");
                string copy = Directory.CreateDirectory(Path.Combine(root, "StatsDirect.work.v1", prefix + Guid.NewGuid().ToString("N"))).FullName;
                File.Copy(Path.Combine(live, ".statsdirect-lease"), Path.Combine(copy, ".statsdirect-lease"));
                WorkspaceCall("Sweep", prefix);
                Check(!Directory.Exists(live), "the abandoned workspace is reclaimed after a crash");
                Check(File.Exists(Path.Combine(fake, "my-data.csv")) && Directory.Exists(copy), "neither a name alone nor a copied lease permits cleanup");
                var house = typeof(RController).Assembly.GetType("StatsDirect.R.RHousekeeping", true)!;
                house.GetMethod("AtClose", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[]{ docs });
                Check(names.All(name => File.ReadAllText(Path.Combine(docs, name)) == "preserve"), "R cleanup never infers ownership in Documents");
            }
            finally { if (!child.HasExited) { child.Kill(true); child.WaitForExit(5000); } }
        }
        finally
        {
            Environment.SetEnvironmentVariable("TEMP", oldTemp);
            Environment.SetEnvironmentVariable("TMP", oldTmp);
        }
    }
}

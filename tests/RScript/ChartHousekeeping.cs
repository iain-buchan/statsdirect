using System.Diagnostics;
using System.Reflection;
using StatsDirect.R;

internal static partial class Program
{
    // R session data is temporary (Iain's ruling of 19 December 2026): the sessions' and the runner's own files in the R folder, and the R
    // temp and data folders of the temp folder, go once no running StatsDirect can own them, that is when last touched before the cutoff,
    // the earliest start of the StatsDirect processes running.  Files named by the user or by R itself stay however old.
    private static void CheckChartHousekeeping()
    {
        Type housekeeping = typeof(RController).Assembly.GetType("StatsDirect.R.RHousekeeping", throwOnError: true)!;
        MethodInfo sweep = housekeeping.GetMethod("Sweep", BindingFlags.Static | BindingFlags.NonPublic)!;
        MethodInfo cutoffOf = housekeeping.GetMethod("Cutoff", BindingFlags.Static | BindingFlags.NonPublic)!;
        string root = Path.Combine(TemporaryRoot, "statsdirect-housekeeping-" + Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(root, "R"), temp = Path.Combine(root, "temp");
        Directory.CreateDirectory(folder); Directory.CreateDirectory(temp);
        DateTime cutoff = new(2026, 12, 19, 9, 0, 0, DateTimeKind.Utc);
        string run = Guid.NewGuid().ToString("N"), other = Guid.NewGuid().ToString("N");
        void Stamp(FileSystemInfo item, double hoursBefore, double? createdHoursBefore = null)
        {
            item.CreationTimeUtc = cutoff.AddHours(-(createdHoursBefore ?? hoursBefore)); item.LastWriteTimeUtc = cutoff.AddHours(-hoursBefore);
        }
        void Write(string name, double hoursBefore, double? createdHoursBefore = null)
        {
            string path = Path.Combine(folder, name); File.WriteAllText(path, "<svg/>"); Stamp(new FileInfo(path), hoursBefore, createdHoursBefore);
        }
        // touched before the cutoff, however recently: what a crash or a forced close left
        string[] leftovers = { $"Rplot-{run}-1-001.svg", $"Rplot-{run}-2-001.pdf", $"continue-{run}.r", $"script-{run}.r", $"console-{run}-1-plot-1-rev-1.svg",
            $"console-{run}-1-device-1-001.svg", $"console-{run}-1-file-1.png", $"console-{run}-1-file-1-preview.png", $"console-plots-{run}-1.tsv",
            $"console-{run}-3-run-7.r", $"console-{run}-1-file-2.csv" };
        foreach (string name in leftovers) Write(name, 0.1);
        // touched after it: what a running StatsDirect may own, among them a copy, made after the cutoff with its original's older time of writing
        Write($"Rplot-{other}-1-001.svg", -0.1); Write($"console-{other}-1-plot-1-rev-1.svg", -0.1); Write($"console-{other}-1-file-1.png", 30, createdHoursBefore: -0.1);
        // names a user or R gives, however old
        string[] named = { "Rplot001.svg", "Rplot-mine.svg", "agreement.svg", "console-notes.txt", "results.txt", "script.r", "continue.r", $"Rplot-{run}.svg", $"my-{run}.r" };
        foreach (string name in named) Write(name, 24 * 30);
        // the temp folder: R temp and data folders of earlier sessions go with what is inside them; recent ones, R's own and others stay
        void Folder(string name, double hoursBefore)
        {
            var made = Directory.CreateDirectory(Path.Combine(temp, name));
            File.WriteAllText(Path.Combine(made.FullName, "x"), "x"); Directory.CreateDirectory(Path.Combine(made.FullName, "Rtmp1"));
            Stamp(made, hoursBefore);
        }
        Folder("StatsDirect-R-temp-" + run, 0.1); Folder("StatsDirect-R-data-" + run, 0.1); Folder("StatsDirect-R-temp-" + other, -0.1);
        Folder("Rtmpabc123", 24 * 30); Folder("StatsDirect-worksheet-r-" + run, 24 * 30); Folder("StatsDirect-R-temp-mine", 24 * 30);

        sweep.Invoke(null, new object[] { folder, temp, (DateTime?)cutoff });
        var left = Directory.GetFiles(folder).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        var folders = Directory.GetDirectories(temp).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        Check(!leftovers.Any(left.Contains), "the sessions' and the runner's own files touched before the cutoff go, however recently: charts, run scripts, snapshots, device pages, file copies, previews and plot indexes");
        Check(left.Contains($"Rplot-{other}-1-001.svg") && left.Contains($"console-{other}-1-plot-1-rev-1.svg") && left.Contains($"console-{other}-1-file-1.png"),
              "files touched after the cutoff stay, a copy made after it with an older time of writing among them");
        Check(named.All(left.Contains), "files named by the user or by R stay however old");
        Check(!folders.Contains("StatsDirect-R-temp-" + run) && !folders.Contains("StatsDirect-R-data-" + run), "R temp and data folders of earlier sessions go, with what is in them");
        Check(folders.Contains("StatsDirect-R-temp-" + other) && folders.Contains("Rtmpabc123") && folders.Contains("StatsDirect-worksheet-r-" + run) && folders.Contains("StatsDirect-R-temp-mine"),
              "a recent R temp folder, R's own temporary folders, the worksheet-R folders and other names stay");
        sweep.Invoke(null, new object[] { folder, temp, null });
        Check(left.SetEquals(Directory.GetFiles(folder).Select(Path.GetFileName)) && folders.SetEquals(Directory.GetDirectories(temp).Select(Path.GetFileName)),
              "without a cutoff nothing is swept");
        sweep.Invoke(null, new object[] { Path.Combine(root, "absent"), Path.Combine(root, "absent too"), (DateTime?)cutoff });
        Check(true, "a sweep of folders that do not exist is a no-op");

        // The cutoff: at a start it is no later than this StatsDirect's own start, so nothing of its own can go; at a close this StatsDirect
        // does not count, and the cutoff is the earliest start of the others, or the end of time when none runs.
        using Process self = Process.GetCurrentProcess();
        DateTime started = self.StartTime.ToUniversalTime();
        var atStart = (DateTime?)cutoffOf.Invoke(null, new object[] { true });
        var atClose = (DateTime?)cutoffOf.Invoke(null, new object[] { false });
        Check(atStart is DateTime s && s <= started, "at a start the cutoff is no later than this StatsDirect's own start");
        Check(atClose is DateTime c && atStart is DateTime s2 && c >= s2, "at a close the cutoff does not count this StatsDirect: no earlier than at a start");
        Directory.Delete(root, true);
    }
}

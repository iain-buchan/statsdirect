using StatsDirect.UI;
using StatsDirect.R;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SpreadsheetGear.Windows.Forms;

internal static partial class Program
{
    private static void TestDocumentRecovery()
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "recovery")).FullName;
        CheckWorksheetImportCleanup(folder);
        string script = Path.Combine(folder, "paired.R"), data = frmScript.DataFileBeside(script);
        string staged = Path.Combine(folder, "new.tmp"), rows = Path.Combine(folder, "data.tmp");
        string marker = ScriptDataTransaction.Journal(script), backup = marker + ".previous.csv";
        static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
        void SetUp()
        {
            File.WriteAllText(script, "old");
            File.WriteAllText(staged, "new");
            File.WriteAllText(data, "original");
            File.WriteAllText(rows, "updated");
        }
        void Interrupted()
        {
            File.WriteAllText(marker, JsonSerializer.Serialize(new
            {
                ScriptBefore = Hash("old"), ScriptAfter = Hash("new"),
                DataBefore = Hash("original"), DataAfter = Hash("updated")
            }));
            File.Replace(rows, data, backup);
        }
        SetUp();
        byte[] approved = SHA256.HashData(File.ReadAllBytes(data));
        File.WriteAllText(data, "changed during consent");
        bool conflict = false;
        try { ScriptDataTransaction.Commit(script, staged, rows, approved); }
        catch (IOException) { conflict = true; }
        Check(conflict && File.ReadAllText(data) == "changed during consent" && !File.Exists(marker),
            "an earlier confirmation cannot overwrite newer worksheet data");
        SetUp();
        using (File.OpenRead(script))
        {
            bool refused = false;
            try { ScriptDataTransaction.Commit(script, staged, rows, approved); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { refused = true; }
            Check(refused && File.ReadAllText(script) == "old" && File.ReadAllText(data) == "original" && !File.Exists(marker),
                "a locked script restores its previous data and retires the transaction");
        }
        SetUp();
        Interrupted();
        bool cancel = false;
        try { ScriptDataTransaction.Recover(script, _ => false); }
        catch (OperationCanceledException) { cancel = true; }
        Check(cancel && File.Exists(marker) && File.Exists(backup), "declining recovery preserves both copies and leaves the script closed");
        File.WriteAllText(data, "changed externally");
        bool refusedConflict = false;
        try { ScriptDataTransaction.Recover(script, _ => true); }
        catch (IOException) { refusedConflict = true; }
        Check(refusedConflict && File.ReadAllText(data) == "changed externally", "recovery refuses an unrecognised third version");
        File.WriteAllText(data, "updated");
        ScriptDataTransaction.Recover(script, _ => true);
        Check(File.ReadAllText(data) == "original" && File.ReadAllText(script) == "old" &&
            File.ReadAllText(marker + ".recovered.csv") == "updated" && !File.Exists(marker), "recovery restores the matching worksheet data and keeps the displaced file");
        SetUp();
        Interrupted();
        File.Move(staged, script, true);
        bool changed = false;
        try { ScriptDataTransaction.Recover(script, _ => { File.WriteAllText(backup, "third party"); return true; }); }
        catch (IOException) { changed = true; }
        Check(changed && File.ReadAllText(backup) == "third party" && File.Exists(marker), "a recovery copy changed during confirmation is never removed");
        File.WriteAllText(backup, "original");
        ScriptDataTransaction.Recover(script, _ => true);
        Check(File.ReadAllText(script) == "new" && File.ReadAllText(data) == "updated" && !File.Exists(marker) && !File.Exists(backup),
            "a script committed before an interruption keeps the completed pair");
        SetUp();
        ScriptDataTransaction.Commit(script, staged, rows, approved);
        Check(File.ReadAllText(script) == "new" && File.ReadAllText(data) == "updated" && !File.Exists(marker), "ordinary save commits both files");

        // The test executable acts as a slow converter, the original application never starts.
        using var sheet = new frmSpreadsheetGear();
        var view = (WorkbookView)Field(sheet, "workbookView");
        using var beat = new System.Windows.Forms.Timer { Interval = 30 };
        int ticks = 0;
        beat.Tick += (_, _) =>
        {
            var window = Application.OpenForms.Cast<Form>().FirstOrDefault(x => x.Text == "Opening R data…");
            if (window != null && ++ticks == 6) window.Controls.OfType<Button>().Single().PerformClick();
        };
        var original = Environment.GetEnvironmentVariable("STATSDIRECT_SYNTHETIC_R_DATA");
        bool stopped = false;
        var clock = Stopwatch.StartNew();
        try
        {
            Environment.SetEnvironmentVariable("STATSDIRECT_SYNTHETIC_R_DATA", "wait");
            beat.Start();
            view.GetLock();
            try
            {
                RDataFiles.Read(view.ActiveWorkbookSet, Path.Combine(folder, "empty.rds"),
                    Path.Combine(AppContext.BaseDirectory, "StatsDirect.LearningChecks.exe"), out _, view);
            }
            finally { view.ReleaseLock(); }
        }
        catch (OperationCanceledException) { stopped = true; }
        finally { beat.Stop(); Environment.SetEnvironmentVariable("STATSDIRECT_SYNTHETIC_R_DATA", original); }
        Check(stopped && ticks >= 6 && clock.Elapsed < TimeSpan.FromSeconds(10), "R conversion stays responsive and Cancel stops the waiting child");
    }

    private static void CheckWorksheetImportCleanup(string scratch)
    {
        var previous = Environment.GetEnvironmentVariable("TMP");
        try
        {
            Environment.SetEnvironmentVariable("TMP", scratch);
            string live = WorksheetRLauncher.CreateImportFolder();
            try
            {
                string file = Path.Combine(live, "worksheet-data.csv");
                File.WriteAllText(file, "live");
                var unrelated = new[] { Path.GetTempPath(), Path.GetDirectoryName(live)! }.Select(parent =>
                {
                    string folder = Directory.CreateDirectory(Path.Combine(parent, "StatsDirect-worksheet-r-" + Guid.NewGuid().ToString("N"))).FullName;
                    string path = Path.Combine(folder, "worksheet-data.csv");
                    File.WriteAllText(path, "keep");
                    Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow.AddYears(-1));
                    return path;
                }).ToArray();
                WorksheetRLauncher.DeleteLeftoverImports(atStart: true);
                Check(File.ReadAllText(file) == "live" && unrelated.All(path => File.ReadAllText(path) == "keep"),
                    "startup preserves live worksheet imports and unrelated old folders with matching import names");
            }
            finally { WorksheetRLauncher.DeleteImportFolder(live); }
            Check(!Directory.Exists(live), "the owner can retire its worksheet import");
        }
        finally { Environment.SetEnvironmentVariable("TMP", previous); }
    }
}

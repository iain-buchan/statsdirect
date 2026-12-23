using System.Diagnostics;
using System.Reflection;
using SpreadsheetGear;
using StatsDirect.UI;
using System.Drawing;
using System.Windows.Forms;

// Propensity Scores and Regression in the real program. One mode per run (see README.md):
//   guide     the whole guide in the real main window: variables by list, selection bar and worksheet selection, coding, design,
//             weighting and matching, the design report, the result in an ordinary report, Help, a changed worksheet
//   guide-r   the same walk, and Continue in R on each of the three results in the ordinary R window (needs R)
//   tab       the tab among the other documents: File menu, closing order, a selection made with Ctrl held, what the
//             worksheet reader refuses
//   writer    the script behind Continue in R for weighting, from a record, run in R (needs R; no window)
//   pairs     the same for matched pairs, with the pairs that MatchIt chose (needs R; no window)
//   example   the teaching data in the bundled Example workbook, read with an independent reader (no window)
//   help      the chapter in the packaged Help, as the program and the assistants find it (no window)
internal static partial class Program
{
    private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private const string Title = "Propensity Scores and Regression";
    private const int HelpTopic = 1408;
    private const string Chapter = "https://help.statsdirect.invalid/regression_and_correlation/propensity_scores.htm";
    private static readonly string[] Headings = { "Training ID", "Training", "Age (training)", "Education", "Race (training)",
        "Married", "No diploma", "Earnings 1974", "Earnings 1975", "Earnings 1978" };
    private static int checks, unexpected;

    private static void Check(bool valid, string label)
    {
        if (!valid) throw new InvalidOperationException(label);
        ++checks;
        Console.WriteLine("PASS " + label);
    }

    private static async Task Wait(Func<Task<bool>> condition, string label, int seconds = 25)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        do
        {
            if (await condition()) { Check(true, label); return; }
            await Task.Delay(50);
        } while (DateTime.UtcNow < until);
        throw new TimeoutException(label);
    }

    // Fixtures are read and never written. Everything a run writes goes to a scratch folder beside the test profile, which
    // the shared test isolation removes after a run that passed.
    private static readonly string fixtures = FindFixtures();
    private static readonly string scratch = Path.Combine(Environment.GetEnvironmentVariable("STATSDIRECT_USER_DATA_ROOT")!, "propensity");
    private static string FindFixtures()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string candidate = Path.Combine(d.FullName, "tests", "Propensity", "fixtures");
            if (File.Exists(Path.Combine(candidate, "lalonde.csv"))) return candidate;
        }
        throw new DirectoryNotFoundException("tests/Propensity/fixtures");
    }

    /// <summary>The 614 people of the teaching data, as text fields: ID, treatment, age, education, race, married, no diploma and
    /// earnings in 1974, 1975 and 1978.</summary>
    private static string[][] People()
    {
        var rows = File.ReadAllLines(Path.Combine(fixtures, "lalonde.csv")).Skip(1).Where(line => line.Length > 0)
            .Select(line => line.Split(',')).ToArray();
        if (rows.Length != 614 || rows.Any(r => r.Length != 10)) throw new InvalidDataException("fixtures/lalonde.csv should hold 614 people with ten fields");
        return rows;
    }

    // R as the node tests beside this file find it: STATSDIRECT_RSCRIPT (GitHub's workflow sets it), else the newest R under
    // Program Files.  Run with --vanilla: no profile, no site or user library, nothing saved.
    private static string Rscript()
    {
        string named = Environment.GetEnvironmentVariable("STATSDIRECT_RSCRIPT");
        if (!string.IsNullOrWhiteSpace(named)) return named;
        string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "R");
        string newest = !Directory.Exists(home) ? null : Directory.GetDirectories(home, "R-*")
            .Select(d => (file: Path.Combine(d, "bin", "Rscript.exe"), version: Version.TryParse(Path.GetFileName(d)[2..], out var v) ? v : new Version()))
            .Where(r => File.Exists(r.file)).OrderByDescending(r => r.version).Select(r => r.file).FirstOrDefault();
        return newest ?? throw new FileNotFoundException("R was not found. Set STATSDIRECT_RSCRIPT to Rscript.exe.");
    }

    private static string RunR(string script)
    {
        var command = new ProcessStartInfo(Rscript(), "--vanilla -")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
        };
        command.Environment["LC_ALL"] = "C";
        using var process = Process.Start(command)!;
        var errors = process.StandardError.ReadToEndAsync();
        process.StandardInput.WriteLine(script);
        process.StandardInput.Close();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException("R stopped: " + Tail(errors.Result) + " | " + Tail(output));
        return output;
        static string Tail(string text) => text.Length > 1500 ? text[^1500..] : text;
    }

    private static void HideForTest(Form form)
    {
        form.StartPosition = FormStartPosition.Manual;
        form.ShowInTaskbar = false;
        form.Opacity = 0;
        form.Bounds = new Rectangle(-20000, -20000, 1120, 820);
    }

    private static bool Offscreen(Form form) => !form.ShowInTaskbar && form.Opacity == 0 &&
        Screen.AllScreens.All(s => !s.Bounds.IntersectsWith(form.Bounds));

    private static string LabelOf(ToolStripItem item) => item.Text.Replace("&", "");
    private static ToolStripMenuItem Submenu(ToolStripItemCollection items, string label) =>
        items.OfType<ToolStripMenuItem>().Single(item => LabelOf(item) == label);

    [STAThread]
    static int Main(string[] args)
    {
        string mode = args.Length == 1 ? args[0] : "guide";
        // The shared test isolation has already set a scratch profile. Everything this program writes goes beside it.
        Directory.CreateDirectory(scratch);
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(scratch, "webview"));
        var assembly = typeof(frmMain).Assembly;
        Console.WriteLine("StatsDirect.dll " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(assembly.Location)))[..16]);
        if (mode is "writer" or "pairs" or "example" or "help")
        {
            try
            {
                if (mode == "writer") Writer();
                else if (mode == "pairs") Pairs();
                else if (mode == "help") Help();
                else Example();
                Console.WriteLine("PASS " + checks + " Propensity checks (" + mode + ")");
                return 0;
            }
            catch (Exception ex) { Console.WriteLine("FAIL " + ex); return 1; }
        }
        if (mode is not ("guide" or "guide-r" or "tab")) { Console.WriteLine("FAIL unknown mode " + mode); return 1; }

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => { unexpected++; Console.WriteLine("UI error " + e.Exception); };
        foreach (string file in new[] { "index.html", "style.css", "engine.js", "app.js", "analysis.R" })
            Check(assembly.GetManifestResourceNames().Contains("Propensity." + file), "embedded resource " + file);
        var license = assembly.GetCustomAttributes().Single(a => a.GetType().Name == "SpreadsheetGearLicenseAttribute");
        Factory.SetSignedLicense((string)license.GetType().GetProperty("LicenseString")!.GetValue(license)!);
        var appType = assembly.GetType("StatsDirect.UI.SdApplication")!;
        var app = appType.GetProperty("SoleInstance", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        using var main = new frmMain();
        appType.GetProperty("MainWindow", Members)!.SetValue(app, main);
        foreach (var (evt, method) in new[] { ("Load", "frmMain_Load"), ("Shown", "frmMain_Shown"),
                                             ("FormClosing", "frmMain_FormClosing"), ("FormClosed", "frmMain_FormClosed") })
        {
            var e = typeof(frmMain).GetEvent(evt)!;
            e.RemoveEventHandler(main, typeof(frmMain).GetMethod(method, Members)!.CreateDelegate(e.EventHandlerType!, main));
        }
        HideForTest(main);
        int result = 1;
        main.Shown += async (_, _) =>
        {
            try
            {
                Check(Offscreen(main), "main window hidden offscreen");
                typeof(frmMain).GetMethod("AddTemplates", Members)!.Invoke(main, null);
                if (mode == "tab") await Tab(main);
                else await Guide(main, mode == "guide-r");
                Check(unexpected == 0, "no unhandled exceptions on the UI thread");
                Console.WriteLine("PASS " + checks + " Propensity checks (" + mode + ")");
                result = 0;
            }
            catch (Exception ex) { Console.WriteLine("FAIL " + ex); }
            finally
            {
                foreach (var script in main.MdiChildren.OfType<frmScript>())
                    if (script.InteractiveConsole != null) await script.InteractiveConsole.ShutdownAsync();
                foreach (var f in main.OwnedForms) f.Dispose();
                foreach (var f in main.MdiChildren) f.Dispose();
                main.Close();
            }
        };
        Application.Run(main);
        return unexpected == 0 ? result : 1;
    }
}

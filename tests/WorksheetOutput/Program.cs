using StatsDirect.Data;
using StatsDirect.TemplateProcessing;
using StatsDirect.Templates;
using StatsDirect.UI;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

// Checks of the writing of an operation's output frames to a worksheet by the real document host: the sheet the user picks is written
// to even when the operation's steps keep the selection, as the fits and residuals of a multiple linear regression do; the frames after
// the first follow it; a pick of a new sheet makes one sheet; and without a pick a step that keeps the selection still writes after the
// selection of the active grid.
internal static class Program
{
    const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static int checks, unhandled;
    static readonly List<object> evidence = new();

    static void Check(bool passed, string description)
    {
        evidence.Add(new { description, passed });
        if (!passed) throw new InvalidOperationException(description);
        checks++;
        Console.WriteLine("PASS " + description);
    }

    static object? Get(object obj, string name) => obj.GetType().GetProperty(name, Members)?.GetValue(obj)
        ?? obj.GetType().GetField(name, Members)?.GetValue(obj);

    [STAThread]
    static int Main()
    {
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
        // The real document host without start-up, settings writes, IPC or update dialogs.
        foreach (var pair in new[] { ("Load", "frmMain_Load"), ("Shown", "frmMain_Shown"), ("FormClosing", "frmMain_FormClosing"), ("FormClosed", "frmMain_FormClosed") })
        {
            var evt = typeof(frmMain).GetEvent(pair.Item1)!;
            evt.RemoveEventHandler(main, typeof(frmMain).GetMethod(pair.Item2, Members)!.CreateDelegate(evt.EventHandlerType!, main));
        }
        main.Location = new Point(-16000, -16000); main.StartPosition = FormStartPosition.Manual;
        main.Size = new Size(1600, 1000); main.ShowInTaskbar = false;
        int result = 1; string? failure = null;
        main.Shown += (_, _) =>
        {
            try
            {
                Run(main, app);
                Check(unhandled == 0, "no exception escapes to the Windows UI thread");
                Console.WriteLine($"PASS {checks} worksheet output checks");
                result = 0;
            }
            catch (Exception error) { failure = error.ToString(); Console.WriteLine("FAIL " + failure); }
            finally
            {
                foreach (var child in main.MdiChildren) { child.GetType().GetProperty("Dirty", Members)?.SetValue(child, false); child.Dispose(); }
                main.Close();
            }
        };
        Application.Run(main);
        string? artifacts = Environment.GetEnvironmentVariable("STATSDIRECT_WORKSHEET_OUTPUT_ARTIFACTS");
        if (!string.IsNullOrEmpty(artifacts))
        {
            Directory.CreateDirectory(artifacts);
            File.WriteAllText(Path.Combine(artifacts, "results.json"), JsonSerializer.Serialize(new { passed = result == 0 && unhandled == 0, checks, unhandled, failure, evidence }, new JsonSerializerOptions { WriteIndented = true }));
        }
        return unhandled > 0 ? 1 : result;
    }

    static void CheckFormulaDifferences(frmMain main)
    {
        var form = (Form)typeof(frmMain).GetMethod("CreateGrid", Members, Type.EmptyTypes)!.Invoke(main, null)!;
        try
        {
            var view = (SpreadsheetGear.Windows.Forms.WorkbookView)form.GetType().GetField("workbookView", Members)!.GetValue(form)!;
            var reader = (IGetCells)form;
            double[] Read(int column) => reader.GetCellValues(column, 0, 6).Item1;
            foreach (var (a, b, c, power) in new[] { (300000.2, 300000.4, 600000.6, -33), (600000.3, 600000.4, 1200000.7, -32),
                (150000.1, 150000.2, 300000.3, -34), (.1, .2, .3, -54) })
            {
                // The other five differences are 1 to 5. Counting the residue as positive
                // would change the two-sided signed-rank probability from 1/16 to 1/32.
                double residue = Math.ScaleB(1, power);
                view.GetLock();
                try
                {
                    var cells = view.ActiveWorksheet.Cells;
                    cells["A1"].EntireRow.Hidden = true;
                    cells["A2"].EntireRow.Hidden = false;
                    cells["A2"].Value = a;
                    cells["B2"].Value = b;
                    cells["C2"].Value = c;
                    cells["D2"].Formula = "=A2+B2-C2";
                    cells["E2"].Formula = "=(A2+B2-C2)";
                    cells["F2"].Formula = "=(A2+B2-C2)*1";
                    cells["G2"].Formula = "=E2";
                    cells["H2"].Formula = "=IFERROR(E2,0)";
                    cells["I2"].Formula = "=ROUND(E2,9)";
                    cells["J2"].Value = residue;
                    cells["K2"].Formula = "=2^" + power;
                    cells["L2"].Formula = "=-E2";
                    cells["M2"].Formula = "=9*E2";
                    cells["N2"].Formula = "=J2";
                    cells["O2"].Value = 1;
                    cells["P2"].Value = 131072;
                    cells["Q2"].Formula = "=$O2/P$2";
                    cells["R2"].Formula = "=POWER(2,-17)";
                    cells["S2"].Formula = "=(2^-17)";
                    for (int col = 3; col <= 11; col++)
                        for (int i = 1; i <= 5; i++) cells[i + 1, col].Value = i * (power == -54 ? 1e-10 : power == -34 ? .01 : 1);
                    Check((double)cells["E2"].Value == residue && (double)cells["F2"].Value == residue, "the worksheet retains the nonzero subtraction result");
                }
                finally { view.ReleaseLock(); }
                Check(Read(3)[0] == 0 && Read(8)[0] == 0, "final subtraction and explicit rounding give usable zeroes");
                Check(Read(9)[0] == residue && Read(10)[0] == residue, "literal and deliberate power of two stay available");
                Check(Read(13)[0] == residue && Read(16)[0] == 1.0 / 131072 && Read(17)[0] == Read(16)[0] && Read(18)[0] == Read(16)[0],
                    "direct reference to a reading and deliberately small ratios and powers remain available");
                foreach (int col in new[] { 4, 5, 6, 7, 11, 12 })
                {
                    bool held = false;
                    try { Read(col); }
                    catch (InvalidOperationException error) { held = error.Message.Contains($"Cell {(char)('A' + col)}2 ") && error.Message.Contains("round"); }
                    Check(held, "the visible formula is identified before a near-zero difference can change a rank");
                }
                var learn = form.GetType().GetMethod("LearningRead", Members)!;
                var request = new System.Text.Json.Nodes.JsonObject { ["firstRow"] = 2, ["lastRow"] = 7, ["columns"] = new System.Text.Json.Nodes.JsonArray(4) };
                bool stopped = false;
                try { learn.Invoke(form, [request, null, false, false]); }
                catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException err && err.Message.Contains("Cell E2 ")) { stopped = true; }
                Check(stopped, "the local Tutor reader stops at the same formula");
                request["columns"] = new System.Text.Json.Nodes.JsonArray(9);
                Check(learn.Invoke(form, [request, null, false, false]) != null, "a typed measurement remains readable");
                view.GetLock();
                try { view.ActiveWorksheet.Cells["A2"].EntireRow.Hidden = true; }
                finally { view.ReleaseLock(); }
                Check(Read(4).Length == 5 && Read(4).SequenceEqual(Read(9)), "hidden formula left out without losing another row");
            }
        }
        finally { form.GetType().GetProperty("Dirty", Members)!.SetValue(form, false); form.Close(); }
    }

    static void Run(frmMain main, object app)
    {
        string? only = Environment.GetEnvironmentVariable("STATSDIRECT_WORKSHEET_OUTPUT_ONLY");
        if (string.IsNullOrEmpty(only) || only == "residue") CheckFormulaDifferences(main);
        if (only == "residue") return;
        if (only == "sort") { UndoChecks.RunSort(main, app, Check); return; }
        if (only == "tables") { TableChecks.Run(main, Check); return; }
        if (only == "hidden") { UndoChecks.RunHiddenColumns(main, Check); return; }
        if (only == "dates") { DateIntervalChecks.Run(main, Check); return; }
        if (only == "yearless") { YearlessDateChecks.Run(main, Check); return; }
        if (only == "yearless-paste") { YearlessDateChecks.RunPaste(main); return; }   // started by the one above
        IUserInterface host = (IUserInterface)app;
        var createGrid = typeof(frmMain).GetMethod("CreateGrid", Members, new[] { typeof(string) })!;
        var data = (IGrid)createGrid.Invoke(main, new object?[] { "Example data" })!;
        data.SetValues(0, 0, new object[,] { { "Y", "X" }, { 1.0, 2.0 }, { 2.0, 3.0 }, { 4.0, 3.0 } });
        var target = (IGrid)createGrid.Invoke(main, new object?[] { "Data 1" })!;
        // The grid of the data is the active one, as it is when the follow-on of a regression is run; the pick is of the other grid.
        data.EnsureActive(); Application.DoEvents();
        Check(ReferenceEquals(ActiveGrid(app), data), "the grid of the data is the active grid before the output");
        var panes = Panes(target);
        Check(panes.Count == 2 && "Sheet1".Equals(panes[0].Tag) && panes[1].Tag == null, "the other grid offers its one sheet and a new sheet");
        var pick = Pick(panes[0], RelativePosition.LastColumn);

        // The first frame of a step that keeps the selection, with the other grid's sheet picked.
        host.OutputFrame(Frame("Y Fit", "SD Y Fit", "Residual"), true, false, "*", pick, RelativePosition.AfterSelection);
        Application.DoEvents();
        Check(Titles(target, 0, 2) == "Y Fit|SD Y Fit|Residual", "the first frame of a step that keeps the selection goes to the picked sheet of the other grid");
        Check(Titles(data, 0, 1) == "Y|X" && data.UsedArea.Columns == 2, "the active grid of the data is untouched by the pick");
        Check(ReferenceEquals(ActiveGrid(app), target), "the picked grid is the active grid after the first frame");

        // The frames after the first, with the same pick.
        host.OutputFrame(Frame("Studentised", "Leverage", "Cook"), true, false, "*", pick, RelativePosition.AfterSelection);
        host.OutputFrame(Frame("Jackknife", "DFIT"), true, false, "*", pick, RelativePosition.AfterSelection);
        Application.DoEvents();
        Check(Titles(target, 3, 7) == "Studentised|Leverage|Cook|Jackknife|DFIT", "the frames after the first follow it on the picked sheet");
        Check(Panes(target).Count == 2, "the frames after the first add no sheet");
        Check(data.UsedArea.Columns == 2, "the grid of the data stays untouched");

        // A pick of a new sheet: one sheet for the operation's frames.
        data.EnsureActive(); Application.DoEvents();
        var fresh = Pick(panes[1], RelativePosition.LastColumn);
        host.OutputFrame(Frame("Fit"), true, false, "*", fresh, RelativePosition.AfterSelection);
        host.OutputFrame(Frame("SE"), true, false, "*", fresh, RelativePosition.AfterSelection);
        Application.DoEvents();
        Check(Panes(target).Count == 3, "a pick of a new sheet makes one sheet for an operation's frames");
        Check(target.ActiveWorksheetName != "Sheet1" && Titles(target, 0, 1) == "Fit|SE", "both frames are on the new sheet, the second after the first");

        // Without a pick, a step that keeps the selection writes after the selection of the active grid, as it did.
        data.EnsureActive(); Application.DoEvents();
        data.Selection = new StatsDirect.UI.Range(new[] { new Area(data, 0, 0, 3, 0) });
        host.OutputFrame(Frame("After"), true, false, "*", null, RelativePosition.AfterSelection);
        Application.DoEvents();
        Check(Titles(data, 0, 2) == "Y|After|X", "without a pick, a step that keeps the selection writes after the selection in the active grid");

        // A pick made afresh, equal to the first, is taken again though the step keeps the selection: a later run of the operation.
        var again = Pick(panes[0], RelativePosition.LastColumn);
        Check(again.Equals(pick) && !ReferenceEquals(again, pick), "the pick made afresh equals the first without being it");
        host.OutputFrame(Frame("Fit 2"), true, false, "*", again, RelativePosition.AfterSelection);
        Application.DoEvents();
        Check(target.ActiveWorksheetName == "Sheet1" && Titles(target, 8, 8) == "Fit 2", "a pick made afresh is taken again for a step that keeps the selection");
        Check(Titles(data, 0, 2) == "Y|After|X" && data.UsedArea.Columns == 3, "the grid of the data is untouched by the later pick");

        // The workbook font of the preferences, as a new grid takes it. 5.3.9 and earlier wrote and read its size in the culture of the
        // day: the 10,5 points saved where the decimal separator is a comma were 105 points where it is a point.
        object settings = typeof(frmMain).Assembly.GetType("StatsDirect.UI.Properties.Settings")!.GetProperty("Default", BindingFlags.Static | BindingFlags.Public)!.GetValue(null)!;
        PropertyInfo workbookFont = settings.GetType().GetProperty("DefaultWorkbookFont", Members)!;
        object? fontBefore = workbookFont.GetValue(settings);
        CultureInfo culture = CultureInfo.CurrentCulture;
        List<string> sizes = new();
        string written;
        try
        {
            foreach ((string reader, string saved) in new[] { ("en-GB", "Arial;0;10,5"), ("de-DE", "Arial;0;10.5"), ("de-DE", "Arial;0;10,5"), ("en-GB", "Arial;0;10.5") })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(reader);
                workbookFont.SetValue(settings, saved);
                sizes.Add(DefaultFontSize((IGrid)createGrid.Invoke(main, new object?[] { "Font " + sizes.Count })!).ToString(CultureInfo.InvariantCulture));
            }
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            using Font chosen = new("Arial", 10.5f);
            written = StatsDirect.Utilities.Utilities.SaveStringFromFont(chosen);
        }
        finally { CultureInfo.CurrentCulture = culture; workbookFont.SetValue(settings, fontBefore); }
        Application.DoEvents();
        Check(string.Join(" ", sizes) == "10.5 10.5 10.5 10.5",
            "a new grid takes the saved workbook font at its 10.5 points, whether the size was saved with a comma or with a point: " + string.Join(" ", sizes));
        Check(written == "Arial;0;10.5", "a workbook font chosen where the decimal separator is a comma is saved with its size in the invariant culture: " + written);

        // A recent file that could not be opened leaves the list, but not one whose volume is not there, such as a USB stick not plugged
        // in: the failure says nothing of that file, as its absence says nothing at start-up. Up to 5.3.9 choosing such a file from the
        // list took it off the list. The path on the absent volume is only named here; nothing is made there.
        PropertyInfo recentFiles = settings.GetType().GetProperty("RecentFileList", Members)!;
        MethodInfo noteRecentFile = app.GetType().GetMethod("NoteRecentFile", Members)!;
        object? recentBefore = recentFiles.GetValue(settings);
        string gone = Path.Combine(Path.GetTempPath(), "recent file that has gone " + Guid.NewGuid().ToString("N") + ".xlsx");
        string absent = OnAbsentVolume("recent file on a drive not plugged in.xlsx");
        string[] listed;
        try
        {
            recentFiles.SetValue(settings, new List<string> { gone, absent });
            noteRecentFile.Invoke(app, new object[] { gone, false });
            noteRecentFile.Invoke(app, new object[] { absent, false });
            listed = ((IReadOnlyList<string>)recentFiles.GetValue(settings)!).ToArray();
        }
        finally { recentFiles.SetValue(settings, recentBefore); main.UpdateFileList(); }
        Check(listed.SequenceEqual(new[] { absent }),
            $"a recent file that could not be opened stays listed when its volume is absent ({absent[..2]}) and leaves the list when its volume is there: " +
            (listed.Length == 0 ? "none listed" : string.Join(" | ", listed.Select(Path.GetFileName))));

        // Formulas that name an Excel table
        // Results in a new column beside dates are numbers: a new column takes the format of its neighbour, and 45 would show as a date
        var dated = (IGrid)createGrid.Invoke(main, new object?[] { "Dates" })!;
        dated.SetValues(0, 0, new object[,] { { "When", "Rate" }, { 46000.0, 0.5 }, { 46001.0, 0.25 }, { 46002.0, 0.75 } });
        var datedView = (SpreadsheetGear.Windows.Forms.WorkbookView)dated.GetType().GetField("workbookView", Members)!.GetValue(dated)!;
        datedView.GetLock();
        try { var cells = datedView.ActiveWorksheet.Cells; cells["A:A"].NumberFormat = "dd/mm/yyyy"; cells["B:B"].NumberFormat = "0%"; cells["A1:A4"].Select(); } finally { datedView.ReleaseLock(); }
        dated.EnsureActive(); Application.DoEvents();
        host.OutputFrame(Frame("Y Fit"), false, false, "*", Pick(Panes(dated)[0], RelativePosition.AfterSelection), RelativePosition.AfterSelection);
        Application.DoEvents();
        datedView.GetLock();
        try
        {
            var cells = datedView.ActiveWorksheet.Cells;
            Check(cells["B1"].Text == "Y Fit" && cells["B2"].NumberFormat == "General" && !cells["B2"].Text.Contains('/') && cells["A2"].Text == "09/12/2025" && cells["C2"].Text == "50%",
                $"results in a new column beside dates and percentages are shown as numbers: {cells["A2"].Text} | {cells["B1"].Text}: {cells["B2"].Text} ({cells["B2"].NumberFormat}) | {cells["C2"].Text}");
        }
        finally { datedView.ReleaseLock(); }
        TableChecks.Run(main, Check);
        DateIntervalChecks.Run(main, Check);
        YearlessDateChecks.Run(main, Check);

        // Edit > Undo after an operation has written its results beside the selection
        UndoChecks.Run(main, app, Check);
    }

    static string OnAbsentVolume(string name)
    {
        HashSet<char> present = DriveInfo.GetDrives().Select(drive => char.ToUpperInvariant(drive.Name[0])).ToHashSet();
        for (char letter = 'Z'; letter >= 'D'; letter--)
            if (!present.Contains(letter) && !Directory.Exists(letter + ":" + Path.DirectorySeparatorChar))
                return letter + ":" + Path.DirectorySeparatorChar + name;
        throw new InvalidOperationException("Every drive letter has a volume, so a file on an absent one cannot be named.");
    }

    // The default font size of the grid's workbook set, read under the workbook set's lock as the program reads it
    static double DefaultFontSize(IGrid grid)
    {
        object view = Get(grid, "workbookView")!;
        view.GetType().GetMethod("GetLock", Type.EmptyTypes)!.Invoke(view, null);
        try
        {
            object set = view.GetType().GetProperty("ActiveWorkbookSet")!.GetValue(view)!;
            return Convert.ToDouble(set.GetType().GetInterface("SpreadsheetGear.IWorkbookSet")!.GetProperty("DefaultFontSize")!.GetValue(set), CultureInfo.InvariantCulture);
        }
        finally { view.GetType().GetMethod("ReleaseLock", Type.EmptyTypes)!.Invoke(view, null); }
    }

    static object? ActiveGrid(object app) => Get(Get(app, "ActiveGrid")!, "Window");
    internal static IList<Pane> Panes(IGrid grid) => (IList<Pane>)Get(grid, "AvailablePanes")!;
    internal static PaneAndPosition Pick(Pane pane, RelativePosition position) =>
        (PaneAndPosition)Activator.CreateInstance(typeof(PaneAndPosition), Members, null, new object[] { pane, position }, null)!;

    static DataFrame Frame(params string[] titles)
    {
        DataFrame frame = new();
        foreach (string title in titles)
        {
            DoubleVariable variable = new(3, title);
            for (int i = 0; i < 3; i++) variable.SetData(i, i + 0.5);
            frame.Variables.Add(variable);
        }
        return frame;
    }

    static string Titles(IGrid grid, int left, int right)
    {
        object[,] values = grid.GetValues(0, left, 0, right);
        return string.Join("|", Enumerable.Range(0, values.GetLength(1)).Select(c => values[0, c]?.ToString() ?? ""));
    }
}

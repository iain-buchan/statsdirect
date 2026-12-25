using SpreadsheetGear;
using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

// A day and a month without a year (5.4.24), typed with real key messages in the program's own worksheet and pasted as text. SpreadsheetGear reads 5/6 with
// the month first in every region, so in the United Kingdom 5/6 was 6 May and 13/5 stayed text. The expected values for the United Kingdom are those of
// Excel 16 with that region's settings, measured on 25 December 2026.
internal static class YearlessDateChecks
{
    const BindingFlags Members = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Results = "STATSDIRECT_YEARLESS_RESULTS";
    static WorkbookView view = null!;
    static readonly int Year = DateTime.Today.Year;

    static T Locked<T>(Func<T> work) { view.GetLock(); try { return work(); } finally { view.ReleaseLock(); } }
    static void Pump(int times = 2) { for (int i = 0; i < times; i++) { Application.DoEvents(); Thread.Sleep(2); } }
    static IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => new[] { x }.Concat(All(x)));

    static string Of(IRange cell)
    {
        double days = cell.Worksheet.Workbook.Date1904 ? 1462 : 0; string format = cell.NumberFormat;
        return cell.Value switch
        {
            null => "empty",
            string text => $"text {text}",
            double number when format.Contains("mmm") || format.Contains("yyyy") || format.Contains("h:mm") || format.Contains("h.mm") =>
                DateTime.FromOADate(number + days).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture).Replace(" 00:00", "") + " " + format,
            double number => Math.Round(number, 6).ToString(CultureInfo.InvariantCulture) + " " + format,
            var other => other.ToString()!
        };
    }

    // A worksheet of its own for a region, as the program opens one with those settings of Windows
    static Form Sheet(frmMain main, string region)
    {
        CultureInfo.CurrentCulture = new CultureInfo(region, false);
        var grid = (Form)typeof(frmMain).GetMethod("CreateGrid", Members, Type.EmptyTypes)!.Invoke(main, null)!;
        view = (WorkbookView)grid.GetType().GetField("workbookView", Members)!.GetValue(grid)!; Pump(6);
        return grid;
    }

    static void Close(Form? grid) { if (grid == null) return; grid.GetType().GetProperty("Dirty", Members)!.SetValue(grid, false); grid.Close(); }
    static void Select(string address) { Locked(() => { view.ActiveWorksheet.Cells[address].Select(); return 0; }); view.Focus(); Pump(1); }
    static void Set(string address, Action<IRange> how) => Locked(() => { how(view.ActiveWorksheet.Cells[address]); return 0; });
    static string At(string address) => Locked(() => string.Join(", ", view.ActiveWorksheet.Cells[address].Cast<IRange>().Select(Of)));
    static void Letters(string text) { foreach (char letter in text) { PostMessageW(GetFocus(), 0x0102, letter, 0); Application.DoEvents(); } }
    static void Return() { PostMessageW(GetFocus(), 0x0100, 0x0D, 0x001C0001); PostMessageW(GetFocus(), 0x0101, 0x0D, unchecked((nint)0xC01C0001)); Pump(); }

    internal static void Run(frmMain main, Action<bool, string> check)
    {
        var failed = new List<string>(); int cases = 0;
        void Case(string what, string found, string expected) { cases++; if (found != expected) failed.Add($"{what}: {found}  (expected {expected})"); }
        var culture = CultureInfo.CurrentCulture; Form? grid = null;
        // Pasting needs the clipboard. The same program does it meanwhile in a window station of its own, which has its own clipboard: that of the person at this computer is neither read nor written.
        string results = Path.Combine(Path.GetTempPath(), "StatsDirect paste checks " + Guid.NewGuid().ToString("N") + ".txt");
        var ended = InOwnStation(results);
        try
        {
            void Typed(string region, params (string Format, string Entry, string Expected)[] entries)
            {
                grid = Sheet(main, region); int row = 0;
                foreach (var (format, entry, expected) in entries)
                {
                    string address = "A" + (row += 2);         // an empty cell between them, so that nothing is completed from the cell above
                    if (format != "General") Set(address, cell => cell.NumberFormat = format);
                    Select(address); Letters(entry); Return();
                    if (view.IsEditing) { view.CancelEdit(); Pump(); }
                    Case($"{region}, {entry} typed in a cell formatted {format}", At(address), expected);
                }
            }

            string leap = DateTime.IsLeapYear(Year) ? $"{Year}-02-29 d-mmm" : "text 29/2";
            Typed("en-GB",
                // A day and a month, as Excel reads them there
                ("General", "5/6", $"{Year}-06-05 d-mmm"), ("General", "05/06", $"{Year}-06-05 d-mmm"), ("General", "5-6", $"{Year}-06-05 d-mmm"), ("General", "5 / 6", $"{Year}-06-05 d-mmm"),
                ("General", "13/5", $"{Year}-05-13 d-mmm"), ("General", "31-12", $"{Year}-12-31 d-mmm"), ("General", "12/12", $"{Year}-12-12 d-mmm"), ("General", "29/2", leap),
                ("General", "5/6 10:30", $"{Year}-06-05 10:30 dd/mm/yyyy h:mm"), ("General", "10:30 5/6", $"{Year}-06-05 10:30 dd/mm/yyyy h:mm"), ("General", "13/5 9:05 PM", $"{Year}-05-13 21:05 dd/mm/yyyy h:mm"),
                // No such day: a month and a year
                ("General", "5/13", "2013-05-01 mmm-yy"), ("General", "5-29", "2029-05-01 mmm-yy"), ("General", "5/30", "1930-05-01 mmm-yy"), ("General", "2/29", "2029-02-01 mmm-yy"), ("General", "5/13 10:30", "2013-05-01 10:30 dd/mm/yyyy h:mm"),
                // Neither, and entries that were read as the region writes them before
                ("General", "31/2", "text 31/2"), ("General", "13/13", "text 13/13"), ("General", "32/1", "text 32/1"), ("General", "0/5", "text 0/5"), ("General", "-5/6", "text -5/6"), ("General", "10:30 5/6 11:30", "text 10:30 5/6 11:30"),
                ("General", "5/6/2020", "2020-06-05 dd/mm/yyyy"), ("General", "5 Jun", $"{Year}-06-05 d-mmm"), ("General", "5/2020", "2020-05-01 mmm-yy"), ("General", "10:30", "1899-12-30 10:30 h:mm"),
                ("General", "5.6", "5.6 General"), ("General", "1 1/2", "1.5 # ?/?"), ("General", "'5/6", "text 5/6"),
                // The format of the cell decides what an entry is: text, a fraction, a date in the cell's own format
                ("@", "5/6", "text 5/6"), ("@", "13/5", "text 13/5"), ("0.00", "5/6", "0.833333 0.00"), ("0.00", "13/5", "2.6 0.00"), ("# ?/?", "5/6", "0.833333 # ?/?"), ("0%", "5/6", "0.008333 0%"),
                ("dd/mm/yyyy", "5/6", $"{Year}-06-05 dd/mm/yyyy"), ("yyyy-mm-dd", "13/5", $"{Year}-05-13 yyyy-mm-dd"), ("h:mm", "5/6", $"{Year}-06-05 d-mmm"));

            // One step for Undo and Redo; the formula bar; a whole selection with Control+Return; F2 on text that looks like a date
            Select("C2"); Letters("5/6"); Return();
            var undo = Locked(() => view.ActiveCommandManager); Locked(() => undo.Undo()); Pump(); Case("the typed date after Undo", At("C2"), "empty");
            Locked(() => undo.Redo()); Pump(); Case("and after Redo", At("C2"), $"{Year}-06-05 d-mmm");
            Select("C4"); var bar = All(grid!).First(c => c.GetType().Name == "FormulaBar"); All(bar).Last(c => c.CanSelect).Focus(); Pump(); Letters("13/5"); Return(); Case("typed in the formula bar", At("C4"), $"{Year}-05-13 d-mmm");
            Select("C6:C8"); Letters("5/6"); var keys = new byte[256]; GetKeyboardState(keys); keys[0x11] = 0x80; SetKeyboardState(keys); Return(); keys[0x11] = 0; SetKeyboardState(keys);
            Case("typed with Control+Return for three cells", At("C6:C8"), string.Join(", ", Enumerable.Repeat($"{Year}-06-05 d-mmm", 3)));
            Set("C10", cell => ((SpreadsheetGear.Advanced.Cells.IValues)cell.Worksheet).SetText(9, 2, "5/6")); Select("C10"); PostMessageW(GetFocus(), 0x0100, 0x71, 0x003C0001); PostMessageW(GetFocus(), 0x0101, 0x71, unchecked((nint)0xC03C0001)); Pump(); Return();
            Case("text that is opened with F2 and closed", At("C10"), $"{Year}-06-05 d-mmm");
            Close(grid); grid = null;

            // Points between the numbers, where the region writes dates with them; and regions that write the month first
            Typed("de-DE", ("General", "5.6.", $"{Year}-06-05 d-mmm"), ("General", "5.6", $"{Year}-06-05 d-mmm"), ("General", "13.5.", $"{Year}-05-13 d-mmm"), ("General", "5/6", $"{Year}-06-05 d-mmm"), ("General", "1.234", "1234 #.##0"), ("General", "5,6", "5.6 General")); Close(grid); grid = null;
            Typed("fr-FR", ("General", "5/6", $"{Year}-06-05 d-mmm"), ("General", "5.6", "text 5.6"), ("General", "13.5", "text 13.5")); Close(grid); grid = null;
            Typed("en-US", ("General", "5/6", $"{Year}-05-06 d-mmm"), ("General", "13/5", "text 13/5"), ("General", "5/13", $"{Year}-05-13 d-mmm"), ("General", "5/6 10:30", $"{Year}-05-06 10:30 m/d/yyyy h:mm")); Close(grid); grid = null;
            Typed("sv-SE", ("General", "5/6", $"{Year}-05-06 d-mmm"), ("General", "13/5", "text 13/5")); Close(grid); grid = null;
        }
        catch { ended(0); File.Delete(results); throw; }
        finally { CultureInfo.CurrentCulture = culture; Close(grid); }
        if (failed.Count > 0) { ended(0); File.Delete(results); }
        check(failed.Count == 0, failed.Count == 0 ? $"a day and a month typed without a year are read as the region writes them ({cases} entries)" : $"{failed.Count} of {cases} typed entries are wrong:\n     " + string.Join("\n     ", failed));

        try
        {
            int code = ended(90_000); string[] lines = File.Exists(results) ? File.ReadAllLines(results) : Array.Empty<string>();
            foreach (string line in lines.Where(l => l.StartsWith("PASS "))) check(true, line[5..]);
            check(code == 0 && lines.Any(l => l.StartsWith("PASS ")) && !lines.Any(l => l.StartsWith("FAIL ")), $"the paste checks end (exit code {code})" + string.Concat(lines.Where(l => !l.StartsWith("PASS ")).Select(l => "\n     " + l)));
        }
        finally { File.Delete(results); }
    }

    // In the second process: dates in text that is pasted
    internal static void RunPaste(frmMain main)
    {
        string path = Environment.GetEnvironmentVariable(Results) ?? throw new InvalidOperationException("The paste checks are started by the check of typed dates.");
        using var output = new StreamWriter(path) { AutoFlush = true };
        var failed = new List<string>(); int cases = 0;
        void Case(string what, string found, string expected) { cases++; if (found != expected) failed.Add($"{what}: {found}  (expected {expected})"); }
        void Copy(DataObject data) { if (Station().Equals("WinSta0", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("This is the user's own window station: nothing is copied."); Clipboard.SetDataObject(data, true); }
        void Text(string text) { var data = new DataObject(); data.SetText(text, TextDataFormat.UnicodeText); Copy(data); }
        Form? grid = null, old = null;
        try
        {
            grid = Sheet(main, "en-GB"); string June = $"{Year}-06-05 d-mmm";
            var undo = Locked(() => view.ActiveCommandManager);

            Set("B2", c => c.Formula = "old"); Set("C3", c => c.NumberFormat = "@"); Set("C4", c => c.NumberFormat = "0.00"); Set("B6", c => c.Formula = "7");
            Text("When\tKind\r\n5/6\t5/6\r\n13/5\t5/6\r\n5/13\t1,234\r\n5/6/2020\t31/2\r\n5-6 10:30\tx 5/6\r\n");
            Select("B2"); view.Paste(); Pump();
            Case("a column of dates that is pasted", At("B2:B7"), $"text When, {June}, {Year}-05-13 d-mmm, 2013-05-01 mmm-yy, 2020-06-05 dd/mm/yyyy, {Year}-06-05 10:30 dd/mm/yyyy h:mm");
            Case("the column beside it: text, a fraction and what is no date", At("C2:C7"), "text Kind, text 5/6, 0.833333 0.00, 1234 #,##0, text 31/2, text x 5/6");
            Case("the selection", Locked(() => view.RangeSelection.Address), "$B$2:$C$8".Replace("$8", "$7"));
            Locked(() => undo.Undo()); Pump();
            Case("all of it after one Undo", At("B2:C7"), "text old, empty, empty, empty, empty, empty, empty, empty, 7 General, empty, empty, empty");

            Text("5/6\n13/5"); Select("E2"); view.Paste(); Pump(); Case("lines that end as on a Mac or in R", At("E2:E3"), $"{June}, {Year}-05-13 d-mmm");
            Set("F2:F4", c => c.NumberFormat = "dd/mm/yyyy"); Text("5/6\n13/5\n5/13"); Select("F2"); view.Paste(); Pump(); Case("cells with a date format of their own", At("F2:F4"), $"{Year}-06-05 dd/mm/yyyy, {Year}-05-13 dd/mm/yyyy, 2013-05-01 dd/mm/yyyy");
            Text("5/6\t1/2"); Select("G2:H4"); view.Paste(); Pump(); Case("one line into three selected rows", At("G2:H4"), $"{June}, {Year}-02-01 d-mmm, empty, empty, empty, empty");
            int column = 9; foreach (PasteType kind in new[] { PasteType.All, PasteType.Values, PasteType.Formulas })
            { string to = Locked(() => view.ActiveWorksheet.Cells[1, column++].Address); Text("13/5"); Select(to); view.PasteSpecial(kind, PasteOperation.None, false, false); Pump(); Case($"Paste Special ({kind})", At(to), $"{Year}-05-13 d-mmm"); }

            // Cells of a worksheet come with their dates and formats, whatever they look like
            Set("N2", c => { c.Value = new DateTime(Year, 5, 6).ToOADate(); c.NumberFormat = "m/d"; }); Set("N3", c => { c.NumberFormat = "@"; c.Value = "13/5"; });
            Select("N2:N3"); view.Copy(); Pump(); string seen = Clipboard.GetText().Trim().Replace("\r\n", " "); Select("P2"); view.Paste(); Pump();
            Case("copied cells that look like 5/6 and 13/5", seen + ": " + Locked(() => $"{view.ActiveWorksheet.Cells["P2"].Value} {view.ActiveWorksheet.Cells["P3"].Value}"), $"5/6 13/5: {new DateTime(Year, 5, 6).ToOADate()} 13/5");

            // Many: 100,000 rows, each with a date without a year and one with a time
            var rows = new StringBuilder(); for (int i = 0; i < 100_000; i++) rows.Append(i % 28 + 1).Append('/').Append(i % 12 + 1).Append('\t').Append(i % 28 + 1).Append('/').Append(i % 12 + 1).Append(' ').Append(i % 24).Append(':').Append((i % 60).ToString("00")).Append("\r\n");
            Text(rows.ToString()); Select("R1"); var watch = Stopwatch.StartNew(); view.Paste(); Pump(); double seconds = watch.Elapsed.TotalSeconds;
            int wrong = Locked(() => { int n = 0; var cells = view.ActiveWorksheet.Cells; for (int i = 0; i < 100_000; i += 7) { var day = new DateTime(Year, i % 12 + 1, i % 28 + 1); if (cells[i, 17].Value is not double a || a != day.ToOADate() || cells[i, 18].Value is not double b || Math.Abs(b - day.AddHours(i % 24).AddMinutes(i % 60).ToOADate()) > 1e-6) n++; } return n; });
            Case("wrong ones among 100,000 rows with two dates", wrong.ToString(), "0"); output.WriteLine($"NOTE 100,000 rows with two dates pasted in {seconds:0.0} s");

            // A workbook that counts its days from 1904
            string file = Path.Combine(Path.GetTempPath(), "Old Mac " + Guid.NewGuid().ToString("N") + ".xlsx");
            try
            {
                DateIntervalChecks.Write1904(file, 43890); old = Sheet(main, "en-GB"); old.GetType().GetMethod("OpenFile", Members)!.Invoke(old, new object?[] { file, false, null });
                Text("5/6\r\n13/5"); Select("C2"); view.Paste(); Pump(); Case("in a workbook that counts its days from 1904", Locked(() => view.ActiveWorkbook.Date1904) + " " + At("C2:C3"), $"True {June}, {Year}-05-13 d-mmm");
            }
            finally { Close(old); File.Delete(file); }

            Close(grid); grid = Sheet(main, "en-US"); Text("5/6\r\n13/5"); Select("B2"); view.Paste(); Pump(); Case("in the United States", At("B2:B3"), $"{Year}-05-06 d-mmm, text 13/5");
        }
        catch (Exception error) { failed.Add(error.ToString()); }
        finally { Close(grid); }
        output.WriteLine(failed.Count == 0 ? $"PASS dates without a year in pasted text are read as the region writes them ({cases} cases)" : $"FAIL {failed.Count} of {cases} pasted cases: " + string.Join(" || ", failed).Replace("\r", "").Replace("\n", " "));
    }

    static string Station() { var name = new StringBuilder(256); GetUserObjectInformationW(GetProcessWindowStation(), 2, name, 512, out _); return name.ToString(); }

    // Starts this program for the paste checks in a new window station. What it returns waits for the end, at most so many milliseconds, and gives the exit code.
    static Func<uint, int> InOwnStation(string results)
    {
        IntPtr own = GetProcessWindowStation(), station = CreateWindowStationW(null, 0, 0x10000000, IntPtr.Zero);
        if (station == IntPtr.Zero || !SetProcessWindowStation(station)) throw new InvalidOperationException("No window station: " + Marshal.GetLastWin32Error());
        string name = Station(); IntPtr desktop = CreateDesktopW("checks", IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero); int error = Marshal.GetLastWin32Error(); SetProcessWindowStation(own);
        if (desktop == IntPtr.Zero) throw new InvalidOperationException("No desktop: " + error);
        const string only = "STATSDIRECT_WORKSHEET_OUTPUT_ONLY"; string? before = Environment.GetEnvironmentVariable(only), artifacts = Environment.GetEnvironmentVariable("STATSDIRECT_WORKSHEET_OUTPUT_ARTIFACTS");
        Environment.SetEnvironmentVariable(only, "yearless-paste"); Environment.SetEnvironmentVariable(Results, results); Environment.SetEnvironmentVariable("STATSDIRECT_WORKSHEET_OUTPUT_ARTIFACTS", null);
        try
        {
            var startup = new Startup { Desktop = name + "\\checks" }; startup.Size = Marshal.SizeOf(startup);
            if (!CreateProcessW(Environment.ProcessPath!, new StringBuilder("\"" + Environment.ProcessPath + "\""), IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, null, ref startup, out var started)) throw new InvalidOperationException("Not started: " + Marshal.GetLastWin32Error());
            return milliseconds =>
            {
                if (WaitForSingleObject(started.Process, milliseconds) != 0) { TerminateProcess(started.Process, 9); WaitForSingleObject(started.Process, 5000); }
                GetExitCodeProcess(started.Process, out int code); CloseHandle(started.Process); CloseHandle(started.Thread); CloseDesktop(desktop); CloseWindowStation(station); return code;
            };
        }
        finally { Environment.SetEnvironmentVariable(only, before); Environment.SetEnvironmentVariable(Results, null); Environment.SetEnvironmentVariable("STATSDIRECT_WORKSHEET_OUTPUT_ARTIFACTS", artifacts); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Startup
    { public int Size; public string? Reserved, Desktop, Title; public int X, Y, Width, Height, Columns, Rows, Fill, Flags; public short Show, More; public IntPtr Data, Input, Output, Error; }
    [StructLayout(LayoutKind.Sequential)] struct Started { public IntPtr Process, Thread; public int ProcessId, ThreadId; }
    [DllImport("user32.dll")] static extern IntPtr GetFocus();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool PostMessageW(IntPtr window, int message, nint wide, nint more);
    [DllImport("user32.dll")] static extern bool GetKeyboardState(byte[] keys);
    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] keys);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateWindowStationW(string? name, int flags, uint access, IntPtr security);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SetProcessWindowStation(IntPtr station);
    [DllImport("user32.dll")] static extern IntPtr GetProcessWindowStation();
    [DllImport("user32.dll")] static extern bool CloseWindowStation(IntPtr station);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformationW(IntPtr thing, int index, StringBuilder text, int bytes, out int needed);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcessW(string program, StringBuilder line, IntPtr process, IntPtr thread, bool inherit, int flags, IntPtr environment, string? folder, ref Startup startup, out Started started);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr process, out int code);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr process, int code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
}

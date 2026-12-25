using SpreadsheetGear.Windows.Forms;
using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Templates;
using StatsDirect.UI;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;

// Date and Time Intervals (5.4.23): the reference typed in the box, the cells of a real worksheet and the intervals between them. Until then a
// time typed alone was taken as that time today, so the times of a worksheet were a century and a quarter from it; a year typed with two figures
// from 30 to 49 was in the 2000s in the box and the 1900s in the worksheet; an entry that is no date was taken as the year 1 without a word; and
// the dates of a workbook that counts its days from 1904 were four years early.
internal static class DateIntervalChecks
{
    const BindingFlags Members = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Type Extractor = typeof(frmMain).Assembly.GetType("StatsDirect.UI.InlineParameterValueExtractor")!;

    internal static void Run(frmMain main, Action<bool, string> check)
    {
        var failed = new List<string>();
        void Case(bool ok, string text) { if (ok) check(true, text); else failed.Add(text); }
        var culture = CultureInfo.CurrentCulture;
        string folder = Path.Combine(Path.GetTempPath(), "StatsDirect date checks " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        Form? opened = null;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-GB");
            var grid = (IGrid)typeof(frmMain).GetMethod("CreateGrid", Members, new[] { typeof(string) })!.Invoke(main, new object?[] { "When" })!;
            int column = 0;
            object? Cells(params object?[] cells)
            {
                var block = new object?[cells.Length, 1];
                for (int i = 0; i < cells.Length; i++) block[i, 0] = cells[i];
                grid.SetValues(0, column, block!);
                return Dates(grid, column++, cells.Length);
            }
            void Gives(string what, string typed, string unit, object? cells, string expected)
            {
                string found = Intervals(typed, unit, cells);
                Case(found == expected, $"{what}: {found}" + (found == expected ? "" : $"  (expected {expected})"));
            }

            // The help's own example, and the entries that the box itself suggests
            object? events = Cells(Serial(1997, 3, 1), Serial(1997, 5, 2), Serial(1996, 12, 12), Serial(1996, 11, 1), Serial(1997, 1, 3), Serial(1997, 5, 5), Serial(1997, 8, 7), Serial(1996, 10, 8));
            Gives("days from a date", "1/4/96", "d", events, "When~Days from 01/04/1996: 334 396 255 214 277 399 493 190");
            object? times = Cells(0.5 + 55.0 / 1440, 9.5 / 24, null, 0.0);
            Gives("times from a time", "10:00:00", "n", times, "When~Minutes from 10:00:00: 175 -30 * -600");
            Gives("times typed as text from a time", "10:00", "h", Cells("12:55", "9:30 PM", "not known"), "When~Hours from 10:00:00: 2 11 *");
            object? both = Cells(Serial(1970, 3, 1) + 0.5, Serial(1970, 2, 28));
            Gives("a date with a time", "1/3/70 10:00:00", "h", both, "When~Hours from 01/03/1970 10:00:00: 2 -34");
            Gives("dates from a time are from that time today", "10:00", "h", Cells(DateTime.Today.ToOADate() + 0.5, DateTime.Today.ToOADate()), $"When~Hours from {DateTime.Today:dd/MM/yyyy} 10:00:00: 2 -10");
            Gives("times from a date are refused", "1/3/70", "h", times, "refused: The selected cells hold times without dates. For \"Time or date from\", type a time alone, for example 10:00.");
            Gives("a time among dates has no interval from a date", "28/2/1970", "d", Cells(Serial(1970, 3, 1), 0.5), "When~Days from 28/02/1970: 1 *");

            // Complete units: over the turn of the year no day has passed, and no month or year either (5.4.24; the calendar had turned, so it was 1)
            object? turn = Cells(Serial(2026, 1, 1) + 9.0 / 24);
            foreach (var (unit, expected) in new[] { ("yyyy", "Years from 31/12/2025 10:00:00: 0"), ("m", "Months from 31/12/2025 10:00:00: 0"), ("w", "Weeks from 31/12/2025 10:00:00: 0"), ("d", "Days from 31/12/2025 10:00:00: 0"), ("h", "Hours from 31/12/2025 10:00:00: 23"), ("s", "Seconds from 31/12/2025 10:00:00: 82800") })
                Gives("over the turn of the year", "31/12/2025 10:00", unit, turn, "When~" + expected);
            object? birthdays = Cells(Serial(2026, 6, 14), Serial(2026, 6, 15), Serial(2026, 6, 15) + 0.5, Serial(2008, 6, 16), Serial(2008, 6, 15), Serial(2008, 6, 14), null);
            Gives("years from a date, before and after", "15/6/2017", "yyyy", birthdays, "When~Years from 15/06/2017: 8 9 9 -8 -9 -9 *");
            Gives("months from a date, before and after", "15/6/2017", "m", birthdays, "When~Months from 15/06/2017: 107 108 108 -107 -108 -108 *");
            Gives("years from a date with a time", "15/6/2017 10:00", "yyyy", birthdays, "When~Years from 15/06/2017 10:00:00: 8 8 9 -8 -9 -9 *");
            // The end of a month: Excel's DATEDIF gives the same
            object? ends = Cells(Serial(2024, 2, 28), Serial(2024, 2, 29), Serial(2024, 3, 1), Serial(2024, 3, 30), Serial(2024, 3, 31), Serial(2025, 1, 30), Serial(2025, 1, 31));
            Gives("months from the last day of January", "31/1/2024", "m", ends, "When~Months from 31/01/2024: 0 0 1 1 2 11 12");
            Gives("years from 29 February", "29/2/2024", "yyyy", Cells(Serial(2025, 2, 28), Serial(2025, 3, 1), Serial(2028, 2, 28), Serial(2028, 2, 29), Serial(2023, 3, 1), Serial(2023, 2, 28)), "When~Years from 29/02/2024: 0 1 3 4 0 -1");
            // Against a count of the anniversaries one by one. One that a month does not have falls on the first day of the next month.
            var random = new System.Random(5424); int unlike = 0, compared = 0;
            foreach (string typed in new[] { "31/1/2024 10:00", "29/2/2024", "30/11/2023 23:59:59", "1/1/2020", "31/12/1999 00:00:01" })
            {
                var reference = DateTime.Parse(typed, new CultureInfo("en-GB"));
                var days = Enumerable.Range(0, 400).Select(i => { var day = new DateTime(1995, 1, 1).AddDays(random.Next(14600)); if (i % 3 == 0) day = new DateTime(day.Year, day.Month, DateTime.DaysInMonth(day.Year, day.Month)); return i % 2 == 0 ? day : day.AddSeconds(random.Next(86400)); }).ToArray();
                int Months(DateTime a, DateTime b)
                {
                    for (int k = 1; ; k++)
                    {
                        var month = new DateTime(a.Year, a.Month, 1).AddMonths(k);
                        var anniversary = a.Day <= DateTime.DaysInMonth(month.Year, month.Month) ? month.AddDays(a.Day - 1) + a.TimeOfDay : month.AddMonths(1);
                        if (anniversary > b) return k - 1;
                    }
                }
                double[] Found(string unit) => Intervals(typed, unit, days).Split(": ")[1].Split(' ').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                double[] months = Found("m"), years = Found("yyyy");
                for (int i = 0; i < days.Length; i++)
                {
                    int expected = days[i] >= reference ? Months(reference, days[i]) : -Months(days[i], reference); compared++;
                    if (months[i] != expected || years[i] != expected / 12) unlike++;
                }
            }
            Case(unlike == 0 && compared == 2000, $"complete months and years equal a count of the anniversaries for {compared} dates ({unlike} do not)");

            // Years of two figures: 30 to 99 are in the 1900s, as SpreadsheetGear reads them in a cell
            var view = (WorkbookView)grid.GetType().GetField("workbookView", Members)!.GetValue(grid)!;
            foreach (string typed in new[] { "3/3/29", "3/3/30", "3/3/45", "3/3/49", "3/3/50" })
            {
                view.GetLock();
                try { view.ActiveWorksheet.Cells[0, column].Formula = typed; } finally { view.ReleaseLock(); }
                string year = (typed.EndsWith("29") ? "20" : "19") + typed[^2..];
                Gives($"{typed} in a cell and in the box", typed, "d", Dates(grid, column++, 1), $"When~Days from 03/03/{year}: 0");
                Gives($"{typed} as text and in the box", typed, "d", Cells("'" + typed), $"When~Days from 03/03/{year}: 0");
            }

            // Entries that are neither a date nor a time
            foreach (string typed in new[] { "31/2/2024", "soon", "25:00", "2024", "" })
            {
                var (value, stopped) = Box(typed);
                Case(value == null && stopped, $"the box stops at \"{typed}\" ({(stopped ? "stopped" : "taken as " + value)})");
            }

            // January 1900, where the worksheet, as Excel does, counts one day more than there was; and a number that is no day at all
            Gives("days from 15 January 1900", "15/1/1900", "d", Cells(15.0, 59.0, 61.0, 5_000_000.0, -900_000.0), "When~Days from 15/01/1900: 0 44 45 * *");

            // A workbook that counts from 1904, as those of old Excel for Mac do
            string path = Path.Combine(folder, "Old Mac.xlsx");
            Write1904(path, 43890, 0.5, 43890.75);
            opened = (Form)typeof(frmMain).GetMethod("CreateGrid", Members, Type.EmptyTypes)!.Invoke(main, null)!;
            Case((bool)opened.GetType().GetMethod("OpenFile", Members)!.Invoke(opened, new object?[] { path, false, null })!, "a workbook that counts its days from 1904 opens");
            var old = (WorkbookView)opened.GetType().GetField("workbookView", Members)!.GetValue(opened)!;
            string shown; bool counts;
            old.GetLock();
            try { counts = old.ActiveWorkbook.Date1904; shown = Convert.ToDateTime(old.ActiveWorksheet.Cells["A1"].Text, new CultureInfo("en-GB")).ToString("yyyy-MM-dd"); } finally { old.ReleaseLock(); }
            Case(counts && shown == "2024-03-01", $"its first cell shows 1 March 2024 ({shown})");
            Gives("days from a date in it", "1/3/2024", "d", Dates((IGrid)opened, 0, 1), "When~Days from 01/03/2024: 0");
            Gives("hours from a date and time in it", "1/3/2024 10:00", "h", Dates((IGrid)opened, 0, 3, 2), "When~Hours from 01/03/2024 10:00:00: 8");
            Gives("a time alone in it", "10:00", "h", Dates((IGrid)opened, 0, 2, 1), "When~Hours from 10:00:00: 2");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            if (opened != null) { opened.GetType().GetProperty("Dirty", Members)!.SetValue(opened, false); opened.Close(); }
            Directory.Delete(folder, true);
        }
        check(failed.Count == 0, failed.Count == 0 ? "the reference and the worksheet's dates and times are read alike" : failed.Count + " faults:\n     " + string.Join("\n     ", failed));
    }

    static double Serial(int year, int month, int day) => new DateTime(year, month, day).ToOADate();

    // The cells of a column from a row (from 0) on, as an analysis takes them
    static object Dates(IGrid grid, int column, int rows, int first = 0)
    {
        try { return ((IGetCells)grid).GetCellDateValues(column, first, rows - 1).Item1; }
        catch (ArgumentException error) { return "error: " + error.Message; }
    }

    // What the panel makes of an entry: its value, or that it stops there and marks the box
    static (object? Value, bool Stopped) Box(string typed)
    {
        using var box = new TextBox { Text = typed };
        var output = new ParameterBag();
        object extractor = Activator.CreateInstance(Extractor, true)!;
        foreach (var (name, value) in new (string, object)[] { ("Control", box), ("DoValidation", true), ("OutputParameters", output) }) Extractor.GetProperty(name, Members)!.SetValue(extractor, value);
        Extractor.GetMethod("Visit", Members, new[] { typeof(DateParameter) })!.Invoke(extractor, new object[] { new DateParameter { Name = "indate" } });
        bool stopped = ReferenceEquals(Extractor.GetProperty("FailedValidationControl", Members)!.GetValue(extractor), box);
        return (output.ContainsKey("indate") ? output["indate"].AsDate : null, stopped);
    }

    static string Intervals(string typed, string unit, object? cells)
    {
        var (value, stopped) = Box(typed);
        if (stopped) return "the box stopped";
        if (cells is string error) return error;
        var frame = new DataFrame();
        frame.Variables.Add(new DateVariable((DateTime[])cells!, "When"));
        var bag = new ParameterBag("data", FilledParameterFactory.Input(frame)) { ["indate"] = FilledParameterFactory.Input((DateTime)value!), ["interval"] = FilledParameterFactory.Input(unit) };
        try
        {
            var result = (DoubleVariable)Sheet.ShtDates(bag).ParameterBag["output"].AsDataFrame.Variables[0];
            return result.Title + ": " + string.Join(" ", result.Data.Select(x => x == StatsDirect.Numerics.Constant.MISSING ? "*" : x.ToString(CultureInfo.InvariantCulture)));
        }
        catch (StatsDirect.Utilities.TemplateOperationCancelledException refusal) { return "refused: " + refusal.Message; }
    }

    internal static void Write1904(string path, params double[] serials)
    {
        const string m = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships",
            relations = "http://schemas.openxmlformats.org/package/2006/relationships", part = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string name, string xml) { using var writer = new StreamWriter(zip.CreateEntry(name).Open()); writer.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n" + xml); }
        Add("[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
            + $"<Override PartName=\"/xl/workbook.xml\" ContentType=\"{part}sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"{part}worksheet+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"{part}styles+xml\"/></Types>");
        Add("_rels/.rels", $"<Relationships xmlns=\"{relations}\"><Relationship Id=\"rId1\" Type=\"{r}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
        Add("xl/workbook.xml", $"<workbook xmlns=\"{m}\" xmlns:r=\"{r}\"><workbookPr date1904=\"1\"/><sheets><sheet name=\"Old\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
        Add("xl/_rels/workbook.xml.rels", $"<Relationships xmlns=\"{relations}\"><Relationship Id=\"rId1\" Type=\"{r}/worksheet\" Target=\"worksheets/sheet1.xml\"/><Relationship Id=\"rId2\" Type=\"{r}/styles\" Target=\"styles.xml\"/></Relationships>");
        Add("xl/styles.xml", $"<styleSheet xmlns=\"{m}\"><numFmts count=\"1\"><numFmt numFmtId=\"170\" formatCode=\"dd/mm/yyyy\"/></numFmts><fonts count=\"1\"><font/></fonts><fills count=\"1\"><fill/></fills><borders count=\"1\"><border/></borders>"
            + "<cellStyleXfs count=\"1\"><xf/></cellStyleXfs><cellXfs count=\"2\"><xf/><xf numFmtId=\"170\" applyNumberFormat=\"1\"/></cellXfs></styleSheet>");
        Add("xl/worksheets/sheet1.xml", $"<worksheet xmlns=\"{m}\"><sheetData>"
            + string.Concat(serials.Select((x, i) => FormattableString.Invariant($"<row r=\"{i + 1}\"><c r=\"A{i + 1}\" s=\"1\"><v>{x}</v></c></row>"))) + "</sheetData></worksheet>");
    }
}

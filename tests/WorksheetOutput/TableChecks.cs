using SpreadsheetGear;
using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using System.Collections;
using System.IO.Compression;
using System.Reflection;
using System.Xml.Linq;

// Formulas that name an Excel table (5.4.22). The worksheet component knows no tables: such a formula opened as #REF!, could not be analysed,
// and was saved as #REF!. StatsDirect reads them as the ordinary references that Excel's own Convert to Range writes. The expected references
// below are Excel's, noted from a workbook that Excel made and converted itself.
internal static class TableChecks
{
    const BindingFlags Members = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Type Reader = typeof(frmMain).Assembly.GetType("StatsDirect.UI.TableFormulas")!;

    internal static void Run(frmMain main, Action<bool, string> check)
    {
        Turned(check);
        string folder = Path.Combine(Path.GetTempPath(), "StatsDirect table checks " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            foreach (string extension in new[] { ".xlsx", ".xlsm" }) Opened(main, folder, extension, check);
            Untouched(folder, check);
            WithoutStyles(main, folder, check);
        }
        finally { Directory.Delete(folder, true); }
    }

    // The table Sales at B3:G8 of the sheet Data, with headings and a totals row, and a table without either
    static void Turned(Action<bool, string> check)
    {
        var record = Reader.GetNestedType("Table", BindingFlags.NonPublic)!;
        object Table(params object[] values) => Activator.CreateInstance(record, values)!;
        var tables = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(string), record), StringComparer.OrdinalIgnoreCase)!;
        tables["Sales"] = Table("Data", 3, 2, 8, 1, 1, new[] { "Name", "Value", "Unit price ($)", "Line\nbreak", "It's [odd] #1", "Double" });
        tables["Tab_2.x"] = Table("It's other", 5, 27, 9, 0, 0, new[] { "A", "B" });
        tables["Trial"] = Table("Data", 20, 2, 23, 1, 0, new[] { "Patients'", "Time (hh:mm)", "Group", "hh:mm:ss" });
        string? Turn(string formula, string? sheet, int row) => (string?)Reader.GetMethod("Turn", Members)!.Invoke(null, new object?[] { formula, sheet, row, tables });
        var wrong = new List<string>();
        int cases = 0;
        void Case(string formula, string? expected, string? sheet = "Data", int row = 5)
        {
            cases++;
            string? found = Turn(formula, sheet, row);
            if (found != expected) wrong.Add($"{formula} in {sheet ?? "a name"}, row {row}: {found ?? "none"} instead of {expected ?? "none"}");
        }
        // This row
        Case("Sales[[#This Row],[Value]]*2", "$C5*2");
        Case("Sales[[#This Row],[Value]]*2", "'Data'!$C5*2", "It's other");
        Case("SUM(Sales[[#This Row],[Value]:[Unit price ($)]])+Sales[[#This Row],[It''s '[odd'] '#1]]", "SUM($C5:$D5)+$F5");
        Case("SUM(Sales[@Value],Sales[@[Unit price ($)]],Sales[@])", "SUM($C5,$D5,$B5:$G5)");
        Case("Sales[[#This Row],[Value]]", null, "Data", 3); Case("Sales[[#This Row],[Value]]", null, "Data", 8); Case("Sales[[#This Row],[Value]]", null, null, 0);
        // Headings as StatsDirect for Mac up to 1.3.1 saved them: without the apostrophes before their marks, and cut at a colon
        Case("SUM(Sales[It's [odd] #1])*Sales[[#This Row],[It's [odd] #1]]", "SUM($F$4:$F$7)*$F5");
        Case("SUM(Sales[Its [odd] #1])", null); Case("SUM(Sales[It's [odd] #1)", null);
        Case("SUM(Trial[Patients''])/COUNT(Trial[Time (hh:mm)])", "SUM($B$21:$B$23)/COUNT($C$21:$C$23)");
        Case("SUM(Trial[Patients'])/COUNT(Trial[[Time (hh]:[mm)]])+Sales[[#This Row],[Value]]", "SUM($B$21:$B$23)/COUNT($C$21:$C$23)+$C5");
        Case("SUM(Trial[[Time (hh]:[mm)]:[Group]])-Trial[[#This Row],[Time (hh]:[mm)]]", "SUM($C$21:$D$23)-$C22", "Data", 22);
        Case("SUM(Trial[[hh]:[mm]:[ss]])", "SUM($E$21:$E$23)"); Case("SUM(Trial[[Time (hh]:[Group]])", null);
        // A table of another workbook that bears the name of one here, as Excel and as those versions saved it
        Case("SUM([1]!Sales[Value])", null); Case("SUM([1]Sales[Value])", null);
        // Whole columns and parts of the table
        Case("Sales[[#This Row],[Value]]/SUM(Sales[Value])", "$C5/SUM($C$4:$C$7)");
        Case("SUM(Sales[Value])", "SUM('Data'!$C$4:$C$7)", null, 0);
        Case("SUM(Sales[[#All],[Value]],Sales[[#Totals],[Value]],Sales[[#Headers],[Value]])", "SUM($C$3:$C$8,$C$8,$C$3)");
        Case("COUNTA(Sales[#Headers],Sales[#All],Sales[#Data],Sales[#Totals],Sales[])", "COUNTA($B$3:$G$3,$B$3:$G$8,$B$4:$G$7,$B$8:$G$8,$B$4:$G$7)");
        Case("SUM(Sales[[#Data],[#Totals],[Value]])+COUNTA(Sales[[#Headers],[#Data],[Name]])", "SUM($C$4:$C$8)+COUNTA($B$3:$B$7)");
        Case("SUM(Sales[[Value]:[Unit price ($)]],Sales[[Unit price ($)]:[Value]])", "SUM($C$4:$D$7,$C$4:$D$7)");
        Case("ROWS( sales )+ROWS(SALES[ [#Data] , [value] ])", "ROWS( $B$4:$G$7 )+ROWS($C$4:$C$7)");
        Case("COUNTA(Sales[Line\nbreak],Sales[Line_x000a_break])", "COUNTA($E$4:$E$7,$E$4:$E$7)");
        Case("SUM(Tab_2.x[A],Tab_2.x[B],Tab_2.x)", "SUM('It''s other'!$AA$5:$AA$9,'It''s other'!$AB$5:$AB$9,'It''s other'!$AA$5:$AB$9)");
        Case("SUM(Tab_2.x[A])", "SUM($AA$5:$AA$9)", "It's other");
        // What only looks like a table stays as it is
        foreach (string same in new[] { "\"Sales[Value]\"&\" and \"\"Sales\"\"\"", "Sales!A1+'Sales'!B2+'It''s Sales'!C3", "MYSALES+Sales_2+xSales+Sales(1)", "[1]Sheet1!$A$1*2", "SUM(A1:B2)" })
            Case(same, same);
        // Without an ordinary form
        foreach (string none in new[] { "[1]!Sales[Value]", "'Other book.xlsx'!Sales[Value]", "Unknown[Value]", "SUM(Sales[Missing])", "Tab_2.x[#Headers]", "Tab_2.x[[#Totals],[A]]", "Sales[[Value],[Name]]", "Sales[[#Headers],[#Totals]]", "Sales[Value" })
            Case(none, null);
        check(wrong.Count == 0, $"references to a table are the ones that Excel's own conversion writes ({cases} formulas)" + (wrong.Count == 0 ? "" : ": " + string.Join("; ", wrong.Take(6))));
    }

    static void Opened(frmMain main, string folder, string extension, Action<bool, string> check)
    {
        string path = Path.Combine(folder, "Tables" + extension), copy = Path.Combine(folder, "Saved" + extension);
        Write(path, extension == ".xlsm", true);
        byte[] before = File.ReadAllBytes(path);
        var grid = (Form)typeof(frmMain).GetMethod("CreateGrid", Members, Type.EmptyTypes)!.Invoke(main, null)!;
        try
        {
            check((bool)grid.GetType().GetMethod("OpenFile", Members)!.Invoke(grid, new object?[] { path, false, null })!, "a workbook with tables opens (" + extension + ")");
            var view = (WorkbookView)grid.GetType().GetField("workbookView", Members)!.GetValue(grid)!;
            string Seen(string sheet, params string[] cells)
            {
                view.GetLock();
                try { return string.Join("; ", cells.Select(cell => { var c = view.ActiveWorkbook.Worksheets[sheet].Cells[cell]; return $"{cell} {(c.HasFormula ? c.Formula : "value")} {c.Value}"; })); }
                finally { view.ReleaseLock(); }
            }
            string data = Seen("Data", "D5", "E4", "E5", "E6", "G3", "G4", "G5", "G6"), other = Seen("It's other", "A1", "A2", "A3", "A4", "A5");
            const string expected = "D5 =$C5*2 4; E4 =$C4/SUM($C$4:$C$6) 0.166666666666667; E5 =$C5/SUM($C$4:$C$6) 0.333333333333333; E6 =$C6/SUM($C$4:$C$6) 0.5; G3 =SUM($C$4:$C$6*$D$4:$D$6) 28; G4 value north; G5 value 7; G6 value 8";
            check(Rounded(data) == Rounded(expected), $"formulas in and beside the table have their values and ordinary references; one to another workbook keeps the value that Excel saved ({extension}: {data})");
            check(other == "A1 =SUM(Data!$C$4:$C$6) 6; A2 =MAX(Prices) 6; A3 =Data!$B$3 Name; A4 =SUM(#REF!) Ref; A5 =Data!$C5 2", $"so have those of another sheet and of a name; one that Excel never calculated shows its error ({extension}: {other})");
            check(File.ReadAllBytes(path).SequenceEqual(before) && (bool)grid.GetType().GetProperty("Dirty", Members)!.GetValue(grid)! == false, "the file is as it was, and the worksheet has no change to save");

            view.GetLock();
            try { view.ActiveWorkbook.Worksheets["Data"].Cells["C5"].Value = 20; } finally { view.ReleaseLock(); }
            string after = Seen("Data", "D5") + "; " + Seen("It's other", "A1", "A2");
            check(after == "D5 =$C5*2 40; A1 =SUM(Data!$C$4:$C$6) 24; A2 =MAX(Prices) 40", "a changed cell of the table brings the new results (" + after + ")");
            check((bool)grid.GetType().GetMethod("SaveWorkbookAs", Members)!.Invoke(grid, new object[] { copy })!, "the workbook is saved");
            string kept = Seen("Data", "D5", "E4", "E5", "E6", "G3", "G4", "G5", "G6") + "; " + Seen("It's other", "A1", "A2", "A3", "A5");
            grid.GetType().GetProperty("Dirty", Members)!.SetValue(grid, false);
            grid.Close();
            grid = (Form)typeof(frmMain).GetMethod("CreateGrid", Members, Type.EmptyTypes)!.Invoke(main, null)!;
            view = (WorkbookView)grid.GetType().GetField("workbookView", Members)!.GetValue(grid)!;
            check((bool)grid.GetType().GetMethod("OpenFile", Members)!.Invoke(grid, new object?[] { copy, false, null })!, "the saved workbook opens");
            string again = Seen("Data", "D5", "E4", "E5", "E6", "G3", "G4", "G5", "G6") + "; " + Seen("It's other", "A1", "A2", "A3", "A5");
            check(again == kept && again.Contains("D5 =$C5*2 40") && !again.Contains("#REF!") && !again.Contains("Sales["), "the saved workbook opens with the same formulas and results (" + (again == kept ? "" : kept + " became ") + again + ")");
        }
        finally { grid.GetType().GetProperty("Dirty", Members)!.SetValue(grid, false); grid.Close(); }
    }

    static string Rounded(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"0\.\d{4,}", number => Math.Round(double.Parse(number.Value, System.Globalization.CultureInfo.InvariantCulture), 6).ToString(System.Globalization.CultureInfo.InvariantCulture));

    // A workbook without styles, as simple programs write one, was refused as corrupt
    static void WithoutStyles(frmMain main, string folder, Action<bool, string> check)
    {
        string path = Path.Combine(folder, "No styles.xlsx"), copy = Path.Combine(folder, "No styles saved.xlsx");
        Write(path, false, false, false);
        byte[] file = File.ReadAllBytes(path);
        string Seen(string name, bool save)
        {
            var grid = (Form)typeof(frmMain).GetMethod("CreateGrid", Members, Type.EmptyTypes)!.Invoke(main, null)!;
            try
            {
                if (!(bool)grid.GetType().GetMethod("OpenFile", Members)!.Invoke(grid, new object?[] { name, false, null })!) return "not opened";
                var view = (WorkbookView)grid.GetType().GetField("workbookView", Members)!.GetValue(grid)!;
                view.GetLock();
                try
                {
                    var sheet = view.ActiveWorkbook.Worksheets["Data"];
                    if (save) view.ActiveWorkbook.SaveAs(copy, SpreadsheetGear.FileFormat.OpenXMLWorkbook);
                    return string.Join(" ", new[] { "B3", "C3", "B4", "C4", "C6" }.Select(cell => cell + " " + sheet.Cells[cell].Text)) + ", " + sheet.Cells["C4"].Font.Name + " " + sheet.Cells["C4"].Font.Size;
                }
                finally { view.ReleaseLock(); }
            }
            finally { grid.GetType().GetProperty("Dirty", Members)!.SetValue(grid, false); grid.Close(); }
        }
        const string expected = "B3 Name C3 Value B4 r1 C4 1 C6 3, Calibri 11";
        string opened = Seen(path, true);
        check(opened == expected && File.ReadAllBytes(path).AsSpan().SequenceEqual(file), "a workbook without styles opens with its data, and the file is not changed (" + opened + ")");
        string again = Seen(copy, false);
        check(again == expected, "saved by StatsDirect, it opens again (" + again + ")");
    }

    // Workbooks that have nothing to turn are opened from the file itself, as before
    static void Untouched(string folder, Action<bool, string> check)
    {
        string plain = Path.Combine(folder, "Plain.xlsx"), damaged = Path.Combine(folder, "Damaged.xlsx"), text = Path.Combine(folder, "Text.xlsx");
        Write(plain, false, false);
        File.WriteAllBytes(damaged, File.ReadAllBytes(plain)[..900]);
        File.WriteAllText(text, "not a workbook");
        string Read(string path) { using var stream = File.OpenRead(path); stream.Position = 3; var read = Reader.GetMethod("Read", Members)!.Invoke(null, new object[] { stream }); return (read == null ? "nothing" : "a copy") + " at " + stream.Position; }
        string found = string.Join("; ", new[] { plain, damaged, text }.Select(Read));
        check(found == "nothing at 0; nothing at 0; nothing at 0", "a table that no formula names, a damaged package and a file of another kind are left to the worksheet component (" + found + ")");
    }

    // A synthetic workbook as Excel writes one: a table with a calculated column, a shared formula, an array formula, names, and links to another workbook
    static void Write(string path, bool macros, bool formulas, bool styles = true)
    {
        XNamespace m = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        const string relations = "http://schemas.openxmlformats.org/package/2006/relationships", types = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        string Text(string cell, string text) => $"<c r=\"{cell}\" t=\"inlineStr\"><is><t>{text}</t></is></c>";
        string Number(string cell, double value) => FormattableString.Invariant($"<c r=\"{cell}\"><v>{value}</v></c>");
        string Formula(string cell, string formula, string value, string attributes = "", string type = "") => $"<c r=\"{cell}\"{type}>" + (formula == "" ? $"<f{attributes}/>" : $"<f{attributes}>{formula}</f>") + (value == "" ? "" : $"<v>{value}</v>") + "</c>";
        string F(string cell, string formula, string value, string attributes = "", string type = "") => formulas ? Formula(cell, formula, value, attributes, type) : "";
        string data = "<row r=\"3\">" + Text("B3", "Name") + Text("C3", "Value") + Text("D3", "Double") + Text("E3", "Share") + F("G3", "SUM(Sales[Value]*Sales[Double])", "28", " t=\"array\" ref=\"G3\"") + "</row>";
        for (int i = 1; i <= 3; i++)
            data += $"<row r=\"{i + 3}\">" + Text("B" + (i + 3), "r" + i) + Number("C" + (i + 3), i) + F("D" + (i + 3), "Sales[[#This Row],[Value]]*2", (2 * i).ToString())
                + F("E" + (i + 3), i == 1 ? "Sales[[#This Row],[Value]]/SUM(Sales[Value])" : "", FormattableString.Invariant($"{i / 6.0}"), " t=\"shared\" si=\"0\"" + (i == 1 ? " ref=\"E4:E6\"" : ""))
                + (i == 1 ? F("G4", "[1]!Regions[Best]", "north", "", " t=\"str\"") : F("G" + (i + 3), i == 2 ? "SUM([1]!Regions[Count])" : "", (5 + i).ToString(), " t=\"shared\" si=\"1\"" + (i == 2 ? " ref=\"G5:G6\"" : ""))) + "</row>";
        string other = "<row r=\"1\">" + F("A1", "SUM(Sales[Value])", "6") + "</row><row r=\"2\">" + F("A2", "MAX(Prices)", "6") + "</row><row r=\"3\">" + F("A3", "Sales[[#Headers],[Name]]", "Name", "", " t=\"str\"") + "</row><row r=\"4\">"
            + F("A4", "SUM(Missing[Value])", "") + "</row><row r=\"5\">" + F("A5", "Sales[[#This Row],[Value]]", "2") + "</row>";
        string Sheet(string rows, string end) => $"<worksheet xmlns=\"{m}\" xmlns:r=\"{r}\"><sheetData>{rows}</sheetData>{end}</worksheet>";
        string Related(params (string Id, string Type, string Target)[] parts) => $"<Relationships xmlns=\"{relations}\">" + string.Concat(parts.Select(p => $"<Relationship Id=\"{p.Id}\" Type=\"{types}/{p.Type}\" Target=\"{p.Target}\"/>")) + "</Relationships>";
        const string part = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
        string main = macros ? "application/vnd.ms-excel.sheet.macroEnabled.main+xml" : part + "sheet.main+xml";
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string name, string xml) { using var writer = new StreamWriter(zip.CreateEntry(name).Open()); writer.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n" + xml); }
        Add("[Content_Types].xml", $"<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>"
            + $"<Override PartName=\"/xl/workbook.xml\" ContentType=\"{main}\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"{part}worksheet+xml\"/><Override PartName=\"/xl/worksheets/sheet2.xml\" ContentType=\"{part}worksheet+xml\"/>"
            + $"<Override PartName=\"/xl/tables/table1.xml\" ContentType=\"{part}table+xml\"/>" + (styles ? $"<Override PartName=\"/xl/styles.xml\" ContentType=\"{part}styles+xml\"/>" : "") + "</Types>");
        Add("_rels/.rels", Related(("rId1", "officeDocument", "xl/workbook.xml")));
        Add("xl/workbook.xml", $"<workbook xmlns=\"{m}\" xmlns:r=\"{r}\"><sheets><sheet name=\"Data\" sheetId=\"1\" r:id=\"rId1\"/><sheet name=\"It's other\" sheetId=\"2\" r:id=\"rId2\"/></sheets>" + (formulas ? "<definedNames><definedName name=\"Prices\">Sales[Double]</definedName></definedNames>" : "") + "</workbook>");
        Add("xl/_rels/workbook.xml.rels", Related(new[] { ("rId1", "worksheet", "worksheets/sheet1.xml"), ("rId2", "worksheet", "/xl/worksheets/sheet2.xml"), ("rId3", "styles", "styles.xml") }[..(styles ? 3 : 2)]));
        Add("xl/worksheets/sheet1.xml", Sheet(data, "<tableParts count=\"1\"><tablePart r:id=\"rId1\"/></tableParts>"));
        Add("xl/worksheets/_rels/sheet1.xml.rels", Related(("rId1", "table", "../tables/table1.xml")));
        Add("xl/worksheets/sheet2.xml", Sheet(other, ""));
        Add("xl/tables/table1.xml", $"<table xmlns=\"{m}\" id=\"1\" name=\"Sales\" displayName=\"Sales\" ref=\"B3:E6\" totalsRowShown=\"0\"><autoFilter ref=\"B3:E6\"/><tableColumns count=\"4\"><tableColumn id=\"1\" name=\"Name\"/><tableColumn id=\"2\" name=\"Value\"/><tableColumn id=\"3\" name=\"Double\"/><tableColumn id=\"4\" name=\"Share\"/></tableColumns></table>");
        if (styles) Add("xl/styles.xml", $"<styleSheet xmlns=\"{m}\"><fonts count=\"1\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts><fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills><borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>"
            + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs><cellXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/></cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>");
    }
}

using System.Diagnostics;
using System.Globalization;
using SpreadsheetGear;
using SpreadsheetGear.Windows.Forms;
using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.R;
using StatsDirect.Templates;
using StatsDirect.UI;
using StatsDirect.Utilities;

internal static partial class Program
{
    private sealed class ExportProgress(double cancelAt) : IProgressBar
    {
        public void Dispose() { }
        public void Finish() { }
        public bool Update(double fractionComplete) => fractionComplete >= cancelAt;
    }

    private static async Task CheckDocumentWrites(frmMain main, string folder)
    {
        Directory.CreateDirectory(folder);
        string workbook = Path.Combine(folder, "Lock test α.xlsx");
        string code = Path.Combine(folder, "script.vb");
        var book = Factory.GetWorkbook();
        book.Worksheets[0].Cells["A1"].Value = "old";
        book.SaveAs(workbook, FileFormat.OpenXMLWorkbook);
        book.Close();
        File.WriteAllText(code, "' old");

        using var answer = new System.Windows.Forms.Timer { Interval = 40 };
        int questions = 0, errors = 0;
        answer.Tick += (_, _) =>
        {
            if (!(bool)Field(main, "waitingForModalMessage")) return;
            string text = ((Label)Field(main, "lblModalMessageText")).Text;
            if (text.Contains("changes that have not been saved")) questions++;
            else errors++;
            ((Button)Field(main, "cmdModalMessage1")).PerformClick(); // Yes, then OK if the write failed
        };
        answer.Start();
        // Excel keeps a file it has open locked against writing. StatsDirect must still open it, as a workbook or as a CSV file.
        string csv = Path.Combine(folder, "Held by Excel.csv");
        File.WriteAllText(csv, "Before,After\n1,2\n3,4\n");
        foreach (string held in new[] { workbook, csv })
        {
            errors = 0;
            var before = main.MdiChildren.ToHashSet();
            bool opened;
            using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
                opened = main.OpenFile(held, false);
            await Task.Delay(100);
            var added = main.MdiChildren.Where(child => !before.Contains(child)).ToArray();
            Check(opened && errors == 0 && added is [frmSpreadsheetGear], "a file that Excel holds open still opens: " + Path.GetExtension(held));
            added[0].Close(); // only the window this open added: later checks use the others
            await Task.Delay(100);
        }
        // A text file rewritten in place, to the same size, while its separator is chosen: File Open and Import worksheet read the
        // bytes that were previewed (Codex's review of 8135a7eb, R1).
        string ambiguous = Path.Combine(folder, "Rewritten while choosing.csv");
        static string Lines(string line) => string.Concat(Enumerable.Repeat(line + "\r\n", 1000));
        foreach (bool import in new[] { false, true })
        {
            File.WriteAllText(ambiguous, Lines("1,5;2,5;3,5"));
            int asked = 0;
            using var writer = new FileStream(ambiguous, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            char Rewrite(DelimitedData.Preview first, DelimitedData.Preview other)
            {
                asked++;
                writer.Position = 0;
                writer.Write(System.Text.Encoding.ASCII.GetBytes(Lines("11,222,3333")));
                writer.Flush();
                return first.Columns == 3 ? first.Separator : other.Separator; // the semicolon reading, three columns
            }
            if (import)
                Check(ImportExport.ReadWorksheet(ambiguous, Rewrite).VariableCount == 3 && asked == 1,
                    "Import worksheet reads the previewed bytes of a file rewritten while its separator is chosen");
            else
            {
                var chosenBook = SpreadsheetFiles.Open(Factory.GetWorkbookSet(), ambiguous, Rewrite);
                var chosenSheet = chosenBook.Worksheets[0];
                Check(asked == 1 && chosenSheet.UsedRange.ColumnCount == 3 && chosenSheet.Cells["A1"].Value is double a1 && a1 == 1.5,
                    "File Open reads the previewed bytes of a file rewritten while its separator is chosen");
                chosenBook.Close();
            }
        }
        foreach (string file in new[] { workbook, code })
        {
            questions = errors = 0;
            byte[] before = File.ReadAllBytes(file);
            Check(main.OpenFile(file, false), "open for locked-save test " + Path.GetExtension(file));
            var child = (StatsDirectForm)main.ActiveMdiChild;
            if (file == workbook)
            {
                Check(main.OpenFile(Path.Combine(folder, ".", Path.GetFileName(file)), false) && main.ActiveMdiChild == child,
                    "a second open of the same workbook activates its existing window");
                WithWorksheet((WorkbookView)Field(child, "workbookView"), s => { s.Cells["A1"].Value = "new"; return true; });
            }
            else ((RichTextBox)Field(child, "rtbDoc")).AppendText("\r\n' new");
            await Task.Delay(100);
            Check(child.Dirty, "the edited document is dirty before close");
            using (var hold = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (Environment.GetEnvironmentVariable("STATSDIRECT_LEARNING_ONLY") == "file-integrity")
                {
                    // Reattach the real parent close hook for this one attempt, with a fixture veto as a last resort.
                    var closing = (FormClosingEventHandler)typeof(frmMain).GetMethod("frmMain_FormClosing", Members)!
                        .CreateDelegate(typeof(FormClosingEventHandler), main);
                    bool refused = false;
                    FormClosingEventHandler guard = (_, args) => { refused = args.Cancel; args.Cancel = true; };
                    main.FormClosing += closing;
                    main.FormClosing += guard;
                    try { main.Close(); }
                    finally { main.FormClosing -= guard; main.FormClosing -= closing; }
                    Check(refused && questions == 1 && errors == 1 && !child.IsDisposed && child.Dirty,
                        "a failed save vetoes application exit " + Path.GetExtension(file));
                    questions = errors = 0;
                }
                child.Close();
            }
            Check(questions == 1 && errors == 1 && !child.IsDisposed && child.Dirty && main.MdiChildren.Contains(child) &&
                before.SequenceEqual(File.ReadAllBytes(file)), "a failed save keeps the dirty child and original file " + Path.GetExtension(file));
            child.Close();
            Check(questions == 2 && errors == 1 && child.IsDisposed, "retrying after unlock saves and closes " + Path.GetExtension(file));
            if (file == workbook)
            {
                var result = Factory.GetWorkbook(workbook);
                Check(result.Worksheets[0].Cells["A1"].Text == "new", "retry preserved the workbook edit");
                result.Close();
            }
            else Check(File.ReadAllText(code).EndsWith("' new"), "retry preserved the script edit");
        }
        answer.Stop();

        foreach (var (extension, format) in new[] { (".xls", FileFormat.Excel8), (".xlsm", FileFormat.OpenXMLWorkbookMacroEnabled) })
        {
            string file = Path.Combine(folder, "save-as" + extension);
            var grid = (frmSpreadsheetGear)main.CreateGrid();
            WithWorksheet((WorkbookView)Field(grid, "workbookView"), s => { s.Cells["A1"].Value = 42; return true; });
            Check((bool)typeof(frmSpreadsheetGear).GetMethod("SaveWorkbookAs", Members)!.Invoke(grid, [file])!,
                "staged Save As " + extension);
            var result = Factory.GetWorkbook(file);
            Check(result.FileFormat == format && result.Worksheets[0].Cells["A1"].Text == "42", "reopened correct format " + extension);
            result.Close();
            CloseTestDocument(grid);
        }
        var stamp = WorkbookSource.Capture(workbook);
        File.WriteAllBytes(workbook, [1, 2, 3]);
        bool rejected = false;
        try { DocumentWrite.SaveWorkbook(workbook, temp => File.WriteAllBytes(temp, [4, 5, 6]), stamp); }
        catch (WorkbookChangedException) { rejected = true; }
        Check(rejected && File.ReadAllBytes(workbook).SequenceEqual(new byte[] { 1, 2, 3 }), "external replacement wins over a stale save");
        try { DocumentWrite.Save(workbook, temp => { File.WriteAllText(temp, "partial"); throw new IOException("injected"); }); }
        catch (IOException) { }
        Check(File.ReadAllBytes(workbook).SequenceEqual(new byte[] { 1, 2, 3 }) && !Directory.EnumerateFiles(folder, ".statsdirect-*").Any(),
            "a failed staged write preserves the target and removes the incomplete copy");
    }

    private static void CheckDelimitedFiles(string folder)
    {
        var frame = new DataFrame();
        string[] values = ["  space ", "x\ny", "x\ry", "x\r\ny", "x\ty", "x\"y", "café"];
        frame.Variables.Add(new StringVariable(values, "  Label \"α\" "));
        frame.Variables.Add(new StringVariable(values.Select(_ => "control").ToArray(), "ID"));
        foreach (string extension in new[] { ".csv", ".tab" })
        {
            string file = Path.Combine(folder, "export" + extension);
            foreach (bool existing in new[] { false, true })
                foreach (double point in new[] { 0d, .25, 1d })
                {
                    if (existing) File.WriteAllText(file, "prior");
                    bool stopped = false;
                    try { ImportExport.WriteWorksheet(file, frame, new ExportProgress(point)); }
                    catch (TemplateOperationCancelledException) { stopped = true; }
                    Check(stopped && (existing ? File.ReadAllText(file) == "prior" : !File.Exists(file)) &&
                        !Directory.EnumerateFiles(folder, ".statsdirect-*").Any(),
                        $"Cancel at {point} leaves {(existing ? "previous" : "no")} {extension}");
                }
            ImportExport.WriteWorksheet(file, frame, new ExportProgress(2));
            var imported = ImportExport.ReadWorksheet(file);
            var expected = values.Prepend(frame.Variables[0].Title).ToArray();
            Check(imported.VariableCount == 2 && ((StringVariable)imported.Variables[0]).Data.SequenceEqual(expected),
                extension + " Import keeps delimiters, quotes, newlines and significant whitespace");
            var workbook = SpreadsheetFiles.Open(Factory.GetWorkbookSet(), file);
            var sheet = workbook.Worksheets[0];
            Check(sheet.UsedRange.ColumnCount == 2 && sheet.UsedRange.RowCount == expected.Length &&
                expected.Select((value, row) => (string)sheet.Cells[row, 0].Value == value).All(ok => ok),
                extension + " Open preserves the exported cells exactly");
            workbook.Close();
        }

        string wide = Path.Combine(folder, "wide.tab");
        foreach (int count in new[] { 257, 258, 400, 16384, 16385 })
        {
            File.WriteAllText(wide, string.Join("\t", Enumerable.Range(1, count)));
            if (count > 16384)
            {
                bool rejected = false;
                try { ImportExport.ReadWorksheet(wide); } catch (IOException) { rejected = true; }
                Check(rejected, "Import explicitly rejects the column after XFD");
                continue;
            }
            var imported = ImportExport.ReadWorksheet(wide);
            Check(imported.VariableCount == count && ((StringVariable)imported.Variables[^1]).Data[0] == count.ToString(),
                $"TAB imported all {count} fields");
        }
        File.WriteAllText(wide, "\nA\tB\n1\t2\n");
        Check(ImportExport.ReadWorksheet(wide).VariableCount == 2, "Import accepts a blank first line");
        long Allocations(int n)
        {
            File.WriteAllLines(wide, Enumerable.Repeat("1\t2\t3\t4", n));
            long before = GC.GetAllocatedBytesForCurrentThread();
            var frame = ImportExport.ReadWorksheet(wide);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Check(frame.MaxRows == n, "imported all " + n + " rows");
            return allocated;
        }
        long small = Allocations(6000), large = Allocations(12000);
        Check(large < 3 * small, $"doubling TAB rows costs less than three times the allocations ({small} to {large} bytes)");

        string path = Path.Combine(folder, "decimal.csv");
        var original = CultureInfo.CurrentCulture;
        try
        {
            foreach (string culture in new[] { "en-GB", "de-DE", "fr-FR" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                foreach (string heading in new[] { "", "Time;Weight;Cost\n" })
                {
                    File.WriteAllText(path, heading + "1,5;2,5;3,5\n4,5;5,5;6,5\n");
                    var data = SpreadsheetFiles.Open(Factory.GetWorkbookSet(), path);
                    int r = heading.Length == 0 ? 0 : 1;
                    Check(data.Worksheets[0].UsedRange.ColumnCount == 3 && (double)data.Worksheets[0].Cells[r, 1].Value == 2.5,
                        culture + " semicolon preview with decimal commas, heading " + (r == 1));
                    data.Close();
                }
                File.WriteAllText(path, "1,5;2,5;3,5\n4,5;5,5;6,5\n");
                bool preview = false;
                var forced = ImportExport.ReadWorksheet(path, (a, b) => { preview = a.Separator == ';' && b.Separator == ','; return ','; });
                Check(preview && forced.VariableCount == 4, culture + " ambiguous input permits an override");
                File.WriteAllText(path, "ID,Note\n0007,\"not;a;delimiter\"\n");
                var csv = SpreadsheetFiles.Open(Factory.GetWorkbookSet(), path, (_, _) => throw new Exception("delimiter inside quotes is not ambiguous"));
                Check(csv.Worksheets[0].UsedRange.ColumnCount == 2 && (string)csv.Worksheets[0].Cells[1, 0].Value == "0007",
                    culture + " ordinary quoted comma CSV keeps literal identifiers");
                csv.Close();
            }
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    private static async Task CheckLegacyConversions(frmMain main, string folder)
    {
        string source = Path.Combine(folder, "sample.sdw"), neighbor = Path.Combine(folder, "sample~fromsd2.xls");
        File.WriteAllText(source, "source");
        File.WriteAllText(neighbor, "original");
        bool failed = false;
        try { typeof(frmMain).GetMethod("ConvertSdwAndOpen", Members)!.Invoke(main, [source, Path.Combine(folder, "absent.exe")]); }
        catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is System.ComponentModel.Win32Exception) { failed = true; }
        Check(failed && File.ReadAllText(source) == "source" && File.ReadAllText(neighbor) == "original",
            "a failed legacy conversion launch never touches an existing workbook beside the source");
        string a, b;
        using (var first = new LegacyConversion())
        using (var second = new LegacyConversion())
        {
            a = first.Folder; b = second.Folder;
            File.WriteAllText(Path.Combine(a, "input.xls"), "longer");
            File.WriteAllText(Path.Combine(b, "input.xls"), "new");
            Check(a != b && File.ReadAllText(Path.Combine(b, "input.xls")) == "new", "concurrent clipboard conversions are separate");
            using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"))
                { UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "-n", "60", "127.0.0.1" } };
            bool cancelled = false;
            try { await LegacyConversion.RunAsync(start, stop.Token).WaitAsync(TimeSpan.FromSeconds(8)); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled, "a stalled legacy helper can be cancelled within a bounded interval");
        }
        Check(!Directory.Exists(a) && !Directory.Exists(b), "legacy conversion workspaces are removed");
    }
}

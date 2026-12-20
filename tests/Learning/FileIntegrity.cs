using System.Diagnostics;
using System.Globalization;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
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

    // The access rules a save must keep (Codex's audit, R5), each with an explicit deny for the Guests group: "protected" is inheritance
    // off with the current user's rule alone; "mixed" keeps the folder's inherited rules beside the deny; "explicit" is inheritance off
    // with the inherited rules copied as explicit ones. Returns the file's DACL, which a save must leave exactly as it was.
    // "undeletable" (mixed, with everyone denied Delete and Change permissions) is checked apart, in folders that do and do not let you
    // delete their files (the denial case).
    internal static readonly string[] Shapes = { "protected", "mixed", "explicit" };
    internal static string Restrict(string file, string shape = "protected")
    {
        var rules = new FileInfo(file).GetAccessControl(AccessControlSections.Access);
        if (shape == "protected")
        {
            rules = new FileSecurity();
            rules.SetAccessRuleProtection(true, false);
            rules.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl, AccessControlType.Allow));
        }
        else if (shape == "explicit") rules.SetAccessRuleProtection(true, true);
        rules.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null),
            FileSystemRights.ReadData | FileSystemRights.WriteData, AccessControlType.Deny));
        if (shape == "undeletable")
            rules.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null),
                FileSystemRights.Delete | FileSystemRights.ChangePermissions, AccessControlType.Deny));
        new FileInfo(file).SetAccessControl(rules);
        return Dacl(file);
    }

    internal static string Dacl(string file) => new FileInfo(file).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access);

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
        string lastMessage = "";
        answer.Tick += (_, _) =>
        {
            if (!(bool)Field(main, "waitingForModalMessage")) return;
            string text = ((Label)Field(main, "lblModalMessageText")).Text;
            lastMessage = text;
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
        // A script and a workbook keep their access rules, explicit deny included, when a save replaces them (Codex's audit, R5).
        foreach (string shape in Shapes)
        {
            string restrictedScript = Path.Combine(folder, "Restricted script " + shape + ".vb");
            File.WriteAllText(restrictedScript, "' old");
            string scriptRules = Restrict(restrictedScript, shape);
            DocumentWrite.Save(restrictedScript, temp => File.WriteAllText(temp, "' new"));
            Check(File.ReadAllText(restrictedScript) == "' new" && Dacl(restrictedScript) == scriptRules, "a script keeps its " + shape + " access rules when a save replaces it: " + Dacl(restrictedScript));
            string restrictedBook = Path.Combine(folder, "Restricted workbook " + shape + ".xlsx");
            var restricting = Factory.GetWorkbook();
            restricting.SaveAs(restrictedBook, FileFormat.OpenXMLWorkbook);
            string bookRules = Restrict(restrictedBook, shape);
            restricting.Worksheets[0].Cells["A1"].Value = "new";
            DocumentWrite.SaveWorkbook(restrictedBook, temp => restricting.SaveAs(temp, FileFormat.OpenXMLWorkbook), WorkbookSource.Capture(restrictedBook));
            restricting.Close();
            Check(Dacl(restrictedBook) == bookRules, "a workbook keeps its " + shape + " access rules when a save replaces it: " + Dacl(restrictedBook));
        }
        // Two report windows on one HTML file (Codex's audit, D1): the second window's ordinary save finds the file saved by the
        // first since it opened it and is refused, its edits kept unsaved, instead of overwriting the first window's edits.
        string sharedReport = Path.Combine(folder, "Shared report.html");
        var reportA = (frmReportWebView)main.CreateReport();
        var reportB = (frmReportWebView)main.CreateReport();
        try
        {
            await reportA.SaveReportFileAsync(sharedReport, 1);
            await reportB.LoadHtmlAsync(sharedReport, false);
            await reportA.LearningReport.AppendAsync("<p>EDIT_A_1183</p>", "Edit A", "TUnpaired", 0);
            await reportB.LearningReport.AppendAsync("<p>EDIT_B_1183</p>", "Edit B", "TUnpaired", 0);
            bool savedA = await reportA.SaveReportFileAsync(sharedReport, 1), refused = false;
            try { await reportB.SaveReportFileAsync(sharedReport, 1); }
            catch (WorkbookChangedException) { refused = true; }
            string onDisk = File.ReadAllText(sharedReport);
            Check(savedA && refused && reportB.Dirty && onDisk.Contains("EDIT_A_1183") && !onDisk.Contains("EDIT_B_1183"),
                "a report window's ordinary save is refused when another window saved the file since, and keeps its edits unsaved");
            string reportRules = Restrict(sharedReport);
            await reportA.LearningReport.AppendAsync("<p>EDIT_A_1184</p>", "Edit A again", "TUnpaired", 0);
            Check(await reportA.SaveReportFileAsync(sharedReport, 1) && Dacl(sharedReport) == reportRules && File.ReadAllText(sharedReport).Contains("EDIT_A_1184"),
                "the window that saved last saves again, and the report keeps its protected access rules: " + Dacl(sharedReport));
            // R5: exports keep their access rules too when they replace a file
            var exportNotebook = typeof(frmReportWebView).GetMethod("ExportNotebookFileAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            foreach (string shape in Shapes)
            {
                foreach ((int index, string extension) in new[] { (2, ".docx"), (3, ".pdf") })
                {
                    string exported = Path.Combine(folder, "Restricted export " + shape + extension);
                    await reportA.SaveReportFileAsync(exported, index);
                    string exportRules = Restrict(exported, shape);
                    await reportA.SaveReportFileAsync(exported, index);
                    Check(Dacl(exported) == exportRules, "a " + extension + " export keeps its " + shape + " access rules when it is exported again: " + Dacl(exported)
                        + (Dacl(exported) == exportRules ? "" : " (before the second export: " + exportRules + ")"));
                }
                string notebook = Path.Combine(folder, "Restricted export " + shape + ".ipynb");
                await (Task)exportNotebook.Invoke(reportA, new object[] { notebook })!;
                string notebookRules = Restrict(notebook, shape);
                await (Task)exportNotebook.Invoke(reportA, new object[] { notebook })!;
                Check(Dacl(notebook) == notebookRules, "a notebook export keeps its " + shape + " access rules when it is exported again: " + Dacl(notebook));
            }
        }
        finally { CloseTestDocument(reportA); CloseTestDocument(reportB); }
        // D2: a report of 1,001 sections, more than an earlier version could open again, saves and opens again whole
        string largeReport = Path.Combine(folder, "Large report.html");
        var large = (frmReportWebView)main.CreateReport();
        var reopened = (frmReportWebView)main.CreateReport();
        try
        {
            for (int section = 1; section <= 1001; section++)
                await large.LearningReport.AppendAsync($"<p>SECTION_{section}</p>", $"Section {section}", "TUnpaired", 0);
            Check(await large.SaveReportFileAsync(largeReport, 1), "a report of 1,001 sections saves");
            await reopened.LoadHtmlAsync(largeReport, false);
            int sections = (await reopened.LearningReport.CallAsync("snapshot")).GetProperty("entries").GetArrayLength();
            Check(sections == 1001 && File.ReadAllText(largeReport).Contains("SECTION_1001"), "a report of 1,001 sections opens again with every section: " + sections);
        }
        finally { CloseTestDocument(large); CloseTestDocument(reopened); }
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
        // R5 through the window's own save: a workbook with access rules of its own is saved again, and keeps them
        foreach (string shape in Shapes)
        {
            string file = Path.Combine(folder, "Restricted window save " + shape + ".xlsx");
            var grid = (frmSpreadsheetGear)main.CreateGrid();
            var save = typeof(frmSpreadsheetGear).GetMethod("SaveWorkbookAs", Members)!;
            WithWorksheet((WorkbookView)Field(grid, "workbookView"), s => { s.Cells["A1"].Value = 1; return true; });
            save.Invoke(grid, [file]);
            string rules = Restrict(file, shape);
            WithWorksheet((WorkbookView)Field(grid, "workbookView"), s => { s.Cells["A1"].Value = 2; return true; });
            bool saved = (bool)save.Invoke(grid, [file])!;
            var result = Factory.GetWorkbook(file);
            Check(saved && result.Worksheets[0].Cells["A1"].Text == "2" && Dacl(file) == rules,
                "the window saves a workbook with " + shape + " access rules of its own again, and the rules are kept: " + Dacl(file));
            result.Close();
            CloseTestDocument(grid);
        }
        // R5, the denial case (Codex's review): a file that Windows does not let you delete. Where the folder lets you delete its files, a
        // save still replaces it and keeps its rules. Where it does not, as an administrator may set up a shared drive, the save is refused
        // before anything is written, with a message to use Save As: the file and its rules are unchanged, nothing is left beside it, and
        // the window keeps its changes. Nothing is written over the file in place, which could leave neither version whole.
        var you = WindowsIdentity.GetCurrent().User!;
        foreach (bool deleteAllowed in new[] { true, false })
        {
            string place = Directory.CreateDirectory(Path.Combine(folder, deleteAllowed ? "Delete allowed" : "No delete")).FullName;
            string where = deleteAllowed ? " in a folder that lets you delete its files" : " in a folder that does not let you delete its files";
            void Allow(FileSystemRights rights)
            {
                var rules = new DirectorySecurity();
                rules.SetAccessRuleProtection(true, false);
                rules.AddAccessRule(new FileSystemAccessRule(you, rights, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None, AccessControlType.Allow));
                new DirectoryInfo(place).SetAccessControl(rules);
            }
            Allow(deleteAllowed ? FileSystemRights.FullControl : FileSystemRights.Modify | FileSystemRights.Synchronize);
            string script = Path.Combine(place, "Undeletable script.vb");
            File.WriteAllText(script, "' old");
            string scriptRules = Restrict(script, "undeletable");
            string refusal = null;
            try { DocumentWrite.Save(script, temp => File.WriteAllText(temp, "' new")); }
            catch (DocumentNotReplaceableException ex) { refusal = ex.Message; }
            bool clean = !Directory.EnumerateFiles(place, ".statsdirect-*").Any();
            Check(deleteAllowed ? refusal == null && File.ReadAllText(script) == "' new" && Dacl(script) == scriptRules && clean
                : refusal?.Contains("Use Save As") == true && File.ReadAllText(script) == "' old" && Dacl(script) == scriptRules && clean,
                (deleteAllowed ? "a script that you may not delete is saved over" + where + ", and keeps its rules"
                    : "a save over a script that you may not delete is refused" + where + ", saying to use Save As; the script, its rules and the folder are unchanged") + ": " + Dacl(script));
            string undeletableBook = Path.Combine(place, "Undeletable workbook.xlsx");
            var grid = (frmSpreadsheetGear)main.CreateGrid();
            WithWorksheet((WorkbookView)Field(grid, "workbookView"), s => { s.Cells["A1"].Value = 1; return true; });
            typeof(frmSpreadsheetGear).GetMethod("SaveWorkbookAs", Members)!.Invoke(grid, [undeletableBook]);
            string bookRules = Restrict(undeletableBook, "undeletable");
            byte[] saved = File.ReadAllBytes(undeletableBook);
            WithWorksheet((WorkbookView)Field(grid, "workbookView"), s => { s.Cells["A1"].Value = 2; return true; });
            typeof(frmSpreadsheetGear).GetMethod("MarkWorkbookEdited", Members)!.Invoke(grid, null);
            int errorsBefore = errors;
            bool active = main.ActiveMdiChild == grid && grid.Dirty;
            answer.Start(); // answers the message that the file was not saved
            typeof(frmMain).GetMethod("saveToolStripButton_Click", Members)!.Invoke(main, [null, EventArgs.Empty]);
            answer.Stop();
            clean = !Directory.EnumerateFiles(place, ".statsdirect-*").Any();
            if (deleteAllowed)
            {
                var result = Factory.GetWorkbook(undeletableBook);
                Check(active && errors == errorsBefore && !grid.Dirty && result.Worksheets[0].Cells["A1"].Text == "2" && Dacl(undeletableBook) == bookRules && clean,
                    "Save writes a workbook that you may not delete" + where + ", and it keeps its rules: " + Dacl(undeletableBook));
                result.Close();
            }
            else
                Check(active && errors == errorsBefore + 1 && lastMessage.Contains("The file was not saved.") && lastMessage.Contains("Use Save As") && grid.Dirty
                    && File.ReadAllBytes(undeletableBook).SequenceEqual(saved) && Dacl(undeletableBook) == bookRules && clean,
                    "Save refuses a workbook that you may not delete" + where + ", saying to use Save As; the workbook, its rules and the folder are unchanged, and the window keeps its changes: " + lastMessage);
            CloseTestDocument(grid);
            Allow(FileSystemRights.FullControl); // so that the test's folder can be removed
        }
        await CheckSharedFolderSaves(main, folder);
        await CheckNamesTakenMeanwhile(main, folder, there: false);
        await CheckNamesTakenMeanwhile(main, folder, there: true);
        await CheckOneSaveAtATime(main, folder);
        await CheckNotebookOpensAgain(main, folder);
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

    // A folder whose files you may change but not who may open them, as an administrator may set up a shared drive: there a file's owner may
    // not change its permissions either (OWNER RIGHTS). Windows cannot give a file's new version the same rules there, and need not, as both
    // have their folder's. Every kind of document is saved over there. tests/SaveLocations tests the save code alone, also on a real
    // share and on real FAT32 and exFAT disks.
    private static async Task CheckSharedFolderSaves(frmMain main, string folder)
    {
        const string where = " in a folder that does not let you change permissions";
        string shared = Directory.CreateDirectory(Path.Combine(folder, "Shared drive")).FullName;
        var you = WindowsIdentity.GetCurrent().User!;
        void Share(FileSystemRights rights, params SecurityIdentifier[] people)
        {
            var rules = new DirectorySecurity();
            rules.SetAccessRuleProtection(true, false);
            rules.AddAccessRule(new FileSystemAccessRule(you, FileSystemRights.FullControl, AccessControlType.Allow));
            foreach (SecurityIdentifier who in people)
                rules.AddAccessRule(new FileSystemAccessRule(who, rights, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.InheritOnly, AccessControlType.Allow));
            new DirectoryInfo(shared).SetAccessControl(rules);
        }
        Share(FileSystemRights.Modify | FileSystemRights.Synchronize, you, new SecurityIdentifier("S-1-3-4"));
        bool Clean(string place) => !Directory.EnumerateFiles(place, "*statsdirect-*").Any();
        var report = (frmReportWebView)main.CreateReport();
        try
        {
            var exportNotebook = typeof(frmReportWebView).GetMethod("ExportNotebookFileAsync", Members)!;
            foreach ((int index, string extension) in new[] { (1, ".html"), (2, ".docx"), (3, ".pdf"), (0, ".ipynb") })
            {
                string file = Path.Combine(shared, "Report" + extension), refusal = null;
                async Task Save()
                {
                    if (index == 0) await (Task)exportNotebook.Invoke(report, new object[] { file })!;
                    else if (!await report.SaveReportFileAsync(file, index) && index == 1) refusal = "not saved"; // false for an export, by design
                }
                await Save();
                string rules = Dacl(file);
                byte[] first = File.ReadAllBytes(file);
                await report.LearningReport.AppendAsync("<p>SHARED " + extension + "</p>", "Edit", "TUnpaired", 0);
                try { await Save(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { refusal = ex.Message; }
                Check(refusal == null && !File.ReadAllBytes(file).SequenceEqual(first) && Dacl(file) == rules && Clean(shared),
                    "a " + extension + " report is saved over" + where + ": " + (refusal ?? Dacl(file)));
            }
        }
        finally { CloseTestDocument(report); }

        string book = Path.Combine(shared, "Workbook.xlsx");
        var grid = (frmSpreadsheetGear)main.CreateGrid();
        var saveAs = typeof(frmSpreadsheetGear).GetMethod("SaveWorkbookAs", Members)!;
        WithWorksheet((WorkbookView)Field(grid, "workbookView"), s => { s.Cells["A1"].Value = 1; return true; });
        bool saved = (bool)saveAs.Invoke(grid, [book])!;
        WithWorksheet((WorkbookView)Field(grid, "workbookView"), s => { s.Cells["A1"].Value = 2; return true; });
        saved &= (bool)saveAs.Invoke(grid, [book])!;
        var result = Factory.GetWorkbook(book);
        Check(saved && result.Worksheets[0].Cells["A1"].Text == "2" && Clean(shared), "a workbook is saved over" + where);
        result.Close();
        CloseTestDocument(grid);

        // A script and the worksheet data that it reads, saved by its window: in the shared folder, and, in an ordinary one, over data
        // restricted to their owner, which stay restricted.
        var write = typeof(frmScript).GetMethod("WriteRScript", Members)!;
        foreach (string restricted in new[] { null, "protected", "mixed" })
        {
            string place = restricted == null ? shared : Directory.CreateDirectory(Path.Combine(folder, "Restricted data " + restricted)).FullName;
            string import = Directory.CreateDirectory(Path.Combine(folder, "Import " + (restricted ?? "shared"))).FullName, own = Path.Combine(import, "worksheet-data.csv");
            string script = Path.Combine(place, "With data.R"), data = frmScript.DataFileBeside(script), source = "d <- read.csv(\"" + own.Replace('\\', '/') + "\")\n";
            var window = (frmScript)main.CreateScriptWindow();
            window.WorksheetImportFolder = import;
            File.WriteAllText(own, "a\n1\n");
            write.Invoke(window, [script, source, false]);
            string rules = restricted == null ? Dacl(data) : Restrict(data, restricted);
            File.WriteAllText(own, "a\n2\n");
            typeof(frmScript).GetField("ownDataHash", Members)!.SetValue(window, null); // the window's data are different now
            string refusal = null;
            try { write.Invoke(window, [script, source + "summary(d)\n", true]); }
            catch (System.Reflection.TargetInvocationException ex) { refusal = ex.InnerException!.Message; }
            Check(refusal == null && File.ReadAllText(data) == "a\n2\n" && File.ReadAllText(script).Contains("summary(d)") && Dacl(data) == rules && Clean(place),
                (restricted == null ? "a script and its worksheet data are saved over" + where : "a script is saved over with its worksheet data, which keep their " + restricted + " access rules")
                + ": " + (refusal ?? Dacl(data)));
            CloseTestDocument(window);
        }
        Share(FileSystemRights.FullControl, you); // so that the test's folder can be removed
    }

    // Another copy of StatsDirect is putting its version of a file in place until this is disposed (DocumentWrite.Alone).
    private sealed class SavingElsewhere : IDisposable
    {
        private readonly ManualResetEventSlim holding = new(), finished = new();
        private readonly Thread other;
        internal SavingElsewhere(string file)
        {
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(file).ToUpperInvariant())));
            other = new Thread(() =>
            {
                using var turn = new Mutex(false, @"Local\StatsDirect-Save-" + key);
                turn.WaitOne();
                holding.Set();
                finished.Wait();
                turn.ReleaseMutex();
            }) { IsBackground = true };
            other.Start();
            holding.Wait();
        }
        public void Dispose() { finished.Set(); other.Join(); }
    }

    // Two copies of StatsDirect save over the same file at the same moment: each would find the version that it is to replace, so the one
    // that comes second is refused, with nothing changed and nothing left beside the file, and can save again. tests/SaveLocations lets
    // two saves race.
    private static async Task CheckOneSaveAtATime(frmMain main, string folder)
    {
        string place = Directory.CreateDirectory(Path.Combine(folder, "Saved twice at once")).FullName, refusal = null;
        bool Refused() => refusal?.Contains("Another window is saving this file") == true && !Directory.EnumerateFiles(place, "*statsdirect-*").Any();
        const string outcome = " is refused while another copy of StatsDirect saves there, and is saved afterwards: ";

        var report = (frmReportWebView)main.CreateReport();
        try
        {
            await report.LearningReport.AppendAsync("<p>OURS</p>", "Edit", "TUnpaired", 0);
            var exportNotebook = typeof(frmReportWebView).GetMethod("ExportNotebookFileAsync", Members)!;
            string notebook = Path.Combine(place, "Report.ipynb");
            File.WriteAllText(notebook, "before");
            using (new SavingElsewhere(notebook))
                try { await (Task)exportNotebook.Invoke(report, [notebook])!; }
                catch (IOException ex) { refusal = ex.Message; }
            bool kept = Refused() && File.ReadAllText(notebook) == "before";
            await (Task)exportNotebook.Invoke(report, [notebook])!;
            Check(kept && File.ReadAllText(notebook).Contains("OURS"), "a notebook" + outcome + refusal);
        }
        finally { CloseTestDocument(report); }

        var write = typeof(frmScript).GetMethod("WriteRScript", Members)!;
        string import = Directory.CreateDirectory(Path.Combine(folder, "Import for two saves")).FullName, own = Path.Combine(import, "worksheet-data.csv");
        foreach (string held in new[] { "a script", "a script with worksheet data", "the worksheet data of a script" })
        {
            bool withData = held != "a script";
            string script = Path.Combine(place, held + ".R"), data = frmScript.DataFileBeside(script);
            string source = withData ? "d <- read.csv(\"" + own.Replace('\\', '/') + "\")\n" : "1 + 1\n";
            var window = (frmScript)main.CreateScriptWindow();
            window.WorksheetImportFolder = import;
            File.WriteAllText(own, "a\n1\n");
            write.Invoke(window, [script, source, false]);
            string before = File.ReadAllText(script);
            File.WriteAllText(own, "a\n2\n");
            typeof(frmScript).GetField("ownDataHash", Members)!.SetValue(window, null); // the window's data are different now
            refusal = null;
            using (new SavingElsewhere(held.StartsWith("the ") ? data : script))
                try { write.Invoke(window, [script, source + "2 + 2\n", true]); }
                catch (System.Reflection.TargetInvocationException ex) { refusal = ex.InnerException!.Message; }
            bool kept = Refused() && File.ReadAllText(script) == before && (!withData || File.ReadAllText(data) == "a\n1\n");
            write.Invoke(window, [script, source + "2 + 2\n", true]);
            Check(kept && File.ReadAllText(script).Contains("2 + 2") && (!withData || File.ReadAllText(data) == "a\n2\n"), held + outcome + refusal);
            CloseTestDocument(window);
        }
    }

    // A notebook that StatsDirect could not open again is not saved, so that it never takes the place of one that opens. An opened notebook
    // has a worksheet for each of its different inputs, and 1,000 at most.
    private static async Task CheckNotebookOpensAgain(frmMain main, string folder)
    {
        string place = Directory.CreateDirectory(Path.Combine(folder, "Notebooks that open")).FullName, there = Path.Combine(place, "There.ipynb");
        string Opening(string file)
        {
            try { StatsDirect.UI.WebReports.ReportNotebookImport.Read(File.ReadAllText(file), "Again"); return "it opens"; }
            catch (InvalidOperationException ex) { return ex.Message; }
        }
        var report = (frmReportWebView)main.CreateReport();
        try
        {
            var exportNotebook = typeof(frmReportWebView).GetMethod("ExportNotebookFileAsync", Members)!;
            await report.LearningReport.AppendAsync("<p>FIRST</p>", "First", "TUnpaired", 0);
            await (Task)exportNotebook.Invoke(report, [there])!;
            byte[] before = File.ReadAllBytes(there);
            string record = JsonSerializer.Serialize(new
            {
                version = 1, operation = "Many inputs", parameters = new { },
                inputs = Enumerable.Range(0, 1001).Select(i => new { name = "Input " + i, kind = "entered", columns = new[] { new { title = "Values", values = new[] { i, 1, 2 } } } })
            });
            await report.LearningReport.AppendAsync("<p>MANY</p>", "Many", "Many inputs", 0, record);
            foreach (string file in new[] { there, Path.Combine(place, "New.ipynb") })
            {
                string refusal = null;
                try { await (Task)exportNotebook.Invoke(report, [file])!; }
                catch (InvalidOperationException ex) { refusal = ex.Message; }
                Check(refusal == "No notebook was saved, because StatsDirect could not open it again (the notebook needs more than 1,000 worksheets). Try exporting fewer analyses together."
                    && (file == there ? File.ReadAllBytes(file).SequenceEqual(before) && Opening(file) == "it opens" : !File.Exists(file)) && !Directory.EnumerateFiles(place, "*statsdirect-*").Any(),
                    "a notebook that StatsDirect could not open again is not saved " + (file == there ? "over one that opens" : "under a new name") + ": "
                    + (refusal ?? "it was saved, and opening it says: " + Opening(file)));
            }
        }
        finally { CloseTestDocument(report); }
    }

    private sealed class Meanwhile(Action act) : IProgressBar
    {
        private bool done;
        public void Dispose() { }
        public void Finish() { }
        public bool Update(double fractionComplete) { if (!done) { done = true; act(); } return false; }
    }

    // Someone else saves under the name chosen here, after it was chosen and before StatsDirect has written its own file there: a file
    // under a new name, or another version of the file that is `there` already and was to be replaced. Theirs is kept and the save is
    // refused. tests/SaveLocations checks the save code alone, also on a share and on FAT32 and exFAT.
    private static async Task CheckNamesTakenMeanwhile(frmMain main, string folder, bool there)
    {
        string place = Directory.CreateDirectory(Path.Combine(folder, there ? "Files changed" : "Names taken")).FullName;
        string reason = there ? "that file changed while it was being saved" : "appeared while it was being saved";
        string theirs = there ? "a file that changes while it is replaced by " : "a file that appears under the new name of ";
        void Before(string file) { if (there) File.WriteAllText(file, "before"); }
        bool Kept(string file, string refusal) => refusal?.Contains(reason) == true && File.ReadAllText(file) == "theirs"
            && !Directory.EnumerateFiles(place, "*statsdirect-*").Any();

        var report = (frmReportWebView)main.CreateReport();
        try
        {
            await report.LearningReport.AppendAsync("<p>OURS</p>", "Edit", "TUnpaired", 0);
            var exportNotebook = typeof(frmReportWebView).GetMethod("ExportNotebookFileAsync", Members)!;
            foreach ((int index, string extension) in new[] { (1, ".html"), (2, ".docx"), (3, ".pdf"), (0, ".ipynb") })
            {
                string file = Path.Combine(place, "Taken" + extension), refusal = null;
                Before(file);
                Task save = index == 0 ? (Task)exportNotebook.Invoke(report, [file])! : report.SaveReportFileAsync(file, index);
                File.WriteAllText(file, "theirs");
                try { await save; }
                catch (IOException ex) { refusal = ex.Message; }
                Check(Kept(file, refusal) && report.Dirty, theirs + "a " + extension + " report is kept, and the report stays unsaved: " + refusal);
            }
            string again = Path.Combine(place, "Taken.html");
            Check(await report.SaveReportFileAsync(again, 1) && File.ReadAllText(again).Contains("OURS"), "saved again under that name, as the user then chooses, the report replaces the file");
        }
        finally { CloseTestDocument(report); }

        // A workbook is written in one go, so the other person is a thread that saves as soon as StatsDirect's staged file is there. When
        // StatsDirect was quicker, nothing is learned, and it is tried again.
        var grid = (frmSpreadsheetGear)main.CreateGrid();
        var saveAs = typeof(frmSpreadsheetGear).GetMethod("SaveWorkbookAs", Members)!;
        string book = null, bookRefusal = null;
        bool theirsFirst = false;
        for (int attempt = 0; attempt < 20 && !theirsFirst; attempt++)
        {
            string name = book = Path.Combine(place, "Taken " + attempt + ".xlsx");
            Before(name);
            WithWorksheet((WorkbookView)Field(grid, "workbookView"), s => { s.Cells["A1"].Value = attempt; return true; });
            bookRefusal = null;
            using var done = new CancellationTokenSource();
            var other = Task.Run(() =>
            {
                while (!done.IsCancellationRequested && !Directory.EnumerateFiles(place, ".statsdirect-*").Any()) { }
                try { using var writer = new StreamWriter(new FileStream(name, there ? FileMode.Truncate : FileMode.CreateNew)); writer.Write("theirs"); return true; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
            });
            try { saveAs.Invoke(grid, [book]); }
            catch (System.Reflection.TargetInvocationException ex) { bookRefusal = ex.InnerException!.Message; }
            done.Cancel();
            theirsFirst = await other && (!there || bookRefusal?.Contains(reason) == true);
        }
        Check(theirsFirst && Kept(book, bookRefusal) && grid.Dirty, theirs + "a workbook is kept, and the workbook stays unsaved: " + bookRefusal);
        CloseTestDocument(grid);

        string table = Path.Combine(place, "Taken.csv"), tableRefusal = null;
        var frame = new DataFrame();
        frame.Variables.Add(new StringVariable(["1", "2"], "Ours"));
        Before(table);
        try { ImportExport.WriteWorksheet(table, frame, new Meanwhile(() => File.WriteAllText(table, "theirs"))); }
        catch (IOException ex) { tableRefusal = ex.Message; }
        Check(Kept(table, tableRefusal), theirs + "a CSV export is kept: " + tableRefusal);

        string import = Directory.CreateDirectory(Path.Combine(folder, "Import taken" + (there ? " again" : ""))).FullName, own = Path.Combine(import, "worksheet-data.csv");
        string script = Path.Combine(place, "Taken.R"), data = frmScript.DataFileBeside(script), scriptRefusal = null;
        File.WriteAllText(own, "a\n1\n");
        File.WriteAllText(data, "someone else's data");
        Before(script);
        var window = (frmScript)main.CreateScriptWindow();
        window.WorksheetImportFolder = import;
        window.ReplaceDataConfirmer = _ => { File.WriteAllText(script, "theirs"); return true; };
        try { typeof(frmScript).GetMethod("WriteRScript", Members)!.Invoke(window, [script, "d <- read.csv(\"" + own.Replace('\\', '/') + "\")\n", false]); }
        catch (System.Reflection.TargetInvocationException ex) { scriptRefusal = ex.InnerException!.Message; }
        Check(Kept(script, scriptRefusal) && File.ReadAllText(data) == "someone else's data",
            theirs + "a script, while StatsDirect asks about its data, is kept, and so is the data file beside it: " + scriptRefusal);
        CloseTestDocument(window);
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

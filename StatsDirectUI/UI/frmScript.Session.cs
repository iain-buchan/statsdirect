using StatsDirect.R.Interactive;
using StatsDirect.Utilities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StatsDirect.UI;

// Saving and opening an R session (RSessionFile; Iain's accepted design of 20 December 2026).  A session file holds the Script, what
// the Console showed with its charts, R's variables and the worksheet data the Script reads.  Opening one shows all of it again in a
// fresh R and runs nothing.  An unsaved session stays temporary, as before: closing the window asks about it only when it holds work
// of the user's own.
public partial class frmScript
{
    internal const string SessionFolderPrefix = "StatsDirect-r-session-";
    private const string BusyR = "R is busy or is waiting for an answer. Finish or stop that command first.";

    // The session file this window was opened from or last saved to
    private string sessionFile;
    // Since the session was opened or saved, the user has changed the Script (typing in the Console adds to it) or run AI Assist code
    private bool sessionChanged;
    // AI Assist code has run since then: work of the user's own that saving the Script as an R file does not keep
    private bool aiRanSinceSessionSave;
    // The session file holds R variables; and it holds some that this window's R does not, because the session was opened without
    // them or they could not be loaded.  Such a file is not replaced unasked (SaveSessionAsync).
    private bool sessionFileHasVariables, sessionVariablesLeftInFile;
    private ToolStripMenuItem saveSessionItem, saveSessionAsItem;

    /// <summary>The window was opened on code an assistant wrote (an AI suggestion to review): running it is work of the user's own,
    /// as running AI Assist code in an open window is, where running a script StatsDirect itself wrote is not.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool AIWrittenScript { private get; set; }

    // The window's document is the file its title shows: the session, or an R file.  Save saves that one.
    private bool SessionIsDocument => sessionFile != null && Path != null && SameFile(Path, sessionFile);

    private Task<bool> SaveDocumentAsync() => SessionIsDocument ? SaveSessionAsync(false) : SaveInteractiveAsync(false);

    // File > Save R Session and Save R Session As, after Save As in the main window's File menu, for an R window only
    private void AddSessionMenuItems()
    {
        saveSessionItem = new ToolStripMenuItem("Save &R Session") { Name = "SaveRSessionToolStripMenuItem", MergeAction = MergeAction.Insert, MergeIndex = 6, Visible = false };
        saveSessionAsItem = new ToolStripMenuItem("Save R Session As...") { Name = "SaveRSessionAsToolStripMenuItem", MergeAction = MergeAction.Insert, MergeIndex = 7, Visible = false };
        saveSessionItem.Click += (_, _) => { if (IsInteractiveR) _ = GuardInteractiveAsync(async () => await SaveSessionAsync(false)); };
        saveSessionAsItem.Click += (_, _) => { if (IsInteractiveR) _ = GuardInteractiveAsync(async () => await SaveSessionAsync(true)); };
        FileToolStripMenuItem.DropDownItems.Add(saveSessionItem);
        FileToolStripMenuItem.DropDownItems.Add(saveSessionAsItem);
    }

    // The file Save R Session saves to, from the user, or null when they cancel.  The checks answer in the user's place.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<string, string> RSessionFileChooser { private get; set; }
    private string ChooseSessionFile(string current, bool leavesVariables)
    {
        if (RSessionFileChooser != null) return RSessionFileChooser(current);
        using var dialog = new SaveFileDialog
        {
            Title = leavesVariables ? "Save R session (this R does not hold the saved file's variables)" : "Save R session", Filter = RSessionFile.Filter + "|All files (*.*)|*.*", DefaultExt = RSessionFile.Extension.TrimStart('.'), AddExtension = true,
            FileName = current ?? System.IO.Path.ChangeExtension(ScriptFileName(Text), RSessionFile.Extension)
        };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
    }

    private static string RPath(string path) => WorksheetRImport.QuoteR(path.Replace('\\', '/'));

    /// <summary>
    /// Saves the session to its file, or to one the user chooses.  R must be idle at its prompt, or not running, in which case the
    /// session is saved without variables; a busy R is not interrupted and nothing is written.  The file is written beside its
    /// destination and put in place whole (DocumentWrite), and its hash is remembered, so that this StatsDirect opens it again without
    /// asking about its variables.  A session file whose variables this window's R does not hold (it was opened without them, they
    /// could not be loaded, or R is no longer running) is not replaced unasked: the user chooses the name, and Windows asks before a
    /// file is replaced.  True when the session is saved and nothing has changed since.
    /// </summary>
    internal async Task<bool> SaveSessionAsync(bool choose)
    {
        if (savingInteractive) return false;
        savingInteractive = true;
        string stage = null;
        try
        {
            var console = InteractiveConsole;
            string source = await console.GetScriptAsync();
            var session = console.Session;
            bool running = session != null && console.NativeState != "stopped";
            if (running && console.NativeState != "ready") throw new InvalidOperationException(BusyR);
            string destination = sessionFile;
            bool leavesVariables = destination != null && (sessionVariablesLeftInFile || sessionFileHasVariables && !(running && session.PersistentWorkspace));
            if (choose || destination == null || leavesVariables)
            {
                destination = ChooseSessionFile(destination, leavesVariables);
                if (destination == null) return false;
            }
            destination = System.IO.Path.GetFullPath(destination);
            var chosen = new ChosenName(destination);
            stage = TemporaryWorkspace.Create(SessionFolderPrefix);

            // The Script as Save writes it, with a copy of the worksheet data it reads beside it.  In the file the Script names that
            // copy by its bare name: each computer keeps the data in a place of its own, and puts the real path in on opening.
            string scriptFile = System.IO.Path.Combine(stage, RSessionFile.ScriptEntry);
            var written = WriteRScript(scriptFile, source, false);
            if (written.Cancelled) return false;
            string script = File.ReadAllText(scriptFile, new UTF8Encoding(false, true));
            if (written.DataFile != null) script = WorksheetRImport.RenameInCode(script, written.DataFile, RSessionFile.DataEntry);

            // R's variables, as R itself saves them, with its version and the packages it has attached, newest first
            string workspace = null, rVersion = Regex.Match(session?.RDescription ?? "", @"\d+\.\d+(\.\d+)?").Value;
            var packages = new List<string>();
            if (running && session.PersistentWorkspace)
            {
                workspace = System.IO.Path.Combine(stage, RSessionFile.WorkspaceEntry);
                string facts = System.IO.Path.Combine(stage, "r.txt");
                string code = "base::local({\n"
                    + "  base::save(list = base::ls(base::globalenv(), all.names = TRUE), file = " + RPath(workspace) + ", envir = base::globalenv(), version = 3)\n"
                    + "  base::writeLines(base::enc2utf8(base::c(base::paste(base::R.version$major, base::R.version$minor, sep = \".\"), base::.packages())), "
                    + RPath(facts) + ", useBytes = TRUE)\n})";
                if (!await session.RunQuietlyAsync(code) || !File.Exists(workspace) || !File.Exists(facts))
                    throw new IOException("R could not save its variables, so the session was not saved.");
                string[] lines = File.ReadAllLines(facts, Encoding.UTF8);
                if (lines.Length > 0) rVersion = lines[0].Trim();
                packages.AddRange(lines.Skip(1).Select(line => line.Trim()));
            }
            if (IsDisposed || Disposing) return false;

            var content = new RSessionFile.Content(System.IO.Path.GetFileNameWithoutExtension(destination), DateTime.UtcNow, "windows",
                typeof(frmScript).Assembly.GetName().Version?.ToString(3) ?? "", rVersion, packages, script, console.SessionEntries(), workspace, written.DataFile);
            // The hash remembered is of the file as written here, before it is put in place
            string hash = null;
            await DocumentWrite.SaveAsync(destination, temporary => Task.Run(() => { RSessionFile.Write(temporary, content); hash = RSessionFile.Hash(temporary); }), chosen);
            RSessionFile.Remember(hash);
            if (IsDisposed || Disposing) return true;

            sessionFile = destination; Path = destination;
            sessionFileHasVariables = workspace != null; sessionVariablesLeftInFile = false;
            aiRanSinceSessionSave = false;
            sessionChanged = console.Script != source;
            if (!sessionChanged) { rtbDoc.Modified = false; Dirty = false; }
            SdApplication.SoleInstance.NoteRecentFile(destination, true);
            string without = workspace != null ? ""
                : !running ? ", without R's variables: R is not running"
                : ", without R's variables: this R runs each command on its own";
            string data = written.DataFile == null && written.Notice != null ? " The worksheet data the Script reads are no longer there, so they are not in it." : "";
            console.ReportNotice("(the R session is saved as " + System.IO.Path.GetFileName(destination) + without + ")" + data);
            return !sessionChanged && !Dirty;
        }
        finally
        {
            savingInteractive = false;
            if (stage != null) TemporaryWorkspace.Release(stage);
        }
    }

    // Whether to load the variables of a session this StatsDirect did not save: Yes loads them, No opens the session without them,
    // Cancel leaves it closed.  The checks answer in the user's place, before the window exists.
    internal static Func<string, DialogResult> SessionVariablesAnswer { private get; set; }
    internal static DialogResult AskToLoadVariables(string path)
    {
        if (SessionVariablesAnswer != null) return SessionVariablesAnswer(path);
        return SdApplication.SoleInstance.AskInDialog("Load this session's R variables?",
            "This R session was not saved by StatsDirect on this computer. Saved R variables can contain code that runs when they are loaded. "
            + "Load them only if you trust where the file came from.",
            "Load Variables", "Open Without Variables", "Cancel", 2);
    }

    /// <summary>
    /// Shows a saved session in this new window: its Script in the editor, reading a copy of its worksheet data that the window
    /// keeps, and then, once R has started, what its Console showed and R's variables.  The folder holds what was read from the file
    /// and goes with the window.
    /// </summary>
    internal void OpenSession(string path, RSessionFile.Content content, string folder, bool loadVariables)
    {
        Disposed += (_, _) => TemporaryWorkspace.Release(folder);
        string scriptFile = System.IO.Path.Combine(folder, RSessionFile.ScriptEntry);
        string script = content.Script;
        // In the file the Script names its data by the entry's bare name; here it reads the window's own copy
        if (content.Data != null) script = WorksheetRImport.RenameInCode(script, RSessionFile.DataEntry, DataFileBeside(scriptFile));
        rtbDoc.Text = AdoptSavedWorksheetData(scriptFile, script);
        rtbDoc.SelectionStart = 0;
        rtbDoc.SelectionLength = 0;
        sessionFile = path; Path = path;
        sessionFileHasVariables = sessionVariablesLeftInFile = content.Workspace != null;
        rtbDoc.Modified = false; Dirty = false;
        cboLanguage.SelectedIndex = 1;
        EnsureRTools();
        sessionChanged = aiRanSinceSessionSave = false;
        PendingSessionRestore = GuardInteractiveAsync(() => RestoreSessionAsync(content, folder, loadVariables));
    }

    /// <summary>Completes when an opened session's Console and variables are back, or could not be brought back; the checks wait on it.</summary>
    internal Task PendingSessionRestore { get; private set; }

    private async Task RestoreSessionAsync(RSessionFile.Content content, string folder, bool loadVariables)
    {
        var console = InteractiveConsole;
        await console.SetModeAsync("console");
        await console.StartAsync();
        if (IsDisposed || Disposing) return;
        var session = console.Session;
        console.ShowSavedSession(content.Console, "Saved R session of "
            + content.SavedUtc.ToLocalTime().ToString("d MMMM yyyy, HH:mm", CultureInfo.CurrentCulture) + ". Nothing was run again.");

        if (!session.PersistentWorkspace)
        {
            if (content.Workspace != null)
                console.ReportNotice("R's variables were not loaded: the interactive console is not available with this R, which runs each command on its own.");
            return;
        }
        // The packages the session had attached, oldest first, as they were; then its variables.  Only a package R has installed is
        // loaded, and the names are those a package can have (RSessionFile.PackageNames).
        string wanted = System.IO.Path.Combine(folder, "packages.txt"), result = System.IO.Path.Combine(folder, "restored.txt");
        File.WriteAllLines(wanted, content.Packages, new UTF8Encoding(false));
        bool load = loadVariables && content.Workspace != null;
        string code = "base::local({\n"
            + "  wanted <- base::readLines(" + RPath(wanted) + ", warn = FALSE)\n"
            + "  missing <- base::character(0)\n"
            + "  for (p in base::rev(wanted)) {\n"
            + "    if (base::paste0(\"package:\", p) %in% base::search()) next\n"
            + "    ok <- base::suppressWarnings(base::suppressPackageStartupMessages(base::tryCatch(\n"
            + "      base::require(p, character.only = TRUE, quietly = TRUE, warn.conflicts = FALSE), error = function(e) FALSE)))\n"
            + "    if (!base::isTRUE(ok)) missing <- base::c(missing, p)\n"
            + "  }\n"
            + "  loaded <- " + (load
                ? "base::tryCatch({ base::load(" + RPath(content.Workspace) + ", envir = base::globalenv()); \"loaded\" }, error = function(e) \"failed\")"
                : "\"none\"") + "\n"
            + "  base::writeLines(base::c(loaded, base::paste(base::R.version$major, base::R.version$minor, sep = \".\"), missing), " + RPath(result) + ")\n"
            + "})";
        bool ran = await session.RunQuietlyAsync(code);
        if (IsDisposed || Disposing) return;
        string[] lines = ran && File.Exists(result) ? File.ReadAllLines(result) : Array.Empty<string>();
        if (lines.Length < 2)
        {
            console.ReportNotice("R could not load the saved session's packages and variables. The Script and the Console's output are as they were saved.");
            return;
        }
        if (lines[0] == "loaded") sessionVariablesLeftInFile = false;
        if (lines[0] == "failed") console.ReportNotice("R could not load the saved variables. The Script and the Console's output are as they were saved.");
        else if (content.Workspace != null && !loadVariables) console.ReportNotice("R's variables were not loaded, as you chose.");
        if (content.RVersion.Length > 0 && lines[1] != content.RVersion)
            console.ReportNotice("This session was saved with R " + content.RVersion + "; this is R " + lines[1] + ".");
        if (lines.Length > 2)
            console.ReportNotice((lines.Length == 3 ? "This package was loaded in the saved session and is not installed here: "
                : "These packages were loaded in the saved session and are not installed here: ") + string.Join(", ", lines.Skip(2)) + ".");
        // Showing a saved session is not work of the user's own
        sessionChanged = aiRanSinceSessionSave = false;
    }

    private enum CloseQuestion { None, Script, Session }

    /// <summary>
    /// What closing the window asks.  A session is asked about only when it holds work of the user's own: a changed Script (typing
    /// in the Console adds to it) or AI Assist code that has run, in this window or as the script the window was opened on.  A window
    /// that only ran a script StatsDirect wrote closes without a question.  A window that shows an R file still asks about that file's unsaved changes, as it always has; when only AI Assist
    /// runs are unsaved, or the window has no file and R has shown something, the question is about the session.
    /// </summary>
    private CloseQuestion QuestionOnClose()
    {
        if (SessionIsDocument) return sessionChanged || Dirty ? CloseQuestion.Session : CloseQuestion.None;
        if (currentFile != null) return Dirty ? CloseQuestion.Script : aiRanSinceSessionSave ? CloseQuestion.Session : CloseQuestion.None;
        if (!Dirty && !aiRanSinceSessionSave) return CloseQuestion.None;
        return InteractiveConsole.HasOutput ? CloseQuestion.Session : CloseQuestion.Script;
    }

    // Save, Don't Save and Cancel, returned as Yes, No and Cancel; the same words on the Mac
    private static DialogResult AskToSaveSession() => SdApplication.SoleInstance.Ask("Save this R session?",
        "The Script, the Console's output and charts, and R's variables are kept only if you save the session.", "Save", "Don't Save", "Cancel");
}

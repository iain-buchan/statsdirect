using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using StatsDirect.Configuration;
using StatsDirect.R;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StatsDirect.UI;

public partial class frmMain
{
    internal const string PropensityMenuItem = "propensityMenuItem";

    /// <summary>
    /// Analysis, Regression and Correlation, Propensity Scores and Regression: a guided analysis of the worksheet in front, in a
    /// tab of its own. It opens no workbook, changes no sheet and takes no variable from the selection: the guide starts empty.
    /// </summary>
    internal void ShowPropensity()
    {
        if (IsDisposed || Disposing) return;
        if (ActiveMdiChild is frmPropensity current) { current.Activate(); return; }
        // A refusal says which of the two things is the matter: an analysis that is still running, or no worksheet in front
        // (a report, a script or nothing at all), in the words that the other analyses use for it.
        bool busy = InOperation || LearningCalculationRunning;
        if (busy || ActiveMdiChild is not frmSpreadsheetGear grid)
        {
            MessageBox.Show(this, busy ? frmPropensity.Busy : frmPropensity.NoWorksheet,
                frmPropensity.Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        OpenPropensityTab(grid);
    }

    private void OpenPropensityTab(frmSpreadsheetGear grid)
    {
        var sheet = grid.workbookView.WithLock(() => grid.workbookView.ActiveWorksheet);
        var existing = MdiChildren.OfType<frmPropensity>().FirstOrDefault(item => item.BoundTo(grid, sheet));
        if (existing != null)
        {
            if (existing.WindowState == FormWindowState.Minimized) existing.WindowState = FormWindowState.Maximized;
            existing.Activate();
            return;
        }
        var guide = new frmPropensity(grid, sheet);
        if (MdiChildren.OfType<frmPropensity>().Any())
            guide.Text += " · " + grid.Text + " / " + grid.workbookView.WithLock(() => sheet.Name);
        SetUpForm(guide);
        guide.Icon = Icon;
    }

    // Use the ordinary selection bar. Unlike the fast path in GetSelection,
    // the existing range must always be confirmed for this particular role.
    internal bool PickPropensityColumns(frmPropensity guide, frmSpreadsheetGear grid, string prompt, bool multiple)
    {
        if (ActiveMdiChild != guide || grid.MdiParent != this || !mnuMain.Enabled ||
            InOperation || LearningCalculationRunning || IsSelecting || IsInputtingData)
            throw new InvalidDataException("Finish the current task and return to this analysis before selecting columns.");

        var app = SdApplication.SoleInstance;
        var previousTopic = app.ActiveHelpTopic;
        var previousUrl = app.ActiveHelpUrl;
        var previousColour = grid.BackColor;
        bool batchEnabled = chkBatchMode.Enabled;
        var escape = new PropensityEscape(this);
        void CancelIfSwitched(object sender, EventArgs e)
        {
            if (IsSelecting && ActiveMdiChild != grid) NoteEndOfSelection(false);
        }
        void CancelIfClosed(object sender, FormClosedEventArgs e)
        {
            if (IsSelecting) NoteEndOfSelection(false);
        }
        try
        {
            grid.Activate();
            if (ActiveMdiChild != grid) throw new InvalidDataException("Return to the original worksheet and try again.");
            mnuMain.Enabled = false;
            chkBatchMode.Enabled = false;
            app.ActiveHelpTopic = frmPropensity.HelpContextId;
            grid.BackColor = SystemColors.Info;
            grid.workbookView.Focus();
            MdiChildActivate += CancelIfSwitched;
            grid.FormClosed += CancelIfClosed;
            guide.FormClosed += CancelIfClosed;
            Application.AddMessageFilter(escape);
            return app.SelectCells(prompt, null, multiple, false, out _) && ActiveMdiChild == grid;
        }
        finally
        {
            Application.RemoveMessageFilter(escape);
            if (previousUrl == null) app.ActiveHelpTopic = previousTopic;
            else app.ActiveHelpUrl = previousUrl;
            MdiChildActivate -= CancelIfSwitched;
            grid.FormClosed -= CancelIfClosed;
            guide.FormClosed -= CancelIfClosed;
            if (!grid.IsDisposed && !grid.Disposing) grid.BackColor = previousColour;
            if (!IsDisposed && !Disposing)
            {
                if (IsSelecting) NoteEndOfSelection(false);
                if (currentPanelType == PanelType.Selection) ShowPanel(PanelType.Default, false);
                chkBatchMode.Enabled = batchEnabled;
                mnuMain.Enabled = true;
                if (!guide.IsDisposed && !guide.Disposing && !grid.IsDisposed && !grid.Disposing) guide.Activate();
            }
        }
    }

    private sealed class PropensityEscape(frmMain owner) : IMessageFilter
    {
        public bool PreFilterMessage(ref Message message)
        {
            const int KeyDown = 0x0100;
            if (message.Msg != KeyDown || (Keys)message.WParam.ToInt32() != Keys.Escape ||
                !owner.IsSelecting || !owner.Enabled || !owner.Contains(Control.FromChildHandle(message.HWnd))) return false;
            owner.NoteEndOfSelection(false);
            return true;
        }
    }
}

internal sealed class frmPropensity : StatsDirectForm
{
    internal const string Caption = PropensityRecord.Title;
    internal const string NoWorksheet = "Please open or select a data workbook first.";
    internal const string Busy = "Please wait for the current analysis to finish, then choose this command again.";
    internal const int HelpContextId = 1408;   // regression_and_correlation/propensity_scores.htm
    internal static string HelpTopic => HelpContextId.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private readonly frmSpreadsheetGear grid;
    private readonly WebView2 browser = new WebReports.DocumentBrowser { Name = "browser", Dock = DockStyle.Fill, AllowExternalDrop = false };
    private readonly Label loading = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = "Opening analysis…" };
    private bool writing, picking, failed, stale, checkQueued;
    private readonly SpreadsheetGear.IWorksheet source;
    private PropensitySheet.Snapshot snapshot;

    internal bool BoundTo(frmSpreadsheetGear workbook, SpreadsheetGear.IWorksheet sheet) =>
        !IsDisposed && !Disposing && grid == workbook && source == sheet;

    internal frmPropensity(frmSpreadsheetGear grid, SpreadsheetGear.IWorksheet source)
    {
        this.grid = grid;
        this.source = source;
        Name = nameof(frmPropensity);
        Text = Caption;
        AutoScaleMode = AutoScaleMode.Dpi;
        Width = 1100;
        Height = 800;
        Controls.Add(browser);
        Controls.Add(loading);
        loading.BringToFront();
        CreateFileMenu();
        Shown += OpenView;
        Activated += TabActivated;
        grid.WorkbookContentsChanged += QueueSourceCheck;
        grid.TextChanged += QueueSourceCheck;
        grid.FormClosed += SourceClosed;
        Disposed += (_, _) =>
        {
            grid.WorkbookContentsChanged -= QueueSourceCheck;
            grid.TextChanged -= QueueSourceCheck;
            grid.FormClosed -= SourceClosed;
        };
    }

    private void CreateFileMenu()
    {
        // The same automatic MDI menu merging as a worksheet and a report. The guide is not a document: its results are kept in
        // the report, so Save and Save As are not offered while this tab is in front. Close and Print are the tab's own.
        var menu = new MenuStrip { Name = "propensityFileMenu", Visible = false };
        var file = new ToolStripMenuItem("&File") { MergeAction = MergeAction.MatchOnly };
        menu.Items.Add(file);
        // The merged menu finishes closing before the print dialog opens or the tab closes.
        ToolStripMenuItem Command(string name, string text, Action action, Keys shortcut = Keys.None) =>
            new(text, null, (_, _) => BeginInvoke(new Action(() => { if (!IsDisposed && !Disposing) action(); })))
            {
                Name = name, MergeAction = MergeAction.Replace, ShortcutKeys = shortcut, Enabled = action != null
            };
        file.DropDownItems.Add(Command("propensitySave", "&Save", null));
        file.DropDownItems.Add(Command("propensitySaveAs", "S&ave As...", null));
        file.DropDownItems.Add(Command("propensityClose", "&Close", Close));
        file.DropDownItems.Add(Command("propensityPrint", "&Print...", Print, Keys.Control | Keys.P));
        Controls.Add(menu);
        MainMenuStrip = menu;
    }

    private void TabActivated(object sender, EventArgs args)
    {
        if (Tag is WindowInformation info) SdApplication.SoleInstance.NoteFormActivated(info);
        QueueSourceCheck(this, EventArgs.Empty);
        TakeKeyboard();
    }

    internal void TakeKeyboard() { if (browser.CoreWebView2 != null && !loading.Visible) browser.Focus(); }

    private void SourceClosed(object sender, FormClosedEventArgs args)
    {
        if (args.CloseReason == CloseReason.MdiFormClosing || IsDisposed || Disposing || !IsHandleCreated) return;
        BeginInvoke(new Action(() => { if (!IsDisposed && !Disposing && !writing) Close(); }));
    }

    // Keep the tab attached to its original sheet, including when a different
    // worksheet or workbook has been active since the last review.
    private void QueueSourceCheck(object sender, EventArgs args)
    {
        if (IsDisposed || Disposing || !IsHandleCreated || stale || checkQueued || writing || picking || snapshot == null) return;
        checkQueued = true;
        BeginInvoke(new Action(() =>
        {
            checkQueued = false;
            if (IsDisposed || Disposing || stale || writing || picking || MdiParent?.ActiveMdiChild != this) return;
            try { CheckSource(); }
            catch (InvalidDataException error) { MarkStale(error.Message); }
        }));
    }

    private void MarkStale(string message)
    {
        stale = true;
        Post(new { type = "stale", message });
    }

    private static string Asset(string file)
    {
        using var stream = typeof(frmPropensity).Assembly.GetManifestResourceStream("Propensity." + file);
        using var reader = new StreamReader(stream ?? throw new IOException("The analysis is incomplete."));
        return reader.ReadToEnd();
    }

    internal static string Page()
    {
        // Only the compiled application resources are executable. Workbook text
        // is sent as a separate JSON message, never interpolated into this page.
        string nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        string policy = "default-src 'none'; base-uri 'none'; form-action 'none'; " +
            $"style-src 'nonce-{nonce}'; script-src 'nonce-{nonce}'; img-src data:";
        string html = Asset("index.html");
        Replace("<!--CSP-->", $"<meta http-equiv=\"Content-Security-Policy\" content=\"{policy}\">");
        Replace("<link rel=\"stylesheet\" href=\"style.css\">", $"<style nonce=\"{nonce}\">" + Asset("style.css") + "</style>");
        foreach (var file in new[] { "engine.js", "app.js" })
            Replace($"<script src=\"{file}\"></script>", $"<script nonce=\"{nonce}\">" + Asset(file) + "</script>");
        return html;

        void Replace(string placeholder, string contents)
        {
            if (!html.Contains(placeholder, StringComparison.Ordinal)) throw new InvalidDataException();
            html = html.Replace(placeholder, contents, StringComparison.Ordinal);
        }
    }

    private async void OpenView(object sender, EventArgs args)
    {
        try
        {
            string html = Page();
            var env = await CoreWebView2Environment.CreateAsync(null, System.IO.Path.Combine(SDConfiguration.LocalDataFolder, "Propensity", "WebView"));
            if (IsDisposed || Disposing) return;
            await browser.EnsureCoreWebView2Async(env);
            if (IsDisposed || Disposing) return;
            var core = browser.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            string encoded = "data:text/html;charset=utf-8;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(html));
            bool Local(string uri) => uri == "about:blank" || uri == encoded;
            bool first = true;
            core.NavigationStarting += (_, e) =>
            {
                if (first && Local(e.Uri)) first = false;
                else e.Cancel = true;
            };
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) =>
                e.Response = env.CreateWebResourceResponse(null, 403, "Offline analysis", "Content-Type: text/plain");
            core.WebMessageReceived += (_, e) => { if (Local(e.Source)) Receive(e); };
            core.ProcessFailed += (_, _) => Failed();
            core.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) Failed();
                else if (e.IsSuccess && !IsDisposed && !Disposing && !failed)
                {
                    loading.Visible = false;
                    // A guide that is still loading leaves the keys with a workbook in front of it or with a tool.
                    if (MdiParent is frmMain { ToolHasKeyboard: false } main && main.ActiveMdiChild == this) browser.Focus();
                }
            };
            core.NavigateToString(html);
        }
        catch (Exception) { Failed(); }
    }

    private void Failed()
    {
        if (IsDisposed || Disposing) return;
        failed = true;
        loading.Text = "The analysis could not run. Close this tab and choose Analysis, Regression and Correlation, Propensity Scores and Regression again. Check the WebView2 runtime if this continues.";
        loading.Visible = true;
        loading.BringToFront();
    }

    private void Post(object message)
    {
        if (IsDisposed || Disposing || failed) return;
        try { browser.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message)); }
        catch (InvalidOperationException) { Failed(); }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != Keys.F1) return base.ProcessCmdKey(ref msg, keyData);
        ShowHelp();
        return true;
    }

    protected override void OnHelpRequested(HelpEventArgs e)
    {
        e.Handled = true;
        ShowHelp();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (writing && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
        base.OnFormClosing(e);
        if (!e.Cancel) SdApplication.SoleInstance.NoteFormClosing(this, e);
    }

    internal override bool SaveContents()
    {
        if (!writing && !stale)
            Post(new { type = "error", message = "Use Design report or Run, then save the report to keep the analysis." });
        return false;
    }
    internal override bool SaveAsContents() => SaveContents();
    internal override void EditCopy() => browser.CoreWebView2?.ExecuteScriptAsync("document.execCommand('copy')");
    internal override void EditCut() => browser.CoreWebView2?.ExecuteScriptAsync("document.execCommand('cut')");
    internal override void EditPaste() => browser.CoreWebView2?.ExecuteScriptAsync("document.execCommand('paste')");
    /// <summary>Prints the step in view. The page's print layout leaves the step bar and the buttons out.</summary>
    internal override void Print() => _ = PrintStep(() => PagePrinting.ShowAsync(browser.CoreWebView2));

    internal async Task PrintStep(Func<Task> showPrintUI)
    {
        if (failed || writing || picking || IsDisposed || Disposing || loading.Visible || stale || snapshot == null ||
            MdiParent?.ActiveMdiChild != this) return;
        // A workbook edit may still be waiting for the queued activation check.
        try { CheckSource(); }
        catch (InvalidDataException error) { MarkStale(error.Message); return; }
        try { await showPrintUI(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            Post(new { type = "error", message = "This step could not be printed. Add a Design report or Run, then print the report." });
        }
    }
    internal override void ShowHelp() => SdApplication.SoleInstance.ShowHelp(this, HelpTopic);
    public override IList<Pane> AvailablePanes => new[] { SelectedPane };
    public override Pane SelectedPane => new(Caption, Tag as WindowInformation, this);
    public override bool SelectPane(Pane pane) { Activate(); return true; }

    private void Receive(CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (IsDisposed || Disposing || failed || writing || picking) return;
        try
        {
            string raw = args.WebMessageAsJson;
            if (raw.Length > 4 * 1024 * 1024) throw new InvalidDataException("This analysis is too large for the report.");
            using var message = JsonDocument.Parse(raw);
            var request = message.RootElement;
            string type = request.GetProperty("type").GetString();
            switch (type)
            {
                case "load":
                    try
                    {
                        snapshot = PropensitySheet.Read(grid, source);
                        stale = false;
                        if (Tag is WindowInformation { TabPage: { } tab })
                            tab.ToolTipText = Caption + " · " + snapshot.book + " / " + snapshot.sheet;
                        Post(snapshot);
                    }
                    catch (Exception error)
                    {
                        MarkStale(error is InvalidDataException ? error.Message : "Cannot read the original worksheet. Check that it is still open.");
                    }
                    break;
                case "help":
                    BeginInvoke(new Action(() => { if (!IsDisposed && !Disposing && MdiParent?.ActiveMdiChild == this) ShowHelp(); }));
                    break;
                case "pick":
                    string role = request.GetProperty("role").GetString();
                    // SelectCells runs a nested event loop. Leave the WebView
                    // callback first and allow just one pending selection.
                    BeginInvoke(new Action(() => PickColumns(role)));
                    picking = true;
                    break;
                case "selection":
                    try { CheckSource(); }
                    catch (InvalidDataException error) { MarkStale(error.Message); return; }
                    // ActiveGrid remembers the last worksheet even after the
                    // guide regains focus. Do not reuse an older range when
                    // the user has just made a selection in a different book.
                    if (SdApplication.SoleInstance.ActiveGrid?.Window is { IsDisposed: false, Disposing: false } last &&
                        last != grid)
                        throw new InvalidDataException("The last selection was in another workbook. Select columns on " +
                            snapshot.sheet + " in " + snapshot.book + ", then return to this tab.");
                    var letters = PropensitySheet.SelectedColumns(grid, source, snapshot);
                    Post(new { type = "selection", letters });
                    break;
                case "editScript":
                case "report":
                    bool editScript = type == "editScript";
                    string html = editScript ? null : request.GetProperty("html").GetString();
                    var spec = request.GetProperty("spec").Clone();
                    if (spec.ValueKind != JsonValueKind.Object || spec.GetRawText().Length > 1024 * 1024 ||
                        (editScript ? !spec.GetProperty("includeEffect").GetBoolean() :
                            string.IsNullOrWhiteSpace(html) || html.Contains('\0') || html.Length > 2 * 1024 * 1024))
                        throw new InvalidDataException("Review the analysis settings and try running again.");
                    // Leave the WebView callback before activating another document.
                    BeginInvoke(new Action(() => OpenResult(html, spec, editScript)));
                    writing = true;
                    break;
                case "close":
                    BeginInvoke(new Action(Close));
                    break;
            }
        }
        catch (InvalidDataException ex) { Post(new { type = "error", message = ex.Message }); }
        catch (Exception) { Post(new { type = "error", message = "Could not read the worksheet or settings. Check them and try again." }); }
    }

    private void PickColumns(string role)
    {
        try
        {
            if (IsDisposed || Disposing || MdiParent is not frmMain main) return;
            string prompt = role switch
            {
                "exposure" => "Select treatment or exposure (1 column)",
                "outcome" => "Select outcome (1 column)",
                "baseline" => "Select baseline variables (1 or more columns)",
                "id" => "Select record ID (1 column)",
                _ => throw new InvalidDataException("Choose the role for the column first.")
            };
            CheckSource();
            if (grid.workbookView.WithLock(() => grid.workbookView.ActiveWorksheet != source))
                throw new InvalidDataException("Activate " + snapshot.sheet + " in " + snapshot.book + " before selecting columns.");
            bool confirmed = main.PickPropensityColumns(this, grid, prompt, role == "baseline");
            if (IsDisposed || Disposing) return;
            CheckSource();
            if (!confirmed) { Post(new { type = "cancelled" }); return; }
            var letters = PropensitySheet.SelectedColumns(grid, source, snapshot);
            if (role != "baseline" && letters.Length != 1)
                throw new InvalidDataException("Select just one visible column with a heading in row 1.");
            Post(new { type = "selection", letters });
        }
        catch (InvalidDataException error)
        {
            if (stale) MarkStale(error.Message);
            else Post(new { type = "error", message = error.Message });
        }
        catch (Exception) { Post(new { type = "error", message = "Could not select columns. Check the worksheet and try again." }); }
        finally { picking = false; }
    }

    private void CheckSource()
    {
        if (!stale && snapshot != null && !IsDisposed && !Disposing && !grid.IsDisposed && !grid.Disposing)
        {
            try
            {
                var current = PropensitySheet.Read(grid, source);
                if (snapshot.book == current.book && snapshot.sheet == current.sheet &&
                    snapshot.columns.Count == current.columns.Count &&
                    snapshot.columns.Zip(current.columns).All(pair =>
                        pair.First.letter == pair.Second.letter && pair.First.name == pair.Second.name &&
                        pair.First.values.SequenceEqual(pair.Second.values))) return;
            }
            catch (InvalidDataException) { stale = true; throw; }
            catch (Exception) { /* Deleted or inaccessible worksheet. */ }
        }
        stale = true;
        throw new InvalidDataException("The worksheet has changed. Reload the data and review your design again.");
    }

    private async void OpenResult(string html, JsonElement spec, bool editScript)
    {
        if (IsDisposed || Disposing) return;
        loading.Text = editScript ? "Preparing the editable R script…" : "Adding the result to the report…";
        loading.Visible = true;
        loading.BringToFront();
        frmScript editor = null;
        frmReportWebView report = null;
        bool created = false;
        try
        {
            CheckSource();
            if (MdiParent is not frmMain main || grid.MdiParent != main || main.ActiveMdiChild != this)
                throw new InvalidDataException("Return to this analysis tab and try again.");
            string record = PropensityRecord.Create(grid, spec, snapshot);
            using var parsed = JsonDocument.Parse(record);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Could not record the analysis settings.");
            if (editScript)
            {
                // Build the script locally from the checked design and the guide's original workbook.
                var script = RScriptWriter.Write(parsed.RootElement, Caption, pointer => PropensityRecord.Read(grid, pointer));
                if (script.DataUnavailable || !script.HasRecipe || string.IsNullOrWhiteSpace(script.Text))
                    throw new InvalidDataException("The R script could not be prepared. Reload the worksheet and review the design again.");
                editor = (frmScript)main.CreateScriptWindow();
                editor.ShowR(script.Text, Caption, HelpTopic, runImmediately: false);
            }
            else
            {
                report = main.ExistingReportDestination as frmReportWebView;
                if (report == null)
                {
                    report = (frmReportWebView)main.CreateReport();
                    created = true;
                }
                await report.AppendPropensityAsync(html, record, CheckSource);
            }
        }
        catch (Exception error)
        {
            writing = false;
            if (editor is { IsDisposed: false, Dirty: false }) editor.Close();
            if (created && report is { IsDisposed: false, Dirty: false } && report.LearningReport.SectionsWithPending == 0)
                report.Close();
            if (IsDisposed || Disposing) return;
            if (grid.IsDisposed || grid.Disposing) { Close(); return; }
            if (MdiParent?.ActiveMdiChild == report) Activate();
            loading.Visible = false;
            if (MdiParent?.ActiveMdiChild == this) browser.Focus();
            if (stale) { MarkStale(error.Message); return; }
            Post(new { type = "error", message = error is InvalidDataException or WebReports.ReportRefusedException
                ? error.Message : editScript ? "Could not open the R script. Check the R editor and try again."
                : "Could not confirm that the result reached the report. Check the report before running again." });
            return;
        }
        writing = false;
        if (IsDisposed || Disposing) return;
        if (grid.IsDisposed || grid.Disposing) { Close(); return; }
        loading.Visible = false;
        if (editScript)
        {
            Post(new { type = "reported", message = "R script opened in a separate tab." });
            return;
        }
        Post(new { type = "reported", message = "Result added to the report." });
        if (report.IsHandleCreated && !report.IsDisposed && !report.Disposing &&
            MdiParent?.ActiveMdiChild == report && !report.LearningReport.Browser.ContainsFocus)
            report.LearningReport.Browser.Focus();
    }
}

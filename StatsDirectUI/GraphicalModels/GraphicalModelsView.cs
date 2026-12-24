using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using StatsDirect.Configuration;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using System.Xml.Linq;

namespace StatsDirect.UI;

public partial class frmMain
{
    private GraphicalModelsView graphicalModels;

    /// <summary>
    /// The diagram editor: one tab among the workbooks, reports and scripts, with the full width of the workspace. It is made at
    /// first use and ends when its tab closes. The command brings the open tab to the front and, as the Graphics menu asks
    /// (<paramref name="withSelection"/>), lists the headings of the columns that are selected in the worksheet. A workbook that
    /// holds a diagram of StatsDirect 5.4.14 to 5.4.16 opens the tab behind itself (<paramref name="inFront"/> false), so that
    /// the workbook stays in view.
    /// </summary>
    internal GraphicalModelsView ShowGraphicalModels(bool inFront = true, bool withSelection = false)
    {
        if (IsDisposed || Disposing) return null;
        // A page that could not run is not shown again: the next use starts a new one.
        if (graphicalModels is { CouldNotRun: true }) graphicalModels.Dispose();
        if (graphicalModels == null)
        {
            Form front = ActiveMdiChild;
            // The editor starts with the worksheet in front or, from a report or a script, with the worksheet that was last in front.
            var follow = front as frmSpreadsheetGear ?? SdApplication.SoleInstance.ActiveGrid?.Window as frmSpreadsheetGear;
            var window = new frmGraphicalModels(this, follow);
            var view = graphicalModels = window.View;
            view.Disposed += (_, _) => { if (graphicalModels == view) graphicalModels = null; };
            bool behind = !inFront && front is { IsDisposed: false, Disposing: false };
            if (behind) DrawingControl.SuspendDrawing(this);
            try
            {
                SetUpForm(window);
                if (behind)
                {
                    // The row of tabs is set before the document returns to the front: set afterwards, it would take the keys from it.
                    if ((front as StatsDirectForm)?.WindowInformation?.TabPage is { } page) EnsureTabSelected(page);
                    front.Activate();
                }
            }
            finally
            {
                if (behind) DrawingControl.ResumeDrawing(this);
            }
            KeepInFront(behind ? front : window);
        }
        else if (inFront)
        {
            graphicalModels.Window.Activate();
            KeepInFront(graphicalModels.Window);
        }
        if (withSelection) graphicalModels.TakeSelection();
        return graphicalModels;
    }

    // A tab that closed a moment ago, such as that of an editor replaced here, has left the document of the tab beside it waiting
    // to come to the front. The wait passes to the document that is meant to be in front now.
    private void KeepInFront(Form document)
    {
        if (mostRecentlySelectedWindow != null) mostRecentlySelectedWindow = document;
    }

    /// <summary>False when the user keeps unsaved diagram edits, so that the main window stays open.</summary>
    internal bool DiagramEditsMayGo() => graphicalModels?.MayClose(true) != false;

    /// <summary>
    /// Opens a causal diagram that was kept as a file of its own, from the File menu, the recent files or a file dropped on the
    /// window: the Graphical Model Designer tab takes it, and asks first when the diagram on screen has unsaved changes.
    /// </summary>
    private bool OpenDiagram(string path)
    {
        string data;
        try { data = GraphicalModelsView.ReadDiagramFile(path); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or
            System.Security.SecurityException or NotSupportedException or ArgumentException)
        {
            GraphicalModelsView.Refused("Could not open '" + path + "' as a causal diagram. " +
                (ex is InvalidDataException ? ex.Message : "Check the file and try again."));
            SdApplication.SoleInstance.NoteRecentFile(path, false);
            return false;
        }
        var editor = ShowGraphicalModels();
        if (editor == null) return false;
        editor.Offer(path, data);
        SdApplication.SoleInstance.NoteRecentFile(path, true);
        return true;
    }

    /// <summary>
    /// Opens the diagram that a picture in a report carries (<see cref="GraphicalReport.Carried"/>): a double-click on the picture, or
    /// Edit diagram in its menu. The report keeps its picture, and Add to report adds the changed diagram as a new item.
    /// </summary>
    internal bool EditDiagram(string diagram, string report)
    {
        try { diagram = GraphicalReport.Carried(diagram); }
        catch (InvalidDataException)
        {
            GraphicalModelsView.Refused("The diagram in " + report + " cannot be edited, because the copy of it in the picture is damaged. " +
                "Open the diagram's own file if you saved one, or draw it again.");
            return false;
        }
        var editor = ShowGraphicalModels();
        if (editor == null) return false;
        editor.Offer(report, diagram, inReport: true);
        return true;
    }
}

/// <summary>The diagram editor's page and its work with the worksheet. It fills the Graphical Model Designer tab.</summary>
internal sealed class GraphicalModelsView : UserControl
{
    internal const string Caption = "Graphical Model Designer";
    private const string HelpTopic = "1407";   // graphics/graphical_models.htm
    private const int FileLimit = 4 * 1024 * 1024;
    private readonly frmMain main;
    private readonly WebView2 browser = new UI.WebReports.DocumentBrowser { Name = "browser", Dock = DockStyle.Fill, AllowExternalDrop = false, TabIndex = 0 };
    private readonly Label loading = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = "Opening the Graphical Model Designer…" };
    private frmSpreadsheetGear grid;
    private GraphicalHeadings.Context context;
    private string bookId = "", revision = "";
    private bool ready, dirty, stale, dialogOpen, reporting, gridClosed, discardAgreed, ending, selectionDue;
    // The diagram files of this session, by the token that the page holds for each: the page never learns where a file is.
    private readonly Dictionary<string, string> diagramFiles = new();
    private (string from, string data, bool inReport)? offered;

    /// <summary>The page could not run. Such an editor is ended, and the next use starts a new one.</summary>
    internal bool CouldNotRun { get; private set; }
    /// <summary>The tab that shows the editor. Each ends with the other.</summary>
    internal frmGraphicalModels Window { get; }

    /// <summary>The question about unsaved diagram edits. A test answers it here, where a message box cannot be answered.</summary>
    internal static Func<IWin32Window, string, bool> Confirm = (owner, text) => MessageBox.Show(owner, text, Caption,
        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    /// <summary>The message that a file could not be opened as a diagram. A test reads it here.</summary>
    internal static Action<string> Refused = text =>
        SdApplication.SoleInstance.MsgboxX(text, MessageBoxButtons.OK, MessageBoxIcon.Error);

    private const string DiagramFilter = "Causal diagram (*.json)|*.json";

    /// <summary>The dialog that names a diagram file to open. Null means cancelled. A test answers it here.</summary>
    internal static Func<IWin32Window, string> ChooseOpenName = owner =>
    {
        using var open = new OpenFileDialog { Title = "Open diagram", Filter = DiagramFilter, RestoreDirectory = true };
        return open.ShowDialog(owner) == DialogResult.OK ? open.FileName : null;
    };

    /// <summary>
    /// The dialog that names the file to save: a diagram ("save") or its picture ("svg"), with the name to suggest, which is a
    /// whole path when the diagram already has a file. Null means cancelled. A test answers it here.
    /// </summary>
    internal static Func<IWin32Window, string, string, string> ChooseSaveName = (owner, kind, suggested) =>
    {
        bool svg = kind == "svg";
        using var save = new SaveFileDialog
        {
            Title = svg ? "Export diagram as SVG" : "Save diagram",
            FileName = Path.GetFileName(suggested),
            Filter = svg ? "SVG picture (*.svg)|*.svg" : DiagramFilter,
            AddExtension = true, DefaultExt = svg ? "svg" : "json", OverwritePrompt = true, RestoreDirectory = true
        };
        // Save As starts in the folder of the diagram's own file.
        if (Path.IsPathRooted(suggested) && Path.GetDirectoryName(suggested) is { Length: > 0 } folder && Directory.Exists(folder))
            save.InitialDirectory = folder;
        return save.ShowDialog(owner) == DialogResult.OK ? save.FileName : null;
    };

    internal GraphicalModelsView(frmMain owner, frmGraphicalModels window, frmSpreadsheetGear follow)
    {
        main = owner;
        Window = window;
        Name = nameof(GraphicalModelsView);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Dock = DockStyle.Fill;
        Controls.Add(loading);
        Controls.Add(browser);
        // The page has the keys as a whole when its tab comes to the front. Left to find a control for itself, the tab would step into
        // the page as the Tab key does, and select the text of its first box, the diagram's title.
        ActiveControl = browser;
        // The worksheet that was in front when the editor was asked for: the editor's own tab then comes to the front in its place.
        if (follow is { IsDisposed: false, Disposing: false }) Follow(follow);
        Load += OpenEditor;
        main.MdiChildActivate += ActiveChildChanged;
    }

    /// <summary>The tab has come to the front: the keys go to the page, and a worksheet change made meanwhile is noticed.</summary>
    internal void CameToFront()
    {
        if (IsDisposed || Disposing) return;
        TakeKeyboard();
        CheckSource();
    }

    internal void TakeKeyboard() { if (!loading.Visible) browser.Focus(); }

    /// <summary>Save, Save As, Undo and Redo from the main window's menus: the page does what its own buttons and keys do.</summary>
    internal void Command(string name)
    {
        if (ready && !CouldNotRun) Post(new { type = "command", name });
    }

    /// <summary>Prints the diagram. The page's print layout leaves the lists and the tools out.</summary>
    internal async void Print()
    {
        if (!ready || CouldNotRun || dialogOpen || IsDisposed || Disposing) return;
        try { await PagePrinting.ShowAsync(browser.CoreWebView2); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            Post(new { type = "notice", message = "The diagram could not be printed. Export SVG gives a picture that other programs print." });
        }
    }

    internal void ShowHelpPage() => SdApplication.SoleInstance.ShowHelp(main, HelpTopic);

    /// <summary>
    /// Asked before unsaved diagram edits would be lost: when the tab closes and, with <paramref name="quitting"/>, when StatsDirect
    /// closes, once every document is ready to close. When StatsDirect closes, an answer of yes holds for a close that takes
    /// more than one step, until the diagram changes again.
    /// </summary>
    internal bool MayClose(bool quitting)
    {
        if (!dirty || CouldNotRun) return true;
        if (quitting && discardAgreed) return true;
        if (!Confirm(main, "Discard your unsaved diagram changes and close? Choose No to return to the diagram and save it."))
        {
            if (!Window.IsDisposed && !Window.Disposing) Window.Activate();
            return false;
        }
        if (quitting) discardAgreed = true;
        return true;
    }

    private static string Asset(string file)
    {
        using var stream = typeof(GraphicalModelsView).Assembly.GetManifestResourceStream("GraphicalModels." + file);
        using var reader = new StreamReader(stream ?? throw new IOException("The diagram editor is incomplete."));
        return reader.ReadToEnd();
    }

    private async void OpenEditor(object sender, EventArgs args)
    {
        try
        {
            string html = Asset("editor.html")
                .Replace("<!--STYLE-->", "<style>" + Asset("editor.css") + "</style>")
                .Replace("<!--GRAPH-->", "<script>" + Asset("graph.js") + "</script>")
                .Replace("<!--EDITOR-->", "<script>" + Asset("editor.js") + "</script>");
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(SDConfiguration.LocalDataFolder, "GraphicalModels", "WebView"));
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
            // NavigateToString has about:blank origin, but some WebView2
            // runtimes present its encoded HTML to NavigationStarting.
            string encoded = "data:text/html;charset=utf-8;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(html));
            bool Local(string address) => address == "about:blank" || address == encoded;
            bool first = true;
            core.NavigationStarting += (_, e) =>
            {
                if (first && Local(e.Uri)) first = false;
                else e.Cancel = true;
            };
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) =>
                e.Response = env.CreateWebResourceResponse(null, 403, "Offline editor", "Content-Type: text/plain");
            core.WebMessageReceived += (_, e) => { if (Local(e.Source)) Receive(e); };
            core.ProcessFailed += (_, _) => Failed();
            core.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) Failed();
                else if (e.IsSuccess && !IsDisposed)
                {
                    loading.Visible = false;
                    // An editor opened behind a workbook leaves the keys with that workbook, and one still loading leaves them with a tool.
                    if (main.ActiveMdiChild == Window && !main.ToolHasKeyboard) browser.Focus();
                }
            };
            core.NavigateToString(html);
        }
        catch (Exception) { Failed(); }
    }

    private void Failed()
    {
        if (IsDisposed || Disposing) return;
        ready = false;
        CouldNotRun = true;
        loading.Text = "The diagram editor could not run. Close this tab and choose Graphics, Graphical Model Designer again. Check the WebView2 runtime if this continues.";
        loading.Visible = true;
        loading.BringToFront();
    }

    private void Post(object message)
    {
        if (IsDisposed || Disposing) return;
        try { browser.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message)); }
        catch (InvalidOperationException) { Failed(); }
    }

    private void Receive(CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (IsDisposed || Disposing) return;
        try
        {
            string raw = args.WebMessageAsJson;
            if (raw.Length > FileLimit * 2) throw new ArgumentException("This diagram is too large to save.");
            using var message = JsonDocument.Parse(raw);
            var request = message.RootElement;
            string type = request.GetProperty("type").GetString();
            if (!ready && type == "ready")
            {
                ready = true;
                SendContext(initial: true, withSelection: selectionDue);
                selectionDue = false;
                SendOffered();
                return;
            }
            if (!ready) return;
            switch (type)
            {
                case "refresh":
                    // Refresh takes the worksheet's selection again, as the Graphical Model Designer command does.
                    SendContext(withSelection: true);
                    break;
                case "headers":
                    SendHeaders(request);
                    break;
                case "check":
                    SendChecked(request);
                    break;
                case "dirty":
                    dirty = request.GetProperty("value").GetBoolean();
                    discardAgreed = false;
                    // The tab's caption says that the diagram has changes that are not saved.
                    if (!Window.IsDisposed && !Window.Disposing) Window.Text = dirty ? Caption + " *" : Caption;
                    break;
                case "help":
                    BeginInvoke(new Action(ShowHelpPage));
                    break;
                case "focus":
                    CheckSource();
                    break;
                case "report":
                    var item = request.Clone();
                    BeginInvoke(new Action(() => AddToReport(item)));
                    break;
                case "open" or "save" or "svg" when !dialogOpen:
                    string data = type == "open" ? null : request.GetProperty("data").GetString();
                    // The token of the diagram's own file, and whether another name is asked for (Save As).
                    string file = type == "save" && request.TryGetProperty("file", out var held) && held.ValueKind == JsonValueKind.String ? held.GetString() : null;
                    bool another = type == "save" && request.TryGetProperty("as", out var asked) && asked.ValueKind == JsonValueKind.True;
                    // Only show a native modal once this WebView callback has returned.
                    BeginInvoke(new Action(() => ChooseFile(type, data, file, another)));
                    break;
            }
        }
        catch (ArgumentException ex) { Post(new { type = "error", message = ex.Message }); }
        catch (Exception) { Post(new { type = "error", message = "Could not complete that request. Refresh the worksheet and try again." }); }
    }

    // The worksheet the editor works with: the one that was last in front. While the editor's own tab, a report or a script is in
    // front, it is the one the editor was following. So working in the editor, adding the diagram to a report or looking at that
    // report does not take the worksheet and its column links away.
    private frmSpreadsheetGear Current
    {
        get
        {
            if (main.ActiveMdiChild is frmSpreadsheetGear active) return active is { IsDisposed: false, Disposing: false } ? active : null;
            return main.ActiveMdiChild != null && !gridClosed && grid is { IsDisposed: false, Disposing: false } ? grid : null;
        }
    }

    // Another window coming to the front is a change only when it brings another worksheet, or this one has changed.
    private void ActiveChildChanged(object sender, EventArgs e) => CheckSource();

    private void FollowedClosed(object sender, FormClosedEventArgs e)
    {
        if (sender != grid) return;
        gridClosed = true;
        SourceChanged(sender, e);
    }

    private void Follow(frmSpreadsheetGear next)
    {
        if (grid == next) return;
        if (grid != null)
        {
            grid.WorkbookContentsChanged -= SourceChanged;
            grid.TextChanged -= SourceChanged;
            grid.workbookView.ActiveTabChanged -= SourceChanged;
            grid.FormClosed -= FollowedClosed;
        }
        grid = next;
        gridClosed = false;
        if (grid != null)
        {
            grid.WorkbookContentsChanged += SourceChanged;
            grid.TextChanged += SourceChanged;
            grid.workbookView.ActiveTabChanged += SourceChanged;
            grid.FormClosed += FollowedClosed;
        }
    }

    private void SourceChanged(object sender, EventArgs e)
    {
        if (!ready || stale || IsDisposed || Disposing || !IsHandleCreated) return;
        stale = true;
        // A paste can raise a series of change notifications under the grid's lock.
        // Wait for completion before touching its sheet collection again.
        BeginInvoke(new Action(ReportChange));
    }

    private void ReportChange()
    {
        if (!stale || !ready || IsDisposed || Disposing) return;
        try { SendContext(); }
        catch (Exception) { Unavailable(); }
    }

    private void CheckSource()
    {
        if (!ready || stale || IsDisposed || Disposing) return;
        try
        {
            if (Current != grid || (grid != null && context?.Matches(GraphicalHeadings.Describe(grid)) != true))
                SourceChanged(this, EventArgs.Empty);
        }
        catch (Exception) { Unavailable(); }
    }

    private void Unavailable()
    {
        context = null;
        stale = false;
        Post(new { type = "stale" });
        Post(new { type = "error", message = "The worksheet is unavailable. Finish editing it and refresh." });
    }

    private void SendContext(bool initial = false, bool withSelection = false, bool onlyNews = false)
    {
        var current = Current;
        var next = current == null ? null : GraphicalHeadings.Describe(current);
        bool bookChanged = current != grid || next?.Book != context?.Book;
        bool changed = stale || bookChanged || (next != null && !next.Matches(context));
        // The columns that are selected in the worksheet, read as headings: asked for by the Graphical Model Designer command and by
        // Refresh, and by nothing else. Coming back to the tab reads nothing.
        var found = withSelection && next != null ? SelectedHeadings(current, next) : null;
        // The command chosen again with nothing to list and nothing changed: the tab comes to the front as it is.
        if (onlyNews && !changed && found == null) return;
        Follow(current);
        if (bookChanged) bookId = next == null ? "" : current.GraphicalModels.Identity;
        if (changed && !initial) Post(new { type = "stale" });
        if (changed || initial) revision = Guid.NewGuid().ToString("N");
        stale = false;
        context = next;
        if (next != null) current.GraphicalModels.Named(next.Workbook);
        // The diagrams that StatsDirect 5.4.14 to 5.4.16 saved inside the workbook: they are shown, and never written.
        var library = next == null ? null : current.workbookView.WithLock(() =>
            current.GraphicalModels.Preview(next.Book, next.Workbook));
        Post(new
        {
            type = "context", workbook = context?.Workbook ?? "", bookId, revision, library,
            sheets = context?.Names ?? Array.Empty<string>(), sheet = context?.Active ?? "",
            row = 1, first = context?.First ?? "A", last = context?.Last ?? "A"
        });
        if (found != null)
            Post(new
            {
                type = "headers", preloaded = true, workbook = next.Workbook, bookId, revision, sheet = next.Active,
                row = found.Row, first = next.First, last = next.Last, headers = found.Headings, skipped = found.Skipped,
                limited = found.Limited
            });
    }

    /// <summary>
    /// The Graphical Model Designer command was chosen: the headings of the columns that are selected in the worksheet are listed, with
    /// no further request. A page that is still loading lists them when it is ready.
    /// </summary>
    internal void TakeSelection()
    {
        if (IsDisposed || Disposing || CouldNotRun) return;
        if (!ready) { selectionDue = true; return; }
        try { SendContext(withSelection: true, onlyNews: true); }
        catch (Exception) { Unavailable(); }
    }

    private static GraphicalHeadings.Selected SelectedHeadings(frmSpreadsheetGear source, GraphicalHeadings.Context described)
    {
        try
        {
            return source.workbookView.WithLock(() =>
                described.Matches(GraphicalHeadings.DescribeLocked(source)) ? GraphicalHeadings.ReadSelected(source) : null);
        }
        catch (ArgumentException) { return null; }   // a hidden heading row, for one: the row and columns stay for the user to choose
    }

    private void SendHeaders(JsonElement request)
    {
        if (stale || context == null || grid == null || grid != Current ||
            request.GetProperty("bookId").GetString() != bookId || request.GetProperty("revision").GetString() != revision)
        {
            SendContext();
            throw new ArgumentException("The worksheet changed. Review the selection and read the headings again.");
        }
        string sheet = request.GetProperty("sheet").GetString();
        int index = Array.IndexOf(context.Names, sheet);
        if (index < 0) throw new ArgumentException("Choose a visible worksheet.");
        int row = request.GetProperty("row").GetInt32();
        string first = request.GetProperty("first").GetString();
        string last = request.GetProperty("last").GetString();
        int skipped = 0;
        var headers = grid.workbookView.WithLock(() =>
        {
            if (!context.Matches(GraphicalHeadings.DescribeLocked(grid))) return null;
            return GraphicalHeadings.Read(context.Sheets[index], row, first, last, out skipped);
        });
        if (headers == null || stale)
        {
            SendContext();
            throw new ArgumentException("The worksheet changed. Review the selection and read the headings again.");
        }
        Post(new { type = "headers", workbook = context.Workbook, bookId, revision, sheet, row, first, last, headers, skipped });
    }

    /// <summary>
    /// Whether the columns that the diagram is linked to are still there. The page asks when it shows a diagram, and again when a
    /// worksheet has changed. They are looked for in the open workbook that the links name, whichever workbook is in front. When it is
    /// not open, the workbook in front is tried, and the page offers to link to it. The answer for each link is where its column is,
    /// or that it was not found, and whether another column has the same heading. What a cell holds in its place is never sent.
    /// </summary>
    private void SendChecked(JsonElement request)
    {
        var links = request.GetProperty("links").EnumerateArray().Select(link => new GraphicalHeadings.Link(
            link.GetProperty("workbook").GetString(), link.GetProperty("sheet").GetString(), link.GetProperty("row").GetInt32(),
            link.GetProperty("column").GetString(), link.GetProperty("heading").GetString())).ToArray();
        var front = Current;
        var open = main.MdiChildren.OfType<frmSpreadsheetGear>().Where(window => window is { IsDisposed: false, Disposing: false })
            .OrderByDescending(window => window == front).ToArray();
        var answers = new object[links.Length];
        foreach (var group in Enumerable.Range(0, links.Length).GroupBy(i => links[i].Workbook))
        {
            int[] asked = group.ToArray();
            var books = open.Where(window => GraphicalHeadings.SameName(GraphicalHeadings.NameOf(window), group.Key)).ToArray();
            if (books.Length == 0) books = open.Where(window => window.GraphicalModels.WasNamed(group.Key)).ToArray();
            string missing = "changed", present = "same";
            if (books.Length == 0)
            {
                (missing, present) = ("closed", "here");
                if (front != null) books = new[] { front };
            }
            foreach (var window in books)
            {
                try
                {
                    string workbook = GraphicalHeadings.NameOf(window);
                    var found = window.workbookView.WithLock(() =>
                        GraphicalHeadings.Find(window.workbookView.ActiveWorkbook, asked.Select(i => links[i]).ToArray()));
                    for (int k = 0; k < asked.Length; k++)
                        if (found[k].Place is { } place) answers[asked[k]] ??= new { state = present, workbook, sheet = place.Sheet, column = place.Column, twin = found[k].Twin };
                }
                // A cell that is being edited holds the workbook. The end of the edit is a change, and the page asks again.
                catch (Exception) when (present == "same") { missing = "unknown"; }
                catch (Exception) { }
            }
            foreach (int i in asked) answers[i] ??= new { state = missing };
        }
        Post(new { type = "checked", id = request.GetProperty("id").GetInt32(), links = answers });
    }

    private string Token(string path)
    {
        string full = Path.GetFullPath(path);
        foreach (var known in diagramFiles)
            if (string.Equals(known.Value, full, StringComparison.OrdinalIgnoreCase)) return known.Key;
        string token = Guid.NewGuid().ToString("N");
        diagramFiles[token] = full;
        return token;
    }

    // The name that the Save dialog suggests: the diagram's title, as far as a file can be named by it.
    private static string SuggestedName(string data)
    {
        string title = "";
        try
        {
            using var model = JsonDocument.Parse(data);
            if (model.RootElement.ValueKind == JsonValueKind.Object && model.RootElement.TryGetProperty("title", out var given) &&
                given.ValueKind == JsonValueKind.String) title = given.GetString();
        }
        catch (JsonException) { }
        var invalid = Path.GetInvalidFileNameChars();
        title = new string(title.Where(ch => !invalid.Contains(ch) && !char.IsControl(ch)).ToArray()).Trim().TrimEnd('.');
        if (title.Length > 80) title = title[..(char.IsHighSurrogate(title[79]) ? 79 : 80)].TrimEnd().TrimEnd('.');
        return title.Length == 0 || title == "Untitled diagram" ? "Causal diagram" : title;
    }

    private void ChooseFile(string kind, string data, string file, bool another)
    {
        if (IsDisposed || Disposing || dialogOpen || reporting) return;
        dialogOpen = true;
        try
        {
            if (kind == "open")
            {
                string chosen = ChooseOpenName(main);
                if (chosen == null) { Post(new { type = "cancelled", kind }); return; }
                data = ReadModelFile(chosen);
                Post(new { type = "opened", data, name = Path.GetFileName(chosen), file = Token(chosen) });
                return;
            }

            bool svg = kind == "svg";
            if (string.IsNullOrWhiteSpace(data) || Encoding.UTF8.GetByteCount(data) > FileLimit)
                throw new InvalidDataException("Choose a non-empty diagram of up to 4 MB.");
            if (svg)
            {
                var image = XElement.Parse(data);
                if (image.Name != XName.Get("svg", "http://www.w3.org/2000/svg"))
                    throw new InvalidDataException("The diagram did not produce an SVG picture.");
            }
            else CheckModel(data);
            // Save goes to the diagram's own file once it has one. Save As, and a diagram with no file yet, ask for a name.
            string own = !svg && file is { Length: > 0 } && diagramFiles.TryGetValue(file, out string held) ? held : null;
            string path = own != null && !another ? own :
                ChooseSaveName(main, kind, own ?? SuggestedName(data) + (svg ? ".svg" : ".json"));
            if (path == null) { Post(new { type = "cancelled", kind }); return; }
            WriteDiagramFile(path, data, svg);
            Post(new { type = "saved", kind, name = Path.GetFileName(path), file = svg ? "" : Token(path) });
        }
        catch (InvalidDataException ex) { Post(new { type = "error", message = ex.Message }); }
        catch (JsonException) { Post(new { type = "error", message = "The file does not contain valid JSON." }); }
        catch (Exception) { Post(new { type = "error", message = "Could not open or save the diagram. Check the file and folder and try again." }); }
        finally { dialogOpen = false; }
    }

    /// <summary>
    /// A diagram file opened from the main window, or the diagram of a picture in a report (<paramref name="inReport"/>, with the
    /// report's name for its path): the page takes it as it takes one from Open diagram, and asks first when the diagram on screen
    /// has unsaved changes. A page that is still loading takes it when it is ready.
    /// </summary>
    internal void Offer(string from, string data, bool inReport = false)
    {
        if (IsDisposed || Disposing || CouldNotRun) return;
        offered = (from, data, inReport);
        if (ready) SendOffered();
    }

    private void SendOffered()
    {
        if (offered is not { } given) return;
        offered = null;
        Post(new
        {
            type = "opened", data = given.data, offered = true, report = given.inReport,
            name = given.inReport ? given.from : Path.GetFileName(given.from), file = given.inReport ? "" : Token(given.from)
        });
    }

    /// <summary>The text of a diagram file, when the file is one: a StatsDirect causal diagram.</summary>
    internal static string ReadDiagramFile(string path)
    {
        string text = ReadModelFile(path);
        using var model = JsonDocument.Parse(text);
        if (!model.RootElement.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String ||
            format.GetString() != "StatsDirect-DAG")
            throw new InvalidDataException("It is not a StatsDirect causal diagram.");
        return text;
    }

    internal static string ReadModelFile(string path)
    {
        if (!Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a diagram file ending in .json.");
        using var stream = File.OpenRead(path);
        if (stream.Length > FileLimit) throw new InvalidDataException("This diagram file is larger than 4 MB.");
        // Accept UTF-8 with or without a BOM. Never substitute damaged bytes
        // in a name that could later be used to identify a workbook column.
        using var reader = new StreamReader(stream, new UTF8Encoding(true, true), false);
        string text;
        try { text = reader.ReadToEnd(); }
        catch (DecoderFallbackException) { throw new InvalidDataException("This is not a diagram file."); }
        CheckModel(text);
        return text;
    }

    internal static void WriteDiagramFile(string path, string data, bool svg)
    {
        string ext = svg ? ".svg" : ".json";
        if (!Path.GetExtension(path).Equals(ext, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a file ending in " + ext + ".");
        var chosen = new ChosenName(path);
        DocumentWrite.Save(path, temp => File.WriteAllText(temp, data, new UTF8Encoding(false, true)), chosen);
    }

    private static void CheckModel(string text)
    {
        using var model = JsonDocument.Parse(text);
        if (model.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("This is not a diagram file.");
    }

    // The picture, the adjustment check and the variables go into the report that receives results, as one item.
    // Every request is answered, with "reported" or "reportFailed", so that the page's button never waits for nothing.
    private async void AddToReport(JsonElement request)
    {
        if (IsDisposed || Disposing) return;
        // One thing at a time: a save or a file dialog that is open, or an item on its way, is finished first.
        if (dialogOpen || reporting)
        {
            Post(new { type = "reportFailed", message = "Finish what is in progress, then add the diagram to the report." });
            return;
        }
        reporting = true;
        try
        {
            string html = GraphicalReport.Html(request);
            var report = main.SelectedReportWindow as frmReportWebView
                ?? throw new InvalidOperationException("Open a report to receive the diagram.");
            string name = report.Text;
            await report.AppendDiagramAsync(html);
            Post(new { type = "reported", name });
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or TimeoutException)
        {
            Post(new { type = "reportFailed", message = ex.Message });
        }
        catch (Exception)
        {
            Post(new { type = "reportFailed", message = "The diagram could not be added to the report. Check the report and try again." });
        }
        finally { reporting = false; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // The tab disposes its editor, and the editor ends its tab: the first call does the work.
            if (ending) return;
            ending = true;
            ready = false;
            main.MdiChildActivate -= ActiveChildChanged;
            Follow(null);
            Window?.EndTab();
        }
        base.Dispose(disposing);
    }
}

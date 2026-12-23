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
    /// first use and ends when its tab closes. The command brings the open tab to the front. A workbook that holds a diagram opens
    /// the tab behind itself (<paramref name="inFront"/> false), so that the workbook stays in view.
    /// </summary>
    internal GraphicalModelsView ShowGraphicalModels(bool inFront = true)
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
        return graphicalModels;
    }

    // A tab that closed a moment ago, such as that of an editor replaced here, has left the document of the tab beside it waiting
    // to come to the front. The wait passes to the document that is meant to be in front now.
    private void KeepInFront(Form document)
    {
        if (postTabTimer.Enabled) mostRecentlySelectedWindow = document;
    }

    /// <summary>False when the user keeps unsaved diagram edits, so that the main window stays open.</summary>
    internal bool DiagramEditsMayGo() => graphicalModels?.MayClose(true) != false;
}

/// <summary>The diagram editor's page and its work with the worksheet. It fills the Graphical models tab.</summary>
internal sealed class GraphicalModelsView : UserControl
{
    internal const string Caption = "Graphical models";
    private const string HelpTopic = "1407";   // graphics/graphical_models.htm
    private const int FileLimit = 4 * 1024 * 1024;
    private readonly frmMain main;
    private readonly WebView2 browser = new() { Name = "browser", Dock = DockStyle.Fill, AllowExternalDrop = false, TabIndex = 0 };
    private readonly Label loading = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = "Opening graphical models…" };
    private frmSpreadsheetGear grid;
    private GraphicalHeadings.Context context;
    private string bookId = "", revision = "";
    private bool ready, dirty, stale, dialogOpen, saving, reporting, gridClosed, discardAgreed, keptByWorkbook, ending;
    private readonly HashSet<(string sheet, int row, string col)> readHeadings = new();
    private frmSpreadsheetGear draftOwner;
    private Func<GraphicalHeadings.Context, object> resumeDraft;

    /// <summary>The page could not run. Such an editor is ended, and the next use starts a new one.</summary>
    internal bool CouldNotRun { get; private set; }
    /// <summary>The tab that shows the editor. Each ends with the other.</summary>
    internal frmGraphicalModels Window { get; }

    /// <summary>The question about unsaved diagram edits. A test answers it here, where a message box cannot be answered.</summary>
    internal static Func<IWin32Window, string, bool> Confirm = (owner, text) => MessageBox.Show(owner, text, Caption,
        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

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
        if (!loading.Visible) browser.Focus();
        CheckSource();
    }

    /// <summary>Save, Save As, Undo and Redo from the main window's menus: the page does what its own buttons and keys do.</summary>
    internal void Command(string name)
    {
        if (ready && !CouldNotRun) Post(new { type = "command", name });
    }

    /// <summary>Prints the diagram. The page's print layout leaves the lists and the tools out.</summary>
    internal void Print()
    {
        if (!ready || CouldNotRun || dialogOpen || IsDisposed || Disposing) return;
        try { browser.CoreWebView2?.ShowPrintUI(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            Post(new { type = "notice", message = "The diagram could not be printed. Export SVG gives a picture that other programs print." });
        }
    }

    internal void ShowHelpPage() => SdApplication.SoleInstance.ShowHelp(main, HelpTopic);

    /// <summary>
    /// Asked before unsaved diagram edits would be lost: when the tab closes and, with <paramref name="quitting"/>, when StatsDirect
    /// closes, once every document is ready to close. Edits to a diagram that a workbook holds leave StatsDirect with that workbook:
    /// its own question about saving covers them, whichever answer it had, so they are not asked about a second time. When StatsDirect
    /// closes, an answer of yes holds for a close that takes more than one step, until the diagram changes again.
    /// </summary>
    internal bool MayClose(bool quitting)
    {
        if (!dirty || CouldNotRun || keptByWorkbook) return true;
        if (quitting && (discardAgreed || draftOwner is { IsDisposed: false, Disposing: false })) return true;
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
                    // An editor opened behind a workbook leaves the keys with that workbook.
                    if (main.ActiveMdiChild == Window) browser.Focus();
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
        loading.Text = "The diagram editor could not run. Close this tab and choose Graphics, Graphical models again. Check the WebView2 runtime if this continues.";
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
                SendContext(initial: true);
                return;
            }
            if (!ready) return;
            switch (type)
            {
                case "refresh":
                    SendContext();
                    break;
                case "headers":
                    SendHeaders(request);
                    break;
                case "activate":
                    if (grid != null && grid == Current &&
                        request.GetProperty("bookId").GetString() == grid.GraphicalModels.Identity)
                        grid.GraphicalModels.Activate(request.GetProperty("id").GetString());
                    break;
                case "update":
                case "embed":
                    var snapshot = request.Clone();
                    BeginInvoke(new Action(() => Embed(snapshot, type == "update")));
                    break;
                case "dirty":
                    dirty = request.GetProperty("value").GetBoolean();
                    discardAgreed = keptByWorkbook = false;
                    TrackDraft(request);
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
                    // Only show a native modal once this WebView callback has returned.
                    BeginInvoke(new Action(() => ChooseFile(type, data)));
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
        // Saving a diagram edits the workbook, and Embed describes the workbook again when that save has ended.
        // Until then a dialog of the save, such as Save As for a workbook with no file yet, has its own message
        // loop: the editor behind it must not show the diagram's own save as a changed worksheet. Embed makes
        // the report due again when the save ends.
        if (!stale || !ready || saving || IsDisposed || Disposing) return;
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

    private void SendContext(bool initial = false)
    {
        var current = Current;
        var next = current == null ? null : GraphicalHeadings.Describe(current);
        bool bookChanged = current != grid || next?.Book != context?.Book;
        bool changed = stale || bookChanged || (next != null && !next.Matches(context));
        Follow(current);
        if (bookChanged) bookId = next == null ? "" : current.GraphicalModels.Identity;
        if (changed || initial) readHeadings.Clear();
        if (changed && !initial) Post(new { type = "stale" });
        if (changed || initial) revision = Guid.NewGuid().ToString("N");
        stale = false;
        context = next;
        var library = next == null ? null : current.workbookView.WithLock(() =>
            current.GraphicalModels.Preview(next.Book, next.Workbook));
        var resume = bookChanged && next != null && current == draftOwner ? resumeDraft?.Invoke(next) : null;
        Post(new
        {
            type = "context", workbook = context?.Workbook ?? "", bookId, revision,
            library, resume, canEmbed = next != null && current.CanEmbedModels,
            embedError = next != null && !current.CanEmbedModels ? "Save the workbook as .xlsx to include graphical models." : "",
            sheets = context?.Names ?? Array.Empty<string>(), sheet = context?.Active ?? "",
            row = 1, first = context?.First ?? "A", last = context?.Last ?? "A"
        });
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
        foreach (var h in headers) readHeadings.Add((sheet,row,h.column));
        Post(new { type = "headers", workbook = context.Workbook, bookId, revision, sheet, row, first, last, headers, skipped });
    }

    private void ForgetDraft()
    {
        if (draftOwner is { IsDisposed:false }) draftOwner.TrackDiagram(null);
        draftOwner = null;
        resumeDraft = null;
    }

    private void TrackDraft(JsonElement request)
    {
        if (!dirty) { ForgetDraft(); return; }
        if (grid == null || context == null || !request.TryGetProperty("id",out var id) ||
            string.IsNullOrEmpty(id.GetString()) || request.GetProperty("bookId").GetString() != bookId ||
            request.GetProperty("revision").GetString() != revision) return;
        if (draftOwner != grid) ForgetDraft();
        var owner = draftOwner = grid;
        var source = context;
        var draft = request.Clone();
        var read = readHeadings.ToHashSet();
        // The owner, sheet objects, worksheet version, file and active sheet
        // must all match before reusing an explicit repair after an MDI switch.
        resumeDraft = returning =>
        {
            if (!source.Matches(returning)) return null;
            readHeadings.UnionWith(read);
            return new { id = draft.GetProperty("id"), token = draft.GetProperty("token"), verified = draft.GetProperty("verified") };
        };
        owner.TrackDiagram(() =>
        {
            if (!source.Matches(GraphicalHeadings.DescribeLocked(owner)))
                throw new IOException("The worksheet changed. Refresh the diagram before saving this workbook.");
            try
            {
                var verified = draft.GetProperty("verified").EnumerateArray().Select(e=>e.GetString()).ToHashSet(StringComparer.Ordinal);
                owner.GraphicalModels.Store(source.Book, source.Workbook, draft.GetProperty("id").GetString(),
                    draft.GetProperty("data").GetString(), verified, read);
                owner.ModelEdited();
                draftOwner = null;
                resumeDraft = null;
                // The workbook's save has taken the edits. Until the page has compared its diagram with the saved one, they are
                // not asked about as unsaved.
                keptByWorkbook = true;
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException or JsonException)
            {
                throw new IOException("Review the graphical model and its column links before saving.",ex);
            }
        });
    }

    private void Embed(JsonElement request, bool switching)
    {
        if (IsDisposed || Disposing) return;
        var target = grid;
        bool stored = false;
        string message = "";
        try
        {
            if (dialogOpen || reporting || stale || target == null || context == null || target != Current || !target.CanEmbedModels ||
                request.GetProperty("bookId").GetString() != bookId || request.GetProperty("revision").GetString() != revision)
                throw new ArgumentException("The workbook changed. Refresh and check the links before saving.");
            var verified = request.GetProperty("verified").EnumerateArray().Select(e=>e.GetString()).ToHashSet(StringComparer.Ordinal);
            target.workbookView.WithLock(() =>
            {
                if (!context.Matches(GraphicalHeadings.DescribeLocked(target)))
                    throw new ArgumentException("The worksheet changed. Check your links before saving.");
                if (switching && request.GetProperty("targetId").GetString() is { Length: > 0 } destination &&
                    !target.GraphicalModels.Contains(destination))
                    throw new ArgumentException("The selected diagram is no longer in this workbook.");
                target.GraphicalModels.Store(context.Book, context.Workbook, request.GetProperty("id").GetString(),
                    request.GetProperty("data").GetString(), verified, readHeadings);
                stored = true;
                target.ModelEdited();
                ForgetDraft();
            });
            // Updating before a switch only changes the open workbook. Leave
            // other pending edits to the user's next explicit workbook save.
            if (!switching)
            {
                dialogOpen = saving = true;
                try
                {
                    if (!target.SaveContents())
                        message = "The diagram is in the open workbook. Save the workbook as .xlsx to keep it on disk.";
                }
                finally
                {
                    dialogOpen = saving = false;
                    if (stale && IsHandleCreated && !IsDisposed && !Disposing) BeginInvoke(new Action(ReportChange));
                }
            }
        }
        catch (Exception ex)
        {
            if (!stored)
            {
                Post(new { type = "error", message = ex is ArgumentException or InvalidDataException ? ex.Message :
                    "The graphical model could not be added. Check the workbook and column links." });
                return;
            }
            message = "The workbook could not be saved. Your diagram is in memory. Save the workbook as .xlsx before closing it.";
        }
        if (IsDisposed || Disposing || target.IsDisposed) return;
        try
        {
            SendContext();
            var source = GraphicalHeadings.Describe(target);
            var library = target.workbookView.WithLock(() => target.GraphicalModels.Preview(source.Book,source.Workbook));
            Post(new { type = switching ? "updated" : "embedded", id = target.GraphicalModels.ActiveId,
                bookId = target.GraphicalModels.Identity, revision, workbook = source.Workbook, library, message });
        }
        catch (Exception) { Post(new { type = "error", message = "Refresh to check the workbook and its saved diagrams." }); }
    }

    private void ChooseFile(string kind, string data)
    {
        if (IsDisposed || Disposing || dialogOpen || reporting) return;
        dialogOpen = true;
        try
        {
            const string models = "Graphical model (*.json)|*.json";
            if (kind == "open")
            {
                using var open = new OpenFileDialog { Title = "Open graphical model", Filter = models, RestoreDirectory = true };
                if (open.ShowDialog(main) != DialogResult.OK) { Post(new { type = "cancelled", kind }); return; }
                data = ReadModelFile(open.FileName);
                Post(new { type = "opened", data, name = open.SafeFileName });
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
            string ext = svg ? "svg" : "json";
            using var save = new SaveFileDialog
            {
                Title = svg ? "Export diagram as SVG" : "Save graphical model",
                FileName = "Causal diagram." + ext,
                Filter = svg ? "SVG picture (*.svg)|*.svg" : models,
                AddExtension = true, DefaultExt = ext, OverwritePrompt = true, RestoreDirectory = true
            };
            if (save.ShowDialog(main) != DialogResult.OK) { Post(new { type = "cancelled", kind }); return; }
            WriteDiagramFile(save.FileName, data, svg);
            Post(new { type = "saved", kind, name = Path.GetFileName(save.FileName) });
        }
        catch (InvalidDataException ex) { Post(new { type = "error", message = ex.Message }); }
        catch (JsonException) { Post(new { type = "error", message = "The file does not contain valid JSON." }); }
        catch (Exception) { Post(new { type = "error", message = "Could not open or save the diagram. Check the file and folder and try again." }); }
        finally { dialogOpen = false; }
    }

    internal static string ReadModelFile(string path)
    {
        if (!Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a graphical model JSON file.");
        using var stream = File.OpenRead(path);
        if (stream.Length > FileLimit) throw new InvalidDataException("This model is larger than 4 MB.");
        // Accept UTF-8 with or without a BOM. Never substitute damaged bytes
        // in a name that could later be used to identify a workbook column.
        using var reader = new StreamReader(stream, new UTF8Encoding(true, true), false);
        string text;
        try { text = reader.ReadToEnd(); }
        catch (DecoderFallbackException) { throw new InvalidDataException("Choose a UTF-8 graphical model file."); }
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
            throw new InvalidDataException("Choose a graphical model JSON file.");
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
            ForgetDraft();
            ready = false;
            main.MdiChildActivate -= ActiveChildChanged;
            Follow(null);
            Window?.EndTab();
        }
        base.Dispose(disposing);
    }
}

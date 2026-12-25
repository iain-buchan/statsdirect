using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StatsDirect.UI.WebReports;

/// <summary>The report editor refused a request before changing anything, such as a result for a report that is full.</summary>
internal sealed class ReportRefusedException(string message) : InvalidOperationException(message);

/// <summary>
/// The browser of a document window. A window that comes to the front passes the keyboard on as the Tab key does, and WebView2 then goes to the
/// first button of the page: Save, in a report. Here the page has the keyboard where it had it before: at the caret in the report. Someone
/// who comes with the Tab key itself, from the Find bar or from the end of the page, begins with the first button.
/// </summary>
internal sealed class DocumentBrowser : WebView2
{
    protected override void Select(bool directed, bool forward) =>
        base.Select(directed && FindForm() is not StatsDirectForm { ComingToFront: true }, forward);
}

/// <summary>The browser boundary; it has no access to the engine or arbitrary native objects.</summary>
internal sealed class ReportView : UserControl
{
    internal const string Origin = "https://reports.statsdirect.invalid";
    internal readonly WebView2 Browser = new DocumentBrowser { Dock = DockStyle.Fill };
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<string, TaskCompletionSource<JsonElement>> requests = new();
    private readonly string assets, userData;
    private bool starting, busy;
    private Task mutations = Task.CompletedTask;
    internal event Action Changed;
    internal event Action<int> TopicRequested;
    internal event Action<string> Notice;
    internal event Action<string> CommandRequested;
    /// <summary>The result (by its id) the user asked to continue in R from the context menu.</summary>
    internal event Action<string> RRequested;
    internal event Action<string> AIRequested;
    /// <summary>The chart under the pointer is to be saved as a file of the given format, "svg" or "png".</summary>
    internal event Action<string> ChartSaveRequested;
    /// <summary>The diagram that a picture carries is to be opened in the Graphical Model Designer: a double-click on it, or Edit diagram.</summary>
    internal event Action<string> DiagramRequested;
    internal int HelpContext { get; private set; }
    internal Task Ready => ready.Task;
    private Exception browserFailure;
    internal bool Unavailable => browserFailure != null || Disposing || IsDisposed;
    internal TimeSpan RequestTimeout = TimeSpan.FromSeconds(45);
    internal long Revision { get; private set; }
    /// <summary>The most sections a report holds, as host.js's MAXIMUM_ENTRIES: the most StatsDirect can save and open again.</summary>
    internal const int MaximumSections = 10000;
    /// <summary>The number of sections, as the page last said with a change or a load, so that a full report is known without asking it.</summary>
    internal int Sections { get; private set; }
    // Sections asked for and not yet in the page: counted from the call until the page's change for them, or until the call fails, so
    // that a full report is known while a result is still on its way, and a section is not counted twice once it is in (Codex's retest
    // of ea420743: a quick second run of a batch).
    private int sectionsOnTheWay;
    internal int SectionsWithPending => Sections + sectionsOnTheWay;
    private void SectionArrivedOrFailed() { if (sectionsOnTheWay > 0) sectionsOnTheWay--; }

    internal ReportView(string assetDirectory, string userDataDirectory = null)
    {
        assets = assetDirectory;
        userData = userDataDirectory ?? System.IO.Path.Combine(StatsDirect.Configuration.SDConfiguration.LocalDataFolder, "WebReports");
        Controls.Add(Browser);
        Load += async (_, _) => await InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        if (starting) return;
        starting = true;
        try
        {
            if (!File.Exists(System.IO.Path.Combine(assets, "index.html"))) throw new FileNotFoundException("The Web Report assets are missing.");
            CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, userData);
            await Browser.EnsureCoreWebView2Async(environment);
            var core = Browser.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = true;   // the request is taken below and the program's own menu shown
            core.ContextMenuRequested += ShowContextMenu;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.SetVirtualHostNameToFolderMapping("reports.statsdirect.invalid", assets, CoreWebView2HostResourceAccessKind.DenyCors);
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.NewWindowRequested += (_, e) => { e.Handled = true; if (e.IsUserInitiated) OpenExternal(e.Uri); };
            bool firstNavigation = true;
            core.NavigationStarting += (_, e) =>
            {
                bool local = e.Uri.Split('#')[0] == Origin + "/index.html";
                if (local && firstNavigation) { firstNavigation = false; return; }
                if (local && e.Uri.Contains('#') && e.Uri != core.Source) return;
                e.Cancel = true;
                if (!local && e.IsUserInitiated) OpenExternal(e.Uri);
            };
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) =>
            {
                if (!e.Request.Uri.StartsWith(Origin + "/", StringComparison.Ordinal) && !e.Request.Uri.StartsWith("data:", StringComparison.Ordinal) && !e.Request.Uri.StartsWith("blob:" + Origin + "/", StringComparison.Ordinal))
                    e.Response = environment.CreateWebResourceResponse(null, 403, "External resources are disabled", "Content-Type: text/plain");
            };
            core.WebMessageReceived += Receive;
            core.ProcessFailed += (_, _) => Fail(new InvalidOperationException("The report browser stopped. Unsaved edits may be unavailable; reopen the last saved HTML report in a new window."));
            core.NavigationCompleted += (_, e) => { if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) Fail(new IOException("The report editor could not load: " + e.WebErrorStatus)); };
            core.Navigate(Origin + "/index.html");
        }
        catch (Exception ex) { Fail(ex); }
    }

    private void Fail(Exception ex)
    {
        browserFailure = ex;
        ready.TrySetException(ex);
        foreach (var p in requests.Values) p.TrySetException(ex);
        requests.Clear();
        Notice?.Invoke(ex.Message + " If the WebView2 Runtime is missing, run StatsDirectSetup.exe to install it.");
    }

    private static bool Trusted(string source) => Uri.TryCreate(source, UriKind.Absolute, out var u) && u.GetLeftPart(UriPartial.Authority) == Origin;
    private void Receive(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!Trusted(e.Source)) return;
        try
        {
            string text = e.WebMessageAsJson;
            if (text.Length > 90_000_000)
            {
                // The caller waiting for an oversize reply gets the size as its answer rather than a 45-second timeout: a reply's id heads it
                var oversize = new InvalidDataException("The report response is too large. Export or save a smaller report.");
                Match reply = Regex.Match(text.Substring(0, Math.Min(text.Length, 200)), "^\\{\"action\":\"reply\",\"id\":\"([0-9a-f]{32})\"");
                if (reply.Success && requests.Remove(reply.Groups[1].Value, out var waiting)) { waiting.TrySetException(oversize); return; }
                throw oversize;
            }
            using var json = JsonDocument.Parse(text);
            var m = json.RootElement;
            string action = m.GetProperty("action").GetString();
            switch (action)
            {
                case "ready": ready.TrySetResult(); break;
                case "reply":
                    if (!requests.Remove(m.GetProperty("id").GetString(), out var request)) break;
                    if (m.TryGetProperty("error", out var error))
                        request.TrySetException(m.TryGetProperty("unchanged", out var unchanged) && unchanged.ValueKind == JsonValueKind.True
                            ? new ReportRefusedException(error.GetString()) : new InvalidOperationException(error.GetString()));
                    else request.TrySetResult(m.GetProperty("value").Clone());
                    break;
                case "changed":
                    Revision = m.GetProperty("revision").GetInt64();
                    if (m.TryGetProperty("sections", out var sections)) Sections = sections.GetInt32();
                    if (m.TryGetProperty("appended", out var appended) && appended.ValueKind == JsonValueKind.True) SectionArrivedOrFailed();
                    Changed?.Invoke(); break;
                case "sections": Sections = m.GetProperty("count").GetInt32(); break;
                case "context": HelpContext = m.GetProperty("context").GetInt32(); break;
                case "help": TopicRequested?.Invoke(m.GetProperty("context").GetInt32()); break;
                case "transferNotice": Notice?.Invoke(m.GetProperty("text").GetString()); break;
                case "editDiagram":
                    // The designer opens after this message: a window made, or a question asked, inside the browser's own event would block it.
                    string diagram = m.GetProperty("diagram").GetString();
                    BeginInvoke(new Action(() => DiagramRequested?.Invoke(diagram)));
                    break;
                case "clipboard": _ = ClipboardCommandAsync(m.GetProperty("command").GetString()); break;
                case "command":
                    string command = m.GetProperty("command").GetString();
                    if (command is "save" or "saveAs" or "open" or "print" or "find" or "continueInR" or "ai") CommandRequested?.Invoke(command);
                    break;
            }
        }
        catch (Exception ex) { Notice?.Invoke(ex.Message); }
    }

    /// <summary>Selects the next match of a term after the selection, round to the start of the report; false when there is none.</summary>
    internal async Task<bool> FindNextAsync(string term, bool matchCase)
    {
        if (string.IsNullOrEmpty(term)) return false;
        await Ready;
        return await Browser.CoreWebView2.ExecuteScriptAsync("window.find(" + Json(term) + ", " + (matchCase ? "true" : "false") + ", false, true, false, false, false)") == "true";
    }

    /// <summary>Replaces the selection when it is the term; false when it is not, or cannot be edited.</summary>
    internal async Task<bool> ReplaceSelectionAsync(string term, string replacement, bool matchCase)
    {
        if (string.IsNullOrEmpty(term)) return false;
        await Ready;
        string same = matchCase ? "t === " + Json(term) : "t.toLowerCase() === " + Json(term) + ".toLowerCase()";
        return await Browser.CoreWebView2.ExecuteScriptAsync("(() => { const t = getSelection().toString(); if (!t || !(" + same + ")) return false; return document.execCommand('insertText', false, " + Json(replacement) + "); })()") == "true";
    }

    /// <summary>Replaces every match from the start of the report; the number replaced.</summary>
    internal async Task<int> ReplaceAllAsync(string term, string replacement, bool matchCase)
    {
        if (string.IsNullOrEmpty(term)) return 0;
        await Ready;
        string script = "(() => { const s = getSelection(), r = document.createRange(); r.setStart(document.body, 0); r.collapse(true); s.removeAllRanges(); s.addRange(r); let n = 0; "
                      + "while (n < 100000 && window.find(" + Json(term) + ", " + (matchCase ? "true" : "false") + ", false, false, false, false, false)) { if (!document.execCommand('insertText', false, " + Json(replacement) + ")) break; n++; } return n; })()";
        return int.TryParse(await Browser.CoreWebView2.ExecuteScriptAsync(script), out int n) ? n : 0;
    }

    private static string Json(string s) => System.Text.Json.JsonSerializer.Serialize(s);

    // Opening a report converts and lays out each section, about 4 ms each for small ones on a current PC: a report of 10,000 sections
    // takes about 40 seconds. Its time limit grows with the sections, so that a report that can be saved also opens on a slower PC.
    internal TimeSpan LoadTimeout(int sections) => RequestTimeout + TimeSpan.FromMilliseconds(15.0 * Math.Max(0, sections));

    internal async Task<JsonElement> CallAsync(string method, object args = null, TimeSpan? timeout = null)
    {
        using var deadline = new System.Threading.CancellationTokenSource(timeout ?? RequestTimeout);
        string id = Guid.NewGuid().ToString("N");
        var result = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await Ready.WaitAsync(deadline.Token);
            if (browserFailure != null) throw new IOException("The report display is unavailable.", browserFailure);
            if (Disposing || IsDisposed) throw new ObjectDisposedException(nameof(ReportView));
            requests.Add(id, result);
            // The renderer can stop during dispatch. Its reply, ProcessFailed,
            // disposal or a failed dispatch all settle the same bounded request.
            Task dispatch = Browser.CoreWebView2.ExecuteScriptAsync("WindowsReport.run(" + JsonSerializer.Serialize(new { id, method, args }) + ")");
            _ = dispatch.ContinueWith(t =>
            {
                if (t.IsFaulted) result.TrySetException(t.Exception.InnerExceptions);
                else if (t.IsCanceled) result.TrySetCanceled();
            }, TaskScheduler.Default);
            return await result.Task.WaitAsync(deadline.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            throw new TimeoutException("The report editor did not respond in time. Check the report before retrying.");
        }
        finally { requests.Remove(id); }
    }

    /// <param name="record">The JSON record of the run that made the result (RunRecord), kept with the item, or null.</param>
    internal Task<string> AppendAsync(string html, string title, string operation, int helpContextId,
        string record = null, Action beforeAppend = null, bool focusResult = false, bool namespaceCharts = false)
    {
        async Task<string> AppendAfter(Task prior)
        {
            try
            {
                await prior;
                await Ready.WaitAsync(TimeSpan.FromSeconds(45));
                beforeAppend?.Invoke();
                string id = Guid.NewGuid().ToString("D");
                await CallAsync("append", new { id, html, title, operation, helpContextId, record = Record(record), focusResult, namespaceCharts });
                return id;
            }
            catch { SectionArrivedOrFailed(); throw; }   // refused or failed before the page added it: no longer on its way
        }
        sectionsOnTheWay++;
        Task<string> appended = AppendAfter(mutations);
        // A cancelled consent check must reject this append without poisoning later edits.
        mutations = appended.ContinueWith(_ => { }, TaskScheduler.Default);
        return appended;
    }

    /// <summary>
    /// More of a result into the item appended for the same run: a chart after its analysis.  The record of the run, as it stands
    /// after this output, replaces the item's.
    /// </summary>
    internal Task ExtendAsync(string id, string html, string record = null)
    {
        async Task ExtendAfter(Task prior)
        {
            await prior;
            await CallAsync("extend", new { id, html, record = Record(record) });
        }
        return mutations = ExtendAfter(mutations);
    }

    private Task expected = Task.CompletedTask;

    /// <summary>An edit that is still to be queued, such as the chart of a result that is still being appended. The task must not throw.</summary>
    internal void Expect(Task edit) => expected = expected.IsCompleted ? edit : Task.WhenAll(expected, edit);

    /// <summary>
    /// Completes when the edits queued for the report, and those expected, have landed or failed: a result being appended,
    /// perhaps to a report that is still starting, and a chart being added to it. A reader that waits for it reads the report
    /// that those edits leave, at the revision they leave.
    /// </summary>
    internal async Task SettledAsync()
    {
        while (true)
        {
            Task queued = mutations, later = expected;
            try { await Task.WhenAll(queued, later); }
            catch (Exception) { /* A failed edit has told its own caller. */ }
            if (ReferenceEquals(queued, mutations) && ReferenceEquals(later, expected)) return;
        }
    }

    private static JsonElement? Record(string json) => json == null ? null : JsonSerializer.Deserialize<JsonElement>(json);

    /// <summary>A result's title, operation and the record of its run (null when it has none), for the R script of the result.</summary>
    internal Task<JsonElement> RecordAsync(string id) => CallAsync("record", new { id });

    /// <summary>
    /// The result for the toolbar's R button: the one the selection or focus is in, else the latest that has a record of its run; its id (null
    /// in a report with neither), how it was chosen (selection, latest or none), its title and operation, and whether it has a record.
    /// </summary>
    internal Task<JsonElement> CurrentResultAsync() => CallAsync("currentTarget");

    internal async Task OpenHtmlAsync(string html, string title)
    {
        if (Encoding.UTF8.GetByteCount(html) > 30_000_000) throw new InvalidDataException("This report is too large to open (30 MB limit).");
        await mutations;
        Match metadata = Regex.Match(html, "<script\\s+type=\"application/json\"\\s+id=\"statsdirect-report-data\">(.*?)</script>", RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        if (metadata.Success)
        {
            using var doc = JsonDocument.Parse(metadata.Groups[1].Value);
            if (doc.RootElement.GetProperty("version").GetInt32() != 1) throw new InvalidDataException("Unsupported saved report version.");
            JsonElement entries = doc.RootElement.GetProperty("entries").Clone();
            await CallAsync("load", new { entries }, LoadTimeout(entries.ValueKind == JsonValueKind.Array ? entries.GetArrayLength() : 0));
        }
        else await CallAsync("load", new { html, title });
        Revision = 0;
    }

    internal Task<string[]> OpenNotebookAsync(JsonElement entries)
    {
        async Task<string[]> LoadAfter(Task prior)
        {
            await prior;
            var result = await CallAsync("loadNotebook", new { entries }, LoadTimeout(entries.ValueKind == JsonValueKind.Array ? entries.GetArrayLength() : 0));
            Revision = 0;
            return result.GetProperty("importWarnings").EnumerateArray().Select(w => w.GetString()).ToArray();
        }
        // In the chain of edits, as an append is: a result that a running operation appends meanwhile queues behind the load rather than being lost to it
        Task<string[]> loaded = LoadAfter(mutations);
        mutations = loaded.ContinueWith(_ => { }, TaskScheduler.Default);
        return loaded;
    }

    internal async Task OpenLegacyAsync(LegacyReport.Document document, string title)
    {
        await mutations;
        var result = await CallAsync("load", new { document.html, document.pictures, legacy = true, title });
        Revision = 0;
        if (result.TryGetProperty("importWarnings", out var warnings) && warnings.GetArrayLength() > 0)
            Notice?.Invoke(string.Join(" ", warnings.EnumerateArray().Select(w => w.GetString())));
    }

    // The version of the HTML report file written by the last save, for the check before the next one.
    internal WorkbookSource SavedVersion { get; private set; }

    internal async Task<long> SaveAsync(string filename, string title, string format, WorkbookSource expected = null)
    {
        var chosen = expected == null ? new ChosenName(filename) : null; // before the report is prepared, which can take a while
        await mutations;
        byte[] data;
        if (format == "pdf")
        {
            await CallAsync("snapshot");
            // Printed to a stream and written by StatsDirect, as the other exports are, so that a file replaced keeps exactly its access
            // rules: a file the viewer's own process creates can carry rules of its own (Codex, from CI run 50507224167: an explicit
            // Administrators grant added to a PDF whose rules were mixed).
            byte[] pdf;
            await PagePrinting.RemoveFooterAsync(Browser.CoreWebView2);
            using (Stream printed = await Browser.CoreWebView2.PrintToPdfStreamAsync(null))
            {
                if (printed == null) throw new IOException("The report could not be printed to PDF.");
                using var copy = new MemoryStream();
                await printed.CopyToAsync(copy);
                pdf = copy.ToArray();
            }
            if (pdf.Length == 0) throw new IOException("The report could not be printed to PDF.");
            await Task.Run(() => DocumentWrite.Save(filename, temp => File.WriteAllBytes(temp, pdf), chosen));
            return Revision;
        }
        var exported = await CallAsync("export", new { format, title });
        string content = exported.GetProperty("content").GetString();
        data = format == "docx" ? Convert.FromBase64String(content) : Encoding.UTF8.GetBytes(content);
        if (format == "html" && data.Length > 30_000_000) throw new IOException("This report is too large to save and reopen as one HTML file (30 MB limit).");
        // Written in full beside the file before it replaces it. An HTML report is not written over a version that another window
        // or program saved after `expected` (Codex's audit, D1).
        if (format == "html") SavedVersion = await Task.Run(() => DocumentWrite.SaveWorkbook(filename, temp => File.WriteAllBytes(temp, data), expected, chosen));
        else await Task.Run(() => DocumentWrite.Save(filename, temp => File.WriteAllBytes(temp, data), chosen));
        return exported.GetProperty("revision").GetInt64();
    }

    internal async Task<JsonElement> NotebookSnapshotAsync(string title)
    {
        await mutations;
        return await CallAsync("notebook", new { title });
    }

    internal async Task ClipboardCommandAsync(string command)
    {
        if (busy || command is not ("copy" or "cut" or "paste")) return;
        busy = true;
        try
        {
            await mutations;
            if (command == "paste")
            {
                var target = await CallAsync("preparePaste");
                if (target.ValueKind != JsonValueKind.Object || !target.TryGetProperty("token", out var token)) return;
                IDataObject contents = Clipboard.GetDataObject();
                string html = ReportClipboard.Fragment(contents);
                if (html == null && new[] { ReportClipboard.SvgFormat, "image/x-svg+xml", "SVG" }.Any(format => contents?.GetDataPresent(format, false) == true))
                    html = ReportClipboard.ImageHtml(contents);
                if (html == null && contents?.GetData(DataFormats.Html) is string publicHtml)
                {
                    html = ReportClipboard.DecodeHtml(publicHtml);
                    // Word, PowerPoint and browsers copy a picture as an HTML fragment whose img points at a file or a web address, with
                    // the picture itself in PNG or bitmap form beside it: the picture is taken when the fragment is nothing but pictures
                    if (ReportClipboard.OnlyExternalPictures(html)) html = ReportClipboard.ImageHtml(contents) ?? html;
                }
                if (string.IsNullOrWhiteSpace(html))
                {
                    html = ReportClipboard.ImageHtml(contents);
                    if (html == null)
                    {
                        // Some native bitmap providers are readable through GetImage
                        // even when IDataObject cannot materialise their Bitmap format.
                        using var bitmap = Clipboard.GetImage();
                        if (bitmap != null) html = ReportClipboard.ImageHtml(new DataObject(DataFormats.Bitmap, bitmap));
                    }
                }
                string text = contents?.GetData(DataFormats.UnicodeText) as string ?? "";
                if ((html?.Length ?? 0) + text.Length > 30_000_000) throw new InvalidDataException("The clipboard content is too large.");
                await CallAsync("paste", new { token = token.GetString(), payload = new { html, text } });
            }
            else
            {
                var fragment = await CallAsync("prepareClipboard", new { cut = command == "cut" });
                if (fragment.ValueKind != JsonValueKind.Object || !fragment.TryGetProperty("token", out var token)) return;
                string html = fragment.GetProperty("html").GetString();
                using var office = JsonDocument.Parse((await CallAsync("officeClipboard", new { html })).GetString());
                var data = new DataObject();
                data.SetData(ReportClipboard.FragmentFormat, false, html);
                data.SetData(DataFormats.Html, ReportClipboard.EncodeHtml(office.RootElement.GetProperty("html").GetString()));
                data.SetData(DataFormats.UnicodeText, fragment.GetProperty("text").GetString());
                string svg = null, png = null;
                if (office.RootElement.TryGetProperty("image", out var picture))
                {
                    png = picture.GetProperty("png").GetString();
                    if (picture.TryGetProperty("svg", out var vector)) svg = vector.GetString();
                }
                svg = OfficeSvg.ForClipboard(svg);
                ReportClipboard.Publish(data, svg, png);
                // A failed clipboard write never removes the selected content.
                if (command == "cut") await CallAsync("cut", new { token = token.GetString() });
            }
        }
        catch (Exception ex) { Notice?.Invoke(ex.Message); }
        finally { busy = false; }
    }

    private ContextMenuStrip contextMenu;
    private int contextMenuRequest;

    // The menu belongs to the report: it goes when the next one is shown or the report closes. An open one is closed first.
    private void RetireContextMenu()
    {
        if (contextMenu is { IsDisposed: false, Visible: true }) contextMenu.Close();
        contextMenu?.Dispose();
        contextMenu = null;
    }

    /// <summary>
    /// The program's own context menu in place of the browser's: the editor's clipboard commands, the selection of the result under the
    /// pointer or of all of them, and the help topic of that result.  The editor records the target of the right-click first.
    /// </summary>
    private async void ShowContextMenu(object sender, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        e.Handled = true;
        var deferral = e.GetDeferral();
        // The editor is asked twice before the menu can be shown. No menu for a report that closed meanwhile (its menu would
        // stay on screen with commands for a report that is gone), nor for a right-click that a later one has overtaken.
        int request = ++contextMenuRequest;
        bool Closed() => Disposing || IsDisposed;
        bool Stale() => Closed() || request != contextMenuRequest;
        try
        {
            var target = await CallAsync("contextTarget");
            if (Stale()) return;
            bool selection = target.ValueKind == JsonValueKind.Object && target.TryGetProperty("hasSelection", out var s) && s.ValueKind == JsonValueKind.True;
            bool editable = target.ValueKind == JsonValueKind.Object && target.TryGetProperty("editable", out var ed) && ed.ValueKind == JsonValueKind.True;
            string resultId = target.ValueKind == JsonValueKind.Object && target.TryGetProperty("resultId", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
            int help = target.ValueKind == JsonValueKind.Object && target.TryGetProperty("helpContextId", out var h) && h.ValueKind == JsonValueKind.Number ? h.GetInt32() : 0;
            bool hasRecord = target.ValueKind == JsonValueKind.Object && target.TryGetProperty("hasRecord", out var hr) && hr.ValueKind == JsonValueKind.True;
            bool chart = target.ValueKind == JsonValueKind.Object && target.TryGetProperty("chart", out var ch) && ch.ValueKind == JsonValueKind.True;
            bool vector = chart && target.TryGetProperty("chartKind", out var ck) && ck.ValueKind == JsonValueKind.String && ck.GetString() == "svg";
            bool diagram = chart && target.TryGetProperty("diagram", out var dg) && dg.ValueKind == JsonValueKind.True;
            string continueInR = await ContinueInRTextAsync(resultId, hasRecord);
            if (Stale()) return;
            // the menu lives until the next right-click: an item's click is handled after the menu has closed
            RetireContextMenu();
            var menu = contextMenu = new ContextMenuStrip();
            void Run(Func<Task> action) => _ = action().ContinueWith(t => { if (t.Exception != null) Notice?.Invoke(t.Exception.GetBaseException().Message); }, TaskScheduler.FromCurrentSynchronizationContext());
            void Try(Action action) { try { action(); } catch (Exception ex) { Notice?.Invoke(ex.Message); } }
            menu.Items.Add(new ToolStripMenuItem("Cu&t", null, (_, _) => Run(() => ClipboardCommandAsync("cut"))) { Enabled = selection && editable, ShortcutKeyDisplayString = "Ctrl+X" });
            menu.Items.Add(new ToolStripMenuItem("&Copy", null, (_, _) => Run(() => ClipboardCommandAsync("copy"))) { Enabled = selection, ShortcutKeyDisplayString = "Ctrl+C" });
            menu.Items.Add(new ToolStripMenuItem("&Paste", null, (_, _) => Run(() => ClipboardCommandAsync("paste"))) { Enabled = editable, ShortcutKeyDisplayString = "Ctrl+V" });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Select &result", null, (_, _) => Run(() => CallAsync("selectResult", new { id = resultId }))) { Enabled = resultId != null });
            menu.Items.Add(new ToolStripMenuItem("Select &all", null, (_, _) => Run(() => CallAsync("selectAll"))) { ShortcutKeyDisplayString = "Ctrl+A" });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("&Help", null, (_, _) => Try(() => TopicRequested?.Invoke(help))) { Enabled = help > 0, ShortcutKeyDisplayString = "F1" });
            menu.Items.Add(new ToolStripMenuItem("&AI assistance", null, (_, _) => Try(() => AIRequested?.Invoke(resultId))));
            // the result in R: its script from the record of its run, with the recipe that record resolves to when there is one
            menu.Items.Add(new ToolStripMenuItem(continueInR, null, (_, _) => Try(() => RRequested?.Invoke(resultId))) { Enabled = hasRecord && resultId != null });
            if (chart)
            {
                // the chart under the pointer as a file: its own markup, or a picture drawn from it
                menu.Items.Add(new ToolStripSeparator());
                // a picture from the Graphical Model Designer carries its diagram, which opens there again; a double-click does the same
                if (diagram) menu.Items.Add(new ToolStripMenuItem("Edit &diagram", null, (_, _) => Run(async () => DiagramRequested?.Invoke((await CallAsync("contextDiagram")).GetString()))));
                menu.Items.Add(new ToolStripMenuItem("Save chart as &SVG…", null, (_, _) => Try(() => ChartSaveRequested?.Invoke("svg"))) { Enabled = vector });
                menu.Items.Add(new ToolStripMenuItem("Save chart as &PNG…", null, (_, _) => Try(() => ChartSaveRequested?.Invoke("png"))));
            }
            menu.Show(Cursor.Position);
        }
        // closing the report cancels what the editor was asked: that is not a failure to report
        catch (Exception ex) { if (!Closed()) Notice?.Invoke(ex.Message); }
        finally { deferral.Complete(); }
    }

    /// <summary>
    /// The R item of a result's context menu: Continue in R when the record of its run resolves to a recipe (a follow-on's, that of
    /// the analysis it continues), as the script written from that record will use it; otherwise Open data and settings in R.
    /// </summary>
    internal async Task<string> ContinueInRTextAsync(string resultId, bool hasRecord)
    {
        bool recipe = false;
        if (hasRecord && resultId != null)
            try
            {
                JsonElement entry = await RecordAsync(resultId);
                recipe = entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("record", out JsonElement record)
                         && record.ValueKind == JsonValueKind.Object && StatsDirect.R.RRecipes.Find(record) != null;
            }
            // the menu is shown all the same, also for a record of an opened report that is not as the program writes one (its
            // parameters not an object, say), which would otherwise end the program from the right-click: continuing in R then says why
            catch (Exception) { }
        return recipe ? "Continue in &R" : "Open data and settings in &R";
    }

    private void OpenExternal(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "mailto")
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception ex) { Notice?.Invoke(ex.Message); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { RetireContextMenu(); ready.TrySetCanceled(); foreach (var p in requests.Values) p.TrySetCanceled(); requests.Clear(); }
        base.Dispose(disposing);
    }
}

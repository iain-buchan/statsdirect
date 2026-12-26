using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StatsDirect.UI.WebReports;

/// <summary>
/// The AI conversation as a page: each message's Markdown rendered, R code blocks with Copy and Open in R (in the AI panes
/// inside one closed "Suggested R code" section per reply, after the explanation), the view following
/// a streamed reply while the reader is at its end.  The page gets the whole conversation after every change and renders only what
/// changed. Only the bundled page can load, and the host validates its action requests against the displayed conversation.
/// </summary>
internal sealed class ConversationView : UserControl
{
    internal const string Origin = "https://tutor.statsdirect.invalid";
    internal WebView2 Browser { get; private set; } = new() { Dock = DockStyle.Fill };
    private readonly string assets, userData;
    private TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private JsonObject last;      // the conversation as last given, sent again if the page loads afresh
    private int sequence, context;
    private bool starting, failed, disposing;
    internal Task Ready => ready.Task;
    /// <summary>A code block's button, "copy", "open" or "run", with the block's code, its message and its place among the
    /// message's R blocks; or, for all of a reply's R code, "copyAll", "runAll" or "openAll" with the blocks joined in order and -1.</summary>
    internal event Action<string, string, int, int> CodeRequested;
    /// <summary>A native worksheet action token and the selected option.</summary>
    internal event Action<string, string> WorksheetActionRequested;
    internal event Action<string> Notice;
    /// <summary>Opens a link the reader clicked, in the system browser unless a host says otherwise.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action<string> OpenLink { get; set; }
    /// <summary>One line more for the right-click menu, asked for each time it opens: its words and what it does, or null for none.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<(string Text, Action Run)?> MenuCommand { get; set; }

    internal ConversationView(string assetDirectory, string userDataDirectory)
    {
        assets = assetDirectory;
        userData = userDataDirectory;
        OpenLink = OpenExternal;
        Controls.Add(Browser);
        Load += async (_, _) => await InitializeAsync();
        VisibleChanged += async (_, _) => { if (Visible) await ReopenAsync(); };
    }

    private async Task InitializeAsync()
    {
        if (starting || disposing || IsDisposed) return;
        starting = true;
        var browser = Browser;
        try
        {
            if (!File.Exists(Path.Combine(assets, "conversation.html"))) throw new FileNotFoundException("The conversation page is missing.");
            CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, userData);
            if (!Current(browser)) return;
            await browser.EnsureCoreWebView2Async(environment);
            if (!Current(browser)) return;
            var core = browser.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.SetVirtualHostNameToFolderMapping("tutor.statsdirect.invalid", assets, CoreWebView2HostResourceAccessKind.DenyCors);
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.NewWindowRequested += (_, e) => { e.Handled = true; if (Current(browser) && e.IsUserInitiated) OpenLink?.Invoke(e.Uri); };
            // the browser's menu kept to copying: the rest, reloading among it, would lose the page's state or leave the conversation
            core.ContextMenuRequested += (_, e) =>
            {
                for (int i = e.MenuItems.Count - 1; i >= 0; i--)
                    if (e.MenuItems[i].Name is not ("copy" or "selectAll")) e.MenuItems.RemoveAt(i);
                if (!Current(browser) || MenuCommand?.Invoke() is not { } command) return;
                var item = environment.CreateContextMenuItem(command.Text, null, CoreWebView2ContextMenuItemKind.Command);
                item.CustomItemSelected += (_, _) => { if (Current(browser)) BeginInvoke(command.Run); };
                e.MenuItems.Add(item);
            };
            bool first = true;
            core.NavigationStarting += (_, e) =>
            {
                if (!Current(browser)) { e.Cancel = true; return; }
                bool local = e.Uri == Origin + "/conversation.html";
                if (local && first) { first = false; return; }
                e.Cancel = true;
                if (!local && e.IsUserInitiated) OpenLink?.Invoke(e.Uri);
            };
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) =>
            {
                if (!e.Request.Uri.StartsWith(Origin + "/", StringComparison.Ordinal))
                    e.Response = environment.CreateWebResourceResponse(null, 403, "External resources are disabled", "Content-Type: text/plain");
            };
            core.WebMessageReceived += (sender, e) => { if (Current(browser) && !failed) Receive(sender, e); };
            core.ProcessFailed += (_, _) => { if (Current(browser)) Fail(new InvalidOperationException("The conversation page stopped. Close and reopen the AI pane.")); };
            core.NavigationCompleted += (_, e) =>
            {
                if (!Current(browser) || failed) return;
                if (!e.IsSuccess) { if (e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) Fail(new IOException("The conversation page could not load: " + e.WebErrorStatus)); return; }
                if (last != null) Post(last);
                ready.TrySetResult();
            };
            core.Navigate(Origin + "/conversation.html");
        }
        catch (Exception ex) { if (Current(browser)) Fail(ex); }
    }

    private bool Current(WebView2 browser) => !disposing && !IsDisposed && browser == Browser && !browser.IsDisposed;

    // Close hides the pane, preserving conversation/drafts. On reopening, replace
    // a failed WebView rather than trying to post into its dead renderer. All
    // security restrictions are reapplied, and NavigationCompleted replays last.
    internal async Task ReopenAsync()
    {
        if (!failed || disposing || IsDisposed) return;
        failed = false;
        starting = false;
        var previous = Browser;
        Browser = new WebView2 { Dock = DockStyle.Fill };
        ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Controls.Remove(previous);
        previous.Dispose();
        Controls.Add(Browser);
        await InitializeAsync();
    }

    private void Fail(Exception ex)
    {
        if (disposing || IsDisposed) return;
        failed = true;
        if (ready.Task.IsCompleted) ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ready.TrySetException(ex);
        Notice?.Invoke(ex.Message + " If the WebView2 Runtime is missing, run StatsDirectSetup.exe to install it.");
    }

    private static bool Trusted(string source) => Uri.TryCreate(source, UriKind.Absolute, out var u) && u.GetLeftPart(UriPartial.Authority) == Origin;

    private void Receive(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!Trusted(e.Source)) return;
        try
        {
            if (e.WebMessageAsJson.Length > 1_000_000) return;
            using var json = JsonDocument.Parse(e.WebMessageAsJson);
            var m = json.RootElement;
            if (m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("action", out var action) || action.ValueKind != JsonValueKind.String) return;
            // A queued click from a different conversation must not act on the new one.
            if (!m.TryGetProperty("context", out var ctx) || ctx.ValueKind != JsonValueKind.Number || !ctx.TryGetInt32(out int requestedContext) || requestedContext != context) return;
            if (action.GetString() == "worksheetAnalysis")
            {
                ReceiveWorksheetAction(m, requestedContext);
                return;
            }
            if (action.GetString() != "code") return;
            string what = m.TryGetProperty("what", out var w) && w.ValueKind == JsonValueKind.String ? w.GetString() : "";
            string code = m.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : "";
            int messageIndex = m.TryGetProperty("messageIndex", out var mi) && mi.TryGetInt32(out int index) ? index : -1;
            int blockIndex = m.TryGetProperty("blockIndex", out var bi) && bi.TryGetInt32(out int block) ? block : -1;
            var messages = last?["messages"] as JsonArray;
            if (messages == null || messageIndex < 0 || messageIndex >= messages.Count) return;
            int request = m.TryGetProperty("request", out var rq) && rq.TryGetInt32(out int number) ? number : -1;
            if (what is "copyAll" or "runAll" or "openAll")
            {
                // Copy all R code and Run all blocks, offered on a reply with several R blocks: the program's own R blocks of the
                // saved reply, in the reply's order, only when they are an assistant's and show exactly the code the page sent for
                // each block.  Otherwise it says so, and neither copies nor runs anything.  Run all needs the R session, as Run does.
                // Open all in R is its counterpart where the code does not run in an R session.  None of the three is taken from
                // a conversation that does not offer them.
                bool session = last?["runInCurrentR"]?.GetValue<bool>() == true;
                if (last?["allRCodeActions"]?.GetValue<bool>() != true) return;
                if (what == "runAll" && (!session || Incomplete(messages[messageIndex]))) return;
                if (what == "openAll" && session) return;
                var shown = CompletedCodeBlocks.Codes(m);
                var all = CompletedCodeBlocks.ReadBlocks(MessageText(messages[messageIndex], "text")).Where(b => b.R).ToList();
                if (MessageText(messages[messageIndex], "role") != "assistant" || shown == null || all.Count == 0
                    || !all.Select(b => b.Shown).SequenceEqual(shown))
                { Notice?.Invoke(CompletedCodeBlocks.Unmatched); return; }
                CodeRequested?.Invoke(what, string.Join("\n\n", all.Select(b => b.Text)), messageIndex, -1);
                if (what == "copyAll" && request >= 0) Post(new JsonObject { ["action"] = "copied", ["request"] = request });
                return;
            }
            if (what is not ("copy" or "open" or "run") || code.Length == 0 || code.Length > 200_000) return;
            if (what != "copy" && (what == "run") != (last?["runInCurrentR"]?.GetValue<bool>() == true)) return;
            if (what == "run" && Incomplete(messages[messageIndex])) return;
            // The program reads the saved reply itself and uses its own text of the block the click means (learning-v1.1.13,
            // HOST-CONTRACT.md, Code blocks).  Open in R and Run: its R block at the page's position, only when that block shows the
            // text clicked and its R blocks before it show the code the page sent in "before".  Copy: the block shown with that
            // text, only when every block shown with it holds the same code.  The text is never looked for elsewhere for Open in R
            // or Run.  When there is no block it says so, and neither copies, opens nor runs another block.
            bool open = what is "open" or "run";
            var blocks = CompletedCodeBlocks.ReadBlocks(MessageText(messages[messageIndex], "text"));
            IReadOnlyList<string> before = null; bool beforeValid = true;
            if (open) before = CompletedCodeBlocks.Before(m, out beforeValid);
            int found = beforeValid ? CompletedCodeBlocks.Find(blocks, open ? blockIndex : -1, code, rOnly: open, before) : -1;
            if (found < 0) { Notice?.Invoke(CompletedCodeBlocks.Unmatched); return; }
            var chosen = open ? blocks.Where(b => b.R).ElementAt(found) : blocks[found];
            CodeRequested?.Invoke(what, chosen.Text, messageIndex, found);
            // The page's Copy button says "Copied" only once the program has copied.
            if (!open && request >= 0) Post(new JsonObject { ["action"] = "copied", ["request"] = request });
        }
        catch (Exception ex) { Notice?.Invoke(ex.Message); }
    }

    private void ReceiveWorksheetAction(JsonElement message, int requestedContext)
    {
        if (!message.TryGetProperty("token", out var tokenValue) || tokenValue.ValueKind != JsonValueKind.String
            || !message.TryGetProperty("choice", out var choiceValue) || choiceValue.ValueKind != JsonValueKind.String)
            return;
        string token = tokenValue.GetString(), choice = choiceValue.GetString();
        if (!Guid.TryParse(token, out _)) return;
        var source = Browser;
        // Return from WebMessageReceived before the confirmation opens a native modal.
        BeginInvoke(new Action(() =>
        {
            if (!Current(source) || failed || requestedContext != context || last?["worksheetAction"] is not JsonObject active
                || token != MessageText(active, "token")) return;
            bool allowed = MessageText(active, "kind") switch
            {
                "empty" => choice is "example" or "help",
                "compare" => choice is "guide" or "browse",
                "choose" => choice is "paired" or "independent",
                "paired-interval" or "independent-interval" => choice is "large" or "normal" or "non-normal" or "back"
                    || (choice == "plot" && MessageText(active, "kind") == "paired-interval" && active["canPlot"]?.GetValue<bool>() == true)
                    || (choice == "check" && active["canCheck"]?.GetValue<bool>() == true)
                    || (choice == "paired" && MessageText(active, "pairingQuestion").Length > 0),
                "clarify" => active["options"] is JsonArray options
                    && options.OfType<JsonObject>().Any(option => MessageText(option, "id") == choice),
                "confirm" => choice == "continue"
                    || (choice == "sample" && MessageText(active, "intervalAdvice").Length > 0)
                    // As the page offers them: Change sample choice with interval advice, Change design without it.
                    || (choice == "change" && MessageText(active, "intervalAdvice").Length == 0
                        && MessageText(active, "choice") is ("paired" or "independent")),
                _ => false
            };
            if (!allowed) return;
            try { WorksheetActionRequested?.Invoke(token, choice); }
            catch (Exception ex) { Notice?.Invoke(ex.Message); }
        }));
    }

    /// <summary>The whole conversation, its streamed reply and any current worksheet action. The page draws the earlier text as a line
    /// after that many messages, where another account took over.</summary>
    internal void Update(JsonArray messages, string partial, bool reset, bool collapseRCode = false, string welcome = "",
        JsonObject worksheetAction = null, bool runInCurrentR = false, bool allRCodeActions = false, int earlierMessages = 0, string earlierText = "")
    {
        var list = new JsonArray();
        foreach (var message in messages)
        {
            var item = new JsonObject { ["role"] = MessageText(message, "role"), ["text"] = MessageText(message, "text") };
            if (item["role"].GetValue<string>() == "assistant" && MessageText(message, "model") is { Length: > 0 } model)
                item["model"] = model;
            if (item["role"].GetValue<string>() == "assistant" && message is JsonObject row && row["worksheetReads"] is JsonArray reads)
            {
                item["worksheetReads"] = reads.DeepClone();
                if (row["worksheetDecision"] is JsonObject decision) item["worksheetDecision"] = decision.DeepClone();
                if (MessageText(row, "worksheetRowNotice") is { Length: > 0 } notice)
                    item["worksheetRowNotice"] = notice;
            }
            // A reply that was stopped before it was complete: the page keeps Copy on its completed code and offers no Run.
            if (Incomplete(message)) item["incomplete"] = true;
            list.Add(item);
        }
        if (reset || last?["runInCurrentR"]?.GetValue<bool>() != runInCurrentR) context++;
        var m = new JsonObject { ["action"] = "update", ["sequence"] = ++sequence, ["context"] = context, ["reset"] = reset, ["collapseRCode"] = collapseRCode, ["runInCurrentR"] = runInCurrentR, ["allRCodeActions"] = allRCodeActions, ["welcome"] = welcome, ["partial"] = partial ?? "", ["messages"] = list };
        if (worksheetAction != null) m["worksheetAction"] = worksheetAction.DeepClone();
        if (earlierMessages > 0) m["earlier"] = new JsonObject { ["count"] = earlierMessages, ["text"] = earlierText };
        last = m;
        if (!failed && ready.Task.IsCompletedSuccessfully) Post(m);
    }
    private static bool Incomplete(JsonNode node) => node is JsonObject o && o["incomplete"] is JsonValue v && v.TryGetValue(out bool yes) && yes;
    private static string MessageText(JsonNode node, string key) => node is JsonObject o && o[key] is JsonValue v && v.TryGetValue(out string s) ? s : "";
    private void Post(JsonObject m)
    {
        try { Browser.CoreWebView2?.PostWebMessageAsJson(m.ToJsonString()); }
        catch (Exception ex) { Notice?.Invoke(ex.Message); }
    }

    /// <summary>Waits until the page has applied the latest conversation given to it.</summary>
    internal async Task SettledAsync()
    {
        await Ready;
        for (int i = 0; i < 250; i++)
        {
            var state = await StateAsync();
            if (state.TryGetProperty("applied", out var applied) && applied.GetInt32() >= sequence) return;
            await Task.Delay(20);
        }
        throw new TimeoutException("The conversation page did not apply the latest messages.");
    }
    private async Task<JsonElement> JsAsync(string expression)
    {
        await Ready;
        string json = await Browser.CoreWebView2.ExecuteScriptAsync(expression);
        return JsonDocument.Parse(json).RootElement.Clone();
    }
    /// <summary>The page's state: count of messages, the streamed reply's length, renders, the scroll position and the text shown.</summary>
    internal Task<JsonElement> StateAsync() => JsAsync("conversation.state()");
    internal async Task<string> TextAsync() => (await StateAsync()).GetProperty("text").GetString();
    internal async Task<bool> EndInViewAsync() => (await StateAsync()).GetProperty("atEnd").GetBoolean();
    internal async Task<double> ScrollTopAsync() => (await StateAsync()).GetProperty("scrollTop").GetDouble();
    internal async Task<bool> SelectAsync(string text) => (await JsAsync("conversation.select(" + JsonSerializer.Serialize(text) + ")")).GetBoolean();
    internal async Task<string> SelectionAsync() => (await JsAsync("conversation.selection()")).GetString();
    internal async Task<bool> ScrollToTextAsync(string text) => (await JsAsync("conversation.scrollToText(" + JsonSerializer.Serialize(text) + ")")).GetBoolean();
    internal async Task<bool> ScrollToEndAsync() => (await JsAsync("conversation.scrollToEnd()")).GetBoolean();

    private void OpenExternal(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https")
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception ex) { Notice?.Invoke(ex.Message); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.disposing = true;
            ready.TrySetCanceled();
            Browser.Dispose();
        }
        base.Dispose(disposing);
    }
}

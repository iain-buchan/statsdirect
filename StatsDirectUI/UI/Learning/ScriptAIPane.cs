using StatsDirect.UI.ToolWindows;
using StatsDirect.UI.WebReports;
using System;
using System.IO;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StatsDirect.UI.Learning;

/// <summary>A dockable assistant with per-document conversations and locally reviewed worksheet proposals.</summary>
internal sealed partial class ScriptAIPane : IDisposable
{
    private const string WorksheetOpeningQuestion = "Do you want me to help you analyse your data?";
    private const string ShareWorkbookLabel = "Share open workbook data";
    /// <summary>What the pane shows for a reply that Gemini could not give. With nothing shared Gemini receives the typed
    /// question alone, and a question about the user's data makes it ask for a tool to look for them. StatsDirect blocks
    /// that request, so the message then names the step that lets Gemini see the data. Sharing that the organisation
    /// has turned off is not offered.</summary>
    internal static string GeminiFailureText(string message, bool nothingShared, bool worksheet, bool report) =>
        message != GeminiAcp.ToolBlocked || !nothingShared ? message
        : message + (worksheet
            ? " To let Gemini see this workbook, choose Workbook not shared below, tick " + ShareWorkbookLabel + " and confirm, then send your question again."
            : " To let Gemini see your " + (report ? "report" : "script") + " or data, choose Sharing options below, tick what to share and confirm, then send your question again.");
    /// <summary>What the conversation adds to that message: a link to the Help page closest to the question. The other
    /// assistants can search StatsDirect Help. Gemini cannot, so a question such as how to run an analysis makes it ask for a
    /// tool. The page is found on this computer, after the request was blocked, and nothing more is sent to Google.</summary>
    internal static string GeminiHelpLink(string message, bool questionOnly, string question, string helpDirectory)
    {
        if (message != GeminiAcp.ToolBlocked || !questionOnly
            || WorksheetAIHelp.ClosestPage(helpDirectory, question) is not { } page) return "";
        string title = page.S("title");
        const string product = " - StatsDirect";
        if (title.EndsWith(product, StringComparison.Ordinal)) title = title[..^product.Length];
        return "\n\nThis StatsDirect Help page may answer your question: [" + title.Replace("[", "").Replace("]", "") + "](" + page.S("url") + ")";
    }
    private string WithProvider => " with " + service.Tutor.ProviderName;
    /// <summary>What a clicked card answer is told in the conversation when the assistant must take it further and no
    /// account is connected. The card stays for the answer to be chosen again. StatsDirect for Mac says the same.</summary>
    internal const string ConnectFirstReply = AIConnectionText.ConnectFirst;
    /// <summary>StatsDirect's own question after I'm not sure on the investigation card. It is asked on this computer and
    /// nothing is sent until the user sends their description. StatsDirect for Mac asks the same.</summary>
    internal const string DescribeStudyQuestion = "What did you measure, and what would you like to find out? For example, you could say, ‘I measured blood pressure before and after treatment and want to know whether it changed.’";
    /// <summary>Added to that question when no account is connected. StatsDirect for Mac adds the same.</summary>
    private string ConnectToSendReply => " Connect to " + service.Tutor.ProviderName + " to send your reply.";
    private readonly LearningService service;
    private readonly UserControl view = new() { Dock = DockStyle.Fill, Font = new Font("Arial", 10) };
    private readonly ToolPaneSession session;
    private readonly Panel viewport = new() { Dock = DockStyle.Fill, AutoScroll = true, TabIndex = 1 };
    private readonly TableLayoutPanel layout = new() { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 2, Padding = new Padding(8) };
    private readonly TableLayoutPanel footer = new() { Dock = DockStyle.Bottom, ColumnCount = 1, RowCount = 4, Padding = new Padding(8, 0, 8, 6), TabIndex = 2 };
    private readonly FlowLayoutPanel sharing = new() { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
    internal readonly ConversationView Transcript;   // the conversation as a page: Markdown rendered, code blocks with their buttons
    internal readonly TextBox Composer = new() { Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, WordWrap = true, MaxLength = 4000, AccessibleName = "Question for the script assistant" };
    internal readonly CheckBox ShareScript = new() { AutoSize = true, Text = "Share this script and its R output" };
    internal readonly CheckBox ShareWorkbook = new() { AutoSize = true, Text = ShareWorkbookLabel };
    internal readonly CheckBox Acknowledge = new() { AutoSize = true };
    internal readonly Button Send = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Text = "Send" };
    private readonly Button stop = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Text = "Stop", Visible = false, Enabled = false };
    private readonly ToolStripMenuItem connection = new(AIConnectionText.Options) { Name = "aiOptions" };
    private readonly ToolTip detail = new();
    private readonly ToolStripMenuItem browseMethods = new("Browse methods") { Available = false };
    private readonly AIReplyActivity replyActivity = new();
    internal readonly LinkLabel SharingOptions = new() { Dock = DockStyle.Fill, Text = "Sharing for this session ▾", Margin = new Padding(6, 7, 3, 3) };
    private readonly Label status = new() { Name = "aiStatus", AutoSize = true, AutoEllipsis = true, Visible = false, Dock = DockStyle.Fill, AccessibleName = "AI status" };
    private readonly Label warning = new() { AutoSize = true };
    private readonly Label questionCaption = new() { Text = "Your reply", AutoSize = true, Dock = DockStyle.Fill };
    private readonly Label worksheetSelection = new() { Name = "worksheetSelection", AutoEllipsis = true, Dock = DockStyle.Top,
        Padding = new Padding(8, 0, 8, 3), ForeColor = SystemColors.GrayText, UseMnemonic = false };
    private readonly Dictionary<string, Conversation> conversations = new();
    private StatsDirectForm script;
    private readonly ToolStripLabel title = new("Script AI");
    private string focusedResultId;
    private Conversation chat;
    private Conversation renderedChat;
    private CancellationTokenSource pending;
    private frmSpreadsheetGear nextWorksheet;
    private bool refreshing, disposed, sharingExpanded, geminiRestricted;
    private HashSet<string> openWorkbookIds;
    private string partial = "", connectionStatus = "";
    private (AIConnectionState State, string Detail, AIProvider Provider) connectionShown;
    internal bool IsOpen => session.IsVisible;
    private sealed class Conversation
    {
        internal const string Unanswered = "unansweredAttempt";
        internal JsonArray Messages = new(); internal string Draft = ""; internal bool ShareScript, ExampleShared, ExampleOffered;
        // Earlier replies and follow-up questions can quote any previously shared document.
        // A narrower grant starts a new outbound history. The transcript remains available locally.
        private readonly HashSet<string> historyDocuments = new();
        private int historyStart;
        internal bool SentWithWorksheet;
        internal readonly object CopilotKey = new();
        internal string QuickDraft;
        internal void RetireSharedHistory()
        {
            if (historyDocuments.Count == 0) return;
            historyStart = Messages.Count;
            historyDocuments.Clear();
        }

        internal void UseDocuments(StatsDirectForm[] documents)
        {
            // A question that never reached the provider may have been returned to the composer.
            historyStart = Math.Min(historyStart, Messages.Count);
            var ids = documents.Select(d => d.Id()).ToHashSet();
            if (!historyDocuments.IsSubsetOf(ids)) RetireSharedHistory();
            historyDocuments.UnionWith(ids);
        }

        internal JsonArray ForProvider(JsonObject resumed, bool currentQuestionOnly)
        {
            // A pending question can join the request only through its own Yes. The local
            // permission exchange itself never goes out, even on a later approved turn.
            var rows = Messages.Skip(historyStart).Where(m => !ReferenceEquals(m, resumed)
                && !m.B(ChatGPTTutor.EarlierAccount) && !m.B(ChatGPTTutor.LocalReportPermissionAcknowledgement)
                && !m.B(LocalTurn) && !m.B(Unanswered));
            if (resumed != null && !resumed.B(LocalTurn)) rows = rows.Append(resumed);
            return new JsonArray(rows.TakeLast(currentQuestionOnly ? 1 : 40).Select(m => (JsonNode)new JsonObject
                { ["role"] = m.S("role"), ["text"] = m.S("text") }).ToArray());
        }

        internal void KeepInterrupted(JsonObject question, JsonObject response)
        {
            // Sharing can end while a reply is streaming. A partial answer arriving
            // after withdrawal belongs on the same side of the boundary as its question.
            bool retired = question != null && Messages.IndexOf(question) < historyStart;
            Messages.Add(response);
            if (retired) historyStart = Messages.Count;
        }
        // The reports whose analysis results the user has said AI Assist may read, by document ID. A new conversation
        // starts without any, and turning the workbook's sharing off forgets them, so that StatsDirect asks again.
        internal readonly HashSet<string> ReportsAllowed = new();
        // The report whose results the assistant last read in this conversation, by document ID.
        internal string ReportLastRead;
        // The answers given on the worksheet buttons for the method selection in hand, and whether the assistant's last
        // reply asked for a further detail, which a typed answer then continues. StatsDirect for Mac does the same.
        internal MethodAnswers MethodAnswers = new(); internal bool AwaitsMethodDetail, AwaitsStudyDescription;
        // The user's own words that decide how far the selection bounds the reads: the last typed question, or the question
        // a report permission answers. An answer chosen on a card keeps them. StatsDirect for Mac does the same.
        internal string ScopeQuestion = "";
        private bool shareWorkbook;
        internal bool ShareWorkbook
        {
            get => shareWorkbook;
            set
            {
                if (shareWorkbook && !value) RetireSharedHistory();
                shareWorkbook = value;
                if (!value) { ReportsAllowed.Clear(); ReportLastRead = null; }
            }
        }
        /// <summary>Another account has taken over. What was said and answered so far stays on this computer, and the next question starts afresh.</summary>
        internal void StartAfresh()
        {
            foreach (var message in Messages.OfType<JsonObject>()) message[ChatGPTTutor.EarlierAccount] = true;
            SentWithWorksheet = false;
            MethodAnswers = new(); AwaitsMethodDetail = AwaitsStudyDescription = false;
            RetireSharedHistory();
            ScopeQuestion = ""; ReportLastRead = null;
        }
    }
    internal frmSpreadsheetGear[] SharedWorkbooks => ShareWorkbook.Checked && !service.Tutor.DataSharingDisabled
        ? service.Documents.OfType<frmSpreadsheetGear>().Where(g => (!WorksheetMode || g == script) && !g.IsDisposed && !g.Disposing && g.MdiParent != null).ToArray()
        : Array.Empty<frmSpreadsheetGear>();
    private StatsDirectForm[] SharedDocuments
    {
        get
        {
            var workbooks = SharedWorkbooks;
            return !WorksheetMode && ShareScript.Checked && !service.Tutor.DataSharingDisabled
                && script is { IsDisposed: false, Disposing: false, MdiParent: not null }
                ? [script, .. workbooks] : workbooks;
        }
    }
    private bool ReportMode => script is frmReportWebView;
    internal bool WorksheetMode => script is frmSpreadsheetGear;
    private bool RunInCurrentR => script is frmScript { CanRunAISuggestion: true };
    private string WorksheetName => string.IsNullOrWhiteSpace(script?.Text) ? "Worksheet" : script.Text.Trim();
    internal ScriptAIPane(frmMain main, LearningService service)
    {
        this.service = service;
        openWorkbookIds = service.Documents.OfType<frmSpreadsheetGear>().Select(g => g.Id()).ToHashSet();
        Transcript = new ConversationView(Path.Combine(Configuration.SDConfiguration.InstallationDirectory, "Tutor"), Path.Combine(service.Storage, "WebView")) { Dock = DockStyle.Fill };
        Transcript.CodeRequested += RequestCode;
        Transcript.Notice += text => { if (!disposed) status.Text = text; };
        Transcript.WorksheetActionRequested += ChooseWorksheetAction;
        var heading = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top, TabIndex = 0, TabStop = true };
        var pop = new ToolStripMenuItem("Pop out");
        var more = new ToolStripDropDownButton("More") { Alignment = ToolStripItemAlignment.Right, Overflow = ToolStripItemOverflow.Never };
        more.DropDownItems.AddRange([new ToolStripMenuItem("New conversation", null, (_, _) => NewConversation()), browseMethods, pop,
            new ToolStripSeparator(), connection]);
        AddCopilotMenu(more);
        var report = new ToolStripMenuItem(AnswerReport.Command, null, (_, _) => ReportAnswer()) { Name = "reportAnswer", Available = false };
        more.DropDownItems.Add(report);
        more.DropDownOpening += (_, _) => report.Available = HasAIAnswer;
        Transcript.MenuCommand = () => HasAIAnswer ? (AnswerReport.Command, ReportAnswer) : null;
        var close = new ToolStripButton("Close") { Alignment = ToolStripItemAlignment.Right, Overflow = ToolStripItemOverflow.Never };
        heading.Items.AddRange([title, close, more]);

        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sharing.Controls.AddRange([warning, ShareScript, ShareWorkbook, Acknowledge]);
        layout.Controls.Add(sharing, 0, 0);
        Transcript.AccessibleName = "AI conversation";
        layout.Controls.Add(Transcript, 0, 1);
        viewport.Controls.Add(layout);

        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute));
        footer.Controls.Add(questionCaption, 0, 0);
        footer.Controls.Add(Composer, 0, 1);
        var actions = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 3, RowCount = 2 };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        actions.RowStyles.Add(new RowStyle(SizeType.Absolute));
        actions.RowStyles.Add(new RowStyle(SizeType.Absolute));
        actions.Controls.Add(Send, 0, 0);
        actions.Controls.Add(stop, 1, 0);
        actions.Controls.Add(SharingOptions, 2, 0);
        actions.Controls.Add(replyActivity, 0, 1);
        actions.SetColumnSpan(replyActivity, 3);
        footer.Controls.Add(actions, 0, 2);
        footer.Controls.Add(status, 0, 3);
        view.Controls.AddRange([viewport, footer, worksheetSelection, heading]);
        // WinForms uses device pixels for the initial floating minimum even when the form uses DPI scaling.
        int DpiPixels(int logical) => (logical * main.DeviceDpi + 95) / 96;
        session = new ToolPaneSession(main, view, "Script AI", DockStyle.Right, 440, new Size(500, 760),
            (floating, canDock) => { pop.Text = floating ? "Dock" : "Pop out"; pop.Enabled = !floating || canDock; }, () => Composer.Focus(), text => status.Text = text,
            minimumDockLength: 330, minimumWindowSize: new Size(DpiPixels(330), DpiPixels(310)));
        pop.Click += async (_, _) => await session.ToggleModeAsync(); close.Click += (_, _) => Hide();
        browseMethods.Click += (_, _) => BrowseWorksheetMethods();
        connection.Click += (_, _) => service.ShowAIOptions(view);
        ShareScript.CheckedChanged += (_, _) => ScopeChanged(); ShareWorkbook.CheckedChanged += (_, _) => ScopeChanged();
        Acknowledge.CheckedChanged += (_, _) => {
            if (refreshing || service.Tutor.DataSharingDisabled) return;
            var documents = SharedDocuments;
            if (documents.Length == 0)
            {
                SyncAcceptance();
                return;
            }
            if (Acknowledge.Checked) {
                // The user's own confirmation replaces the automatic one of an unchanged example workbook.
                if (chat != null) chat.ExampleShared = false;
                service.Sharing.Approve(documents.Select(d => d.Id()));
                sharingExpanded = false;
                if (status.Text is ExampleChangedNotice or "Review the selected content and confirm sharing for this session."
                    or "The open workbooks changed. Review their data and confirm sharing again.") status.Text = "";
                Composer.Focus();
            }
            else if (WorksheetMode)
            {
                chat.ExampleShared = false;
                chat.ReportsAllowed.Clear();
                service.Sharing.Withdraw(script.Id());
                Stop();
                if (ClearWorksheetAnalysisForSharing()) Render();
            }
            else service.RevokeAISharing();
            UpdateControls();
        };
        SharingOptions.LinkClicked += (_, _) =>
        {
            if (service.Tutor.DataSharingDisabled || pending != null) return;
            if (WorksheetMode) UpdateScopeTitle();
            sharingExpanded = !sharing.Visible;
            UpdateControls();
            if (!sharing.Visible) return;
            viewport.ScrollControlIntoView(sharing);
            if (ShareWorkbook.Checked && !Acknowledge.Checked) Acknowledge.Focus();
            else if (WorksheetMode) ShareWorkbook.Focus();
        };
        Send.Click += async (_, _) => await SendAsync(); stop.Click += (_, _) => Stop();
        Composer.KeyDown += (_, e) => { if (ComposerKey(e.KeyData)) { e.SuppressKeyPress = true; e.Handled = true; } };
        const string replyKeys = "Enter sends. Shift+Enter adds a line.";
        detail.SetToolTip(questionCaption, replyKeys);
        Composer.AccessibleDescription = replyKeys;
        worksheetSelection.TextChanged += (_, _) => { if (!disposed) detail.SetToolTip(worksheetSelection, worksheetSelection.Text); };
        // A hidden parent does not always raise VisibleChanged on its descendants.
        session.DockHost.Panel.VisibleChanged += (_, _) => replyActivity.RefreshHost();
        view.ParentChanged += (_, _) => replyActivity.RefreshHost();
        view.Disposed += (_, _) => detail.Dispose();
        // Hide does nothing for a tooltip that Windows showed by itself.
        status.MouseLeave += (_, _) => { if (!disposed && detail.GetToolTip(status).Length > 0) { detail.Active = false; detail.Active = true; } };
        status.TextChanged += (_, _) =>
        {
            if (disposed) return;
            status.Visible = status.Text.Length != 0;
            MarkStatus();
            FitContent();
        };
        void FitContent()
        {
            int width = Math.Max(120, viewport.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - layout.Padding.Horizontal - 12);
            warning.MaximumSize = new Size(width, 0);
            int fixedWidth = Math.Max(120, view.ClientSize.Width - footer.Padding.Horizontal - 12);
            var command = pending == null ? Send : stop;
            // As wide as its words, up to three fifths of the pane, where longer words take a second line and the sharing state
            // keeps its place. It is worked out each time, because popping out scales whatever size it finds.
            foreach (var button in new[] { Send, stop })
            {
                button.MinimumSize = new Size(button.Font.Height * 4, 0);
                button.MaximumSize = new Size(Math.Max(button.MinimumSize.Width, fixedWidth * 3 / 5), 0);
            }
            var commandSize = command.GetPreferredSize(Size.Empty);
            int sharingWidth = Math.Max(1, fixedWidth - commandSize.Width - command.Margin.Horizontal - SharingOptions.Margin.Horizontal);
            int sharingHeight = TextRenderer.MeasureText(SharingOptions.Text, SharingOptions.Font,
                new Size(sharingWidth, int.MaxValue), TextFormatFlags.WordBreak).Height;
            // AutoSize can measure a label before the percent column wraps it. Reserve the wrapped height explicitly.
            questionCaption.MaximumSize = replyActivity.MaximumSize = new Size(fixedWidth, 0);
            int controlsHeight = Math.Max(commandSize.Height + command.Margin.Vertical, sharingHeight + SharingOptions.Margin.Vertical);
            int progressHeight = pending == null ? 0 : replyActivity.GetPreferredSize(new Size(fixedWidth, 0)).Height + replyActivity.Margin.Vertical;
            actions.RowStyles[0].Height = controlsHeight;
            actions.RowStyles[1].Height = progressHeight;
            footer.RowStyles[2].Height = controlsHeight + progressHeight;
            worksheetSelection.Height = worksheetSelection.Font.Height + worksheetSelection.Padding.Vertical;
            // Make room for a wrapped allowance notice, keeping the composer and transcript usable in short panes.
            int statusLines = Math.Clamp(view.ClientSize.Height / status.Font.Height - 14, 3, 7);
            status.MaximumSize = new Size(fixedWidth, status.Font.Height * statusLines + 8);
            // A tooltip only for words that are cut off. Windows 11 keeps a tooltip until the pointer moves away, and after a click on Send
            // the pointer rests here: a tooltip that repeated the message lay over Send and took the next click.
            bool cut = TextRenderer.MeasureText(status.Text, status.Font, new Size(fixedWidth - status.Padding.Horizontal, int.MaxValue),
                TextFormatFlags.WordBreak).Height + status.Padding.Vertical > status.MaximumSize.Height + status.Font.Height / 2;
            string whole = cut ? status.Text : "";
            if (!disposed && detail.GetToolTip(status) != whole) detail.SetToolTip(status, whole);
            // AutoSize checkboxes can clip wrapped text at high DPI. Measure the full label
            // and keep a scrollable minimum height for the conversation in small panes.
            foreach (var box in new[] { ShareScript, ShareWorkbook, Acknowledge })
            {
                box.AutoSize = false;
                int glyph = Math.Max(24, box.Font.Height);
                box.Size = new Size(width, Math.Max(glyph, TextRenderer.MeasureText(box.Text, box.Font, new Size(Math.Max(1, width - glyph), int.MaxValue), TextFormatFlags.WordBreak).Height) + 8);
            }
            int replyLines = view.ClientSize.Height < Composer.Font.Height * 15 ? 2 : 3;
            int captionHeight = questionCaption.PreferredHeight + questionCaption.Margin.Vertical;
            int replyHeight = Composer.Font.Height * replyLines + 12;
            int statusHeight = status.Text.Length == 0 ? 0 : status.PreferredHeight + status.Margin.Vertical;
            footer.RowStyles[0].Height = captionHeight;
            footer.RowStyles[1].Height = replyHeight;
            footer.RowStyles[3].Height = statusHeight;
            footer.Height = footer.Padding.Vertical + captionHeight + replyHeight + controlsHeight + progressHeight + statusHeight;
            Transcript.MinimumSize = new Size(0, Transcript.Font.Height * 4 + 12);
        }
        // Docking the footer resizes the viewport. Do not change the footer's height from within that dock layout.
        view.ClientSizeChanged += (_, _) => FitContent();
        view.FontChanged += (_, _) => FitContent();
        viewport.ClientSizeChanged += (_, _) => layout.MinimumSize = new Size(0, viewport.ClientSize.Height);
        layout.MinimumSize = new Size(0, viewport.ClientSize.Height);
        replyActivity.TextChanged += (_, _) => FitContent();
        Send.TextChanged += (_, _) => FitContent(); Send.VisibleChanged += (_, _) => FitContent(); SharingOptions.TextChanged += (_, _) => FitContent();
        foreach (var box in new[] { ShareScript, ShareWorkbook, Acknowledge }) box.TextChanged += (_, _) => FitContent();
        FitContent();
    }
    internal void FollowWorksheet(frmSpreadsheetGear worksheet)
    {
        if (disposed || !IsOpen || !WorksheetMode
            || worksheet is not { IsDisposed: false, Disposing: false, MdiParent: not null }) return;
        if (pending != null)
        {
            // Let the original conversation receive the reply; keep only the latest workbook selected.
            nextWorksheet = worksheet == script ? null : worksheet;
            return;
        }
        if (worksheet != script) Open(worksheet, takeFocus: false);
    }

    internal void Open(StatsDirectForm document, string resultId = null, bool takeFocus = true)
    {
        if (IsOpen && WorksheetMode && pending != null && document is frmSpreadsheetGear worksheet)
        {
            FollowWorksheet(worksheet);
            if (takeFocus) session.Show(true);
            return;
        }
        nextWorksheet = null;
        if (script != document)
        {
            SaveDraft(); Stop(); ClearWorksheetAnalysis(); status.Text = ""; connectionShown = default;
            UnbindDocument();
            script = document; script.FormClosed += ScriptClosed;
            if (script is frmSpreadsheetGear grid)
            {
                script.TextChanged += WorksheetTitleChanged;
                grid.WorkbookContentsChanged += WorkbookContentsChanged;
                grid.WorkbookSelectionChanged += WorkbookSelectionChanged;
            }
            if (script is frmScript rScript) rScript.ScriptLanguageChanged += ScriptLanguageChanged;
            if (!conversations.TryGetValue(document.Id(), out chat))
                conversations[document.Id()] = chat = new Conversation { ShareScript = !WorksheetMode && service.ShareAIDocument, ShareWorkbook = !WorksheetMode && service.ShareAIWorkbook };
            // The example workbook as distributed holds the published example data only, so its conversation starts with
            // sharing on and confirmed. A change to the workbook withdraws that (ReviewExampleSharing). An open pane follows
            // a new window before its file loads, so the contents' arrival starts the sharing too (QueueWorksheetRefresh).
            StartExampleSharing();
            bool exampleChanged = ReviewExampleSharing(announce: false);
            if (WorksheetMode && !HasSharingApproval([document])) chat.ShareWorkbook = false;
            if (exampleChanged) status.Text = ExampleChangedNotice;
            refreshing = true; Composer.Text = chat.Draft; ShareScript.Checked = chat.ShareScript; ShareWorkbook.Checked = chat.ShareWorkbook; refreshing = false;
            if (!WorksheetMode) { service.ShareAIDocument = ShareScript.Checked; service.ShareAIWorkbook = ShareWorkbook.Checked; }
            sharingExpanded = !WorksheetMode; partial = "";
        }
        focusedResultId = resultId;
        UpdateScopeTitle();
        ShareScript.Visible = !WorksheetMode;
        Acknowledge.Text = WorksheetMode
            ? "This workbook contains no information that identifies people."
            : "I have checked the documents selected above contain no person identifiers. Remember this confirmation for those documents during this session.";
        if (!WorksheetMode)
        {
            Composer.AccessibleName = ReportMode ? "Question for the report assistant" : "Question for the script assistant";
        }
        RefreshWorksheetContents();
        UpdateWorksheetSelection();
        if (pending == null) RefreshWorksheetGuidance();
        RefreshWorkbooks(); SyncAcceptance(); Render(); UpdateConnection();
        if (takeFocus)
        {
            session.Show(true);
            _ = Transcript.ReopenAsync();
            _ = service.CheckConnectionAsync();
        }
    }
    private void UpdateScopeTitle()
    {
        // For providers without local tools, the selected range travels with Send. Show this before consent,
        // and on reviewing an existing grant, including the unchanged public Example workbook.
        string privacy = WorksheetMode
            ? "Remove names, IDs and anything else that could identify someone before sharing."
            : "Workbook sharing includes every open workbook. Do not share person-identifiable data: remove names, dates of birth, patient IDs and identifying free text.";
        warning.Text = service.Tutor.UsesSnapshots
            ? privacy + " " + AIConnectionText.SnapshotWorkbooks + (service.Tutor.IsCopilot ? " " + AIConnectionText.CopilotContext : "") : privacy;
        if (service.Tutor.IsGemini)
            warning.Text += " Google may review shared content. Leave out confidential information. Earlier messages are not sent again.";
        ShareScript.Text = (ReportMode ? "Share this report and its displayed results" : "Share this script and its output") + WithProvider;
        title.Text = WorksheetMode ? "Worksheet AI — " + WorksheetName.Limit(24) : ReportMode ? "Report AI" : "Script AI";
        session.SetTitle(WorksheetMode ? "Worksheet AI — " + WorksheetName : title.Text);
        if (!WorksheetMode)
        {
            title.ToolTipText = title.Text;
            ShareWorkbook.Text = ShareWorkbookLabel + WithProvider;
            return;
        }
        string name = WorksheetName;
        // The display name can be identical for files in different folders. Show the full path when asking the user to share one.
        bool duplicate = script.Path != null && service.Documents.OfType<frmSpreadsheetGear>()
            .Any(grid => grid != script && !grid.IsDisposed && !grid.Disposing && grid.MdiParent != null
                && string.Equals(grid.Text.Trim(), name, StringComparison.OrdinalIgnoreCase));
        title.ToolTipText = duplicate ? script.Path : name;
        ShareWorkbook.Text = ShareWorkbookLabel + " (" + (duplicate ? script.Path : name) + ")" + WithProvider;
    }

    private void WorksheetTitleChanged(object sender, EventArgs e)
    {
        ReviewExampleSharing();
        UpdateScopeTitle();
        UpdateControls();
    }
    private void ScriptLanguageChanged(object sender, EventArgs e) => Render();

    internal void RefreshWorkbooks()
    {
        if (disposed || chat == null) return;
        var ids = service.Documents.OfType<frmSpreadsheetGear>().Where(g => !g.IsDisposed && !g.Disposing && g.MdiParent != null).Select(g => g.Id()).ToHashSet();
        bool changed = !openWorkbookIds.SetEquals(ids);
        openWorkbookIds = ids;
        if (changed && !WorksheetMode && ShareWorkbook.Checked && !service.Tutor.DataSharingDisabled)
        {
            service.RevokeAISharing();
            status.Text = "The open workbooks changed. Review their data and confirm sharing again.";
            return;
        }
        SyncAcceptance(); UpdateControls();
    }
    internal void SessionSharingChanged()
    {
        Stop();
        if (ClearWorksheetAnalysis()) Render();
        foreach (var conversation in conversations.Values)
        {
            conversation.RetireSharedHistory();
            conversation.ReportsAllowed.Clear();
            if (!conversation.ExampleShared) continue;
            conversation.ExampleShared = false;
            conversation.ShareWorkbook = false;
        }
        if (WorksheetMode) TurnOffWorksheetSharing();
        SyncAcceptance();
        sharingExpanded = !WorksheetMode;
        UpdateControls();
    }

    /// <summary>
    /// The account that the questions went to has signed out, or another has taken its place. Nothing that was allowed, staged
    /// or under way for it counts any more, in any document's conversation.
    /// </summary>
    internal void RecipientChanged(bool anotherAccount)
    {
        if (disposed) return;
        if (anotherAccount)
        {
            ForgetOpenedAnalysis();
            foreach (var conversation in conversations.Values) conversation.StartAfresh();
        }
        SessionSharingChanged();
        Render();
    }

    private const string ExampleSharedNotice = "Sharing the public Example workbook";
    private const string ExampleChangedNotice = "The example workbook has changed, so its sharing is off. Check its data and confirm sharing again.";

    /// <summary>
    /// Shares the current workbook without asking, once per conversation, when it is the example workbook as distributed
    /// and no administrator policy restricts sharing. Returns whether it did.
    /// </summary>
    private bool StartExampleSharing()
    {
        if (chat == null || chat.ExampleOffered || !WorksheetMode || service.Tutor.DataSharingDisabled
            || script is not frmSpreadsheetGear { IsDistributedExample: true }) return false;
        chat.ExampleOffered = true;
        chat.ShareWorkbook = chat.ExampleShared = true;
        return true;
    }

    /// <summary>The contents of the pane's workbook arrived or changed: start or end the example workbook's sharing.</summary>
    private void WorksheetContentsArrived()
    {
        ReviewExampleSharing();
        if (!StartExampleSharing()) return;
        refreshing = true;
        ShareWorkbook.Checked = true;
        refreshing = false;
        SyncAcceptance();
        sharingExpanded = false;
        UpdateControls();
    }

    /// <summary>
    /// Ends the automatic sharing of an example workbook that is no longer as distributed, or is closed. Sharing it again
    /// then takes the user's own confirmation, as for any workbook. Returns whether the current conversation's sharing ended.
    /// </summary>
    private bool ReviewExampleSharing(bool announce = true)
    {
        bool currentEnded = false;
        foreach (var (id, conversation) in conversations)
        {
            if (!conversation.ExampleShared) continue;
            var grid = service.Documents.OfType<frmSpreadsheetGear>().FirstOrDefault(g => !g.IsDisposed && g.Id() == id);
            if (grid is { IsDistributedExample: true }) continue;
            conversation.ExampleShared = false;
            conversation.ShareWorkbook = false;
            if (!ReferenceEquals(chat, conversation) || !WorksheetMode) continue;
            currentEnded = true;
            if (!announce) continue;
            Stop();
            ClearWorksheetAnalysisForSharing();
            TurnOffWorksheetSharing();
            SyncAcceptance();
            status.Text = ExampleChangedNotice;
            Render();
            UpdateControls();
        }
        return currentEnded;
    }

    private void TurnOffWorksheetSharing()
    {
        refreshing = true;
        ShareWorkbook.Checked = false;
        refreshing = false;
        if (chat != null) chat.ShareWorkbook = false;
        sharingExpanded = false;
    }
    private frmSpreadsheetGear AutomaticallySharedExample =>
        chat?.ExampleShared == true && script is frmSpreadsheetGear { IsDistributedExample: true } example ? example : null;

    private bool HasSharingApproval(StatsDirectForm[] documents) =>
        (documents.Length == 1 && ReferenceEquals(documents[0], AutomaticallySharedExample))
        || service.Sharing.Accepts(documents.Select(d => d.Id()));

    private void SyncAcceptance()
    {
        refreshing = true;
        Acknowledge.Checked = HasSharingApproval(SharedDocuments);
        refreshing = false;
    }
    private void ScopeChanged()
    {
        if (refreshing || service.Tutor.DataSharingDisabled) return;
        bool worksheetCheckboxFocused = WorksheetMode && ShareWorkbook.Focused;
        if (WorksheetMode)
        {
            Stop();
            if (ClearWorksheetAnalysisForSharing()) Render();
        }
        else
        {
            service.ShareAIDocument = ShareScript.Checked;
            service.ShareAIWorkbook = ShareWorkbook.Checked;
        }
        SyncAcceptance();
        // With nothing shared there is nothing to confirm, so the reminder to confirm sharing goes too.
        if (SharedDocuments.Length == 0 && status.Text == "Review the selected content and confirm sharing for this session.") status.Text = "";
        sharingExpanded = WorksheetMode ? ShareWorkbook.Checked && !Acknowledge.Checked : !Acknowledge.Checked;
        if (chat != null)
        {
            if (chat.ShareScript && !ShareScript.Checked) chat.RetireSharedHistory();
            chat.ShareScript = ShareScript.Checked;
            chat.ShareWorkbook = ShareWorkbook.Checked;
        }
        UpdateControls();
        if (worksheetCheckboxFocused && !sharing.Visible) SharingOptions.Focus();
    }
    internal void UpdateConnection()
    {
        if (disposed) return;
        // The status line says why there is no connection, until there is one again. It leaves other messages alone.
        var tutor = service.Tutor;
        var now = (tutor.State, tutor.Detail, tutor.Provider);
        if (now != connectionShown)
        {
            if (now.Provider != connectionShown.Provider && script != null) UpdateScopeTitle();
            connectionShown = now;
            string text = now.State switch
            {
                AIConnectionState.Offline => AIConnectionText.OfflineFor(now.Provider),
                AIConnectionState.SignedOut => now.Detail ?? "",
                _ => ""
            };
            if (text.Length != 0 || status.Text == connectionStatus) ShowConnectionStatus(text);
        }
        SyncAcceptance();
        UpdateControls();
        if (chat?.Messages.Any(message => message.B(ChatGPTTutor.EarlierAccount)) == true) Render();
    }
    private void ShowConnectionStatus(string text) => status.Text = connectionStatus = text;

    // A Send that sent nothing, or sent less than was shared, must not look as if nothing happened (Iain, 21 December 2026,
    // on a refusal that only the plain status line reported: "Nothing happens if I click send").
    private string statusWarning;
    internal bool StatusWarns => statusWarning != null;
    internal string StatusWarning => statusWarning;
    private void Warn(string text)
    {
        statusWarning = text.Length == 0 ? null : text;
        status.Text = text;
        MarkStatus();
    }
    private void MarkStatus()
    {
        if (statusWarning != status.Text) statusWarning = null;
        bool warns = statusWarning != null, contrast = SystemInformation.HighContrast;
        status.BackColor = !warns ? Color.Empty : contrast ? SystemColors.Highlight : Color.FromArgb(255, 241, 196);
        status.ForeColor = !warns ? Color.Empty : contrast ? SystemColors.HighlightText : Color.FromArgb(77, 52, 0);
        status.Padding = warns ? new Padding(6, 4, 6, 4) : Padding.Empty;
        status.AccessibleName = status.Text.Length == 0 ? "AI status"
            : warns ? "AI status. Please note. " + status.Text : "AI status. " + status.Text;
    }
    private void UpdateControls()
    {
        var tutor = service.Tutor;
        bool snapshots = tutor.UsesSnapshots;
        var securityLevel = tutor.SecurityLevel;
        bool busy = pending != null, disabled = securityLevel == AISecurityLevel.AIRestricted;
        bool sharingRestricted = securityLevel != AISecurityLevel.Unrestricted;
        // Returning to level 1 must not revive a previous Gemini grant, including a Yes to read a report.
        // Record the transition before revocation, which updates the controls synchronously.
        bool wasRestricted = geminiRestricted;
        geminiRestricted = tutor.IsGemini && sharingRestricted;
        if (geminiRestricted && !wasRestricted) service.RevokeAISharing();
        if (tutor.IsGemini && worksheetAction?.Interval != null && RefreshWorksheetGuidance()) Render();
        var documents = SharedDocuments;
        bool share = !sharingRestricted && documents.Length > 0;
        bool approved = share && HasSharingApproval(documents), needsApproval = share && !approved;
        var state = tutor.State;
        string restriction = disabled ? tutor.ProviderRestriction ?? ChatGPTTutor.PolicyMessage : null;
        // Before there is a connection the same button makes one, whether or not sharing is confirmed. It sends only as Send.
        bool sendEnabled = !busy && state switch
        {
            AIConnectionState.Connected => !needsApproval,
            AIConnectionState.Restoring or AIConnectionState.Disabled => false,
            _ => true
        };
        if (!sendEnabled && Send.Focused) Composer.Focus();
        Send.Enabled = sendEnabled;
        Send.Text = AIConnectionText.SendButton(state, tutor.Provider);
        string sendHelp = restriction ?? AIConnectionText.SendHelp(state, tutor.Account, tutor.Provider, tutor.ProviderLocked);
        if (Send.AccessibleDescription != sendHelp) { Send.AccessibleDescription = sendHelp; detail.SetToolTip(Send, sendHelp); }
        Send.Visible = !busy;
        stop.Enabled = busy;
        stop.Visible = replyActivity.Visible = busy;
        connection.ToolTipText = connection.AccessibleDescription = restriction ?? AIConnectionText.ConnectionHelp(state, tutor.Account, tutor.Provider, tutor.ProviderLocked);
        browseMethods.Enabled = !busy && !disabled;
        ShareWorkbook.Enabled = !busy && !sharingRestricted;
        Acknowledge.Enabled = !busy && share;
        ShareScript.Enabled = !WorksheetMode && ShareWorkbook.Enabled;
        if (disabled && (ClearWorksheetAnalysis() || WorksheetMode)) Render();
        SharingOptions.Enabled = !busy && !sharingRestricted;
        bool showSharing = !sharingRestricted && (sharingExpanded || WorksheetMode && needsApproval);
        sharing.Visible = showSharing;
        warning.Visible = !WorksheetMode || needsApproval || snapshots;
        string sharingHelp = geminiRestricted && !disabled ? AIConnectionText.SharingPolicy(tutor.Provider)
            : snapshots && !sharingRestricted ? warning.Text : null;
        if (SharingOptions.AccessibleDescription != sharingHelp)
        {
            SharingOptions.AccessibleDescription = sharingHelp;
            detail.SetToolTip(SharingOptions, sharingHelp);
        }
        Acknowledge.Visible = !WorksheetMode || share;
        if (disabled) SharingOptions.Text = restriction;
        else if (sharingRestricted && WorksheetMode && !tutor.IsGemini)
            SharingOptions.Text = "Workbook sharing disabled by your organisation. Send shares your question with " + (snapshots ? tutor.ProviderName : "OpenAI") + ".";
        else if (sharingRestricted) SharingOptions.Text = AIConnectionText.SharingPolicy(tutor.Provider);
        else if (WorksheetMode)
            SharingOptions.Text = approved && AutomaticallySharedExample != null ? ExampleSharedNotice
                : needsApproval ? "Confirm workbook sharing"
                : (approved ? "Workbook shared" : "Workbook not shared") + (showSharing ? " ▴" : " ▾");
        else
            SharingOptions.Text = showSharing ? "Sharing for this session ▴" : share
                ? Acknowledge.Checked ? "Confirmed: " + (ShareScript.Checked ? (ReportMode ? "report " : "script/output ") : "") + (ShareWorkbook.Checked ? "+ all open workbooks " : "") + "· Review sharing ▸" : "Review sharing ▸"
                : "Question only · Sharing options ▸";
    }
    private void SaveDraft() { if (chat != null) chat.Draft = Composer.Text; }
    private void Render()
    {
        if (chat == null || disposed) return;
        int earlier = chat.Messages.Count(message => message.B(ChatGPTTutor.EarlierAccount));
        // Every assistant shows a reply's explanation first and its R code in one closed Suggested R code section after it,
        // with all the R actions inside: there is no row of R buttons under the conversation. The script and report
        // assistants offer Copy all R code for several blocks; the worksheet assistant has Copy and Open in R on each block.
        Transcript.Update(chat.Messages, partial, renderedChat != chat, collapseRCode: true, allRCodeActions: !WorksheetMode,
            welcome: WorksheetMode && !service.Tutor.Disabled
                ? (!workbookHasData ? "This workbook is empty." : service.Tutor.IsGemini
                    ? "What statistical question would you like to ask?" : WorksheetOpeningQuestion) : "",
            worksheetAction: VisibleWorksheetAction?.Display(), runInCurrentR: RunInCurrentR,
            earlierMessages: earlier, earlierText: AIConnectionText.EarlierMessages(service.Tutor.Account, service.Tutor.Provider));
        renderedChat = chat;
    }
    /// <summary>Enter in the question box sends, as the ChatGPT prompt does; Shift+Enter adds a line, as in the calculator.  True when the key was taken as Send.</summary>
    internal bool ComposerKey(Keys key)
    {
        if ((key & Keys.KeyCode) != Keys.Enter || (key & Keys.Shift) != 0) return false;
        _ = SendAsync();
        return true;
    }
    /// <summary>How long a question waits for a result that is still on its way into a report it reads.</summary>
    private static readonly TimeSpan ReportSettleLimit = TimeSpan.FromSeconds(5);

    /// <summary>
    /// A result may still be on its way into a report when a question is sent: an analysis that has just run, or its chart,
    /// perhaps in a report window that is still starting, as when Yes is answered at once to the offer to interpret it. The
    /// report is read once those edits have landed, so that StatsDirect's lines and the assistant's read see the same report.
    /// Past the limit the report is read as it stands, and a report that then changes during the turn is refused as before.
    /// StatsDirect for Mac waits likewise.
    /// </summary>
    private static async Task ReportSettledAsync(frmReportWebView report)
    {
        try { await report.LearningReport.SettledAsync().WaitAsync(ReportSettleLimit); }
        catch (TimeoutException) { }
    }

    /// <summary>The lines of a question for the newest analysis results of a report the user has allowed. A report that cannot be read here leaves the question as it was.</summary>
    private static async Task<string> NewestResultLinesAsync(frmReportWebView report, QuestionContext context)
    {
        await ReportSettledAsync(report);
        var view = report.LearningReport;
        long revision = view.Revision;
        var main = report.MdiParent;
        var active = main?.ActiveMdiChild;
        bool Current() => !report.IsDisposed && !report.Disposing && main != null && report.MdiParent == main
            && main.ActiveMdiChild == active && view.Revision == revision;
        JsonNode result;
        try
        {
            var results = await ReportAIContext.AnalysisResultsAsync(report, 0, includeResultIds: true);
            if (!Current()) return null;
            result = QuestionLines.ResultForNotes(results.A("results"));
        }
        catch (Exception error) when (error is not OperationCanceledException) { return null; }
        if (result == null) return null;
        string lines = QuestionLines.ForResult(result);
        string id = result.S("id");
        if (id.Length == 0) return lines;
        try
        {
            context.Check();
            var entry = JsonNode.Parse((await view.RecordAsync(id)).GetRawText()) as JsonObject;
            return Current() ? QuestionLines.Join(lines, context.ReportSourceNote(entry?["record"])) : null;
        }
        catch (Exception error) when (error is not OperationCanceledException) { return Current() ? lines : null; }
    }
    internal Task SendAsync(string choiceAnswer = null, bool isClarificationReply = false, string[] helpTopics = null,
        string methodInvestigation = null, MethodAnswers methodAnswers = null, bool notTwoColumns = false) =>
        SendQuestionAsync(choiceAnswer, isClarificationReply, helpTopics, methodInvestigation, methodAnswers, notTwoColumns: notTwoColumns);

    private async Task SendQuestionAsync(string choiceAnswer, bool isClarificationReply, string[] helpTopics = null,
        string methodInvestigation = null, MethodAnswers methodAnswers = null, ReportPermission reportPermission = null,
        bool notTwoColumns = false)
    {
        if (pending != null || chat == null || script?.IsDisposed != false) return;
        // Only an explicit Send or the permission card for a report can start a Gemini turn.
        // A delayed method-selection card must never supply a previous answer.
        bool gemini = service.Tutor.IsGemini;
        if (gemini && reportPermission == null && (choiceAnswer != null || isClarificationReply)) return;
        if (service.Tutor.State == AIConnectionState.Restoring)
        {
            // While the provider is connecting, a typed No still answers the report card as its No button does, sending nothing.
            // Anything else waits in the question box, a typed Yes with its card (StatsDirect for Mac does the same).
            if (choiceAnswer == null && WorksheetMode) TryAnswerTypedReportPermission(Composer.Text, noOnly: true);
            return;
        }
        if (service.Tutor.Disabled) { Warn(service.Tutor.ProviderRestriction ?? ChatGPTTutor.PolicyMessage); UpdateControls(); return; }
        if (choiceAnswer == null && ConfirmEditedQuickDraft()) return;
        if (choiceAnswer == null && WorksheetMode
            && (TryAnswerTypedReportPermission(Composer.Text) || (gemini && TryStartGeminiGuide())
                || TryAnswerTypedWorksheetClarification(Composer.Text.Trim()))) return;
        var origin = script;
        var current = chat;
        bool CanStartReportRead()
        {
            if (reportPermission == null) return true;
            if (!ReferenceEquals(worksheetAction?.Permission, reportPermission)) return false;
            if (ReportForPermission(reportPermission) != null) return true;
            ClearWorksheetAnalysis();
            status.Text = ReportPermissionChanged;
            Render();
            return false;
        }
        if (!CanStartReportRead()) return;
        if (choiceAnswer == null && TryCopilotShortcut(Composer.Text.Trim())) return;
        if (!service.Tutor.Connected)
        {
            // Connecting and sending are two steps. Nothing goes out because a connection came back: the question waits in
            // its box, with the account beside Send, for the user to send it.
            if (isClarificationReply && choiceAnswer != null && reportPermission == null)
            {
                // An answer chosen on a question card that the assistant must take further. The card stays, so that the
                // answer can be chosen again once the provider is connected and then goes with its Help page and the answers
                // already given. The question box is left as it is. The conversation says what is needed, once.
                // StatsDirect for Mac does the same.
                string reply = service.Tutor.UsesSnapshots ? $"Connect to {service.Tutor.ProviderName} first. Then choose your answer again." : ConnectFirstReply;
                if (current.Messages.Count < 2 || current.Messages[^2].S("text") != choiceAnswer
                    || current.Messages[^1].S("text") != reply)
                {
                    AddLocalExchange(choiceAnswer, reply);
                    Render();
                }
            }
            // Keep a report permission card available after sign-in. Its Yes is not a draft question.
            else if (reportPermission == null && choiceAnswer != null && Composer.Text.Length == 0) Composer.Text = choiceAnswer;
            await service.ConnectAsync(view);
            return;
        }
        // The account that Send named. The question goes to that one or stays here.
        string recipient = service.Tutor.Account.Recipient;
        int recipientRevision = service.RecipientRevision;
        bool sent = false;
        if (isClarificationReply && service.Tutor.DataSharingDisabled) { UpdateControls(); return; }
        if (WorksheetMode && RefreshWorksheetContents()) Render();
        string typedAtSend = Composer.Text, question = reportPermission?.Question?.S("text") ?? choiceAnswer ?? typedAtSend.Trim();
        if (question.Length == 0) { Warn("Enter a question."); return; }
        if (ReviewExampleSharing()) return;
        // The selection at Send bounds the reads of this question (SelectionBounds).
        var sendSelection = WorksheetMode && origin is frmSpreadsheetGear selectedGrid && CanCheckWorksheetSelection(selectedGrid)
            ? selectedGrid.LearningSelectionBounds() : null;
        RefreshWorkbooks(); SyncAcceptance();
        bool guidanceOnly = service.Tutor.DataSharingDisabled;
        // What the organisation's policy says. For Gemini guidanceOnly also becomes true below when nothing is shared.
        bool policyOnly = guidanceOnly;
        bool worksheetMode = WorksheetMode;
        StatsDirectForm[] approved = guidanceOnly ? [] : SharedDocuments;
        // A short request such as "help me interpret" needs a local decision before Google
        // sees the question. A one-time Yes authorises one displayed result, never its worksheet.
        bool explainResult = gemini && worksheetMode && !guidanceOnly && ChatGPTTutor.IsGeminiExplanation(question);
        var latestReport = gemini && worksheetMode && !guidanceOnly && !ShareWorkbook.Checked && approved.Length == 0
            && (reportPermission?.LatestOnly == true || (reportPermission == null &&
                (explainResult || System.Text.RegularExpressions.Regex.IsMatch(question,
                    @"\b(interpret(?:ation|ing)?|report|results?|findings?|output|explain (?:this|these|it)|what does (?:this|it) mean)\b",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))))
            ? origin.MdiParent?.ActiveMdiChild as frmReportWebView : null;
        if (gemini && approved.Length == 0 && latestReport == null) guidanceOnly = true;
        // The numbers are worked out here for Claude and Gemini as for Copilot: exact, and nothing leaves the computer.
        bool localSummary = service.Tutor.UsesSnapshots && worksheetMode && choiceAnswer == null && CopilotLocalSummary.Matches(question);
        bool localExplanation = service.Tutor.IsCopilot && (worksheetMode || ReportMode) &&
            (question.Length <= 180 && ExplainResult.IsMatch(question)
             || question.Equals(PairedOfferAnswer, StringComparison.OrdinalIgnoreCase));
        if (approved.Length > 0 && !HasSharingApproval(approved))
        {
            // the reason the confirmation lapsed, when the open workbooks changed, stands; the general reminder otherwise
            Warn(status.Text == "The open workbooks changed. Review their data and confirm sharing again." ? status.Text : "Review the selected content and confirm sharing for this session.");
            return;
        }
        using var request = new CancellationTokenSource(); pending = request;
        bool reportMode = ReportMode;
        string investigation = methodInvestigation ?? worksheetAction?.Clarification?.Investigation;
        // The card leaves the conversation as the question starts. A card answer keeps its card until here, so that an
        // answer that cannot be sent yet (no account, sharing to confirm) can be chosen again.
        if (ClearWorksheetAnalysis()) Render();
        // A typed answer to the assistant's question about a remaining detail continues the method selection in hand. Any
        // other typed question starts a fresh one. The recorded answers never travel under a policy that restricts data
        // sharing. StatsDirect for Mac does the same (WorksheetAIPane.swift, submit). After I'm not sure on the
        // investigation card, what the user types next continues the selection too: it is their description of the study.
        // The answers, and with them the cards that are not shown again, last no longer than the selection: a later typed
        // question that answers nothing the assistant asked starts afresh.
        bool typed = choiceAnswer == null;
        if (typed || reportPermission != null) current.ScopeQuestion = question;
        var continuation = methodAnswers
            ?? (typed && (current.AwaitsMethodDetail || current.AwaitsStudyDescription) ? current.MethodAnswers : null);
        var confirmedAnswers = gemini || guidanceOnly || !worksheetMode ? null : continuation?.Copy();
        if (confirmedAnswers != null) current.MethodAnswers = confirmedAnswers;
        else if (typed || question == GuidanceQuestion) current.MethodAnswers = new();
        current.AwaitsMethodDetail = false;
        // The description that answers StatsDirect's own question goes with the Help's Statistical Method Selection page.
        bool describesStudy = typed && current.AwaitsStudyDescription && confirmedAnswers?.IsUnsure("goal") == true;
        if (describesStudy && helpTopics == null) helpTopics = ["methods/method_selection.htm"];
        bool declinedRedundantCard = false;
        JsonObject asked = null;
        QuestionContext context = null;
        WorksheetAction reportCard = null;
        string answeringModel = null;
        JsonObject AssistantMessage(string message, string model = null)
        {
            var item = new JsonObject { ["role"] = "assistant", ["text"] = message };
            if (!string.IsNullOrEmpty(model)) item["model"] = model;
            if (worksheetMode && context != null) context.AttachWorksheetReads(item);
            else item["rData"] = context?.RData;
            return item;
        }
        // StatsDirect's question about the report is its card alone. A turn that had already read worksheet cells keeps
        // a line for its Data used note.
        void AskToReadReport()
        {
            if (context?.HasWorksheetReads == true) current.Messages.Add(AssistantMessage(WorksheetReadBeforeReportNote));
            partial = "";
            if (chat == current && script == origin && IsOpen) worksheetAction = reportCard;
        }
        if (!worksheetMode) sharingExpanded = false;
        // Until the first words of the answer. What Gemini thinks is neither shown nor kept.
        void ShowActivity(string words)
        {
            if (!disposed && pending == request && partial.Length == 0) replyActivity.Text = words;
        }
        void ShowThinking() => ShowActivity(AIReplyActivity.GeminiThinking);
        void ShowQuiet() => ShowActivity(AIReplyActivity.GeminiQuiet);
        replyActivity.Text = AIReplyActivity.InProgress;
        service.Tutor.Thinking += ShowThinking;
        service.Tutor.Quiet += ShowQuiet;
        UpdateControls();
        try
        {
            context = new QuestionContext(approved, true, request.Token, service.Sharing, service.Tutor, guidanceOnly,
                trackWorksheetReads: worksheetMode, automaticExample: worksheetMode && approved.Length > 0 ? AutomaticallySharedExample : null);
            if (worksheetMode && sendSelection != null && approved.Contains(origin)
                && !SelectionBounds.AsksBeyond(current.ScopeQuestion, sendSelection.DataRows))
                context.BoundBySelection(sendSelection, SelectionBounds.NamesSelection(current.ScopeQuestion));
            if (localExplanation || localSummary)
            {
                // Use the same scoped snapshot as an online question, but never dispatch this turn,
                // even if the data are unsupported or the account changes while the report settles.
                void CheckLocal()
                {
                    context.Check();
                    if (disposed || !IsOpen || pending != request || script != origin || chat != current
                        || !service.Tutor.UsesSnapshots || localExplanation && !service.Tutor.IsCopilot
                        || recipientRevision != service.RecipientRevision
                        || service.Tutor.Account?.Recipient != recipient || policyOnly != service.Tutor.DataSharingDisabled
                        || approved.Length > 0 && !HasSharingApproval(approved))
                        throw new OperationCanceledException();
                }
                CheckLocal();
                string answer;
                if (policyOnly)
                    answer = "Your organisation restricts document access. Use the analysis menu or ask a general statistical question.";
                else if (localSummary)
                {
                    var data = approved.Length == 1 && approved.Contains(origin) ? await context.SnapshotSelectionAsync(blockOnly: true) : null;
                    context.CheckSnapshot(blockOnly: true);
                    answer = CopilotLocalSummary.Explain(question, data);
                }
                else if (!approved.Contains(origin) || origin.MdiParent?.ActiveMdiChild is not frmReportWebView active
                    || active.IsDisposed || active.Disposing || reportMode && active != origin)
                    answer = "For a local explanation, bring the paired t test report to the front and check that it is available to AI Assist.";
                else
                {
                    await active.LearningReport.SettledAsync().WaitAsync(ReportSettleLimit, request.Token);
                    CheckLocal();
                    CheckActive();
                    long revision = active.LearningReport.Revision;
                    if (worksheetMode && reportPermission == null && !current.ReportsAllowed.Contains(active.Id()))
                    {
                        var localQuestion = RecordLocalQuestion();
                        worksheetAction = ReportPermissionCard(active, revision, localQuestion);
                        status.Text = "This explanation stays on this computer.";
                        Render();
                        return;
                    }
                    JsonObject page;
                    if (reportMode && !question.Contains("latest", StringComparison.OrdinalIgnoreCase))
                    {
                        // In the report pane "this" means the focused result, even with a newer entry below.
                        var (snapshot, _) = await ReportAIContext.SnapshotAsync(active, focusedResultId, includeSource: false);
                        var focus = snapshot["focusedResult"];
                        if (!string.IsNullOrEmpty(focusedResultId) && focus.S("id") != focusedResultId)
                            throw new InvalidOperationException(ReportPermissionChanged);
                        page = new JsonObject { ["offset"] = 0, ["results"] = new JsonArray(focus?.DeepClone()) };
                    }
                    else page = await ReportAIContext.AnalysisResultsAsync(active, 0);
                    CheckLocal();
                    CheckActive();
                    if (active.LearningReport.Revision != revision) throw new InvalidOperationException(ReportPermissionChanged);
                    if (!CopilotLocalResult.TryExplain(page, out answer))
                        answer = "I can explain a complete paired t test here. For another result, type a specific question or start it with “Ask Copilot: ” and review sharing before sending.";
                    void CheckActive()
                    {
                        if (active.IsDisposed || active.Disposing || origin.MdiParent?.ActiveMdiChild != active
                            || reportPermission != null && ReportForPermission(reportPermission) != active)
                            throw new InvalidOperationException(ReportPermissionChanged);
                    }
                }
                CheckLocal();
                if (reportPermission?.Question == null) RecordLocalQuestion();
                FinishLocal(answer);
                return;

                JsonObject RecordLocalQuestion()
                {
                    var local = new JsonObject { ["role"] = "user", ["text"] = question, [LocalTurn] = true };
                    current.Messages.Add(local);
                    if (choiceAnswer == null)
                    {
                        if (Composer.Text == typedAtSend) Composer.Clear();
                        if (current.Draft == typedAtSend) current.Draft = "";
                    }
                    return local;
                }
            }
            await context.CaptureReportsAsync(focusedResultId);
            // The Gemini dispatcher builds its snapshot directly from the validated consent object.
            var initial = gemini || guidanceOnly ? new JsonObject() : context.InitialContext();
            // With the workbook shared the assistant has the selection's address. How many columns it spans is said outright:
            // the Help's two comparisons are for two sets of measurements. Nothing is read from the cells for it.
            if (!gemini && worksheetMode && !guidanceOnly && approved.Contains(origin) && origin is frmSpreadsheetGear { IsDisposed: false } spanGrid
                && spanGrid.SelectedColumnSpan() is int selectedColumns)
                initial["selectedColumns"] = selectedColumns;
            // An answer that StatsDirect handed over in place of its card for two sets of measurements says why, in the same
            // words as the tools: the assistant without tools has no other way to know, and with the workbook unshared it is
            // told nothing else of the selection.
            if (!gemini && worksheetMode && !guidanceOnly && notTwoColumns) initial["selectionNote"] = SelectionNotTwoColumns;
            var tools = gemini ? new JsonArray() : context.Tools;
            WorksheetAnalysisTarget analysisTarget = null;
            WorksheetCommand[] analysisCommands = [];
            string methodList = null;
            WorksheetAction stagedAnalysis = null;
            bool worksheetShared = worksheetMode && approved.Contains(origin);
            // The report in front is offered whenever the workbook is shared, by the user's own confirmation or by the
            // automatic sharing of the unchanged example workbook. Its results are read only after the user has answered
            // Yes to StatsDirect's own question about that report (Iain's ruling of 29 November 2026).
            // Snapshot providers have no results tool. General guidance should not interrupt the conversation with
            // an unrelated permission card. A previous Yes is valid only for that same report and conversation.
            bool considerReport = latestReport != null || worksheetShared && (explainResult || !service.Tutor.UsesSnapshots || reportPermission != null ||
                service.Tutor.IsCopilot && question.StartsWith(CopilotPrefix, StringComparison.OrdinalIgnoreCase)
                    && question.Length <= 200 && ExplainResult.IsMatch(question[CopilotPrefix.Length..].Trim()) ||
                System.Text.RegularExpressions.Regex.IsMatch(question,
                    @"\b(report|results?|interpret(?:ation)?|output|findings?|alternative|analysis|analyses|confidence interval|p[- ]?value)\b",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant));
            if (considerReport && origin.MdiParent?.ActiveMdiChild is frmReportWebView { IsDisposed: false, Disposing: false } arriving)
            {
                if (latestReport != null || explainResult)
                    await arriving.LearningReport.SettledAsync().WaitAsync(ReportSettleLimit);
                else
                    await ReportSettledAsync(arriving);
                context.Check();
                if (gemini && arriving != origin.MdiParent?.ActiveMdiChild)
                    throw new InvalidOperationException(ReportPermissionChanged);
            }
            var report = considerReport ? origin.MdiParent?.ActiveMdiChild as frmReportWebView : null;
            if (latestReport != null && (report != latestReport || report.IsDisposed || report.Disposing
                || !service.Tutor.IsGemini || service.Tutor.Account?.Recipient != recipient || ShareWorkbook.Checked))
                throw new InvalidOperationException(ReportPermissionChanged);
            long reportRevision = report?.LearningReport.Revision ?? 0;
            void CheckReportPermission()
            {
                if (reportPermission != null && (report == null || chat != current || script != origin || !IsOpen
                    || !ReferenceEquals(report, ReportForPermission(reportPermission))))
                    throw new InvalidOperationException(ReportPermissionChanged);
            }
            CheckReportPermission();
            // What StatsDirect can see for itself is said in the question's own text (QuestionLines): whether the analysis
            // in hand included agreement and, for a paired t result, which way its difference runs. In the worksheet that
            // comes from the newest results of a report the user has allowed in this conversation: the report in front or,
            // with no report in front, the report last read while it is still open. Nothing of a report is used before the
            // user's Yes. A report or a script with its own AI Assist: from what is shared with the question. With a
            // workbook shared, the question also says that its data can be read in this turn.
            string questionLines = null;
            if (!gemini && considerReport)
            {
                var allowed = report ?? origin.MdiParent?.MdiChildren.OfType<frmReportWebView>()
                    .FirstOrDefault(open => !open.IsDisposed && !open.Disposing && open.Id() == current.ReportLastRead);
                if (allowed != null && (reportPermission != null || current.ReportsAllowed.Contains(allowed.Id())))
                {
                    questionLines = await NewestResultLinesAsync(allowed, context);
                    context.Check();
                    // The report in front, once allowed, is read before the user is asked for anything it shows.
                    if (report != null) questionLines = QuestionLines.Join(questionLines, QuestionLines.Report);
                }
            }
            else if (!gemini && !worksheetMode && !guidanceOnly) questionLines = context.QuestionLinesFor(origin);
            if (!gemini && approved.OfType<frmSpreadsheetGear>().Any()) questionLines = QuestionLines.Join(questionLines, QuestionLines.Data);
            if (report != null && !gemini)
                tools.Add(QuestionContext.Tool(ChatGPTTutor.WorksheetReportResultsTool,
                    "Read displayed analysis results from the report in front, newest first. Use for a question about results or an alternative to an analysis. Returns text and method names, with no chart images, original run data or other report content. Use nextOffset for another page. StatsDirect asks the user for permission itself before the first read of a report.",
                    new() { ["offset"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0 } }));
            string helpDirectory = Configuration.SDConfiguration.HelpDirectory;
            // Only a confirmed worksheet question carries the method list to Gemini.
            if (gemini && worksheetShared && !(explainResult && report != null) && origin.MdiParent is frmMain geminiMenus)
                methodList = WorksheetCommandPicker.Catalogue(geminiMenus.WorksheetCommands());
            if (worksheetMode && !gemini)
            {
                // The answers given on the worksheet buttons go with the question, so that the assistant moves on from them.
                if (confirmedAnswers?.Details() is { Length: > 0 } confirmedDetails)
                    initial["confirmedStudyDetails"] = new JsonArray(confirmedDetails.Select(detail => (JsonNode)detail).ToArray());
                // So do the details answered with I'm not sure: the assistant works each out from what the user says, and the
                // same list is not shown again.
                if (confirmedAnswers?.UnsureDetails() is { Length: > 0 } unsureDetails)
                    initial["unsureStudyDetails"] = new JsonArray(unsureDetails.Select(detail => (JsonNode)detail).ToArray());
                if (workbookHasData && !current.Messages.Any(message => message.S("role") == "assistant" && !message.B(ChatGPTTutor.EarlierAccount)))
                {
                    // StatsDirect's opening question stands at the start of a conversation, not where another account takes it up.
                    if (current.Messages.Count == 0) initial["openingQuestion"] = WorksheetOpeningQuestion;
                    initial["methodSelection"] = WorksheetAIHelp.MethodSelectionGuide();
                }
                // "I'm not sure" on a StatsDirect card: the relevant page of the bundled Statistical Method Selection Help goes
                // with the question, so that the assistant explains the choices in the Help's own words.
                if (helpTopics != null)
                {
                    var helpPages = new JsonArray();
                    foreach (string helpTopic in helpTopics)
                        try { helpPages.Add(WorksheetAIHelp.ReadTopic(helpDirectory, helpTopic)); }
                        catch (Exception error) when (error is InvalidOperationException or ArgumentException) { }
                    if (helpPages.Count > 0) initial["methodSelectionHelp"] = helpPages;
                }
                tools.Add(QuestionContext.Tool(WorksheetAIHelp.SearchTool,
                    "Search the full packaged StatsDirect Help using keywords. Returns excerpts, links and topic IDs.",
                    new() { ["query"] = new JsonObject { ["type"] = "string", ["maxLength"] = 200 } }, "query"));
                tools.Add(QuestionContext.Tool(WorksheetAIHelp.ReadTopicTool,
                    "Read a full packaged StatsDirect Help topic by its topic ID from search. If nextOffset is present, use it to continue reading.",
                    new()
                    {
                        ["topic"] = new JsonObject { ["type"] = "string", ["maxLength"] = 200 },
                        ["offset"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0 }
                    }, "topic"));
                var grid = (frmSpreadsheetGear)origin;
                // Claude and Microsoft Copilot have no tool to look a method up: they are given StatsDirect's own list.
                if (service.Tutor.UsesSnapshots && grid.MdiParent is frmMain menus)
                    methodList = WorksheetCommandPicker.Catalogue(menus.WorksheetCommands());
                if (workbookHasData && grid.MdiParent is frmMain main && ReferenceEquals(main.ActiveMdiChild, grid)
                    && !main.InOperation && !main.LearningCalculationRunning)
                {
                    try { analysisTarget = grid.CaptureWorksheetAnalysisTarget(worksheetShared); }
                    catch (InvalidOperationException) { /* The question can proceed without a local analysis target. */ }
                    if (analysisTarget != null)
                    {
                        analysisCommands = main.WorksheetCommands();
                        tools.Add(QuestionContext.Tool(ChatGPTTutor.WorksheetMethodSearchTool,
                            "Find native methods in the Analyse picker by name, menu path or operation. Returns up to eight public method descriptions and IDs. It does not inspect the worksheet.",
                            new() { ["query"] = new JsonObject { ["type"] = "string", ["maxLength"] = 120 } }, "query"));
                        tools.Add(WorksheetAnalysisToolDefinition());
                        tools.Add(QuestionContext.Tool(ChatGPTTutor.WorksheetTTestChoiceTool,
                            "Open the Help decision tree for a quantitative comparison of two groups or two sets of measurements. It is not for more than two. Omit design when the study design is unclear. Use paired for matched pairs and independent for two independent samples. The card considers the relevant counts and distributions locally. This tool shares no diagnostic data and runs no analysis.",
                            new() { ["design"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("paired", "independent") } }));
                        if (!guidanceOnly)
                            tools.Add(QuestionContext.Tool(ChatGPTTutor.WorksheetClarificationTool,
                                "Show clickable answers for the next missing detail: goal, outcome scale or study design. When asking for the scale, pass design only if the user already stated that the comparison is paired or independent. Wait for the answer. Does not inspect the worksheet or run an analysis.",
                                new()
                                {
                                    ["dimension"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("goal", "scale", "design") },
                                    ["design"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("paired", "independent") }
                                }, "dimension"));
                    }
                }
            }
            string reference = gemini || (guidanceOnly && !worksheetMode) ? "" : initial.ToJsonString();
            if (reference.Length > 28000) throw new InvalidOperationException("The shared context is too large. Close some workbooks or turn off workbook sharing for this question.");
            if (reportPermission != null)
            {
                context.Check();
                CheckReportPermission();
                if (!reportPermission.LatestOnly) current.ReportsAllowed.Add(reportPermission.Id);
            }
            var userMessage = new JsonObject { ["role"] = "user", ["text"] = choiceAnswer ?? question, ["rSource"] = context.RSource };
            current.UseDocuments(approved);
            if (reportPermission?.Question != null)
                userMessage[ChatGPTTutor.LocalReportPermissionAcknowledgement] = true;
            current.Messages.Add(userMessage); asked = userMessage;
            if (choiceAnswer == null)
            {
                // Only the question sent leaves the question box, and only while the box (or the conversation's draft) holds exactly what
                // the box held at Send: a newer draft typed while the context was gathered or a report was read stays, a line break or
                // spaces typed after the question included, as does the draft of another conversation on view.
                if (typedAtSend.Trim() == question)
                {
                    if (chat == current && Composer.Text == typedAtSend) Composer.Clear();
                    if (current.Draft == typedAtSend) current.Draft = "";
                }
            }
            partial = ""; Render();
            status.Text = WorksheetMode ? "" : guidanceOnly ? "Sending your question…" : approved.Length == 0
                ? "Sending the question and conversation only…" : "Sending the confirmed context…";

            Task<JsonNode> CallTool(string name, JsonObject args)
            {
                if (name == ChatGPTTutor.WorksheetReportResultsTool && report != null)
                    return ReadWorksheetReportAsync(args);
                if (worksheetMode && name == WorksheetAIHelp.SearchTool)
                {
                    context.Check();
                    if (args.Count != 1 || args["query"] is not JsonValue queryValue || !queryValue.TryGetValue<string>(out var query) || query.Length is < 1 or > 200)
                        throw new ArgumentException("Provide one search query of up to 200 characters.");
                    return Task.FromResult<JsonNode>(new JsonObject { ["topics"] = WorksheetAIHelp.Search(helpDirectory, query) });
                }
                if (worksheetMode && name == WorksheetAIHelp.ReadTopicTool)
                {
                    context.Check();
                    if (args.Any(pair => pair.Key is not ("topic" or "offset")) || args["topic"] is not JsonValue topicValue
                        || !topicValue.TryGetValue<string>(out var topic) || topic.Length is < 1 or > 200)
                        throw new ArgumentException("Choose a topic ID returned by Help search.");
                    int offset = 0;
                    if (args.TryGetPropertyValue("offset", out var offsetNode)
                        && (offsetNode is not JsonValue value || !value.TryGetValue(out offset) || offset < 0))
                        throw new ArgumentException("Use a non-negative Help text offset.");
                    return Task.FromResult<JsonNode>(WorksheetAIHelp.ReadTopic(helpDirectory, topic, offset));
                }
                if (worksheetMode && name == ChatGPTTutor.WorksheetMethodSearchTool)
                {
                    context.Check();
                    if (analysisTarget == null || args.Count != 1 || args["query"] is not JsonValue queryValue
                        || !queryValue.TryGetValue<string>(out var query) || query.Length is < 1 or > 120 || string.IsNullOrWhiteSpace(query))
                        throw new ArgumentException("Provide one method name or search term of up to 120 characters.");
                    var matches = WorksheetCommandPicker.Search(analysisCommands, query).Where(command => command.CanRun).Take(8);
                    return Task.FromResult<JsonNode>(new JsonObject
                    {
                        ["methods"] = new JsonArray(matches.Select(command => (JsonNode)new JsonObject
                        {
                            ["id"] = command.Id, ["name"] = command.Name, ["menuPath"] = command.MenuPath, ["operation"] = command.Operation
                        }).ToArray())
                    });
                }
                if (worksheetMode && name == ChatGPTTutor.WorksheetClarificationTool)
                {
                    context.Check();
                    if (analysisTarget == null || guidanceOnly || service.Tutor.DataSharingDisabled)
                        throw new InvalidOperationException("Choose an active worksheet before offering analysis choices.");
                    if (args.Any(pair => pair.Key is not ("dimension" or "design")) || args["dimension"] is not JsonValue dimensionValue
                        || !dimensionValue.TryGetValue<string>(out var dimension))
                        throw new ArgumentException("Choose goal, scale or design.");
                    var clarification = AnalysisClarification.Create(dimension);
                    string statedDesign = null;
                    if (args.TryGetPropertyValue("design", out var designNode)
                        && (dimension != "scale" || designNode is not JsonValue designValue
                            || !designValue.TryGetValue(out statedDesign) || statedDesign is not ("paired" or "independent")))
                        throw new ArgumentException("Include paired or independent design only when asking about measurement scale.");
                    // A detail the user has already answered on a button is not asked again: no card is shown and the
                    // assistant gets the answer back. StatsDirect for Mac does the same.
                    if (confirmedAnswers?.Answer(dimension) is { } confirmedAnswer)
                    {
                        declinedRedundantCard = true;
                        return Task.FromResult<JsonNode>(new JsonObject
                        {
                            ["state"] = "already_answered",
                            ["answer"] = confirmedAnswer,
                            ["message"] = "No card was shown. Use this confirmed answer and continue with the next relevant detail or method."
                        });
                    }
                    // A detail answered with I'm not sure is not put to the user as the same list again. No card is shown,
                    // and the assistant is told to work it out from what the user says. StatsDirect for Mac does the same.
                    if (confirmedAnswers?.IsUnsure(dimension) == true)
                        return Task.FromResult<JsonNode>(new JsonObject
                        {
                            ["state"] = "user_unsure",
                            ["message"] = dimension == "goal"
                                ? "No card was shown. The user has seen these answers and chose I'm not sure, and StatsDirect asked them to describe the study in their own words. Do not show this list again and do not tell the user to select from it. Work this detail out from their description, say what you concluded, and continue with the next missing detail or the method. Ask one plain question only if the description leaves it open."
                                : "No card was shown. The user has seen these answers and chose I'm not sure. Do not show this list again and do not tell the user to select from it. Use what they have described, or ask about a concrete feature of their study in everyday language. Then say what you concluded and continue with the next missing detail or the method."
                        });
                    if (stagedAnalysis != null) throw new InvalidOperationException("A worksheet action is already waiting.");
                    if (dimension == "scale")
                        clarification = clarification with
                        {
                            Investigation = confirmedAnswers?.Value("goal")
                                ?? (investigation is "within" or "independent" or "association" or "agreement" ? investigation
                                    : statedDesign == "paired" ? "within" : statedDesign)
                        };
                    stagedAnalysis = new WorksheetAction("clarify", CaptureCurrentGuidanceTarget(analysisTarget), Clarification: clarification);
                    return Task.FromResult<JsonNode>(new JsonObject
                    {
                        ["state"] = "awaiting_clarification",
                        ["message"] = "The question and its answers are shown in the chat. Ask the user to choose an answer."
                    });
                }
                if (worksheetMode && name == ChatGPTTutor.WorksheetTTestChoiceTool)
                {
                    context.Check();
                    if (analysisTarget == null || service.Tutor.Disabled)
                        throw new InvalidOperationException("Choose an active worksheet before offering a study-design choice.");
                    if (stagedAnalysis != null) throw new InvalidOperationException("A worksheet action is already waiting.");
                    string requestedDesign = null;
                    if (args.Count != 0 && (args.Count != 1 || args["design"] is not JsonValue designValue
                        || !designValue.TryGetValue(out requestedDesign) || requestedDesign is not ("paired" or "independent")))
                        throw new ArgumentException("Omit design or set it to paired or independent.");
                    // The size and distribution card belongs to an interval or ratio comparison of two groups or two sets of
                    // measurements. Against answers the user gave on the buttons it is not shown. StatsDirect for Mac does the same.
                    static JsonNode NotApplicable(string message, string answer = null)
                    {
                        var declined = new JsonObject { ["state"] = "not_applicable" };
                        if (answer != null) declined["answer"] = answer;
                        declined["message"] = message;
                        return declined;
                    }
                    if (confirmedAnswers?.Answer("scale") is { } confirmedScale && confirmedAnswers.Value("scale") != "interval")
                    {
                        declinedRedundantCard = true;
                        return Task.FromResult(NotApplicable("No card was shown. Use the confirmed scale and ask only for details relevant to that scale.", confirmedScale));
                    }
                    if (confirmedAnswers?.Value("goal") is "association" or "agreement")
                        return Task.FromResult(NotApplicable("No card was shown. Use the confirmed goal to continue with an association or agreement method."));
                    string cardDesign = confirmedAnswers?.Value("design") ?? requestedDesign;
                    if (cardDesign is not (null or "paired" or "independent"))
                        return Task.FromResult(NotApplicable("No card was shown. The confirmed design needs a more specific question about repetitions or clusters."));
                    // Nor is it shown for three or more columns of measurements: it compares two. The assistant is told only
                    // that the selection is not the card's two columns.
                    if (analysisTarget.Grid.CountSelectedMeasurementColumns() >= SeveralMeasurementColumns)
                        return Task.FromResult(NotApplicable(TwoColumnsOnly("No card was shown: the card compares two columns of measurements")));
                    IntervalDecision interval = cardDesign == null ? null : new IntervalDecision(cardDesign == "paired");
                    stagedAnalysis = new WorksheetAction(interval?.Kind ?? "choose", CaptureCurrentGuidanceTarget(analysisTarget), Interval: interval);
                    return Task.FromResult<JsonNode>(new JsonObject
                    {
                        ["state"] = interval == null ? "awaiting_design" : "awaiting_distribution",
                        ["message"] = interval == null
                            ? "Ask the user to choose “Same people or units” or “Separate groups” in the chat."
                            : "The decision card is shown. It checks the two selected columns on the user's computer, with a Shapiro–Wilk test of normality for smaller samples, and suggests a branch. If two columns are not selected, ask the user to select them and choose the card's Check button. Do not ask the user whether the data are normally distributed. Ask them to review the card."
                    });
                }
                if (worksheetMode && name == ChatGPTTutor.WorksheetAnalysisTool)
                {
                    context.Check();
                    if (analysisTarget == null || service.Tutor.Disabled)
                        throw new InvalidOperationException("Choose an active worksheet before asking for a local analysis proposal.");
                    if (stagedAnalysis != null) throw new InvalidOperationException("An analysis is already waiting for the user to review.");
                    if (args.Count != 1 || args["methodId"] is not JsonValue idValue
                        || !idValue.TryGetValue<string>(out var methodId) || methodId.Length is < 1 or > 600)
                        throw new ArgumentException("Choose one method ID returned by the Analyse search.");
                    var method = analysisCommands.FirstOrDefault(command => command.Id == methodId && command.CanRun);
                    if (method == null)
                        throw new ArgumentException("Find a method in the Analyse picker before proposing it.");
                    // A method that compares two sets of measurements is not staged on three or more columns of them.
                    // With data selection by group identifiers (Analysis Options) the columns are not one for each group.
                    if (method.Operation is "TPaired" or "TUnpaired" or "ZUnpaired" or "Wilcoxon" or "MannWhitney" or "Smirnov" or "VarianceRatio"
                        && !SdApplication.SoleInstance.Preferences.SelectGroupsByIdentifier
                        && analysisTarget.Grid.CountSelectedMeasurementColumns() >= SeveralMeasurementColumns)
                        return Task.FromResult<JsonNode>(new JsonObject
                        {
                            ["state"] = "selection_mismatch",
                            ["operation"] = method.Operation,
                            ["message"] = TwoColumnsOnly("Nothing was staged: this method compares two columns of measurements")
                        });
                    try { stagedAnalysis = ConfirmWorksheetAnalysis(analysisTarget, method); }
                    catch (InvalidOperationException)
                    {
                        // Keep errors about the captured workbook or selection on the user's side of the connection.
                        throw new InvalidOperationException("Review the worksheet in StatsDirect and send the question again.");
                    }
                    return Task.FromResult<JsonNode>(new JsonObject
                    {
                        ["state"] = "pending_review",
                        ["operation"] = method.Operation,
                        ["method"] = stagedAnalysis.Proposal.MethodName,
                        ["message"] = "The proposal is shown in this chat. Ask the user to check it and choose Continue to analysis. Nothing has run."
                    });
                }
                return context.CallAsync(name, args);
            }

            async Task<JsonNode> ReadWorksheetReportAsync(JsonObject args)
            {
                int offset = args.I("offset", -1);
                if (args.Count != (args.ContainsKey("offset") ? 1 : 0) || (args.ContainsKey("offset") && offset < 0))
                    throw new ArgumentException("Choose a non-negative result offset.");
                CheckReport();
                if (!current.ReportsAllowed.Contains(report.Id()))
                {
                    // Nothing of the report is read or sent. The turn ends here and StatsDirect asks the user itself.
                    reportCard = ReportPermissionCard(report, reportRevision, userMessage);
                    view.BeginInvoke(new Action(() => { if (pending == request) request.Cancel(); }));
                    return new JsonObject
                    {
                        ["state"] = "awaiting_permission",
                        ["message"] = "StatsDirect is asking the user whether you may read this report. Nothing was read. Stop and wait for their answer."
                    };
                }
                var results = await ReportAIContext.AnalysisResultsAsync(report, Math.Max(0, offset), latestOnly: explainResult);
                CheckReport();
                if (explainResult && (results.A("results") is not [JsonObject latest] || string.IsNullOrWhiteSpace(latest.S("text"))))
                    throw new InvalidOperationException("The report has no readable analysis result. Nothing was sent.");
                current.ReportLastRead = report.Id();
                return results;

                void CheckReport()
                {
                    context.Check();
                    if (report.IsDisposed || report.Disposing || report.MdiParent?.ActiveMdiChild != report
                        || report.LearningReport.Revision != reportRevision)
                        throw new InvalidOperationException("The report in front has changed. Send your question again with the report you want to use in front.");
                }
            }

            // After withdrawing worksheet sharing, every question stands on its own until
            // sharing is confirmed again or the user starts a fresh conversation.
            // The original question resumes on a report Yes. Neither the permission text nor
            // any earlier message joins a Gemini prompt, including when a document is approved.
            var outgoing = gemini
                ? new JsonArray(new JsonObject { ["role"] = "user", ["text"] = question })
                : current.ForProvider(reportPermission?.Question, worksheetMode && !worksheetShared && current.SentWithWorksheet);
            // Snapshot providers cannot call local tools. Use the same permission card and read path,
            // before sending the question, when a report is in front of a shared worksheet.
            JsonNode reportSnapshot = null;
            if (service.Tutor.UsesSnapshots && report != null)
            {
                if (latestReport == null)
                    reportSnapshot = await ReadWorksheetReportAsync(new JsonObject());
                else if (reportPermission?.LatestOnly != true)
                {
                    // Showing the card must not read any part of the report or contact the provider.
                    reportCard = LatestResultCard(latestReport, reportRevision, userMessage);
                }
                else
                    reportSnapshot = await context.CaptureLatestGeminiResultAsync(latestReport, CheckReportPermission);
                if (reportCard != null)
                {
                    userMessage[ChatGPTTutor.LocalReportPermissionAcknowledgement] = true;
                    throw new OperationCanceledException();
                }
            }
            void CheckSnapshotReport()
            {
                if (latestReport != null) { CheckReportPermission(); return; }
                if (report != null && (report.IsDisposed || report.Disposing || report.MdiParent?.ActiveMdiChild != report
                    || report.LearningReport.Revision != reportRevision || !current.ReportsAllowed.Contains(report.Id())))
                    throw new InvalidOperationException(ReportPermissionChanged);
            }
            void Dispatched()
            {
                sent = true;
                if (worksheetShared) current.SentWithWorksheet = true;
                reportPermission?.Question?.Remove(ChatGPTTutor.LocalReportPermissionAcknowledgement);
                if (!disposed && pending == request && chat == current && context.SnapshotNotice is string omitted)
                    Warn(omitted);
            }
            var reply = await service.Tutor.ConverseAsync(reference, outgoing, tools, true,
                text => { if (!disposed && pending == request && chat == current) { partial = text; replyActivity.Text = AIReplyActivity.InProgress; Render(); } },
                gemini ? null : CallTool, request.Token, report: reportMode, guidanceOnly: guidanceOnly, worksheet: worksheetMode,
                worksheetReadSent: worksheetMode ? context.WorksheetReadSent : null, questionNote: questionLines,
                recipient: recipient, sent: Dispatched, modelReported: model => answeringModel = model,
                approvedContext: gemini && guidanceOnly ? null : context, approvedReport: reportSnapshot, checkReport: CheckSnapshotReport, methodList: methodList,
                copilotScope: service.Tutor.IsCopilot && !guidanceOnly && approved.Length == 0 && !current.SentWithWorksheet
                    && report == null && reportPermission == null && !ShareWorkbook.Checked && !ShareScript.Checked
                    ? new CopilotScope(current.CopilotKey, service.Sharing.Revision, recipientRevision) : null);
            context.Check();
            // A turn that ended on StatsDirect's question about the report shows that question, not the assistant's words.
            if (reportCard != null) AskToReadReport();
            else
            {
                string replyText = reply.Text, model = reply.Model;
                // A fixed nominal answer leads to StatsDirect's own follow-up question when the assistant tried to repeat a
                // card, as in StatsDirect for Mac. It is not repeated after the user has answered it in text.
                if (!typed && declinedRedundantCard && stagedAnalysis == null && !context.HasWorksheetReads
                    && ConversationRScript.Blocks(replyText).Length == 0 && confirmedAnswers?.NextNominalQuestion is { } nextQuestion)
                {
                    replyText = nextQuestion;
                    model = null;
                }
                current.AwaitsMethodDetail = stagedAnalysis == null && confirmedAnswers != null && replyText.Contains('?');
                if (describesStudy) current.AwaitsStudyDescription = false;
                current.Messages.Add(AssistantMessage(replyText, model));
            }
            partial = "";
            if (chat == current && script == origin && IsOpen)
            {
                if (reportCard == null) worksheetAction = WithCurrentWorksheetSelection(stagedAnalysis, newCard: true);
                Render();
                // A shared workbook whose cells could not go with the question is said here, where the reply ends.
                string allowance = service.Tutor.TakeAllowanceWarning(recipient);
                if (context.SnapshotNotice is { } unsent) Warn(allowance == null ? unsent : unsent + " " + allowance);
                else if (allowance != null) status.Text = allowance;
                else status.Text = (worksheetMode
                    ? ""
                    : guidanceOnly || gemini ? "Reply received. Review suggested code before running." : "Reply received. Review suggested code before running. Earlier shared content remains in this conversation.");
            }
        }
        catch (Exception ex)
        {
            // A question whose account no longer counts stopped for that reason, whatever it was waiting for at the time.
            bool accountChanged = ex is AIRecipientChangedException || recipientRevision != service.RecipientRevision;
            if (!sent && asked != null && (reportCard == null || accountChanged))
            {
                // A rejected or cancelled draft must never be included in the next Send.
                // A pending report question stays local until its own Yes.
                // The composer can already contain the user's next draft. Leave a local copy
                // in the original conversation in that case. Do not retain script or report data.
                var draft = chat == current ? Composer.Text : current.Draft;
                if (!accountChanged && typed && reportPermission == null && draft.Length != 0 && draft != typedAtSend)
                {
                    asked.Clear();
                    asked["role"] = "user";
                    asked["text"] = "Unsent draft\n" + typedAtSend;
                    asked[LocalTurn] = true;
                }
                else current.Messages.Remove(asked);
                if (chat != current && current.Draft.Length == 0) current.Draft = question;
            }
            // Count every dispatch. An unanswered attempt and any worksheet receipt
            // stay in the transcript but do not precede a manual retry in the prompt.
            // Claude and Gemini as Copilot: a question that brought no answer is not sent, and paid for, a second time.
            bool unanswered = sent && !accountChanged && service.Tutor.UsesSnapshots && partial.Length == 0;
            if (unanswered && (reportPermission?.Question ?? asked) is { } attempt)
                attempt[Conversation.Unanswered] = true;
            // What a question leaves behind belongs to the account it was asked as.
            void Keep(JsonObject message)
            {
                if (unanswered) message[Conversation.Unanswered] = true;
                if (service.Superseded(recipient)) message[ChatGPTTutor.EarlierAccount] = true;
                current.KeepInterrupted(asked, message);
            }
            if (chat == current && pending == request)
            {
                bool stopped = ex is OperationCanceledException;
                if (stopped && reportCard != null && !accountChanged)
                {
                    // StatsDirect stopped the turn itself, to ask whether the report may be read.
                    AskToReadReport();
                    Render();
                    status.Text = "";
                    return;
                }
                if (partial.Length > 0)
                {
                    // An incomplete reply: its completed code can still be copied, or opened for review, but is not run
                    // from the conversation. A reply that stopped inside a code block has the block closed first, so that
                    // the line saying it stopped is not shown as code. That line is a paragraph of its own, as in Learning,
                    // even when the reply stopped inside a paragraph or a list item. StatsDirect for Mac does the same.
                    var reason = gemini && ex is GeminiTurnException
                        ? " " + GeminiFailureText(ex.Message, guidanceOnly && !policyOnly, worksheetMode, reportMode)
                            + GeminiHelpLink(ex.Message, guidanceOnly, question, Configuration.SDConfiguration.HelpDirectory) : "";
                    var incomplete = AssistantMessage(partial + WebReports.CompletedCodeBlocks.ClosingFence(partial) + "\n\n[Reply stopped before completion.]" + reason, answeringModel);
                    incomplete["incomplete"] = true;
                    Keep(incomplete);
                }
                else if (gemini && sent && !stopped && !accountChanged && ex is GeminiTurnException)
                {
                    // Keep the sanitised explanation alongside the question even when a later status
                    // replaces the footer. Never include it in a subsequent provider request.
                    var failure = AssistantMessage(GeminiFailureText(ex.Message, guidanceOnly && !policyOnly, worksheetMode, reportMode)
                        + GeminiHelpLink(ex.Message, guidanceOnly, question, Configuration.SDConfiguration.HelpDirectory));
                    failure["incomplete"] = true;
                    failure[ChatGPTTutor.LocalReportPermissionAcknowledgement] = true;
                    Keep(failure);
                }
                else if (context?.HasWorksheetReads == true)
                    Keep(AssistantMessage(stopped || accountChanged ? "[Reply stopped before any text.]" : "[No reply was received.]"));
                partial = "";
                bool restored = Composer.Text.Length == 0 && question.Length > 0 && !(localExplanation && reportPermission != null);
                if (restored) Composer.Text = question;
                Render();
                if (gemini && service.Tutor.IsGemini && !service.Tutor.Disabled && ex is GeminiConnectionException)
                    ShowConnectionStatus(ex.Message);
                else if (accountChanged) ShowConnectionStatus(service.RecipientChangedMessage(recipient, sent));
                else if (!stopped || status.Text != ExampleChangedNotice)
                {
                    // The status line says what the conversation says: for a request that Gemini made with nothing shared,
                    // the step that lets it see the data.
                    string failed = gemini && ex is GeminiTurnException
                        ? GeminiFailureText(ex.Message, guidanceOnly && !policyOnly, worksheetMode, reportMode) : ex.Message;
                    string outcome = stopped ? "Reply stopped. Your question is kept here."
                        : restored && ex is ChatGPTTutor.ModelFailure { MentionRestoredQuestion: true }
                            ? failed + " " + AIConnectionText.QuestionBack : failed;
                    // A question that never left says so where it cannot be missed.
                    if (stopped || sent) status.Text = outcome; else Warn(outcome);
                }
            }
        }
        finally
        {
            service.Tutor.Thinking -= ShowThinking;
            service.Tutor.Quiet -= ShowQuiet;
            if (pending == request)
            {
                pending = null;
                var worksheet = nextWorksheet;
                nextWorksheet = null;
                if (!disposed)
                {
                    FollowWorksheet(worksheet);
                    SyncAcceptance(); UpdateControls();
                    if (WorksheetMode) { UpdateWorksheetSelection(); RefreshWorksheetContents(); Render(); }
                }
            }
        }
    }
    private static JsonObject WorksheetAnalysisToolDefinition() => QuestionContext.Tool(ChatGPTTutor.WorksheetAnalysisTool,
        "Stage one requested native method using an exact id from statsdirect_find_worksheet_methods. Use after any clarifications needed to choose the method, or when the user explicitly requests the method by name. It posts a local confirmation with the current worksheet selection. Staging does not run the method or return data or results.",
        new() { ["methodId"] = new JsonObject { ["type"] = "string", ["maxLength"] = 600 } }, "methodId");

    internal void Stop() { pending?.Cancel(); }
    /// <summary>Puts copied code on the clipboard.  A check puts its own in its place, so that it need not use the user's clipboard.</summary>
    internal Action<string> CopyToClipboard = Clipboard.SetText;
    // Copy all R code gives the reply's R blocks joined in order. Run all blocks runs them in order as one submission.
    // Open all in R opens them, with what they need before them, as one script for review.
    // Copied code that reads worksheet values has the fixed values it reads before it, so that it runs wherever it is pasted.
    internal void RequestCode(string what, string code, int messageIndex, int blockIndex)
    {
        if (what is "copy" or "copyAll") CopyToClipboard(chat == null ? code : ConversationRScript.ForClipboard(chat.Messages, messageIndex, code));
        else _ = OpenCodeAsync(messageIndex, blockIndex, what is "run" or "runAll");
    }
    private async Task OpenCodeAsync(int messageIndex, int blockIndex, bool run)
    {
        try
        {
            if (disposed || !IsOpen || chat == null) return;
            if (run)
            {
                if (script is not frmScript { CanRunAISuggestion: true } rScript)
                    throw new InvalidOperationException("Choose an R window before running this code.");
                if (messageIndex >= 0 && messageIndex < chat.Messages.Count && chat.Messages[messageIndex].B("incomplete"))
                    throw new InvalidOperationException("This reply was stopped before it was complete. Copy the code you need, or ask again.");
                string suggestion = ConversationRScript.BuildForCurrentSession(chat.Messages, messageIndex, blockIndex);
                await rScript.RunAISuggestionAsync(suggestion);
                return;
            }
            string code = ConversationRScript.Build(chat.Messages, messageIndex, blockIndex, currentReplyOnly: WorksheetMode);
            if (WorksheetMode && chat.Messages[messageIndex].B("confirmWorksheetRows"))
            {
                var current = chat;
                string warning = current.Messages[messageIndex].S("worksheetRowNotice");
                if (MessageBox.Show(view, warning + "\n\nOpen this code for review with only the rows read?",
                    "Check the data rows", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)
                    != DialogResult.Yes || disposed || !IsOpen || chat != current) return;
            }
            // an assistant's code: running it is work of the user's own, which closing the window asks about (frmScript.Session.cs)
            service.OpenScript(code, "AI suggestion", false, reportOutput: WorksheetMode).AIWrittenScript = true;
        }
        catch (Exception ex) { if (!disposed) status.Text = ex.Message; }
    }
    internal void Hide() { nextWorksheet = null; SaveDraft(); Stop(); ClearWorksheetAnalysis(); session.Hide(); }
    /// <summary>Whether the conversation holds an answer from the provider. What StatsDirect answered on this computer does not count.</summary>
    private bool HasAIAnswer => chat?.Messages.Any(message => message.S("role") == "assistant" && !message.B(LocalTurn)) == true;
    private void ReportAnswer() { if (!disposed && !service.ReportAnswer()) status.Text = AnswerReport.NoMail; }
    internal void NewConversation()
    {
        Stop(); ClearWorksheetAnalysis();
        if (script == null) return;
        conversations[script.Id()] = chat = new()
        {
            ShareScript = !WorksheetMode && ShareScript.Checked,
            ShareWorkbook = !WorksheetMode && ShareWorkbook.Checked,
            ExampleOffered = WorksheetMode && script is frmSpreadsheetGear { IsDistributedExample: true }
        };
        refreshing = true;
        Composer.Clear(); ShareScript.Checked = chat.ShareScript; ShareWorkbook.Checked = chat.ShareWorkbook;
        refreshing = false;
        partial = ""; status.Text = ""; SyncAcceptance(); sharingExpanded = !WorksheetMode && !Acknowledge.Checked; Render(); UpdateControls();
    }
    private void ScriptClosed(object sender, FormClosedEventArgs e)
    {
        if (sender != script) return;
        nextWorksheet = null;
        Stop(); ClearWorksheetAnalysis(); conversations.Remove(script.Id()); UnbindDocument();
        script = null; chat = null; session.Hide();
    }
    private void UnbindDocument()
    {
        if (script == null) return;
        script.FormClosed -= ScriptClosed;
        if (script is frmSpreadsheetGear grid)
        {
            script.TextChanged -= WorksheetTitleChanged;
            grid.WorkbookContentsChanged -= WorkbookContentsChanged;
            grid.WorkbookSelectionChanged -= WorkbookSelectionChanged;
        }
        if (script is frmScript rScript) rScript.ScriptLanguageChanged -= ScriptLanguageChanged;
    }
    public void Dispose() { if (disposed) return; disposed = true; ForgetOpenedAnalysis(); Stop(); UnbindDocument(); session.Dispose(); view.Dispose(); }
}

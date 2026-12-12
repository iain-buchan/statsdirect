using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.Automation;
using StatsDirect.UI.ToolWindows;

namespace StatsDirect.UI.Learning;

/// <summary>
/// AI Options: which provider answers, who is signed in, any restriction the organisation has set, and the ways to connect,
/// switch account or sign out. Lesson preferences and permission to share documents are elsewhere.
/// </summary>
internal sealed class frmAIOptions : Form, IKeepsToolsInPlace
{
    // The same sentences as on the Mac, so both apps describe the account in one way.
    internal const string AccountUse = "Sign in with your own account in your browser. No API key is needed. StatsDirect AI uses the Codex allowance on your ChatGPT plan, including Free. Usage limits and workspace settings still apply. Lessons, practice, local analysis, R and help are available without signing in.";
    internal const string SharingUse = "Signing in shares none of your work. To see which provider and account will receive your question, hover over Send or move keyboard focus to it. Send shares your question and usually recent messages from the same conversation. Learning also includes relevant learning options and course excerpts. You choose and confirm which documents to share. Worksheet AI automatically shares the unchanged public Example workbook, but asks before it first reads a report. After you switch accounts, confirm sharing again. Leave out information that could identify anyone.";
    internal const string StaysHere = "Your conversations and learning record stay on this computer when you switch account or sign out. They are not sent to another account.";

    private const int TextWidth = 500;
    private readonly LearningService service;
    private readonly TableLayoutPanel facts = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = new Padding(0, 0, 0, 8) };
    private readonly Label account = Value("aiAccount"), workspace = Value("aiWorkspace"), restriction = Value("aiRestriction");
    private readonly Label workspaceCaption = Caption("Workspace"), restrictionCaption = Caption("Restriction");
    private readonly Label connection = Paragraph("aiConnection"), message = Paragraph("aiMessage"), guidance = Paragraph("aiGuidance");
    private readonly Button primary = Action("aiPrimary"), secondary = Action("aiSecondary"), close = Action("aiClose");
    private Func<Task> primaryAction, secondaryAction;
    private bool working;

    internal frmAIOptions(LearningService service)
    {
        this.service = service;
        SuspendLayout();
        Text = "AI Options"; Font = new Font("Arial", 10);
        StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var layout = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(18), FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var provider = Value("aiProvider"); provider.Text = AIConnectionText.ProviderLine;
        foreach (var (caption, value) in new[] { (Caption("AI provider"), provider), (Caption("Account"), account), (workspaceCaption, workspace), (restrictionCaption, restriction) })
        {
            int row = facts.RowCount++;
            facts.Controls.Add(caption, 0, row); facts.Controls.Add(value, 1, row);
        }
        guidance.ForeColor = SystemColors.GrayText;
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 8, 0, 0), WrapContents = false };
        buttons.Controls.AddRange([primary, secondary, close]);
        layout.Controls.AddRange([facts, connection, message, guidance, buttons]);
        Controls.Add(layout);
        connection.LiveSetting = message.LiveSetting = AutomationLiveSetting.Polite;
        primary.Click += async (_, _) => await RunAsync(primaryAction);
        secondary.Click += async (_, _) => await RunAsync(secondaryAction);
        close.Text = "Close"; close.DialogResult = DialogResult.Cancel; CancelButton = close;
        Shown += async (_, _) =>
        {
            // The saved sign-in is looked at first, so that nobody is asked to sign in who does not have to.
            if (!service.Tutor.Checked) await service.CheckConnectionAsync();
            if (IsDisposed) return;
            if (primary is { Visible: true, Enabled: true } && service.Tutor.State != AIConnectionState.Connected) primary.Focus(); else close.Focus();
        };
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(true);
        UpdateConnection();
    }

    private static Button Action(string name) => new() { Name = name, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10, 2, 10, 2), Margin = new Padding(0, 0, 8, 0) };
    private static Label Caption(string text) => new() { AutoSize = true, Text = text, Margin = new Padding(0, 0, 16, 6) };
    private static Label Value(string name) => new() { Name = name, AutoSize = true, UseMnemonic = false, MaximumSize = new Size(TextWidth - 110, 0), Margin = new Padding(0, 0, 0, 6) };
    private static Label Paragraph(string name) => new() { Name = name, AutoSize = true, UseMnemonic = false, MaximumSize = new Size(TextWidth, 0), Margin = new Padding(0, 0, 0, 8) };

    /// <summary>Shows the connection as it is now. The service calls this after every change, from whichever window it came.</summary>
    internal void UpdateConnection()
    {
        if (IsDisposed || Disposing) return;
        var tutor = service.Tutor;
        var state = tutor.State;
        var current = tutor.Account;
        bool connected = state == AIConnectionState.Connected, signingIn = tutor.LoginUrl != null;

        account.Text = !connected ? "Not connected" : current.Email ?? AIConnectionText.NoDetails;
        workspace.Text = connected ? current.Workspace ?? "" : "";
        workspace.Visible = workspaceCaption.Visible = workspace.Text.Length != 0;
        restriction.Text = state == AIConnectionState.Disabled ? ChatGPTTutor.PolicyMessage : tutor.DataSharingDisabled ? ChatGPTTutor.DataSharingPolicyMessage : "";
        restriction.Visible = restrictionCaption.Visible = restriction.Text.Length != 0;
        // A restriction is already in its own row.
        Say(connection, state == AIConnectionState.Disabled ? "" : AIConnectionText.ConnectionHelp(state, current)
            + (connected && signingIn ? " Finish signing in to the other account in your browser. Until then this account stays connected." : ""));
        if (!working || tutor.Detail != null) Say(message, connected || state is AIConnectionState.Restoring or AIConnectionState.Disabled ? "" : tutor.Detail ?? "");
        string sharing = tutor.DataSharingDisabled ? AIConnectionText.RestrictedSharing : SharingUse;
        guidance.Text = state == AIConnectionState.Disabled ? "" : AccountUse + "\n\n" + sharing + "\n\n" + StaysHere;
        guidance.Visible = guidance.Text.Length != 0;

        (string first, primaryAction) = state switch
        {
            AIConnectionState.Disabled or AIConnectionState.Restoring => ("", null),
            _ when signingIn => ("&Open sign-in page again", (Func<Task>)(() => { if (tutor.LoginUrl is { } page) service.OpenSignInPage(page); return Task.CompletedTask; })),
            AIConnectionState.Connected => ("S&witch account…", () => service.SignInAsync(this, useSaved: false)),
            AIConnectionState.Setup => ("&Set up ChatGPT…", () => service.SetUpAsync(this)),
            AIConnectionState.Offline => ("&Retry", () => service.CheckConnectionAsync()),
            _ => ("&Sign in to ChatGPT…", () => service.SignInAsync(this))
        };
        (string second, secondaryAction) = state switch
        {
            AIConnectionState.Disabled or AIConnectionState.Restoring => ("", null),
            _ when signingIn => ("&Cancel sign-in", (Func<Task>)(() => tutor.CancelSignInAsync())),
            AIConnectionState.Connected => ("Sign &out", tutor.SignOutAsync),
            AIConnectionState.Offline => ("Sign in &again…", () => service.SignInAsync(this, useSaved: false)),
            _ => ("", null)
        };
        Show(primary, first); Show(secondary, second);
        primary.AccessibleDescription = secondary.AccessibleDescription = connection.Text;
        AcceptButton = connected || first.Length == 0 ? close : primary;

        void Show(Button button, string text)
        {
            bool focused = button.Focused;
            button.Text = text; button.Visible = text.Length != 0; button.Enabled = !working;
            // A button that goes away or changes under the keyboard leaves the focus on Close, never on another action.
            if (focused && (!button.Visible || !button.Enabled)) close.Focus();
        }
        static void Say(Label label, string text)
        {
            label.Visible = text.Length != 0;
            if (label.Text == text) return;
            label.Text = text;
            if (label.IsHandleCreated && label.Visible) label.AccessibilityObject.RaiseLiveRegionChanged();
        }
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (working || action == null) return;
        working = true; message.Text = ""; UseWaitCursor = true; UpdateConnection();
        string failure = null;
        try { await action(); }
        catch (Exception ex) { failure = ex.Message; }
        working = false;
        if (IsDisposed || Disposing) return;
        UseWaitCursor = false; UpdateConnection();
        if (failure != null && message.Text.Length == 0) { message.Text = failure; message.Visible = true; message.AccessibilityObject.RaiseLiveRegionChanged(); }
    }
}

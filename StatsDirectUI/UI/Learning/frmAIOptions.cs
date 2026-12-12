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
    private readonly Label modelCaption = Caption("Model"), allowanceCaption = Caption("Allowance");
    private readonly Label allowance = Value("aiAllowance"), modelNotice = Paragraph("aiModelNotice");
    private readonly Button model = new()
    {
        Name = "aiModel", TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, Width = TextWidth - 110, Height = 29,
        AutoEllipsis = true, AccessibleRole = AccessibleRole.ButtonDropDown, Padding = new Padding(5, 0, 22, 0), Margin = new Padding(0, 0, 0, 6)
    };
    private readonly ContextMenuStrip modelList = new() { ShowImageMargin = false, ShowCheckMargin = true, ShowItemToolTips = true };
    private readonly ToolTip modelHelp = new();
    private string optionsRecipient;
    private bool shown;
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
        int modelRow = facts.RowCount++, allowanceRow = facts.RowCount++;
        facts.Controls.Add(modelCaption, 0, modelRow);
        facts.Controls.Add(model, 1, modelRow);
        facts.Controls.Add(allowanceCaption, 0, allowanceRow);
        facts.Controls.Add(allowance, 1, allowanceRow);
        model.Click += (_, _) => ShowModels();
        model.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Down or Keys.F4) { e.SuppressKeyPress = true; ShowModels(); }
        };
        model.Paint += (_, e) =>
        {
            int size = model.Font.Height / 3, x = model.Width - 3 * size, y = (model.Height - size) / 2;
            e.Graphics.FillPolygon(SystemBrushes.ControlText, new Point[] { new(x - size, y), new(x + size, y), new(x, y + size) });
        };
        guidance.ForeColor = SystemColors.GrayText;
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 8, 0, 0), WrapContents = false };
        buttons.Controls.AddRange([primary, secondary, close]);
        layout.Controls.AddRange([facts, modelNotice, connection, message, guidance, buttons]);
        Controls.Add(layout);
        connection.LiveSetting = message.LiveSetting = modelNotice.LiveSetting = AutomationLiveSetting.Polite;
        primary.Click += async (_, _) => await RunAsync(primaryAction);
        secondary.Click += async (_, _) => await RunAsync(secondaryAction);
        close.Text = "Close"; close.DialogResult = DialogResult.Cancel; CancelButton = close;
        Shown += async (_, _) =>
        {
            MaximumSize = Screen.FromControl(this).WorkingArea.Size;
            AutoScroll = true;
            shown = true;
            service.Tutor.OptionsChanged += ShowDetails;
            UpdateConnection();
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
        ShowDetails();
        string recipient = connected ? current.Recipient : null;
        if (shown && optionsRecipient != recipient)
        {
            optionsRecipient = recipient;
            if (connected) _ = service.Tutor.ReadOptionsAsync();
        }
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

    private void ShowDetails()
    {
        if (IsDisposed || Disposing) return;
        var tutor = service.Tutor;
        bool connected = tutor.State == AIConnectionState.Connected;
        if (modelList.Visible && (!connected || optionsRecipient != tutor.Account.Recipient)) modelList.Close();
        var selected = connected ? tutor.Choice ?? tutor.Models[0] : null;
        model.Visible = modelCaption.Visible = connected;
        model.Enabled = connected && !tutor.LoadingModels;
        model.Text = selected?.Name ?? "";
        model.AccessibleName = "Model: " + model.Text;
        model.AccessibleDescription = selected?.Description;
        modelHelp.SetToolTip(model, selected?.Description);
        allowance.Text = connected ? tutor.AllowanceText : "";
        allowance.Visible = allowanceCaption.Visible = allowance.Text.Length > 0;
        modelNotice.Text = connected ? tutor.ModelNotice ?? "" : "";
        modelNotice.Visible = modelNotice.Text.Length > 0;
        // The rows can arrive after the dialog has been centred.
        if (Visible)
        {
            var screen = Screen.FromControl(this).WorkingArea;
            if (Bottom > screen.Bottom) Top = Math.Max(screen.Top, screen.Bottom - Height);
        }
    }

    // A checked drop-down gives each choice a real accessible name, description and tooltip,
    // including the distinction between following the default and pinning today's default.
    private void ShowModels()
    {
        var tutor = service.Tutor;
        if (tutor.State != AIConnectionState.Connected || modelList.Visible) return;
        while (modelList.Items.Count > 0) modelList.Items[0].Dispose();
        foreach (var choice in tutor.Models)
        {
            var item = new ToolStripMenuItem(choice.Name.Replace("&", "&&"))
            {
                Checked = choice.Id == tutor.Choice?.Id, AccessibleName = choice.Name, AutoToolTip = false,
                AccessibleDescription = choice.Description, ToolTipText = choice.Description
            };
            item.Click += (_, _) => tutor.ChooseModel(choice);
            modelList.Items.Add(item);
        }
        modelList.MinimumSize = new Size(model.Width, 0);
        modelList.Show(model, new Point(0, model.Height));
        modelList.Items.OfType<ToolStripMenuItem>().FirstOrDefault(item => item.Checked)?.Select();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            service.Tutor.OptionsChanged -= ShowDetails;
            modelList.Dispose();
            modelHelp.Dispose();
        }
        base.Dispose(disposing);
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

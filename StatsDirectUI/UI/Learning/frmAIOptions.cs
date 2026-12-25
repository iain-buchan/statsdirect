using System;
using System.Collections.Generic;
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
    private const string ClaudeUse = "Claude uses a workspace API key. Anthropic bills API usage separately from Claude chat. Check credits and spending limits in Claude Console.";
    private const string GeminiUse = "Google Gemini works through the Antigravity CLI, a program from Google. If it is not installed for your Windows account, Continue with Google first downloads it from Google, over 300 MB, and installs it. If you are 18 or over, sign in with a free personal Google account. Continue with Google opens your usual browser. No API key or billing setup is needed. Google’s usage limits apply.";
    internal const string GetCli = "&Get Antigravity CLI…";
    private const string GeminiPrivacy = "Google may review what you share and the replies to improve its services. Disconnect ends the StatsDirect connection. Google may keep you signed in.";
    private const string DocumentSharing = "Send includes your question and recent chat. Learning can add course material. You choose which documents to share. Workbook sharing includes selected cells and headings. Leave out identifying information.";
    private const string DocumentPrivacy = "Worksheet AI shares the unchanged public Example workbook automatically and asks before reading a report. Switching account or provider clears sharing permissions and keeps previous messages local.";
    internal const string SharingUse = "Signing in shares none of your StatsDirect work. To see which provider and account will receive your question, hover over Send or move keyboard focus to it. Send shares your question and usually recent messages from the same conversation. Learning also includes relevant learning options and course excerpts. You choose and confirm which documents to share. Worksheet AI automatically shares the unchanged public Example workbook, but asks before it first reads a report. After you switch providers or accounts, confirm sharing again. Leave out information that could identify anyone.";
    internal const string StaysHere = "Your conversations and learning record stay on this computer when you switch provider or account or sign out. They are not sent to another account.";

    private const int TextWidth = 500;
    private readonly LearningService service;
    private readonly TableLayoutPanel facts = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = new Padding(0, 0, 0, 8) };
    private readonly List<AIProvider> offered = [];
    private readonly CopilotRequestPanel request;
    private readonly Button setupGuide;
    // Everything above the buttons scrolls on a small screen or with large text, so that sign-in and Close stay in view.
    private readonly Panel body = new() { Name = "aiBody", AutoScroll = true, Margin = Padding.Empty };
    private readonly FlowLayoutPanel layout, buttons;
    internal Func<Rectangle> ReadScreen;
    private readonly ComboBox provider = new()
    {
        Name = "aiProvider", AccessibleName = "AI provider", DropDownStyle = ComboBoxStyle.DropDownList,
        Width = TextWidth - 110, Margin = new Padding(0, 0, 0, 6)
    };
    private readonly Label account = Value("aiAccount"), workspace = Value("aiWorkspace"), restriction = Value("aiRestriction");
    private readonly Label accountCaption = Caption("Account"), workspaceCaption = Caption("Workspace"), restrictionCaption = Caption("Restriction");
    // The picker shows Microsoft Copilot where the organisation has not set it up: the window holds the request for IT, and the
    // provider chosen before stays in use. Nothing about it is saved, so the window opens on the provider in use.
    private bool asking;
    private readonly Label inUse = Paragraph("aiInUse");
    private readonly Label connection = Paragraph("aiConnection"), message = Paragraph("aiMessage"), guidance = Paragraph("aiGuidance");
    private readonly Button primary = Action("aiPrimary"), secondary = Action("aiSecondary"), close = Action("aiClose");
    private readonly Label modelCaption = Caption("Model"), allowanceCaption = Caption("Allowance");
    private readonly Label modelStatus = Value("aiModelStatus"), allowance = Value("aiAllowance"), modelNotice = Paragraph("aiModelNotice");
    private readonly Button model = Picker("aiModel"), effort = Picker("aiEffort", TextWidth - 145);
    private readonly Button advanced = new()
    {
        Name = "aiAdvanced", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, AccessibleName = "Advanced",
        Margin = Padding.Empty, FlatStyle = FlatStyle.Flat, TextAlign = ContentAlignment.MiddleLeft
    };
    private readonly FlowLayoutPanel effortRow = new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, WrapContents = false
    };
    private bool expanded;
    private static Button Picker(string name, int width = TextWidth - 110) => new()
    {
        Name = name, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, Width = width, Height = 29,
        AutoEllipsis = true, AccessibleRole = AccessibleRole.ButtonDropDown, Padding = new Padding(5, 0, 22, 0), Margin = new Padding(0, 0, 0, 6)
    };
    private const string LoadingModels = "Loading available models…", CheckingAllowance = "Checking allowance…";
    private readonly ProgressBar progress = new()
    {
        Name = "aiProgress", Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 0, Visible = false,
        Width = TextWidth, Height = 7, Margin = new Padding(0, 0, 0, 8), TabStop = false
    };
    // Windows Forms can leave a menu's own item tooltip on screen after the menu has closed, over the picker.
    // choiceHelp describes the highlighted choice under the open menu instead, and goes when the menu closes.
    private readonly ContextMenuStrip modelList = new() { ShowImageMargin = false, ShowCheckMargin = true, ShowItemToolTips = false };
    private readonly ContextMenuStrip effortList = new() { ShowImageMargin = false, ShowCheckMargin = true, ShowItemToolTips = false };
    private readonly ToolTip modelHelp = new(), choiceHelp = new();
    private readonly System.Windows.Forms.Timer choiceWatch = new() { Interval = 100 };
    private ContextMenuStrip openList;
    private string choiceShown = "";
    private string optionsRecipient;
    private bool shown;
    private Func<Task> primaryAction, secondaryAction;
    private bool working, cancelling;
    // What the message line says about the action that just failed. It stands out while it is shown: a user took a
    // refused Continue with Google for a button that did nothing (22 December 2026).
    private string failed;
    internal static readonly Color FailedAction = Color.FromArgb(176, 0, 32);

    internal frmAIOptions(LearningService service)
    {
        this.service = service;
        SuspendLayout();
        Text = "AI Options"; Font = new Font("Arial", 10);
        StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        ReadScreen = () => Screen.FromControl(this).WorkingArea;
        layout = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(18, 18, 18, 0), FlowDirection = FlowDirection.TopDown, WrapContents = false };
        request = new CopilotRequestPanel(service, () => ShowCopilotSetup(), OpenSetupGuide, TextWidth);
        setupGuide = CopilotRequestPanel.GuideButton("aiSetupGuide", OpenSetupGuide);
        ShowCopilotSetup();
        provider.SelectedIndexChanged += async (_, _) =>
        {
            if (provider.SelectedIndex < 0) return;
            var selected = offered[provider.SelectedIndex];
            bool ask = selected == AIProvider.MicrosoftCopilot && !service.Tutor.OffersCopilot;
            if (ask || asking)
            {
                asking = ask;
                UpdateConnection();
                if (ask) return;
            }
            if (selected == service.Tutor.Provider && !service.Tutor.NeedsProviderChoice) return;
            if (!provider.Enabled || service.Tutor.ProviderLocked) { UpdateConnection(); return; }
            await RunAsync(() => service.ChangeProviderAsync(selected));
        };
        foreach (var (caption, value) in new (Label, Control)[] { (Caption("AI &provider"), provider), (null, request), (accountCaption, account), (workspaceCaption, workspace), (restrictionCaption, restriction) })
        {
            int row = facts.RowCount++;
            if (caption != null) facts.Controls.Add(caption, 0, row);
            facts.Controls.Add(value, caption == null ? 0 : 1, row);
            if (caption == null) facts.SetColumnSpan(value, 2);
        }
        facts.Controls.Add(setupGuide, 1, facts.RowCount++);
        int modelRow = facts.RowCount++, allowanceRow = facts.RowCount++;
        facts.Controls.Add(modelCaption, 0, modelRow);
        // Use a normal-contrast label while waiting. Reserve the picker's place so the rows below it stay put.
        var modelSlot = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        modelStatus.MinimumSize = model.Size;
        modelSlot.Controls.AddRange([modelStatus, model]);
        facts.Controls.Add(modelSlot, 1, modelRow);
        facts.Controls.Add(allowanceCaption, 0, allowanceRow);
        facts.Controls.Add(allowance, 1, allowanceRow);
        BindPicker(model, ShowModels);
        BindPicker(effort, ShowEfforts);
        choiceWatch.Tick += (_, _) => DescribeChoice();
        foreach (var menu in new[] { modelList, effortList })
        {
            menu.Opened += (_, _) => { openList = menu; choiceWatch.Start(); };
            menu.Closed += (_, _) =>
            {
                if (openList != menu) return;
                openList = null;
                choiceWatch.Stop();
                DescribeChoice();
            };
        }
        advanced.FlatAppearance.BorderSize = 0;
        advanced.Click += (_, _) => { expanded = !expanded; ShowDetails(); };
        facts.Controls.Add(advanced, 0, facts.RowCount++);
        facts.SetColumnSpan(advanced, 2);
        var effortCaption = Caption("Reasoning effort");
        effortCaption.Margin = new Padding(0, 5, 16, 6);
        effortRow.Controls.AddRange([effortCaption, effort]);
        facts.Controls.Add(effortRow, 0, facts.RowCount++);
        facts.SetColumnSpan(effortRow, 2);
        guidance.ForeColor = SystemColors.GrayText;
        buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, Padding = new Padding(18, 8, 18, 18), WrapContents = false };
        buttons.Controls.AddRange([primary, secondary, close]);
        layout.Controls.AddRange([facts, inUse, progress, modelNotice, connection, message, guidance]);
        body.Controls.Add(layout);
        var whole = new FlowLayoutPanel { Margin = Padding.Empty, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        whole.Controls.AddRange([body, buttons]);
        Controls.Add(whole);
        layout.SizeChanged += (_, _) => FitScreen();
        buttons.SizeChanged += (_, _) => FitScreen();
        inUse.Visible = false;
        account.LiveSetting = inUse.LiveSetting = restriction.LiveSetting = modelStatus.LiveSetting = allowance.LiveSetting = connection.LiveSetting = message.LiveSetting = modelNotice.LiveSetting = AutomationLiveSetting.Polite;
        primary.Click += async (_, _) => await RunAsync(primaryAction);
        secondary.Click += async (_, _) => await RunAsync(secondaryAction, cancelSignIn: AwaitingBrowser);
        close.Text = "Close"; close.DialogResult = DialogResult.Cancel; CancelButton = close;
        // Begin a connected account's refresh before the first visible frame, including a quick reopen.
        Load += (_, _) =>
        {
            shown = true;
            FitScreen();
            service.Tutor.OptionsChanged += ShowDetails;
            UpdateConnection();
        };
        Activated += (_, _) => { if (shown) ShowCopilotSetup(); };
        Shown += async (_, _) =>
        {
            // The saved sign-in is looked at first, so that nobody is asked to sign in who does not have to.
            if (!service.Tutor.Checked && !AwaitingBrowser) await service.CheckConnectionAsync();
            if (IsDisposed) return;
            if (service.Tutor.NeedsProviderChoice && provider.Enabled) provider.Focus();
            else if (primary is { Visible: true, Enabled: true } && service.Tutor.State != AIConnectionState.Connected) primary.Focus(); else close.Focus();
        };
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(true);
        UpdateConnection();
    }

    private void FitScreen()
    {
        if (!shown) { body.Size = layout.Size; return; }
        var screen = ReadScreen();
        Size frame = Size - ClientSize;
        int most = Math.Max(120, screen.Height - frame.Height - buttons.Height);
        bool scrolls = layout.Height > most;
        body.Size = new Size(Math.Min(layout.Width + (scrolls ? SystemInformation.VerticalScrollBarWidth : 0), screen.Width - frame.Width), Math.Min(layout.Height, most));
        // A window that has grown stays on the screen.
        if (Bottom > screen.Bottom) Top = Math.Max(screen.Top, screen.Bottom - Height);
    }

    /// <summary>Offers the providers and the Copilot request that the policy allows now. Microsoft Copilot is listed where an
    /// organisation has set it up, and where the user is free to ask IT for it: there, choosing it shows the request.</summary>
    private CopilotSetup ShowCopilotSetup(bool withinUpdate = false)
    {
        var tutor = service.Tutor;
        var setup = tutor.CopilotSetup;
        bool free = setup == CopilotSetup.Request && !tutor.OffersCopilot;
        // The request no longer applies once IT has set Copilot up, fixed a provider or left the settings incomplete.
        bool ended = asking && !free;
        if (ended) asking = false;
        List<AIProvider> now = [AIProvider.ChatGPT];
        if (tutor.OffersCopilot || free) now.Add(AIProvider.MicrosoftCopilot);
        now.Add(AIProvider.Claude);
        now.Add(AIProvider.Gemini);
        if (!offered.SequenceEqual(now))
        {
            offered.Clear(); offered.AddRange(now);
            provider.Items.Clear();
            foreach (var choice in offered)
                provider.Items.Add(choice switch
                {
                    AIProvider.MicrosoftCopilot => CopilotRequest.Title,
                    AIProvider.Claude => "Claude (API key)",
                    AIProvider.Gemini => AIConnectionText.Gemini + " (via Antigravity)",
                    _ => AIConnectionText.ProviderName(choice)
                });
        }
        provider.SelectedIndex = asking ? offered.IndexOf(AIProvider.MicrosoftCopilot) : tutor.NeedsProviderChoice ? -1 : offered.IndexOf(tutor.Provider);
        bool leaves = request.ContainsFocus && !asking || setupGuide.Focused && setup != CopilotSetup.GuideOnly;
        request.Visible = asking;
        setupGuide.Visible = setup == CopilotSetup.GuideOnly;
        if (leaves) close.Focus();
        // The rows of the provider in use come back.
        if (ended && !withinUpdate) UpdateConnection();
        return setup;
    }

    /// <summary>While the picker shows Microsoft Copilot where the organisation has not set it up, the window holds the request
    /// for IT and Close. Every other row and button belongs to the provider that is still in use, and waits out of sight.</summary>
    private void ShowRequestAlone()
    {
        var tutor = service.Tutor;
        var parts = new Control[] { accountCaption, account, workspaceCaption, workspace, restrictionCaption, restriction, modelCaption, modelStatus, model,
            allowanceCaption, allowance, advanced, effortRow, progress, modelNotice, connection, message, guidance, primary, secondary };
        bool leaves = parts.Any(part => part.ContainsFocus);
        // One layout for the whole change, so that the window takes its new size in one step.
        facts.SuspendLayout(); layout.SuspendLayout(); buttons.SuspendLayout();
        try
        {
            if (modelList.Visible) modelList.Close();
            if (effortList.Visible) effortList.Close();
            foreach (var part in parts) part.Visible = false;
            // The next look at the provider in use starts its progress indicator afresh.
            progress.AccessibleName = ""; progress.MarqueeAnimationSpeed = 0;
            Say(inUse, tutor.NeedsProviderChoice ? CopilotRequest.NoneChosen : CopilotRequest.StillUses(tutor.ProviderName));
            // The way back to the provider in use is always open.
            provider.Enabled = true;
            provider.AccessibleDescription = CopilotRequest.Explanation;
            UseWaitCursor = false;
            AcceptButton = close;
        }
        finally { buttons.ResumeLayout(true); facts.ResumeLayout(true); layout.ResumeLayout(true); }
        if (leaves) close.Focus();
    }

    private void OpenSetupGuide()
    {
        if (ShowCopilotSetup() != CopilotSetup.None) service.OpenGuide(this, CopilotRequest.Guide);
    }

    private static Button Action(string name) => new() { Name = name, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10, 2, 10, 2), Margin = new Padding(0, 0, 8, 0) };
    private static Label Caption(string text) => new() { AutoSize = true, Text = text, Margin = new Padding(0, 0, 16, 6) };
    private static Label Value(string name) => new() { Name = name, AutoSize = true, UseMnemonic = false, MaximumSize = new Size(TextWidth - 110, 0), Margin = new Padding(0, 0, 0, 6) };
    private static Label Paragraph(string name) => new() { Name = name, AutoSize = true, UseMnemonic = false, MaximumSize = new Size(TextWidth, 0), Margin = new Padding(0, 0, 0, 8) };

    // The form can paint before Shown starts the saved sign-in check. Do not offer a second sign-in during that gap.
    private AIConnectionState DisplayState
    {
        get
        {
            var tutor = service.Tutor;
            var state = tutor.State;
            return !tutor.Checked && state == AIConnectionState.SignedOut && (!tutor.IsChatGPT || !tutor.ComponentMissing)
                ? AIConnectionState.Restoring : state;
        }
    }

    private bool AwaitingBrowser => (service.Tutor.IsCopilot || service.Tutor.IsGemini) && service.Tutor.State == AIConnectionState.SigningIn;

    /// <summary>Shows the connection as it is now. The service calls this after every change, from whichever window it came.</summary>
    internal void UpdateConnection()
    {
        if (IsDisposed || Disposing) return;
        var tutor = service.Tutor;
        ShowCopilotSetup(withinUpdate: true);
        if (asking) { ShowRequestAlone(); return; }
        inUse.Visible = false;
        accountCaption.Visible = true;
        message.Visible = message.Text.Length != 0;
        var state = DisplayState;
        var current = tutor.Account;
        bool copilot = tutor.IsCopilot, claude = tutor.IsClaude, gemini = tutor.IsGemini, connected = state == AIConnectionState.Connected;
        bool signingIn = AwaitingBrowser || tutor.IsChatGPT && tutor.LoginUrl != null;
        bool disabled = state == AIConnectionState.Disabled, busy = working || cancelling;
        bool hasKey = claude && !disabled && tutor.HasClaudeKey;
        provider.Enabled = !tutor.ProviderLocked && !busy && !disabled && !signingIn && state != AIConnectionState.Restoring;
        provider.AccessibleDescription = tutor.ProviderRestriction ?? (disabled ? ChatGPTTutor.PolicyMessage
            : "Changing provider keeps earlier messages on this computer and clears document sharing.");
        // The modal Claude key dialog has its own progress and a working Cancel button.
        UseWaitCursor = busy && !claude && !AwaitingBrowser;

        Say(account, state switch
        {
            AIConnectionState.Connected when claude => "Key verified",
            AIConnectionState.Connected => current.Email ?? AIConnectionText.NoDetails,
            AIConnectionState.Restoring or AIConnectionState.SigningIn => AIConnectionText.Label(state, tutor.Provider),
            AIConnectionState.Offline => "Unable to connect",
            AIConnectionState.SignedOut or AIConnectionState.Setup when claude => hasKey ? "Key not verified" : "No API key",
            AIConnectionState.SignedOut => "Not signed in",
            AIConnectionState.Setup => "Setup needed",
            _ => "Not connected"
        });
        workspace.Text = connected ? current.Workspace ?? "" : "";
        workspace.Visible = workspaceCaption.Visible = workspace.Text.Length != 0;
        string policy = tutor.ProviderRestriction ?? (disabled ? ChatGPTTutor.PolicyMessage : "");
        if (!disabled && tutor.SecurityLevel == AISecurityLevel.DataSharingRestricted)
            policy = (policy.Length == 0 ? "" : policy + "\n") + AIConnectionText.SharingPolicy(tutor.Provider);
        Say(restriction, policy);
        restrictionCaption.Visible = policy.Length != 0;
        string recipient = connected && !copilot ? current.Recipient : null;
        if (shown && optionsRecipient != recipient)
        {
            if (modelList.Visible) modelList.Close();
            expanded = false;
            optionsRecipient = recipient;
            // Claude's verification already returned the available models.
            if (recipient != null && tutor.IsChatGPT) _ = tutor.ReadOptionsAsync();
        }
        ShowDetails();
        // A restriction is already in its own row.
        Say(connection, disabled ? "" : AIConnectionText.ConnectionHelp(state, current, tutor.Provider, tutor.ProviderLocked)
            + (connected && signingIn ? " Finish signing in to the other account in your browser. Until then this account stays connected." : ""));
        if (!busy || tutor.Detail != null)
            Say(message, connected || state is AIConnectionState.Restoring or AIConnectionState.Disabled || tutor.Detail == connection.Text || tutor.Detail == policy
                ? "" : tutor.Detail ?? "");
        MarkFailedAction();
        string signing = tutor.Provider switch
        {
            AIProvider.MicrosoftCopilot => AIConnectionText.CopilotContext,
            AIProvider.Claude => ClaudeUse,
            AIProvider.Gemini => GeminiUse,
            _ => AccountUse
        };
        (string sharing, string privacy) = tutor.Provider switch
        {
            AIProvider.Gemini when tutor.DataSharingDisabled => (AIConnectionText.GeminiSharing, GeminiPrivacy),
            AIProvider.Gemini => (AIConnectionText.GeminiDocuments + " " + AIConnectionText.SnapshotWorkbooks, GeminiPrivacy),
            _ when tutor.DataSharingDisabled => (AIConnectionText.RestrictedSharing, StaysHere),
            AIProvider.ChatGPT => (SharingUse, StaysHere),
            _ => (DocumentSharing, DocumentPrivacy)
        };
        guidance.Text = disabled ? "" : tutor.NeedsProviderChoice ? tutor.ProviderChoiceReason + " Choose a provider above."
            : signing + "\n\n" + sharing + "\n\n" + privacy;
        guidance.Visible = guidance.Text.Length != 0;

        (string first, primaryAction) = state switch
        {
            AIConnectionState.Disabled or AIConnectionState.Restoring => ("", null),
            _ when tutor.NeedsProviderChoice => ("", null),
            AIConnectionState.Offline when claude && hasKey => ("&Retry", (Func<Task>)(() => service.CheckConnectionAsync())),
            _ when claude => (connected || hasKey ? "&Change API key…" : "&Set up Claude…", SetUpClaudeAsync),
            AIConnectionState.SigningIn when copilot || gemini => ("", null),
            _ when signingIn => ("&Open sign-in page again", (Func<Task>)(() => { if (tutor.LoginUrl is { } page) service.OpenSignInPage(page); return Task.CompletedTask; })),
            AIConnectionState.Connected when gemini => ("&Disconnect", tutor.SignOutAsync),
            AIConnectionState.Connected => ("S&witch account…", () => service.SignInAsync(this, useSaved: false)),
            AIConnectionState.Setup when tutor.IsChatGPT => ("&Set up ChatGPT…", () => service.SetUpAsync(this)),
            AIConnectionState.Offline => ("&Retry", () => service.CheckConnectionAsync()),
            _ when gemini => ("&Continue with Google…", () => service.SignInAsync(this)),
            _ => ("&Sign in to " + tutor.ProviderName + "…", () => service.SignInAsync(this))
        };
        (string second, secondaryAction) = state switch
        {
            AIConnectionState.Disabled or AIConnectionState.Restoring => ("", null),
            _ when tutor.NeedsProviderChoice => ("", null),
            _ when claude && (connected || hasKey) => ("&Remove key", (Func<Task>)tutor.SignOutAsync),
            _ when claude => ("", null),
            _ when signingIn => ("&Cancel sign-in", (Func<Task>)(() => tutor.CancelSignInAsync())),
            // The Antigravity CLI is missing and its set-up was stopped or could not finish. Google's page with the steps
            // for doing it by hand is one click away.
            _ when gemini && !connected && tutor.Detail == AntigravityProcess.Missing => (GetCli, (Func<Task>)OpenAntigravityPage),
            AIConnectionState.Connected when gemini => ("", null),
            AIConnectionState.Connected => ("Sign &out", tutor.SignOutAsync),
            AIConnectionState.Offline => ("Sign in &again…", () => service.SignInAsync(this, useSaved: false)),
            _ => ("", null)
        };
        Show(primary, first); Show(secondary, second);
        primary.AccessibleDescription = secondary.AccessibleDescription = connection.Text;
        string about = second == GetCli ? "Opens Google's Get started page in your browser. Choose Antigravity CLI there."
            : claude && second.Length != 0 ? "Forget this key in StatsDirect. To revoke it, use Claude Console." : null;
        if (about != null) secondary.AccessibleDescription = about;
        modelHelp.SetToolTip(secondary, about);
        AcceptButton = connected || first.Length == 0 ? close : primary;

        void Show(Button button, string text)
        {
            bool focused = button.Focused;
            button.Text = text; button.Visible = text.Length != 0;
            button.Enabled = !busy || (button == secondary && AwaitingBrowser && !cancelling);
            // A button that goes away or changes under the keyboard leaves the focus on Close, never on another action.
            if (focused && (!button.Visible || !button.Enabled)) close.Focus();
        }
    }

    /// <summary>Google's page with the steps for the Antigravity CLI, in the user's browser. StatsDirect installs nothing.</summary>
    private Task OpenAntigravityPage()
    {
        service.OpenSignInPage(new Uri(AntigravityProcess.GetStarted));
        return Task.CompletedTask;
    }

    private Task SetUpClaudeAsync()
    {
        using var setup = new frmClaudeSetup(service);
        setup.ShowDialog(this);
        return Task.CompletedTask;
    }

    private static void Say(Label label, string text)
    {
        label.Visible = text.Length != 0;
        if (label.Text == text) return;
        label.Text = text;
        if (label.IsHandleCreated && label.Visible) label.AccessibilityObject.RaiseLiveRegionChanged();
    }

    private void ShowDetails()
    {
        // The rows stay out of sight while the request for IT is shown.
        if (IsDisposed || Disposing || asking) return;
        var tutor = service.Tutor;
        var state = DisplayState;
        bool connected = (tutor.IsChatGPT || tutor.IsClaude) && state == AIConnectionState.Connected;
        string fixedModel = tutor.IsGemini && state == AIConnectionState.Connected ? tutor.Choice?.Name : null;
        bool modelsPending = connected && (!shown || tutor.LoadingModels);
        bool chatGPT = connected && tutor.IsChatGPT;
        bool allowancePending = chatGPT && (!shown || tutor.LoadingAllowance);
        if (modelList.Visible && (!connected || modelsPending || optionsRecipient != tutor.Account.Recipient)) modelList.Close();
        var selected = connected && !modelsPending ? tutor.Choice ?? tutor.Models.FirstOrDefault() : null;
        modelCaption.Visible = connected || fixedModel != null;
        model.Visible = model.Enabled = selected != null;
        Say(modelStatus, fixedModel ?? (modelsPending ? LoadingModels : connected && selected == null ? "No models available" : ""));
        model.Text = selected?.Name ?? "";
        model.AccessibleName = "Model: " + model.Text;
        model.AccessibleDescription = selected?.Description;
        modelHelp.SetToolTip(model, selected?.Description);
        // ChatGPT, Claude and Google's program report the levels a model accepts. Copilot has no such setting.
        var level = (connected || fixedModel != null) && !modelsPending ? tutor.SelectedEffort : null;
        if (level == null) expanded = false;
        if (effortList.Visible && (!expanded || !ReferenceEquals(effortList.Tag, tutor.Efforts))) effortList.Close();
        advanced.Visible = level != null;
        advanced.Text = expanded ? "▾ &Advanced" : "▸ &Advanced";
        advanced.AccessibleDescription = (expanded ? "Hide" : "Show") + " reasoning effort. " + level?.Name;
        effortRow.Visible = expanded;
        effort.Text = level?.Name ?? "";
        effort.AccessibleName = "Reasoning effort: " + effort.Text;
        effort.AccessibleDescription = level?.Description;
        modelHelp.SetToolTip(effort, level?.Description);
        Say(allowance, allowancePending ? CheckingAllowance : chatGPT ? tutor.AllowanceText : "");
        allowanceCaption.Visible = allowance.Text.Length > 0;
        Say(modelNotice, (connected || fixedModel != null) && !modelsPending ? tutor.ModelNotice ?? "" : "");

        // One native indicator for the outstanding work. Each row becomes usable as soon as its own read finishes.
        string activity = state == AIConnectionState.Restoring || AwaitingBrowser ? AIConnectionText.Label(state, tutor.Provider)
            : modelsPending ? LoadingModels : allowancePending ? CheckingAllowance : "";
        if (progress.AccessibleName != activity)
        {
            progress.AccessibleName = activity;
            progress.MarqueeAnimationSpeed = activity.Length == 0 ? 0 : 30;
            progress.Visible = activity.Length != 0;
        }
        // The rows can arrive after the dialog has been centred.
        if (Visible)
        {
            var screen = Screen.FromControl(this).WorkingArea;
            if (Bottom > screen.Bottom) Top = Math.Max(screen.Top, screen.Bottom - Height);
        }
    }

    private static void BindPicker(Button button, Action open)
    {
        button.Click += (_, _) => open();
        button.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Down or Keys.F4) { e.SuppressKeyPress = true; open(); }
        };
        button.Paint += (_, e) =>
        {
            int size = button.Font.Height / 3, x = button.Width - 3 * size, y = (button.Height - size) / 2;
            e.Graphics.FillPolygon(SystemBrushes.ControlText, new Point[] { new(x - size, y), new(x + size, y), new(x, y + size) });
        };
    }

    // A checked drop-down gives each choice a real accessible name, description and tooltip,
    // including the distinction between following the default and pinning today's default.
    private void ShowModels()
    {
        var tutor = service.Tutor;
        if (!(tutor.IsChatGPT || tutor.IsClaude) || tutor.State != AIConnectionState.Connected || tutor.LoadingModels || modelList.Visible) return;
        var choices = tutor.Models;
        if (choices.Count == 0) return;
        string selected = (tutor.Choice ?? choices[0]).Id;
        // Build the full catalogue once, then let the native menu handle keyboard navigation and scrolling.
        modelList.SuspendLayout();
        try
        {
            ClearItems(modelList);
            foreach (var choice in choices)
                AddItem(modelList, choice.Name, choice.Description, choice.Id == selected, () => tutor.ChooseModel(choice));
        }
        finally { modelList.ResumeLayout(); }
        OpenPicker(modelList, model);
    }

    private void ShowEfforts()
    {
        var tutor = service.Tutor;
        if (tutor.IsCopilot || !expanded || tutor.SelectedEffort == null || effortList.Visible) return;
        ClearItems(effortList);
        effortList.Tag = tutor.Efforts;
        foreach (var choice in tutor.Efforts)
            AddItem(effortList, choice.Name, choice.Description, choice == tutor.SelectedEffort, () => tutor.ChooseEffort(choice));
        OpenPicker(effortList, effort);
    }

    // The highlighted choice, whether the mouse or the keyboard moved to it.
    private void DescribeChoice()
    {
        string text = openList?.Items.OfType<ToolStripMenuItem>().FirstOrDefault(item => item.Selected)?.AccessibleDescription ?? "";
        if (text == choiceShown || IsDisposed) return;
        choiceShown = text;
        if (text.Length == 0) choiceHelp.Hide(this);
        else choiceHelp.Show(text, this, openList.Left - Left, openList.Bottom + 2 - Top);
    }

    private static void ClearItems(ContextMenuStrip menu)
    {
        while (menu.Items.Count > 0) menu.Items[0].Dispose();
    }

    private static void AddItem(ContextMenuStrip menu, string name, string description, bool selected, Action choose)
    {
        var item = new ToolStripMenuItem(name.Replace("&", "&&"))
        {
            Checked = selected, AccessibleName = name, AutoToolTip = false,
            AccessibleDescription = description, ToolTipText = description
        };
        item.Click += (_, _) => choose();
        menu.Items.Add(item);
    }

    private static void OpenPicker(ContextMenuStrip menu, Button button)
    {
        menu.MinimumSize = new Size(button.Width, 0);
        menu.Show(button, new Point(0, button.Height));
        // MinimumSize widens only the strip. Without this, a click in the blank right half misses every item.
        menu.SuspendLayout();
        foreach (ToolStripMenuItem item in menu.Items)
        {
            int width = menu.ClientSize.Width - item.Bounds.Left - 1;
            if (item.Width >= width) continue;
            var size = new Size(width, item.Height);
            item.AutoSize = false;
            item.Size = size;
        }
        menu.ResumeLayout();
        menu.Items.OfType<ToolStripMenuItem>().FirstOrDefault(item => item.Checked)?.Select();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            service.Tutor.OptionsChanged -= ShowDetails;
            modelList.Dispose();
            effortList.Dispose();
            choiceWatch.Dispose();
            modelHelp.Dispose();
            choiceHelp.Dispose();
        }
        base.Dispose(disposing);
    }

    private async Task RunAsync(Func<Task> action, bool cancelSignIn = false)
    {
        // Microsoft and Google sign-in await the browser. Cancel must stay usable during that await.
        if (cancelling || working && !cancelSignIn || action == null) return;
        if (cancelSignIn) cancelling = true; else working = true;
        message.Text = ""; failed = null; UpdateConnection();
        string failure = null;
        try { await action(); }
        catch (OperationCanceledException) when (service.Tutor.IsCopilot || service.Tutor.IsGemini) { }
        catch (Exception ex) { failure = ex.Message; }
        if (cancelSignIn) cancelling = false; else working = false;
        if (IsDisposed || Disposing) return;
        UpdateConnection();
        if (failure != null && message.Text.Length == 0 && failure != connection.Text && failure != restriction.Text)
            Say(message, failure);
        if (failure != null && message.Text.Length != 0) failed = message.Text;
        MarkFailedAction();
    }

    private void MarkFailedAction() => message.ForeColor = failed != null && message.Text == failed && !SystemInformation.HighContrast
        ? FailedAction : SystemColors.ControlText;
}

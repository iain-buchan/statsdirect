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
    private const string DocumentSharing = "Send includes your question and recent chat. Learning can add course material. You choose which documents to share. Workbook sharing includes selected cells and headings. Leave out identifying information.";
    private const string DocumentPrivacy = "Worksheet AI shares the unchanged public Example workbook automatically and asks before reading a report. Switching account or provider clears sharing permissions and keeps previous messages local.";
    internal const string SharingUse = "Signing in shares none of your StatsDirect work. To see which provider and account will receive your question, hover over Send or move keyboard focus to it. Send shares your question and usually recent messages from the same conversation. Learning also includes relevant learning options and course excerpts. You choose and confirm which documents to share. Worksheet AI automatically shares the unchanged public Example workbook, but asks before it first reads a report. After you switch providers or accounts, confirm sharing again. Leave out information that could identify anyone.";
    internal const string StaysHere = "Your conversations and learning record stay on this computer when you switch provider or account or sign out. They are not sent to another account.";

    private const int TextWidth = 500;
    private readonly LearningService service;
    private readonly TableLayoutPanel facts = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = new Padding(0, 0, 0, 8) };
    private readonly List<AIProvider> offered = [AIProvider.ChatGPT];
    private readonly ComboBox provider = new()
    {
        Name = "aiProvider", AccessibleName = "AI provider", DropDownStyle = ComboBoxStyle.DropDownList,
        Width = TextWidth - 110, Margin = new Padding(0, 0, 0, 6)
    };
    private readonly Label account = Value("aiAccount"), workspace = Value("aiWorkspace"), restriction = Value("aiRestriction");
    private readonly Label workspaceCaption = Caption("Workspace"), restrictionCaption = Caption("Restriction");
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

    internal frmAIOptions(LearningService service)
    {
        this.service = service;
        SuspendLayout();
        Text = "AI Options"; Font = new Font("Arial", 10);
        StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var layout = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(18), FlowDirection = FlowDirection.TopDown, WrapContents = false };
        if (service.Tutor.OffersCopilot) offered.Add(AIProvider.MicrosoftCopilot);
        offered.Add(AIProvider.Claude);
        foreach (var choice in offered)
            provider.Items.Add(choice switch
            {
                AIProvider.MicrosoftCopilot => "Microsoft Copilot (work or school)",
                AIProvider.Claude => "Claude (API key)",
                _ => "ChatGPT"
            });
        provider.SelectedIndexChanged += async (_, _) =>
        {
            if (provider.SelectedIndex < 0) return;
            var selected = offered[provider.SelectedIndex];
            if (selected == service.Tutor.Provider && !service.Tutor.NeedsProviderChoice) return;
            if (!provider.Enabled || service.Tutor.ProviderLocked) { UpdateConnection(); return; }
            await RunAsync(() => service.ChangeProviderAsync(selected));
        };
        foreach (var (caption, value) in new (Label, Control)[] { (Caption("AI &provider"), provider), (Caption("Account"), account), (workspaceCaption, workspace), (restrictionCaption, restriction) })
        {
            int row = facts.RowCount++;
            facts.Controls.Add(caption, 0, row); facts.Controls.Add(value, 1, row);
        }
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
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 8, 0, 0), WrapContents = false };
        buttons.Controls.AddRange([primary, secondary, close]);
        layout.Controls.AddRange([facts, progress, modelNotice, connection, message, guidance, buttons]);
        Controls.Add(layout);
        account.LiveSetting = restriction.LiveSetting = modelStatus.LiveSetting = allowance.LiveSetting = connection.LiveSetting = message.LiveSetting = modelNotice.LiveSetting = AutomationLiveSetting.Polite;
        primary.Click += async (_, _) => await RunAsync(primaryAction);
        secondary.Click += async (_, _) => await RunAsync(secondaryAction, cancelSignIn: CopilotSigningIn);
        close.Text = "Close"; close.DialogResult = DialogResult.Cancel; CancelButton = close;
        // Begin a connected account's refresh before the first visible frame, including a quick reopen.
        Load += (_, _) =>
        {
            MaximumSize = Screen.FromControl(this).WorkingArea.Size;
            AutoScroll = true;
            shown = true;
            service.Tutor.OptionsChanged += ShowDetails;
            UpdateConnection();
        };
        Shown += async (_, _) =>
        {
            // The saved sign-in is looked at first, so that nobody is asked to sign in who does not have to.
            if (!service.Tutor.Checked && !CopilotSigningIn) await service.CheckConnectionAsync();
            if (IsDisposed) return;
            if (service.Tutor.NeedsProviderChoice && provider.Enabled) provider.Focus();
            else if (primary is { Visible: true, Enabled: true } && service.Tutor.State != AIConnectionState.Connected) primary.Focus(); else close.Focus();
        };
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(true);
        UpdateConnection();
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

    private bool CopilotSigningIn => service.Tutor.IsCopilot && service.Tutor.State == AIConnectionState.SigningIn;

    /// <summary>Shows the connection as it is now. The service calls this after every change, from whichever window it came.</summary>
    internal void UpdateConnection()
    {
        if (IsDisposed || Disposing) return;
        var tutor = service.Tutor;
        var state = DisplayState;
        var current = tutor.Account;
        bool copilot = tutor.IsCopilot, claude = tutor.IsClaude, connected = state == AIConnectionState.Connected;
        bool signingIn = copilot ? state == AIConnectionState.SigningIn : tutor.IsChatGPT && tutor.LoginUrl != null;
        bool disabled = state == AIConnectionState.Disabled, busy = working || cancelling;
        bool hasKey = claude && !disabled && tutor.HasClaudeKey;
        provider.SelectedIndex = tutor.NeedsProviderChoice ? -1 : offered.IndexOf(tutor.Provider);
        provider.Enabled = !tutor.ProviderLocked && !busy && !disabled && !signingIn && state != AIConnectionState.Restoring;
        provider.AccessibleDescription = tutor.ProviderRestriction ?? (disabled ? ChatGPTTutor.PolicyMessage
            : "Changing provider keeps earlier messages on this computer and clears document sharing.");
        // The modal Claude key dialog has its own progress and a working Cancel button.
        UseWaitCursor = busy && !claude && !CopilotSigningIn;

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
        if (!disabled && tutor.DataSharingDisabled)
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
        string signing = tutor.Provider switch
        {
            AIProvider.MicrosoftCopilot => AIConnectionText.CopilotContext,
            AIProvider.Claude => ClaudeUse,
            _ => AccountUse
        };
        string sharing = tutor.DataSharingDisabled ? AIConnectionText.RestrictedSharing : tutor.IsChatGPT ? SharingUse : DocumentSharing;
        string privacy = !tutor.IsChatGPT && !tutor.DataSharingDisabled ? DocumentPrivacy : StaysHere;
        guidance.Text = disabled ? "" : tutor.NeedsProviderChoice ? tutor.ProviderChoiceReason + " Choose a provider above."
            : signing + "\n\n" + sharing + "\n\n" + privacy;
        guidance.Visible = guidance.Text.Length != 0;

        (string first, primaryAction) = state switch
        {
            AIConnectionState.Disabled or AIConnectionState.Restoring => ("", null),
            _ when tutor.NeedsProviderChoice => ("", null),
            AIConnectionState.Offline when claude && hasKey => ("&Retry", (Func<Task>)(() => service.CheckConnectionAsync())),
            _ when claude => (connected || hasKey ? "&Change API key…" : "&Set up Claude…", SetUpClaudeAsync),
            AIConnectionState.SigningIn when copilot => ("", null),
            _ when signingIn => ("&Open sign-in page again", (Func<Task>)(() => { if (tutor.LoginUrl is { } page) service.OpenSignInPage(page); return Task.CompletedTask; })),
            AIConnectionState.Connected => ("S&witch account…", () => service.SignInAsync(this, useSaved: false)),
            AIConnectionState.Setup when tutor.IsChatGPT => ("&Set up ChatGPT…", () => service.SetUpAsync(this)),
            AIConnectionState.Offline => ("&Retry", () => service.CheckConnectionAsync()),
            _ => ("&Sign in to " + tutor.ProviderName + "…", () => service.SignInAsync(this))
        };
        (string second, secondaryAction) = state switch
        {
            AIConnectionState.Disabled or AIConnectionState.Restoring => ("", null),
            _ when tutor.NeedsProviderChoice => ("", null),
            _ when claude && (connected || hasKey) => ("&Remove key", (Func<Task>)tutor.SignOutAsync),
            _ when claude => ("", null),
            _ when signingIn => ("&Cancel sign-in", (Func<Task>)(() => tutor.CancelSignInAsync())),
            AIConnectionState.Connected => ("Sign &out", tutor.SignOutAsync),
            AIConnectionState.Offline => ("Sign in &again…", () => service.SignInAsync(this, useSaved: false)),
            _ => ("", null)
        };
        Show(primary, first); Show(secondary, second);
        primary.AccessibleDescription = secondary.AccessibleDescription = connection.Text;
        string removal = claude && second.Length != 0 ? "Forget this key in StatsDirect. To revoke it, use Claude Console." : null;
        if (removal != null) secondary.AccessibleDescription = removal;
        modelHelp.SetToolTip(secondary, removal);
        AcceptButton = connected || first.Length == 0 ? close : primary;

        void Show(Button button, string text)
        {
            bool focused = button.Focused;
            button.Text = text; button.Visible = text.Length != 0;
            button.Enabled = !busy || (button == secondary && copilot && signingIn && !cancelling);
            // A button that goes away or changes under the keyboard leaves the focus on Close, never on another action.
            if (focused && (!button.Visible || !button.Enabled)) close.Focus();
        }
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
        if (IsDisposed || Disposing) return;
        var tutor = service.Tutor;
        var state = DisplayState;
        bool connected = !tutor.IsCopilot && state == AIConnectionState.Connected;
        bool modelsPending = connected && (!shown || tutor.LoadingModels);
        bool chatGPT = connected && tutor.IsChatGPT;
        bool allowancePending = chatGPT && (!shown || tutor.LoadingAllowance);
        if (modelList.Visible && (!connected || modelsPending || optionsRecipient != tutor.Account.Recipient)) modelList.Close();
        var selected = connected && !modelsPending ? tutor.Choice ?? tutor.Models.FirstOrDefault() : null;
        modelCaption.Visible = connected;
        model.Visible = model.Enabled = selected != null;
        Say(modelStatus, modelsPending ? LoadingModels : connected && selected == null ? "No models available" : "");
        model.Text = selected?.Name ?? "";
        model.AccessibleName = "Model: " + model.Text;
        model.AccessibleDescription = selected?.Description;
        modelHelp.SetToolTip(model, selected?.Description);
        var level = chatGPT && !modelsPending ? tutor.SelectedEffort : null;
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
        Say(modelNotice, connected && !modelsPending ? tutor.ModelNotice ?? "" : "");

        // One native indicator for the outstanding work. Each row becomes usable as soon as its own read finishes.
        string activity = state == AIConnectionState.Restoring || CopilotSigningIn ? AIConnectionText.Label(state, tutor.Provider)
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
        if (tutor.IsCopilot || tutor.State != AIConnectionState.Connected || tutor.LoadingModels || modelList.Visible) return;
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
        if (!tutor.IsChatGPT || !expanded || tutor.SelectedEffort == null || effortList.Visible) return;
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
        // Microsoft sign-in awaits the browser. Its Cancel button must stay usable during that await.
        if (cancelling || working && !cancelSignIn || action == null) return;
        if (cancelSignIn) cancelling = true; else working = true;
        message.Text = ""; UpdateConnection();
        string failure = null;
        try { await action(); }
        catch (OperationCanceledException) when (service.Tutor.IsCopilot) { }
        catch (Exception ex) { failure = ex.Message; }
        if (cancelSignIn) cancelling = false; else working = false;
        if (IsDisposed || Disposing) return;
        UpdateConnection();
        if (failure != null && message.Text.Length == 0 && failure != connection.Text && failure != restriction.Text)
            Say(message, failure);
    }
}

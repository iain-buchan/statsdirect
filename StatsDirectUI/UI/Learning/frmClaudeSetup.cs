using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.Automation;
using StatsDirect.UI.ToolWindows;

namespace StatsDirect.UI.Learning;

/// <summary>Collects a new key without displaying a previously saved one. Verification asks for the model list only.</summary>
internal sealed class frmClaudeSetup : Form, IKeepsToolsInPlace
{
    private const int TextWidth = 490;
    private const string KeysPage = "https://platform.claude.com/keys/api-keys";
    private const string CreditsPage = "https://support.claude.com/en/articles/17154008-monthly-api-credits-for-max-ultra-and-team-plans";
    private readonly LearningService service;
    private readonly TextBox key = new()
    {
        Name = "aiClaudeKey", AccessibleName = "Claude API key", UseSystemPasswordChar = true,
        Width = TextWidth, Margin = new Padding(0, 0, 0, 10)
    };
    private readonly Button connect = Action("aiClaudeConnect", "&Verify and save");
    private readonly Button cancel = Action("aiClaudeCancel", "Cancel");
    private readonly Label status = Paragraph("");
    private readonly ProgressBar progress = new()
    {
        Name = "aiClaudeProgress", AccessibleName = "Verifying Claude API key", TabStop = false,
        Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 0, Visible = false,
        Width = TextWidth, Height = 7, Margin = new Padding(0, 0, 0, 8)
    };
    private CancellationTokenSource verification;

    internal frmClaudeSetup(LearningService service)
    {
        this.service = service;
        SuspendLayout();
        Text = service.Tutor.HasClaudeKey ? "Change Claude API key" : "Set up Claude";
        Font = new Font("Arial", 10);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var layout = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(18),
            FlowDirection = FlowDirection.TopDown, WrapContents = false
        };
        layout.Controls.Add(Paragraph("Anthropic bills API usage separately from Claude chat. Check the balance and spending limits of the organisation you intend to use in Claude Console."));
        layout.Controls.Add(Paragraph("If your plan includes monthly API credits, open Billing on claude.ai and link the Console organisation that should receive them. Usage beyond those credits may incur charges."));
        layout.Controls.Add(Link("aiClaudeCredits", "How to link monthly API credits", CreditsPage));
        layout.Controls.Add(Paragraph("In Claude Console, choose Keys → Create key. If asked where you’ll use it, choose Somewhere else or Continue with an API key. The local-machine option is for command-line sign-in."));
        layout.Controls.Add(Link("aiClaudeConsole", "Open API keys in Claude Console", KeysPage));
        layout.Controls.Add(Paragraph("Create a developer key for one approved workspace. Never use an admin key. Paste the key only in the box below."));
        var caption = Paragraph("Claude API &key");
        caption.UseMnemonic = true;
        layout.Controls.Add(caption);
        layout.Controls.Add(key);
        var explanation = Paragraph("StatsDirect checks the key by asking Anthropic for available models. It sends no question or document and saves the key for this Windows account only after verification.");
        key.AccessibleDescription = explanation.Text;
        layout.Controls.Add(explanation);
        status.Name = "aiClaudeStatus";
        status.LiveSetting = AutomationLiveSetting.Polite;
        status.Visible = false;
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        buttons.Controls.AddRange([connect, cancel]);
        layout.Controls.AddRange([progress, status, buttons]);
        Controls.Add(layout);

        connect.Enabled = false;
        key.TextChanged += (_, _) =>
        {
            connect.Enabled = verification == null && key.TextLength > 0;
            if (connect.Enabled) status.Visible = false;
        };
        connect.Click += async (_, _) => await VerifyAsync();
        cancel.DialogResult = DialogResult.Cancel;
        AcceptButton = connect;
        CancelButton = cancel;
        Load += (_, _) =>
        {
            MaximumSize = Screen.FromControl(this).WorkingArea.Size;
            AutoScroll = true;
        };
        Shown += (_, _) => key.Focus();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(true);
    }

    private static Label Paragraph(string text) => new()
    {
        Text = text, AutoSize = true, UseMnemonic = false, MaximumSize = new Size(TextWidth, 0), Margin = new Padding(0, 0, 0, 8)
    };

    private static Button Action(string name, string text) => new()
    {
        Name = name, Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Padding = new Padding(10, 2, 10, 2), Margin = new Padding(0, 6, 8, 0)
    };

    private LinkLabel Link(string name, string text, string url)
    {
        var link = new LinkLabel
        {
            Name = name, Text = text, AutoSize = true, AccessibleDescription = "Opens in your browser.",
            Margin = new Padding(0, 0, 0, 14)
        };
        link.LinkClicked += (_, _) =>
        {
            try { service.OpenSignInPage(new Uri(url)); }
            catch (Exception) { ShowStatus("The browser could not open this page. Check your default browser and try again."); }
        };
        return link;
    }

    private void ShowStatus(string text)
    {
        status.Text = text;
        status.Visible = true;
        if (status.IsHandleCreated) status.AccessibilityObject.RaiseLiveRegionChanged();
        if (Visible)
        {
            var screen = Screen.FromControl(this).WorkingArea;
            if (Bottom > screen.Bottom) Top = Math.Max(screen.Top, screen.Bottom - Height);
            ScrollControlIntoView(cancel);
        }
    }

    private void ClearKey()
    {
        key.Clear();
        key.ClearUndo();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        ClearKey();
        // Escape, Cancel and the title-bar close button all retire the same operation.
        if (verification != null)
        {
            e.Cancel = true;
            if (!verification.IsCancellationRequested)
            {
                cancel.Enabled = false;
                ShowStatus("Cancelling verification…");
                verification.Cancel();
            }
        }
        base.OnFormClosing(e);
    }

    private async Task VerifyAsync()
    {
        if (verification != null || key.TextLength == 0) return;
        using var pending = new CancellationTokenSource();
        verification = pending;
        key.ReadOnly = true;
        key.Focus();
        connect.Enabled = false;
        progress.Visible = true;
        progress.MarqueeAnimationSpeed = 30;
        ShowStatus("Verifying Claude API key…");

        string failure = null;
        try
        {
            var request = service.Tutor.ConnectClaudeAsync(key.Text.Trim(), pending.Token);
            ClearKey();
            await request;
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        catch (OperationCanceledException) { failure = "Verification timed out. Check your connection and try again."; }
        catch (Exception ex) { failure = ex.Message; }
        // Cancellation can complete synchronously inside OnFormClosing. Let that close attempt return first.
        if (pending.IsCancellationRequested) await Task.Yield();
        verification = null;
        if (IsDisposed || Disposing) return;
        ClearKey();
        progress.MarqueeAnimationSpeed = 0;
        progress.Visible = false;
        if (pending.IsCancellationRequested) DialogResult = DialogResult.Cancel;
        else if (failure == null) DialogResult = DialogResult.OK;
        else
        {
            ShowStatus(failure + " Paste the key again to enable Verify and save.");
            key.ReadOnly = false;
            key.Focus();
        }
    }
}

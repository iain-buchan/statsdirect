using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.Automation;
using StatsDirect.UI.ToolWindows;

namespace StatsDirect.UI.Learning;

/// <summary>
/// Two steps: create and copy a key in the browser, then one button that pastes, checks and saves it. A previously saved key is
/// never displayed. The clipboard is read only when that button is chosen, and verification asks for the model list only.
/// </summary>
internal sealed class frmClaudeSetup : Form, IKeepsToolsInPlace
{
    private const int TextWidth = 490;
    private const string PasteAndConnect = "&Paste key and connect", Connect = "&Connect";
    private const string NoKeyCopied = "No Claude API key has been copied. Create a key in Claude Console, copy it, then choose Paste key and connect.";
    private const string KeysPage = "https://platform.claude.com/keys/api-keys";
    private const string CreditsPage = "https://support.claude.com/en/articles/17154008-monthly-api-credits-for-max-ultra-and-team-plans";
    private readonly LearningService service;
    private readonly TextBox key = new()
    {
        Name = "aiClaudeKey", AccessibleName = "Claude API key", UseSystemPasswordChar = true,
        Width = TextWidth, Margin = new Padding(0, 0, 0, 10)
    };
    private readonly Button console = Action("aiClaudeConsole", "&Open Claude Console");
    private readonly Button connect = Action("aiClaudeConnect", PasteAndConnect);
    private readonly Button cancel = Action("aiClaudeCancel", "Cancel");
    private readonly Label status = Paragraph("");
    private readonly ProgressBar progress = new()
    {
        Name = "aiClaudeProgress", AccessibleName = "Verifying Claude API key", TabStop = false,
        Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 0, Visible = false,
        Width = TextWidth, Height = 7, Margin = new Padding(0, 0, 0, 8)
    };
    private CancellationTokenSource verification;
    internal Func<string> ReadClipboard = () => Clipboard.ContainsText() ? Clipboard.GetText() : "";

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
        layout.Controls.Add(Paragraph("StatsDirect connects to Claude with a key from your Claude Console account. Anthropic charges for this use separately from a Claude subscription."));
        layout.Controls.Add(Link("aiClaudeCredits", "Use the monthly API credits in your Claude plan", CreditsPage));
        layout.Controls.Add(Paragraph("1. Choose Create key in Claude Console, then copy the key. If asked where you’ll use it, choose Somewhere else or Continue with an API key."));
        layout.Controls.Add(console);
        layout.Controls.Add(Paragraph("2. Come back here and choose Paste key and connect. You can also paste the key into the box yourself."));
        var caption = Paragraph("Claude API &key");
        caption.UseMnemonic = true;
        layout.Controls.Add(caption);
        layout.Controls.Add(key);
        var explanation = Paragraph("StatsDirect checks the key with Anthropic, then saves it encrypted for your Windows account. This sends no question or document.");
        key.AccessibleDescription = explanation.Text;
        layout.Controls.Add(explanation);
        status.Name = "aiClaudeStatus";
        status.LiveSetting = AutomationLiveSetting.Polite;
        status.Visible = false;
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        buttons.Controls.AddRange([connect, cancel]);
        layout.Controls.AddRange([progress, status, buttons]);
        Controls.Add(layout);

        console.AccessibleDescription = "Opens in your browser.";
        console.Margin = new Padding(0, 0, 0, 14);
        console.Click += (_, _) =>
        {
            OpenPage(KeysPage);
            // The next step on returning from the browser.
            connect.Focus();
        };
        key.TextChanged += (_, _) =>
        {
            connect.Text = key.TextLength == 0 ? PasteAndConnect : Connect;
            if (verification == null && key.TextLength > 0) status.Visible = false;
        };
        connect.Click += async (_, _) => await VerifyAsync();
        cancel.DialogResult = DialogResult.Cancel;
        AcceptButton = connect;
        CancelButton = cancel;
        Load += (_, _) =>
        {
            MaximumSize = Screen.FromControl(this).WorkingArea.Size;
            AutoScroll = true;
            ActiveControl = console;
        };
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
        link.LinkClicked += (_, _) => OpenPage(url);
        return link;
    }

    private void OpenPage(string url)
    {
        try { service.OpenSignInPage(new Uri(url)); }
        catch (Exception) { ShowStatus("The browser could not open this page. Check your default browser and try again."); }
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
        if (verification != null) return;
        // Match the button label. Only "Paste key and connect" may read the clipboard.
        string entered = key.Text;
        if (entered.Length == 0)
        {
            try { entered = ReadClipboard()?.Trim() ?? ""; }
            catch (ExternalException) { ShowStatus("Windows could not read what you copied. Paste the key into the box."); key.Focus(); return; }
            // Anything else on the clipboard is left alone and is never shown or sent.
            if (!entered.Contains("sk-ant-", StringComparison.Ordinal)) { ShowStatus(NoKeyCopied); return; }
        }
        else if (string.IsNullOrWhiteSpace(entered))
        {
            ClearKey();
            ShowStatus("The box contained only spaces. Paste your Claude API key or choose Paste key and connect.");
            key.Focus();
            return;
        }
        using var pending = new CancellationTokenSource();
        verification = pending;
        key.ReadOnly = true;
        key.Focus();
        connect.Enabled = console.Enabled = false;
        progress.Visible = true;
        progress.MarqueeAnimationSpeed = 30;
        ShowStatus("Verifying Claude API key…");

        string failure = null;
        try
        {
            var request = service.Tutor.ConnectClaudeAsync(entered, pending.Token);
            ClearKey();
            await request;
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        catch (ClaudeAuthenticationException) { failure = "Claude did not accept this key. Create a new key in Claude Console, copy it, then try again."; }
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
            ShowStatus(failure);
            key.ReadOnly = false;
            connect.Enabled = console.Enabled = true;
            connect.Focus();
        }
    }
}

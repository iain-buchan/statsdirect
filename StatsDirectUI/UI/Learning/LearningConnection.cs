using System;
using System.Diagnostics;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StatsDirect.UI.Learning;

/// <summary>Who the assistants are connected as, and the one place that checks, starts and ends that connection for every pane.</summary>
internal sealed partial class LearningService
{
    private frmAIOptions options;
    private string lastRecipient;
    private Task signIn;

    /// <summary>The account that this session's sharing belongs to: the last one confirmed, until it signs out or another takes its place.</summary>
    internal string Recipient { get; private set; }
    /// <summary>Rises each time that account stops counting, so that work begun before can tell.</summary>
    internal int RecipientRevision { get; private set; }
    /// <summary>Whether another account has taken over from this one since StatsDirect started.</summary>
    internal bool Superseded(string recipient) => lastRecipient != recipient;
    /// <summary>Hands an email draft to the computer's own email program. Nothing is sent by StatsDirect.</summary>
    internal Action<string> OpenMailDraft { get; set; } = draft => Process.Start(new ProcessStartInfo(draft) { UseShellExecute = true })?.Dispose();
    internal Action<string> CopyRequest { get; set; } = System.Windows.Forms.Clipboard.SetText;
    internal Action<System.Windows.Forms.Form, string> OpenGuide { get; set; } = (owner, topic) => SdApplication.SoleInstance.ShowHelp(owner, topic);
    /// <summary>Opens the provider's sign-in page in the user's browser. Nothing else in StatsDirect does.</summary>
    internal Action<Uri> OpenSignInPage { get; set; } = page => Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true });

    /// <summary>Opens a draft to StatsDirect about an AI answer. False: no email program could open it.</summary>
    internal bool ReportAnswer()
    {
        try { OpenMailDraft(AnswerReport.Draft(Tutor.Provider)); return true; }
        catch (Exception) { return false; }
    }

    private void UpdateConnection()
    {
        if (disposed) return;
        ReviewRecipient();
        if (View?.IsDisposed == false)
        {
            _ = View.CallAsync("settings", Settings());
            _ = View.CallAsync("diagnostics", Diagnostics());
        }
        ai?.UpdateConnection();
        options?.UpdateConnection();
    }

    private JsonObject Diagnostics() => new()
    {
        ["appVersion"] = Application.ProductVersion, ["engineVersion"] = Application.ProductVersion,
        ["tutorRuntime"] = Tutor.IsChatGPT ? TutorRuntimeInstallation.Version : Tutor.ProviderName,
        ["promptVersion"] = Tutor.PromptVersion,
        ["libraryVersion"] = lessons.FirstOrDefault().S("contentVersion")
    };

    private void ReviewRecipient()
    {
        string now = Tutor.Account?.Recipient;
        if (now == null)
        {
            // A connection that was lost usually comes back as the same person. Signing out is final.
            if (Recipient == null || Tutor.State != AIConnectionState.SignedOut) return;
            Recipient = null;
            WithdrawForRecipient(anotherAccount: false);
        }
        else if (now != Recipient)
        {
            bool another = lastRecipient != null && lastRecipient != now;
            Recipient = lastRecipient = now;
            // What was confirmed before anyone was connected was meant for the account then being connected.
            if (another) WithdrawForRecipient(anotherAccount: true);
        }
    }

    /// <summary>
    /// Ends what was allowed or under way for the earlier account, in every document: replies and their tool calls, sharing,
    /// permission to read reports, answers on cards and analyses waiting for review. With another account, the messages so
    /// far stay on this computer as well.
    /// </summary>
    private void WithdrawForRecipient(bool anotherAccount)
    {
        RecipientRevision++;
        tutorScopes.Clear();
        Sharing.Revoke();
        CancelQuestion();
        if (View?.IsDisposed == false) View.SourceId = "__none__";
        ai?.RecipientChanged(anotherAccount);
        RefreshWorkspace();
    }

    /// <summary>Why a question came back to its box, said of the account that is connected now.</summary>
    internal string RecipientChangedMessage(string recipient, bool sent) =>
        sent && Tutor.Account?.Recipient == recipient ? AIConnectionText.SignedInAgainFor(Tutor.Provider) : AIConnectionText.RecipientChanged(Tutor.Account, sent, Tutor.Provider);

    internal Task ChangeProviderAsync(AIProvider provider) => Tutor.ChangeProviderAsync(provider, () =>
    {
        Recipient = lastRecipient = null;
        WithdrawForRecipient(anotherAccount: true);
    });

    /// <summary>The connection as the Learning page shows it (HOST-CONTRACT.md). The recipient is there only while questions can be sent.</summary>
    internal JsonObject Settings()
    {
        var state = Tutor.State;
        var account = state == AIConnectionState.Connected ? Tutor.Account : null;
        var settings = new JsonObject
        {
            ["state"] = AIConnectionText.ContractName(state),
            ["provider"] = new JsonObject { ["id"] = Tutor.ProviderId, ["name"] = Tutor.ProviderName },
            ["account"] = account == null ? null : new JsonObject { ["display"] = account.Email, ["workspace"] = account.Workspace },
            ["recipient"] = account?.Recipient,
            ["providerManaged"] = Tutor.ProviderLocked,
            ["label"] = state is AIConnectionState.SignedOut or AIConnectionState.Offline ? Tutor.Status : AIConnectionText.Label(state, Tutor.Provider)
        };
        if (state == AIConnectionState.Connected && Tutor.DataSharingDisabled)
            settings["sharingRestriction"] = Tutor.IsGemini ? AIConnectionText.GeminiSharing : AIConnectionText.RestrictedSharing;
        return settings;
    }

    /// <summary>
    /// The button beside a question box when it is not Send. It checks the saved sign-in again, or opens AI Options when there
    /// is something to choose. It never sends a question.
    /// </summary>
    internal async Task ConnectAsync(IWin32Window owner)
    {
        // A window cannot open inside a page's message. Return from it first.
        await Task.Yield();
        if (disposed || Tutor.State is AIConnectionState.Connected or AIConnectionState.Restoring or AIConnectionState.Disabled) return;
        if (Tutor.State == AIConnectionState.Offline) await CheckConnectionAsync();
        if (disposed || Tutor.Connected || owner is Control { IsDisposed: true }) return;
        ShowAIOptions(owner);
    }

    /// <summary>Opens AI Options: the provider, the confirmed account, any restriction, and how to connect, switch or sign out.</summary>
    internal void ShowAIOptions(IWin32Window owner)
    {
        if (disposed) return;
        if (options is { IsDisposed: false }) { options.Activate(); return; }
        using var form = new frmAIOptions(this);
        options = form;
        try { form.ShowDialog(owner); }
        finally { options = null; }
    }

    /// <summary>
    /// Checks the saved sign-in when nobody is connected, quietly: the connection's state and detail say how it went. A
    /// confirmed account is checked again before each question, so a pane that opens leaves a reply elsewhere alone.
    /// </summary>
    internal async Task CheckConnectionAsync()
    {
        if (disposed || Tutor.Disabled || Tutor.Connected) return;
        try { await Tutor.RefreshAccountAsync(); } catch (Exception) { }
    }

    /// <summary>
    /// Installs the connection component when it is missing, with the user's go-ahead in its own window, and then checks the
    /// saved sign-in. It opens no browser. False when the component is still missing.
    /// </summary>
    internal async Task<bool> SetUpAsync(IWin32Window owner)
    {
        Tutor.CheckPolicy();
        if (Tutor.IsChatGPT && Tutor.Runtime != null && !await Task.Run(() => Tutor.Runtime.IsValidAsync(CancellationToken.None)))
        {
            if (disposed || owner is Control { IsDisposed: true }) return false;
            Tutor.CheckPolicy();
            if (!Tutor.IsChatGPT) return false;
            using var setup = new frmInstallTutor(Tutor.Runtime);
            if (setup.ShowDialog(owner) != DialogResult.OK) return false;
        }
        // Google Gemini works through Google's Antigravity CLI. It is got in the same window, at the user's Continue with Google.
        if (Tutor.GeminiProgramMissing)
        {
            if (disposed || owner is Control { IsDisposed: true }) return false;
            using var setup = Tutor.GeminiSetup.SetupWindow();
            if (setup.ShowDialog(owner) != DialogResult.OK) { Tutor.GeminiSetupStopped(); return false; }
        }
        if (disposed) return false;
        if (!Tutor.Connected) await CheckConnectionAsync();
        return !Tutor.ComponentMissing;
    }

    /// <summary>
    /// Opens the sign-in page once. A saved sign-in that still works is used instead, unless the user asked for a new one.
    /// Whoever asks while the page is on its way shares that one page.
    /// </summary>
    internal Task SignInAsync(IWin32Window owner, bool useSaved = true)
    {
        if (signIn is not { IsCompleted: false }) signIn = StartSignInAsync(owner, useSaved);
        return signIn;
    }
    private async Task StartSignInAsync(IWin32Window owner, bool useSaved)
    {
        if (disposed) return;
        if (useSaved || Tutor.ComponentMissing || Tutor.GeminiProgramMissing)
        {
            if (!await SetUpAsync(owner)) return;
            // When ChatGPT could not be reached the saved sign-in may still be good, so Retry comes before a new one.
            if (useSaved && Tutor.State != AIConnectionState.SignedOut) return;
        }
        if (Tutor.LoginUrl != null) return;   // its page is already open
        if (await Tutor.SignInAsync() is { } page) OpenSignInPage(page);
    }
}

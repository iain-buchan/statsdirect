using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI.Learning;

// The connection owner is shared by all four panes. Only ChatGPT uses the ChatGPT component process.
internal sealed partial class ChatGPTTutor
{
    private readonly string recordFolder;
    private string ProviderPath => Path.Combine(recordFolder, "ai-provider.json");
    private AIProvider? selectedProvider;
    private bool unreadableChoice, withdrawnChoice;
    private ICopilotClient copilot;
    private CancellationTokenSource copilotLogin, snapshotReply;
    private (string Tenant, string Client)? registration;
    internal Func<AIProviderPolicy> ReadProviderPolicy { private get; init; } = AIProviderPolicy.Read;
    internal Func<string, string, string, ICopilotClient> CopilotFactory { private get; init; } =
        (tenant, client, path) => new CopilotClient(tenant, client, path);
    private AIProviderPolicy.Resolved Policy =>
        AIProviderPolicy.Resolve(ReadProviderPolicy, ReadSecurityLevel() == AISecurityLevel.DataSharingRestricted, ReadWorkspaceId);

    // Only a user selection is saved. Applying a machine policy never overwrites that preference or a ChatGPT model pin.
    private AIProvider SavedProvider()
    {
        try
        {
            string saved = LearningJson.Read(ProviderPath, 1024).S("provider");
            if (AIProviderPolicy.Parse(saved) is { } provider)
            {
                withdrawnChoice = provider == AIProvider.MicrosoftCopilot && Policy is { Error: null, CopilotSetUp: false };
                if (!withdrawnChoice) return provider;
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return AIProvider.ChatGPT; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        // Never start a saved ChatGPT session as a fallback for a damaged preference, or for a Copilot no longer set up here.
        unreadableChoice = true;
        return AIProvider.ChatGPT;
    }

    internal AIProvider Provider => selectedProvider ??= Policy.RequiredProvider ?? SavedProvider();
    internal bool IsCopilot => Provider == AIProvider.MicrosoftCopilot;
    internal bool IsGemini => Provider == AIProvider.Gemini;
    internal bool IsClaude => Provider == AIProvider.Claude;
    internal bool IsChatGPT => Provider == AIProvider.ChatGPT;
    internal bool UsesSnapshots => IsCopilot || IsClaude || IsGemini;
    internal bool NeedsProviderChoice { get { _ = Provider; return unreadableChoice; } }
    internal string ProviderChoiceReason => !NeedsProviderChoice ? null : withdrawnChoice ? AIProviderPolicy.CopilotNotSetUp : "The saved provider could not be read.";
    /// <summary>Copilot can be chosen only where an organisation has set it up, or where it is the provider in use. Where the
    /// user is free to ask IT for it (CopilotSetup.Request), AI Options lists it too, and shows the request in place of a sign-in.</summary>
    internal bool OffersCopilot => IsCopilot || Policy.CopilotSetUp;
    /// <summary>Whether this computer's policy leaves the user free to ask IT for Copilot, or needs IT to correct it.</summary>
    internal CopilotSetup CopilotSetup
    {
        get
        {
            if (ReadSecurityLevel() == AISecurityLevel.AIRestricted) return CopilotSetup.None;
            var policy = Policy;
            if (policy.Error != null) return CopilotSetup.GuideOnly;
            return policy is { RequiredProvider: null, CopilotSetUp: false } && ProviderErrorMessage == null ? CopilotSetup.Request : CopilotSetup.None;
        }
    }
    internal string ProviderName => AIConnectionText.ProviderName(Provider);
    internal string ProviderId => Provider.ToString().ToLowerInvariant();
    internal string PromptVersion => IsGemini ? "statsdirect-gemini-question-v1" : IsChatGPT ? "statsdirect-chatgpt-tutor-v4" : IsClaude ? "statsdirect-claude-v1" : "statsdirect-copilot-v1";
    private string ProviderErrorMessage
    {
        get
        {
            var policy = Policy;
            if (policy.Error != null) return policy.Error;
            if (selectedProvider is { } selected && policy.RequiredProvider is { } required && selected != required)
                return AIProviderPolicy.Changed;
            if (registration is { } original && (policy.TenantId, policy.ClientId) != original) return AIProviderPolicy.Changed;
            return null;
        }
    }
    internal bool ProviderLocked => Disabled || Policy.RequiredProvider != null;
    internal string ProviderRestriction => ReadSecurityLevel() == AISecurityLevel.AIRestricted ? null
        : ProviderErrorMessage ?? (Policy.RequiredProvider != null ? $"Your organisation requires {ProviderName}." : null);

    private void RequireChatGPT()
    {
        if (!IsChatGPT) throw new AIRecipientChangedException();
    }

    internal async Task ChangeProviderAsync(AIProvider provider, Action withdraw)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!Enum.IsDefined(provider)) throw new ArgumentOutOfRangeException(nameof(provider));
        if (provider == Provider && !NeedsProviderChoice) return;
        if (ProviderLocked) throw new InvalidOperationException(ProviderRestriction ?? PolicyMessage);
        if (provider == AIProvider.MicrosoftCopilot && !Policy.CopilotSetUp) throw new InvalidOperationException(Policy.Error ?? AIProviderPolicy.CopilotNotSetUp);
        if (geminiLogin != null || checking != null || signingOut || copilotLogin != null || claudeVerification != null || loginId != null || startup is { IsCompleted: false })
            throw new InvalidOperationException("Wait for the connection check or cancel sign-in first.");
        LearningJson.Save(ProviderPath, new JsonObject { ["provider"] = provider.ToString() }, 1024);
        // A saved sign-in may be usable again when the user deliberately switches back.
        // Retire data grants even when the pane was opened before the first sign-in.
        snapshotReply?.Cancel();
        EndReplyForRecipient();
        StopComponent(new AIRecipientChangedException());
        CloseClaude();
        CloseGemini();
        geminiRestoreTried = false;
        copilot?.Dispose();
        copilot = null;
        registration = null;
        workspacePolicyCaptured = false;
        runtimeWorkspaceId = unknownRecipient = unknownReport = Detail = null;
        signInRefused = offline = Checked = false;
        componentMissing = null;
        Account = null;
        unreadableChoice = withdrawnChoice = false;
        selectedProvider = provider;
        Choice = IsChatGPT ? store.ReadModel(AIConnectionText.ProviderId) : null;
        withdraw();
        Changed?.Invoke();
        await RefreshQuietlyAsync();
    }

    private ICopilotClient MicrosoftClient()
    {
        CheckPolicy();
        if (!IsCopilot) throw new AIRecipientChangedException();
        if (copilot == null)
        {
            var policy = Policy;
            if (policy.Error != null || policy.RequiredProvider is not (null or AIProvider.MicrosoftCopilot))
                throw new InvalidOperationException(policy.Error ?? AIProviderPolicy.Changed);
            if (!policy.CopilotSetUp) throw new InvalidOperationException(AIProviderPolicy.CopilotNotSetUp);
            registration = (policy.TenantId, policy.ClientId);
            copilot = CopilotFactory(policy.TenantId, policy.ClientId, Path.Combine(recordFolder, "Microsoft Copilot"));
        }
        return copilot;
    }

    private AIAccount MicrosoftAccount(ICopilotClient client)
    {
        CheckPolicy();
        if (disposed || !ReferenceEquals(client, copilot) || string.IsNullOrWhiteSpace(client.AccountId))
            throw new AIRecipientChangedException();
        var (tenant, id) = registration.Value;
        return new(AIAccount.Line(client.DisplayName), null, store.RecipientKey(ProviderId, client.AccountId, tenant + "/" + id));
    }

    private async Task ReadCopilotAccountAsync()
    {
        if (signingOut) return;
        try
        {
            var client = MicrosoftClient();
            bool signedIn = await client.SignInAsync(false, false, CancellationToken.None);
            if (signingOut || disposed) return;
            CheckPolicy();
            Account = signedIn ? MicrosoftAccount(client) : null;
            offline = false;
            Detail = null;
        }
        catch (InvalidOperationException ex)
        {
            Account = null; offline = false; Detail = ex.Message;
            throw;
        }
        catch (Exception)
        {
            Account = null; offline = true; Detail = AIConnectionText.OfflineFor(AIProvider.MicrosoftCopilot);
            throw new IOException(Detail);
        }
    }

    private async Task ConnectCopilotAsync()
    {
        if (copilotLogin != null || signingOut) return;
        await AccountSettledAsync();
        if (copilotLogin != null || signingOut) return;
        var client = MicrosoftClient();
        using var pending = new CancellationTokenSource();
        copilotLogin = pending;
        bool switchAccount = Account != null;
        snapshotReply?.Cancel();
        Account = null; offline = false; Detail = null;
        Changed?.Invoke();
        try
        {
            bool confirmed = await client.SignInAsync(true, switchAccount, pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            if (confirmed) Account = MicrosoftAccount(client);
            else Detail = "Microsoft sign-in was not completed.";
        }
        catch (OperationCanceledException) { Detail = "Microsoft sign-in was cancelled."; }
        catch (InvalidOperationException ex) { Detail = ex.Message; throw; }
        catch (Exception) { offline = true; Detail = AIConnectionText.OfflineFor(AIProvider.MicrosoftCopilot); throw new IOException(Detail); }
        finally
        {
            copilotLogin = null;
            Checked = true;
            if (!disposed) Changed?.Invoke();
        }
    }

    private async Task SignOutCopilotAsync()
    {
        signingOut = true;
        try
        {
            copilotLogin?.Cancel();
            snapshotReply?.Cancel();
            await AccountSettledAsync();
            Account = null; offline = false; Detail = null;
            Changed?.Invoke();
            if (copilot != null) await copilot.SignOutAsync();
            Detail = "Signed out of Microsoft Copilot";
        }
        finally { signingOut = false; Changed?.Invoke(); }
    }
}

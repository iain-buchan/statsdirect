using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI.Learning;

internal sealed partial class ChatGPTTutor
{
    // The model endpoint does not identify a person. The same verified key can restore its
    // own history, but even another key in the same workspace is a different recipient.
    private sealed class ClaudeSession(ClaudeClient client, string key, string recipient, string version)
    {
        internal readonly ClaudeClient Client = client;
        internal readonly string Key = key;
        internal readonly string Recipient = recipient;
        internal readonly string Version = version;
    }

    private ClaudeSession claudeSession;
    // Also remember what the user saw if an existing key was offline, corrupt or rejected.
    // Neither Change nor Remove may silently replace a newer credential from another window.
    private string observedClaudeVersion;
    private ClaudeClient claudeClient;
    private CancellationTokenSource claudeVerification;
    private AIModelChoice[] claudeModels = [];
    // The level chosen for the current model, or null for the model's own default.
    private string claudeEffort;
    internal Func<ClaudeClient> ClaudeFactory { private get; init; } = () => new ClaudeClient();
    private ClaudeKeyStore ClaudeKeys => new(recordFolder);
    private string ClaudeModelPath => Path.Combine(recordFolder, "claude-model.json");
    internal bool HasClaudeKey => IsClaude && ClaudeKeys.Exists;

    private void CheckClaude()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        CheckPolicy();
        if (!IsClaude || signingOut) throw new AIRecipientChangedException();
    }

    private ClaudeSession ClaudeConnection(string recipient)
    {
        var current = claudeSession;
        if (current == null || current.Recipient != recipient) throw new AIRecipientChangedException();
        CheckClaudeRecipient(current);
        return current;
    }

    private void CheckClaudeRecipient(ClaudeSession current)
    {
        CheckClaude();
        if (current != claudeSession || Account?.Recipient != current.Recipient)
            throw new AIRecipientChangedException();
        try
        {
            if (ClaudeKeys.Version() != current.Version) throw new ClaudeKeyChangedException();
        }
        catch (InvalidOperationException ex)
        {
            InvalidateClaude(ex.Message);
            throw new AIRecipientChangedException();
        }
    }

    private void InvalidateClaude(string message)
    {
        ClearClaudeAccount();
        offline = false;
        Detail = message;
        Changed?.Invoke();
    }

    private void ClearClaudeAccount()
    {
        claudeSession = null;
        claudeModels = [];
        claudeEffort = null;
        Choice = null;
        Account = null;
    }

    private void CloseClaude()
    {
        claudeVerification?.Cancel();
        if (IsClaude) ClearClaudeAccount();
        observedClaudeVersion = null;
        claudeClient?.Dispose();
        claudeClient = null;
    }

    internal async Task ConnectClaudeAsync(string key, CancellationToken token)
    {
        CheckClaude();
        key = ClaudeClient.ValidateKey(key);
        await AccountSettledAsync().WaitAsync(token);
        CheckClaude();
        try { await VerifyClaudeAsync(key, save: true, token); }
        catch (ClaudeKeyChangedException ex)
        {
            observedClaudeVersion = null;
            InvalidateClaude(ex.Message);
            throw;
        }
        Checked = true;
        Changed?.Invoke();
    }

    private async Task RestoreClaudeAsync()
    {
        if (signingOut) return;
        try
        {
            CheckClaude();
            observedClaudeVersion = ClaudeKeys.Version();
            var key = ClaudeKeys.Load();
            if (key == null)
            {
                ClearClaudeAccount();
                offline = false;
                Detail = null;
                return;
            }
            // Recheck the saved credential before Send without making a models request per question.
            if (claudeSession?.Key == key && Account != null && ClaudeKeys.Version() == claudeSession.Version) return;
            await VerifyClaudeAsync(key, save: false, CancellationToken.None);
        }
        catch (InvalidOperationException ex)
        {
            ClearClaudeAccount();
            offline = ex is ClaudeConnectionException;
            Detail = ex.Message;
            throw;
        }
    }

    private async Task VerifyClaudeAsync(string key, bool save, CancellationToken cancellation)
    {
        if (claudeVerification != null) throw new InvalidOperationException("Wait for the current Claude key check to finish.");
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        claudeVerification = pending;
        try
        {
            var client = claudeClient ??= ClaudeFactory();
            string version = claudeSession != null && save ? claudeSession.Version : observedClaudeVersion ?? ClaudeKeys.Version();
            void CheckKey()
            {
                pending.Token.ThrowIfCancellationRequested();
                CheckClaude();
                if (ClaudeKeys.Version() != version) throw new ClaudeKeyChangedException();
                if (client != claudeClient || (!save && ClaudeKeys.Load() != key)) throw new AIRecipientChangedException();
            }
            // A rejected or cancelled replacement must leave the previous working key and sharing state alone.
            var catalog = await client.ModelsAsync(key, pending.Token, CheckKey);
            CheckKey();
            var recipient = store.RecipientKey(ProviderId, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))), "");
            var models = catalog.Select(m => new AIModelChoice(m.Id, m.Name, m.Id)
                { Efforts = AIReasoningEffort.ForClaude(m.Efforts), MaxTokens = m.MaxTokens }).ToArray();
            string pin = null, pinnedEffort = null;
            try
            {
                var saved = LearningJson.Read(ClaudeModelPath, 2048);
                if (saved.S("recipient") == recipient)
                {
                    pin = saved.S("model");
                    pinnedEffort = saved.S("effort");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }

            CheckKey();
            if (save) version = ClaudeKeys.Save(key, version);
            observedClaudeVersion = version;
            if (save || claudeSession != null) snapshotReply?.Cancel();
            claudeSession = new ClaudeSession(client, key, recipient, version);
            claudeModels = models;
            Account = new AIAccount(null, null, recipient);
            Choice = models.FirstOrDefault(m => m.Id == pin) ?? models[0];
            // A saved level goes with its own model, and only while that model still offers it.
            claudeEffort = Choice.Id == pin && Choice.Efforts.Any(level => level.Id != null && level.Id == pinnedEffort) ? pinnedEffort : null;
            ModelNotice = pin != null && Choice.Id != pin
                ? $"Your previous Claude model is unavailable. The current choice is {Choice.Name}." : null;
            Detail = null;
            offline = false;
        }
        finally { claudeVerification = null; }
    }

    private void ChooseClaudeModel(AIModelChoice model)
    {
        if (Account == null || signingOut || Disabled) return;
        // A level was chosen for one model. Another model starts at its own default.
        if (Choice?.Id != model.Id) claudeEffort = null;
        Choice = model;
        ModelNotice = null;
        SaveClaudeChoice("This Claude model selection could not be saved. It applies to this session only.");
        OptionsChanged?.Invoke();
    }

    private void ChooseClaudeEffort(AIReasoningEffort level)
    {
        if (Account == null || Choice == null || Disabled) return;
        claudeEffort = level.Id;
        SaveClaudeChoice("This reasoning effort could not be saved. It applies to this session only.");
        OptionsChanged?.Invoke();
    }

    // As with signing out of ChatGPT, removing the key keeps the model pin but not a chosen level.
    private void ForgetClaudeEffort()
    {
        try
        {
            if (LearningJson.Read(ClaudeModelPath, 2048) is JsonObject saved && saved.Remove("effort"))
                LearningJson.Save(ClaudeModelPath, saved, 2048);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
    }

    private void SaveClaudeChoice(string failure)
    {
        var saved = new JsonObject { ["recipient"] = Account.Recipient, ["model"] = Choice.Id };
        if (claudeEffort != null) saved["effort"] = claudeEffort;
        try { LearningJson.Save(ClaudeModelPath, saved, 2048); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ModelNotice = failure; }
    }

    private async Task RemoveClaudeKeyAsync()
    {
        signingOut = true;
        try
        {
            claudeVerification?.Cancel();
            snapshotReply?.Cancel();
            await AccountSettledAsync();
            ClaudeKeys.Remove(claudeSession?.Version ?? observedClaudeVersion ?? "");
            observedClaudeVersion = "";
            ForgetClaudeEffort();
            ClearClaudeAccount();
            offline = false;
            Detail = "Claude API key removed from this computer.";
        }
        catch (ClaudeKeyChangedException ex)
        {
            ClearClaudeAccount();
            offline = false;
            Detail = ex.Message;
            observedClaudeVersion = ClaudeKeys.Version();
            throw;
        }
        finally { signingOut = false; Changed?.Invoke(); }
    }
}

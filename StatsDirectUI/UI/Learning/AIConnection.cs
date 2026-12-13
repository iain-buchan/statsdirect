using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace StatsDirect.UI.Learning;

/// <summary>What the AI controls show. Only Connected can send. The Learning page is given the same names (HOST-CONTRACT.md).</summary>
internal enum AIConnectionState { SignedOut, Setup, Restoring, SigningIn, Connected, Offline, Disabled }

/// <summary>
/// The account the provider last confirmed. Email and Workspace are for the screen only: they are never saved, exported,
/// written to a diagnostic or sent to the assistant. Everything else goes by Recipient, a key that says nothing about who
/// the person is.
/// </summary>
internal sealed record AIAccount(string Email, string Workspace, string Recipient)
{
    /// <summary>"researcher@example.org (University of X)", or null when the provider named no account.</summary>
    internal string Name => Email == null ? null : Workspace == null ? Email : Email + " (" + Workspace + ")";

    /// <summary>One line of provider text for the screen, without control or invisible formatting characters, or null when empty.</summary>
    internal static string Line(string text, int maximum = 120)
    {
        string line = new string((text ?? "").Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != UnicodeCategory.Format).ToArray()).Trim();
        return line.Length == 0 ? null : line.Length <= maximum ? line : line[..(maximum - 1)] + "…";
    }
}

/// <summary>The account is no longer the one the question was asked as. Nothing more goes out for it.</summary>
internal sealed class AIRecipientChangedException() : InvalidOperationException("The ChatGPT account changed.");

/// <summary>
/// What StatsDirect remembers about the AI connection for this Windows user: the provider, whether a sign-in was confirmed,
/// the selected model and any explicit effort for the current recipient. The secret stays in its separate key file.
/// No email, workspace name, provider user id or workspace id is saved.
/// </summary>
internal sealed class AIConnectionStore(string folder)
{
    private const int SecretBytes = 32, HistoryLines = 60;
    private byte[] secret;
    private JsonNode record;
    private string lastNote;
    private string RecordPath => Path.Combine(folder, "ai-connection.json");
    private string SecretPath => Path.Combine(folder, "ai-recipient.key");
    private string HistoryPath => Path.Combine(folder, "ai-connection-history.txt");

    /// <summary>Whether a sign-in with the provider was last confirmed on this computer. Null when nothing is recorded yet.</summary>
    internal bool? SignInChecked(string provider)
    {
        try { if (record == null && File.Exists(RecordPath)) record = LearningJson.Read(RecordPath, 10_000); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        return record == null ? null : record.S("provider") == provider && record.B("signInChecked");
    }

    internal void Record(string provider, bool signInChecked)
    {
        if (SignInChecked(provider) == signInChecked) return;
        // Preserve the model pin across sign-out, but an effort belongs only to the verified recipient.
        Write(provider, signInChecked, ReadModel(provider), null);
    }

    internal AIModelChoice ReadModel(string provider)
    {
        _ = SignInChecked(provider);
        string id = record.S("modelId");
        if (record.S("provider") != provider || string.IsNullOrWhiteSpace(id) || id.Length > 256 ||
            id.Any(char.IsControl) || id == "gpt-reserve") return null;
        return new(id, AIAccount.Line(record.S("modelDisplayName")) ?? id);
    }

    internal AIEffortPreference ReadEffort(string provider)
    {
        if (SignInChecked(provider) != true || record["reasoningEffort"] is not JsonObject saved) return null;
        // Both model and level must still be present in the signed-in account's catalogue before use.
        return new(saved.S("recipient"), saved.S("modelId"), saved.S("level"));
    }

    internal void SaveOptions(string provider, AIModelChoice model, AIEffortPreference effort) =>
        Write(provider, SignInChecked(provider) == true, model, effort);

    private void Write(string provider, bool signInChecked, AIModelChoice model, AIEffortPreference effort)
    {
        record = new JsonObject { ["schemaVersion"] = 1, ["provider"] = provider, ["signInChecked"] = signInChecked };
        if (model != null)
        {
            record["modelId"] = model.Id;
            record["modelDisplayName"] = model.Name;
        }
        if (signInChecked && effort != null && !effort.Recipient.StartsWith("once-", StringComparison.Ordinal))
            record["reasoningEffort"] = new JsonObject
            {
                ["recipient"] = effort.Recipient, ["modelId"] = effort.ModelId, ["level"] = effort.Level
            };
        try { LearningJson.Save(RecordPath, record, 10_000); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// What the connection did last, with times and fixed words only, so that a sign-in that had to be repeated can be
    /// explained. It never names an account, a question or a document.
    /// </summary>
    internal void Note(string what)
    {
        if (what == lastNote) return;
        lastNote = what;
        try
        {
            var kept = File.Exists(HistoryPath) ? File.ReadAllLines(HistoryPath).TakeLast(HistoryLines - 1) : [];
            Directory.CreateDirectory(folder);
            File.WriteAllLines(HistoryPath, [.. kept, DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture) + "  " + what]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// A key for one person in one workspace, the same after a restart or an update. It is made from the provider's own ids
    /// with a secret that stays on this computer, so a saved record cannot be matched to an account anywhere else.
    /// </summary>
    internal string RecipientKey(string provider, string userId, string workspaceId) =>
        Convert.ToHexString(HMACSHA256.HashData(Secret(), Encoding.UTF8.GetBytes(new JsonArray(provider, userId, workspaceId).ToJsonString()))).ToLowerInvariant();

    /// <summary>A key that nothing saved can match, for a connection whose ids the provider did not give.</summary>
    internal static string UnknownRecipientKey() => "once-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(SecretBytes)).ToLowerInvariant();

    private byte[] Secret()
    {
        if (secret != null) return secret;
        try
        {
            if (Saved() is { } saved) return secret = saved;
            Directory.CreateDirectory(folder);
            // A damaged secret cannot be used again. What it named stays on this computer and is no longer sent.
            if (File.Exists(SecretPath)) File.Delete(SecretPath);
            byte[] created = RandomNumberGenerator.GetBytes(SecretBytes);
            try
            {
                using (var file = new FileStream(SecretPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) file.Write(created);
                return secret = created;
            }
            // Another StatsDirect started at the same moment and wrote it first.
            catch (IOException) when (Saved() is { } other) { return secret = other; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        // Without a place to keep it, the keys last as long as StatsDirect is open.
        return secret = RandomNumberGenerator.GetBytes(SecretBytes);

        byte[] Saved()
        {
            if (!File.Exists(SecretPath)) return null;
            byte[] bytes = File.ReadAllBytes(SecretPath);
            return bytes.Length == SecretBytes ? bytes : null;
        }
    }
}

/// <summary>
/// The words for the connection, as recorded in HOST-CONTRACT.md. The AI panes, AI Options and StatsDirect for Mac use the
/// same sentences, and the Learning page has its own copy of them.
/// </summary>
internal static class AIConnectionText
{
    internal const string ProviderId = "chatgpt", Provider = "ChatGPT", ProviderLine = "ChatGPT, from OpenAI";
    internal const string Options = "AI Options…";
    internal const string RestrictedSharing = "Send shares your current question with the AI provider. StatsDirect may include its built-in lesson and Help text. Earlier messages, learning options, imported course material and open documents are not sent.";
    internal const string NoDetails = "Account details unavailable.";
    internal const string Offline = "StatsDirect could not reach ChatGPT to check your sign-in. Your draft is kept. Choose Retry.";
    internal const string ConnectFirst = "Connect to ChatGPT first. Then choose your answer again.";

    /// <summary>The state's name in the Learning page's settings.</summary>
    internal static string ContractName(AIConnectionState state) => char.ToLowerInvariant(state.ToString()[0]) + state.ToString()[1..];

    internal static string Label(AIConnectionState state) => state switch
    {
        AIConnectionState.Connected => "Connected to ChatGPT",
        AIConnectionState.Restoring => "Connecting to ChatGPT…",
        AIConnectionState.SigningIn => "Finish signing in to ChatGPT in your browser",
        AIConnectionState.Setup => "ChatGPT needs setting up",
        AIConnectionState.Offline => "ChatGPT could not be reached",
        AIConnectionState.Disabled => ChatGPTTutor.RestrictedLabel,
        _ => "Not connected"
    };

    /// <summary>The button beside the question box. It sends only when connected; otherwise it says what to do first.</summary>
    internal static string SendButton(AIConnectionState state) => state switch
    {
        AIConnectionState.Connected => "Send",
        AIConnectionState.Restoring => "Connecting to ChatGPT…",
        AIConnectionState.SigningIn => "Finish ChatGPT sign-in…",
        AIConnectionState.Setup => "Set up ChatGPT…",
        AIConnectionState.Offline => "Retry",
        AIConnectionState.Disabled => ChatGPTTutor.RestrictedLabel,
        _ => "Use my AI…"
    };

    internal static string SendHelp(AIConnectionState state, AIAccount account) => state == AIConnectionState.Connected
        ? account?.Name is { } name ? "Send to ChatGPT as " + name + "." : "Send to ChatGPT. " + NoDetails
        : Help(state);

    internal static string ConnectionHelp(AIConnectionState state, AIAccount account) => state == AIConnectionState.Connected
        ? account?.Name is { } name ? "Connected to ChatGPT as " + name + "." : "Connected to ChatGPT. " + NoDetails
        : Help(state);

    private static string Help(AIConnectionState state) => state switch
    {
        AIConnectionState.Restoring => "Checking your saved ChatGPT sign-in. Your draft is kept.",
        AIConnectionState.SigningIn => "Finish signing in to ChatGPT in your browser. Your draft is kept and is not sent.",
        AIConnectionState.Setup => "StatsDirect needs to install the ChatGPT component before it can check your saved sign-in. Your draft is kept.",
        AIConnectionState.Offline => Offline,
        AIConnectionState.Disabled => ChatGPTTutor.PolicyMessage,
        _ => "Choose an AI provider and sign in. Your draft is kept."
    };

    internal const string QuestionBack = "Your question is back in the question box.";
    private const string QuestionNotSent = "Your question was not sent and is back in the question box.";
    private const string EarlierStay = " Earlier messages stay on this computer and are not sent. Check the account, then choose Send.";

    /// <summary>Why a question came back: the account is no longer the one it was asked as. Nothing is sent again by itself.</summary>
    internal static string RecipientChanged(AIAccount account, bool sent)
    {
        if (account == null) return "ChatGPT is no longer connected" + (sent ? ", so the reply was stopped. " + QuestionBack : ". " + QuestionNotSent);
        if (account.Name is { } name) return "ChatGPT is now connected as " + name + (sent ? ", so the reply was stopped. " + QuestionBack : ". " + QuestionNotSent) + EarlierStay;
        return "ChatGPT is now connected. " + NoDetails + " " + (sent ? "The reply was stopped and your question is back in the question box." : QuestionNotSent) + EarlierStay;
    }
    internal const string SignedInAgain = "You signed in to ChatGPT again, so the reply was stopped. " + QuestionBack;

    /// <summary>The line in a conversation where the account changed. It is drawn from the present account and never saved.</summary>
    internal static string EarlierMessages(AIAccount account) =>
        "Messages above stay on this computer. They are not sent to ChatGPT" + (account?.Name is { } name ? " as " + name : "") + ".";
}

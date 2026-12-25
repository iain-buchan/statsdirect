using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI.Learning;

internal sealed partial class ChatGPTTutor
{
    // Each connection has a fresh private folder and recipient. The Google sign-in is kept from one session to the next
    // until Disconnect, as the other providers keep theirs: it is restored once, without a browser, when the connection
    // is first checked. After a failure there is no automatic reconnect: the user chooses Continue with Google.
    private GeminiAcp gemini;
    // Google's program asks a busy Google again by itself, for the second time after more than a minute. The limit before
    // the first sign of an answer leaves time for that. From the first sign on, the shorter limit applies between signs.
    internal TimeSpan GeminiStartTimeout { get; init; } = TimeSpan.FromSeconds(100);
    internal TimeSpan GeminiIdleTimeout { get; init; } = TimeSpan.FromSeconds(60);
    internal TimeSpan GeminiQuietAfter { get; init; } = TimeSpan.FromSeconds(15);
    private CancellationTokenSource geminiLogin, geminiRestore;
    private bool geminiRestoreTried;
    /// <summary>The checks give a stand-in, or their own copy of Google's program. StatsDirect itself uses the installed one.</summary>
    internal Func<IAntigravityPipe> GeminiPipe { private get; init; }
    /// <summary>How Google's program is got when it is missing. Null where a check stands in for the program.</summary>
    internal AntigravityInstallation GeminiSetup { get; init; }
    /// <summary>Google Gemini is chosen and Google's program has still to be got. Looking never downloads.</summary>
    internal bool GeminiProgramMissing => IsGemini && GeminiSetup is { IsInstalled: false };
    /// <summary>The set-up of Google's program was stopped or could not finish: the state says how to go on.</summary>
    internal void GeminiSetupStopped()
    {
        if (disposed || !IsGemini || Account != null) return;
        Detail = AntigravityProcess.Missing;
        Changed?.Invoke();
    }
    private GeminiSignInStore GeminiSignIn => new(recordFolder);
    internal const string GeminiSignInNotRemoved = "Disconnected from Google Gemini, but the saved Google sign-in could not be removed from this computer. Connect and disconnect again to remove it.";

    private void CloseGemini()
    {
        geminiLogin?.Cancel();
        geminiRestore?.Cancel();
        gemini?.Dispose();
        gemini = null;
    }

    /// <summary>
    /// StatsDirect is closing. The connection's private folder holds Google's own copy of the sign-in and Antigravity's
    /// conversation files: closing the connection removes it. The protected saved sign-in stays for the next start.
    /// </summary>
    internal void CloseGeminiAtExit() => CloseGemini();

    /// <summary>
    /// Ends the connection. The user's own Disconnect forgets the saved sign-in, and so does a sign-in that Google no longer
    /// accepts or a provider that the administrator has blocked. Another failure leaves it for the next Continue with Google.
    /// </summary>
    private void DisconnectGemini(string reason = "Disconnected from Google Gemini.", bool forget = true)
    {
        snapshotReply?.Cancel();
        // Closing keeps the connection's latest sign-in, so the forgetting comes after it.
        CloseGemini();
        geminiRestoreTried = true;
        if (forget && !GeminiSignIn.Remove()) reason = GeminiSignInNotRemoved;
        Account = null;
        Choice = null;
        Detail = reason;
        if (!disposed) Changed?.Invoke();
    }

    private async Task OpenGeminiAsync(Action check, CancellationToken token, bool savedOnly = false)
    {
        var pipe = GeminiPipe?.Invoke() ?? new AntigravityProcess(AntigravityProcess.InstalledProgram, GeminiSignIn);
        // Only the user's own Continue with Google may go on to Google's page.
        if (savedOnly) pipe.SavedSignInOnly();
        var client = gemini = new GeminiAcp(pipe, GeminiStartTimeout, GeminiIdleTimeout, GeminiQuietAfter);
        client.ChooseLevel(SavedGeminiLevel());
        await client.ConnectAsync(check, token);
        check();
        Choice = new(client.ModelId, client.ModelName);
        Account = new("Google account", null, AIConnectionStore.UnknownRecipientKey());
    }

    // The level of thinking is a setting of this computer's StatsDirect. It says nothing about the account, and it survives Disconnect.
    private string GeminiLevelPath => Path.Combine(recordFolder, "gemini-level.json");
    private string SavedGeminiLevel()
    {
        try { return LearningJson.Read(GeminiLevelPath, 1024).S("level") is { Length: > 0 and < 100 } level ? level : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException) { return null; }
    }

    private void ChooseGeminiLevel(AIReasoningEffort item)
    {
        gemini.ChooseLevel(item.Id);
        ModelNotice = null;
        try { LearningJson.Save(GeminiLevelPath, new JsonObject { ["level"] = item.Id }, 1024); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ModelNotice = EffortNotSaved;
        }
        OptionsChanged?.Invoke();
    }

    /// <summary>Gemini is thinking about the question in hand, and no words of its answer have come yet. What it thinks is not passed on.</summary>
    internal event Action Thinking;
    /// <summary>Neither a thought nor a word has come for some time since the question in hand was sent. Google may be busy.</summary>
    internal event Action Quiet;

    // A saved sign-in that this copy of Antigravity cannot be used with says nothing about the sign-in itself.
    private static bool GoogleRefused(Exception ex) =>
        ex is GeminiConnectionException && ex.Message is not (GeminiAcp.TooOld or GeminiAcp.NotSupported);

    /// <summary>
    /// The saved sign-in, confirmed as the other providers' are: once, when the connection is first checked, without a
    /// browser. A sign-in that Google no longer accepts is forgotten. Any other failure leaves it, and the state says why.
    /// </summary>
    private async Task RestoreGeminiAsync()
    {
        CheckPolicy();
        if (geminiRestoreTried || Account != null || geminiLogin != null || signingOut || !GeminiSignIn.Exists) return;
        geminiRestoreTried = true;
        using var pending = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        geminiRestore = pending;
        void Check()
        {
            pending.Token.ThrowIfCancellationRequested();
            CheckPolicy();
            if (disposed || !IsGemini || signingOut || geminiRestore != pending) throw new AIRecipientChangedException();
        }
        try { await OpenGeminiAsync(Check, pending.Token, savedOnly: true); }
        catch (AIRecipientChangedException) { }
        // The saved sign-in could not be put into the connection's folder. Nothing opened: the state stays signed out.
        catch (GeminiSavedSignInException) { }
        catch (Exception ex)
        {
            if (GoogleRefused(ex)) { CloseGemini(); GeminiSignIn.Remove(); }
            if (!disposed && IsGemini && !Disabled)
                Detail = ex is InvalidOperationException ? ex.Message
                    : "Antigravity could not connect. Check the installation and your Google account.";
        }
        finally
        {
            geminiRestore = null;
            if (Account == null) CloseGemini();
        }
    }

    private async Task ConnectGeminiAsync()
    {
        CheckPolicy();
        await AccountSettledAsync();
        if (geminiLogin != null || signingOut || Account != null) return;
        using var pending = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        geminiLogin = pending;
        Detail = null;
        void Check()
        {
            pending.Token.ThrowIfCancellationRequested();
            CheckPolicy();
            if (disposed || !IsGemini || signingOut || geminiLogin != pending) throw new AIRecipientChangedException();
        }
        try
        {
            Changed?.Invoke();
            Check();
            geminiRestoreTried = true;
            bool saved = GeminiSignIn.Exists;
            try { await OpenGeminiAsync(Check, pending.Token); }
            catch (Exception ex) when (saved && GoogleRefused(ex) && !Disabled)
            {
                // Google no longer accepts the saved sign-in, or not for Gemini. It is forgotten, and Google's page opens
                // as at a first connection.
                gemini?.Dispose();
                gemini = null;
                GeminiSignIn.Remove();
                Check();
                await OpenGeminiAsync(Check, pending.Token);
            }
        }
        catch (OperationCanceledException) { Detail = "Google sign-in was cancelled or timed out."; }
        catch (InvalidOperationException ex) { Detail = ex.Message; throw; }
        catch (Exception) { throw new IOException(Detail = "Antigravity could not connect. Check the installation and your Google account."); }
        finally
        {
            geminiLogin = null;
            if (Account == null) CloseGemini();
            Checked = true;
            if (!disposed) Changed?.Invoke();
        }
    }

    // Both the question-only and consented document paths start from a single typed question.
    private static string CurrentGeminiQuestion(JsonArray messages)
    {
        var last = messages.Count > 0 ? messages[^1] : null;
        string question = last.S("text");
        if (last.S("role") != "user" || last.B(EarlierAccount) || last.B(LocalReportPermissionAcknowledgement)
            || string.IsNullOrWhiteSpace(question) || question.Length > 8000)
            throw new InvalidOperationException("Enter a current question of up to 8,000 characters.");
        if (question.Contains('@') || question.TrimStart().StartsWith('/') || question.Contains('\0'))
            throw new InvalidOperationException("Remove @ references, slash commands or invalid characters before sending to Gemini.");
        return question;
    }

    // Only short, standalone interpretation requests refer implicitly to the report in front.
    // A question such as "Explain normality" must still work as general guidance.
    internal static bool IsGeminiExplanation(string question) =>
        System.Text.RegularExpressions.Regex.IsMatch(question.Trim(),
            @"^(?:(?:please|help me|can you|could you)\s+)?(?:explain|interpret|summari[sz]e)(?:\s+(?:(?:this|the|these|my)\s+)?(?:it|this|that|these|results?|report|output|analysis|latest analysis result))?(?:\s+please)?[.?!]*$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // Question only. The separate document path uses the shared bounded snapshot projection.
    private async Task<Reply> AskGeminiAsync(string question, string recipient, CancellationToken token,
        Action sent, Action<string> modelReported, Action<string> progress)
    {
        var client = gemini ?? throw new AIRecipientChangedException();
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(token);
        pending.CancelAfter(TimeSpan.FromMinutes(3));
        snapshotReply = pending;
        void Check()
        {
            pending.Token.ThrowIfCancellationRequested();
            CheckPolicy();
            if (disposed || signingOut || !IsGemini || client != gemini || snapshotReply != pending)
                throw new AIRecipientChangedException();
            CheckRecipient(recipient);
        }
        try
        {
            Check();
            modelReported?.Invoke(client.ModelName);
            return await ReceiveGeminiAsync(client, question, Check, sent,
                text => { Check(); progress?.Invoke(ConversationRScript.JoinSplitBrackets(text)); }, pending.Token, token);
        }
        finally { snapshotReply = null; }
    }

    // Keep the same recipient on a failed turn. Only a lost account, an invalid session,
    // or the administrator blocking the provider can invalidate a working sign-in here.
    private async Task<Reply> ReceiveGeminiAsync(GeminiAcp client, string prompt, Action check, Action sent,
        Action<string> progress, CancellationToken deadline, CancellationToken userStop)
    {
        try
        {
            var answer = await client.AskAsync(prompt, check, sent, progress, deadline, () => Thinking?.Invoke(), () => Quiet?.Invoke());
            check();
            return new Reply(ConversationRScript.JoinSplitBrackets(answer), client.ModelName, "");
        }
        catch (Exception ex)
        {
            if (client != gemini || disposed || !IsGemini) throw new AIRecipientChangedException();
            if (ex is GeminiConnectionException || Disabled)
            {
                DisconnectGemini(Disabled ? ProviderRestriction ?? PolicyMessage : ex.Message,
                    forget: Disabled || ex.Message == GeminiAcp.SignInExpired);
                throw;
            }
            if (ex is OperationCanceledException && deadline.IsCancellationRequested && !userStop.IsCancellationRequested)
                throw new GeminiTurnException("Gemini timed out. You can try again.");
            if (ex is GeminiTurnException or AIRecipientChangedException or OperationCanceledException) throw;
            if (ex is IOException or System.ComponentModel.Win32Exception)
                throw new GeminiTurnException("Communication with Antigravity stopped. Check your connection and try again.");
            if (ex is System.Text.Json.JsonException)
                throw new GeminiTurnException("Antigravity sent an unreadable reply. You can try again.");
            if (ex is InvalidOperationException) throw;
            throw new GeminiTurnException("Gemini could not complete the reply. Your question is ready to try again.");
        }
    }
}

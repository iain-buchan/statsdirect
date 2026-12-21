using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI.Learning;

internal sealed partial class ChatGPTTutor
{
    // No automatic reconnect. Each explicit connection has a fresh Google profile and recipient.
    private GeminiAcp gemini;
    internal TimeSpan GeminiIdleTimeout { get; init; } = TimeSpan.FromSeconds(60);
    private CancellationTokenSource geminiLogin;
    internal Func<IAntigravityPipe> GeminiPipe { private get; init; } = () => new AntigravityProcess();

    private void CloseGemini()
    {
        geminiLogin?.Cancel();
        gemini?.Dispose();
        gemini = null;
    }

    private void DisconnectGemini(string reason = "Disconnected from Google Gemini.")
    {
        snapshotReply?.Cancel();
        CloseGemini();
        Account = null;
        Choice = null;
        Detail = reason;
        if (!disposed) Changed?.Invoke();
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
            var client = gemini = new GeminiAcp(GeminiPipe(), GeminiIdleTimeout);
            await client.ConnectAsync(Check, pending.Token);
            Check();
            Choice = new(client.ModelId, client.ModelName);
            Account = new("Google account", null, AIConnectionStore.UnknownRecipientKey());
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
            var answer = await client.AskAsync(prompt, check, sent, progress, deadline);
            check();
            return new Reply(ConversationRScript.JoinSplitBrackets(answer), client.ModelName, "");
        }
        catch (Exception ex)
        {
            if (client != gemini || disposed || !IsGemini) throw new AIRecipientChangedException();
            if (ex is GeminiConnectionException || Disabled)
            {
                DisconnectGemini(Disabled ? ProviderRestriction ?? PolicyMessage : ex.Message);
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

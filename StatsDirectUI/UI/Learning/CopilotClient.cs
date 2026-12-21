using Microsoft.Identity.Client;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI.Learning;

internal interface ICopilotClient : IDisposable
{
    string AccountId { get; }
    string DisplayName { get; }
    Task<bool> SignInAsync(bool interactive, bool switchAccount, CancellationToken token);
    Task SignOutAsync();
    /// <summary>progress is given the whole answer text so far each time it grows. Only the text returned is a complete answer.</summary>
    Task<string> AskAsync(string prompt, CancellationToken token, Action checkBeforeSend, Action sent, Action<string> progress = null);
}

/// <summary>One Windows user's selected work account for one organisation and public client registration.</summary>
internal sealed partial class CopilotClient : ICopilotClient
{
    internal const string Scope = "api://workiq.svc.cloud.microsoft/WorkIQAgent.Ask";
    private const string Reconnect = "Sign in to Microsoft Copilot again in AI Options.";
    private sealed class GrantRefusedException() : InvalidOperationException(Reconnect);
    private readonly Guid tenant, client;
    private readonly byte[] entropy;
    private readonly string path;
    private readonly HttpClient http;
    private readonly Func<byte[], bool, CancellationToken, Task<Grant>> acquire;
    private readonly SemaphoreSlim silentCheck = new(1, 1);
    private CancellationTokenSource session = new();
    private byte[] confirmedCache;

    // Only the scoped identifier goes into the host's local recipient-key calculation. Neither field is a credential.
    public string AccountId { get; private set; }
    public string DisplayName { get; private set; }

    internal CopilotClient(string tenantId, string clientId, string storage)
        : this(tenantId, clientId, storage, new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, null) { }

    internal CopilotClient(string tenantId, string clientId, string storage, HttpMessageHandler handler,
        Func<byte[], bool, CancellationToken, Task<Grant>> acquire)
    {
        if (!Guid.TryParseExact(tenantId, "D", out tenant) || tenant == Guid.Empty ||
            !Guid.TryParseExact(clientId, "D", out client) || client == Guid.Empty)
            throw new ArgumentException("The Microsoft 365 tenant or application ID is invalid.");
        entropy = SHA256.HashData(Encoding.UTF8.GetBytes($"StatsDirect Copilot {tenant:D} {client:D}"));
        path = Path.Combine(storage, "secrets", "copilot-" + Convert.ToHexString(entropy) + ".bin");
        http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(3), MaxResponseContentBufferSize = 4_194_304 };
        this.acquire = acquire ?? MicrosoftGrantAsync;
    }

    public async Task<bool> SignInAsync(bool interactive, bool switchAccount, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (switchAccount) await SignOutAsync();
        else if (interactive) EndSession();
        using var login = CancellationTokenSource.CreateLinkedTokenSource(token, session.Token);
        login.CancelAfter(TimeSpan.FromMinutes(10));
        var grant = await AuthorizeAsync(interactive, null, login.Token);
        login.Token.ThrowIfCancellationRequested();
        // A routine account check during a turn must not stop that turn unless its recipient changed.
        string id = grant == null ? null : Identifier(grant);
        if (AccountId != null && AccountId != id) EndSession();
        if (id == null) return false;
        AccountId = id;
        DisplayName = AIAccount.Line(grant.Username);
        return true;
    }

    public Task<string> AskAsync(string prompt, CancellationToken token, Action checkBeforeSend, Action sent, Action<string> progress = null) =>
        AskContinuingAsync(prompt, null, token, checkBeforeSend, sent, progress);

    private int asking;
    private Continuation continuation;

    internal async Task<string> AskContinuingAsync(string prompt, CopilotScope scope, CancellationToken token,
        Action checkBeforeSend, Action sent, Action<string> progress = null)
    {
        if (Interlocked.Exchange(ref asking, 1) != 0)
            throw new InvalidOperationException("Wait for the current Copilot answer to finish.");
        try
        {
            // Consume once, before sign-in or any other wait. Failure, Stop and unscoped requests all break the chain.
            var previous = Interlocked.Exchange(ref continuation, null);
            return await AskTurnAsync(prompt, scope, previous, token, checkBeforeSend, sent, progress);
        }
        finally { Volatile.Write(ref asking, 0); }
    }

    private async Task<string> AskTurnAsync(string prompt, CopilotScope scope, Continuation previous,
        CancellationToken token, Action checkBeforeSend, Action sent, Action<string> progress)
    {
        var recipient = AccountId ?? throw new InvalidOperationException(Reconnect);
        using var turn = CancellationTokenSource.CreateLinkedTokenSource(token, session.Token);
        var grant = await AuthorizeAsync(false, recipient, turn.Token);
        turn.Token.ThrowIfCancellationRequested();
        if (grant == null)
        {
            EndSession();
            throw new InvalidOperationException(Reconnect);
        }
        // What is shown of an answer on its way is subject to the same sign-in check as the question was.
        Action<string> shown = progress == null ? null : text => { VerifySignIn(); progress(text); };
        try
        {
            var reply = await ChatAsync(prompt, grant.AccessToken, turn.Token, VerifyRecipient, sent, shown,
                recipient, scope, previous);
            if (reply.Next != null)
            {
                VerifySignIn();
                continuation = reply.Next;
                if (turn.IsCancellationRequested)
                {
                    continuation = null;
                    turn.Token.ThrowIfCancellationRequested();
                }
            }
            return reply.Answer;
        }
        catch (GrantRefusedException)
        {
            // A 401 from either POST requires a fresh sign-in. Never replay the question or
            // discard a newer grant, even when it belongs to the same person.
            turn.Token.ThrowIfCancellationRequested();
            if (recipient != AccountId || !grant.CacheVersion.AsSpan().SequenceEqual(confirmedCache))
                throw new InvalidOperationException("The Microsoft sign-in changed. Check AI Options and try again.");
            ForgetSignIn(refused: true);
            throw;
        }

        void VerifyRecipient()
        {
            VerifySignIn();
            checkBeforeSend();
        }
        void VerifySignIn()
        {
            // Another StatsDirect window might have signed out during conversation creation, or while the answer arrives.
            bool current;
            try { current = confirmedCache != null && confirmedCache.AsSpan().SequenceEqual(ReadCache()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { current = false; }
            if (!current || recipient != AccountId)
            {
                EndSession();
                throw new InvalidOperationException(Reconnect);
            }
        }
    }

    // Discard unfinished sign-ins and turns before replacing credentials, including on provider switch.
    private void EndSession()
    {
        var old = session;
        ObjectDisposedException.ThrowIf(old == null, this);
        session = new();
        AccountId = DisplayName = null;
        old.Cancel();
        Interlocked.Exchange(ref continuation, null);
        old.Dispose();
    }

    public Task SignOutAsync()
    {
        ForgetSignIn(refused: false);
        return Task.CompletedTask;
    }

    private void ForgetSignIn(bool refused)
    {
        var expected = confirmedCache;
        EndSession();
        try
        {
            using var guard = LockCache();
            var saved = ReadCache();
            if (saved != null && (expected == null || !expected.AsSpan().SequenceEqual(saved)))
            {
                if (refused) return; // Another window already replaced the rejected sign-in.
                throw new InvalidOperationException("The Microsoft sign-in changed in another window. Check AI Options before signing out.");
            }
            File.Delete(path);
            confirmedCache = null;
        }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Could not remove the saved Microsoft sign-in. Close other StatsDirect windows and try again.");
        }
    }

    public void Dispose()
    {
        if (session == null) return;
        EndSession();
        session.Dispose();
        session = null;
        http.Dispose();
    }

    // Do not put the access token or serialized cache in a record's generated ToString().
    internal sealed class Grant(string tenantId, string homeId, string username, IEnumerable<string> scopes, string accessToken, byte[] cache)
    {
        internal readonly string TenantId = tenantId, HomeId = homeId, Username = username, AccessToken = accessToken;
        internal readonly IEnumerable<string> Scopes = scopes;
        internal readonly byte[] Cache = cache;
        internal byte[] CacheVersion; // Protected bytes associated with this grant only.
    }

    private string Identifier(Grant grant) => $"{tenant:D}/{client:D}/{grant.HomeId}";

    private async Task<Grant> MicrosoftGrantAsync(byte[] cache, bool interactive, CancellationToken token)
    {
        // Each operation gets its own cache. In particular a cancelled browser login cannot add an account
        // to the saved selection, and a subsequent silent refresh cannot pick a different signed-in user.
        var app = PublicClientApplicationBuilder.Create(client.ToString("D"))
            .WithAuthority(AzureCloudInstance.AzurePublic, tenant)
            .WithRedirectUri("http://localhost")
            .WithLegacyCacheCompatibility(false)
            .Build();
        app.UserTokenCache.SetBeforeAccess(args =>
        {
            if (cache != null) args.TokenCache.DeserializeMsalV3(cache, shouldClearExistingCache: true);
        });
        app.UserTokenCache.SetAfterAccess(args =>
        {
            if (args.HasStateChanged) cache = args.TokenCache.SerializeMsalV3();
        });

        AuthenticationResult result;
        if (interactive)
        {
            // MSAL handles the loopback listener and PKCE in the system-browser flow.
            result = await app.AcquireTokenInteractive([Scope]).WithUseEmbeddedWebView(false)
                .WithPrompt(Prompt.SelectAccount).ExecuteAsync(token);
        }
        else
        {
            var accounts = (await app.GetAccountsAsync()).ToArray();
            if (accounts.Length != 1) return null;
            result = await app.AcquireTokenSilent([Scope], accounts[0]).ExecuteAsync(token);
        }
        return new Grant(result.TenantId, result.Account?.HomeAccountId?.Identifier, result.Account?.Username,
            result.Scopes, result.AccessToken, cache);
    }

    private async Task<Grant> AuthorizeAsync(bool interactive, string expected, CancellationToken token)
    {
        if (interactive) return await GrantAsync(true, expected, token);
        // Two checks at once could each refresh the saved sign-in. The later one would find it changed and ask for a sign-in.
        await silentCheck.WaitAsync(token);
        try { return await GrantAsync(false, expected, token); }
        finally { silentCheck.Release(); }
    }

    private async Task<Grant> GrantAsync(bool interactive, string expected, CancellationToken token)
    {
        byte[] input = null;
        Grant result = null;
        try
        {
            byte[] previous = ReadCache();
            if (!interactive)
            {
                if (previous == null) return null;
                input = ProtectedData.Unprotect(previous, entropy, DataProtectionScope.CurrentUser);
            }
            token.ThrowIfCancellationRequested();
            result = await acquire(input, interactive, token);
            token.ThrowIfCancellationRequested();
            if (result == null || !Guid.TryParse(result.TenantId, out var actual) || actual != tenant ||
                string.IsNullOrWhiteSpace(result.HomeId) || string.IsNullOrWhiteSpace(result.AccessToken) ||
                expected != null && Identifier(result) != expected || result.Cache is not { Length: > 0 } ||
                result.Scopes?.Any(s => string.Equals(s, Scope, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(s, "WorkIQAgent.Ask", StringComparison.OrdinalIgnoreCase)) != true)
                return null;

            // Recheck the disk selection after any network wait. An older refresh must not resurrect
            // a sign-in that another StatsDirect process has removed or replaced.
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using var guard = LockCache();
            if (!previous.AsSpan().SequenceEqual(ReadCache())) return null;
            if (!result.Cache.AsSpan().SequenceEqual(input))
            {
                var encrypted = ProtectedData.Protect(result.Cache, entropy, DataProtectionScope.CurrentUser);
                string temporary = path + ".tmp";
                try { File.WriteAllBytes(temporary, encrypted); File.Move(temporary, path, true); }
                finally { File.Delete(temporary); }
                previous = encrypted;
            }
            result.CacheVersion = confirmedCache = previous;
            return result;
        }
        catch (MsalUiRequiredException) when (!interactive) { return null; }
        catch (CryptographicException) when (!interactive) { return null; }
        catch (Exception ex)
        {
            token.ThrowIfCancellationRequested();
            // Provider diagnostics, account names, paths and tokens do not belong in a UI error or log.
            if (!interactive && input != null && result == null && TemporaryFailure(ex))
                throw new IOException(AIConnectionText.OfflineFor(AIProvider.MicrosoftCopilot));
            throw new InvalidOperationException("Could not verify the Microsoft Copilot sign-in. Check the connection and your organisation’s Work IQ access.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(input);
            CryptographicOperations.ZeroMemory(result?.Cache);
        }
    }

    private static bool TemporaryFailure(Exception error)
    {
        // MSAL may wrap a transport failure. A rejected credential takes the separate UI-required path.
        for (; error != null; error = error.InnerException)
        {
            if (error is HttpRequestException or IOException or TimeoutException or OperationCanceledException) return true;
            if (error is MsalException msal && (msal.IsRetryable || msal.ErrorCode == MsalError.RequestTimeout)) return true;
        }
        return false;
    }

    private FileStream LockCache() => new(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite,
        FileShare.None, 1, FileOptions.DeleteOnClose);

    private byte[] ReadCache()
    {
        try { return File.ReadAllBytes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
}

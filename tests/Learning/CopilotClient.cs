using StatsDirect.UI.Learning;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

internal static partial class Program
{
    // No browser, service, real credentials or documents. Exercise the real cache and Work IQ wire format.
    private sealed class CopilotHttp(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token);
    }

    private static async Task TestCopilotClient()
    {
        string folder = Path.Combine(root, "Copilot client");
        string tenant = Guid.NewGuid().ToString(), client = Guid.NewGuid().ToString();
        string account = "synthetic-a", grantedTenant = tenant, scope = "api://workiq.svc.cloud.microsoft/WorkIQAgent.Ask";
        const string synthetic = "SYNTHETIC_TOKEN_MARKER", prompt = "Fictional question α?";
        int logins = 0, created = 0, chats = 0, checks = 0, sent = 0;
        bool forbid = false, echo = false;
        Func<Task> afterCreate = null;
        var context = SynchronizationContext.Current;
        var calls = new List<string>();

        Task<CopilotClient.Grant> Authorize(byte[] cache, bool interactive, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            logins++;
            string marker = synthetic + account;
            if (interactive ? cache != null : Encoding.UTF8.GetString(cache) != marker)
                throw new Exception("Incorrect cache contents for the requested login.");
            return Task.FromResult(new CopilotClient.Grant(grantedTenant, account, "worker@example.org", [scope],
                synthetic, Encoding.UTF8.GetBytes(marker)));
        }

        async Task<HttpResponseMessage> Respond(HttpRequestMessage request, CancellationToken token)
        {
            await Task.Yield();
            string body = await request.Content.ReadAsStringAsync(token);
            string url = request.RequestUri!.AbsoluteUri;
            const string endpoint = "https://workiq.svc.cloud.microsoft/rest/conversations";
            if (request.Method != HttpMethod.Post || request.Content.Headers.ContentType?.MediaType != "application/json" ||
                request.Headers.Authorization?.ToString() != "Bearer " + synthetic)
                throw new Exception("Expected an authorised JSON POST.");
            if (url == endpoint)
            {
                calls.Add("create");
                created++;
                if (body != "{}") throw new Exception("Conversation creation must not send the question.");
                if (afterCreate != null) await afterCreate();
                return new(created == 1 ? HttpStatusCode.Created : HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { id = $"test-{created}", turnCount = 0 }))
                };
            }

            calls.Add("chat");
            chats++;
            using var document = JsonDocument.Parse(body);
            var data = document.RootElement;
            if (url != $"{endpoint}/test-{created}/chat" || data.EnumerateObject().Count() != 3 ||
                data.GetProperty("message").GetProperty("text").GetString() != prompt ||
                string.IsNullOrEmpty(data.GetProperty("locationHint").GetProperty("timeZone").GetString()) ||
                data.GetProperty("contextualResources").GetProperty("webContext").GetProperty("isWebEnabled").GetBoolean())
                throw new Exception("Incorrect Work IQ chat request.");
            if (forbid) return new(HttpStatusCode.Forbidden) { Content = new StringContent(synthetic + prompt) };
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    id = $"test-{created}", turnCount = 1, messages = new[] { new { text = prompt }, new { text = echo ? prompt : "Mock answer" } }
                }))
            };
        }

        CopilotClient NewClient(string tenantId, string clientId) =>
            new(tenantId, clientId, folder, new CopilotHttp(Respond), Authorize);
        void Verify()
        {
            if (SynchronizationContext.Current != context) throw new Exception("The policy check left the calling context.");
            checks++;
            calls.Add("check");
        }
        void Dispatched()
        {
            if (SynchronizationContext.Current != context) throw new Exception("The receipt left the calling context.");
            sent++;
        }

        var none = CancellationToken.None;
        string first;
        using (var login = NewClient(tenant, client))
        {
            Check(!await login.SignInAsync(false, false, none) && logins == 0, "Copilot empty cache does not contact an identity provider");
            grantedTenant = Guid.NewGuid().ToString();
            Check(!await login.SignInAsync(true, false, none), "Copilot refuses a different organisation");
            grantedTenant = tenant;
            scope = "User.Read";
            Check(!await login.SignInAsync(true, false, none) && login.AccountId == null,
                "Copilot requires delegated WorkIQAgent.Ask before saving or sending");
            scope = CopilotClient.Scope;
            Check(await login.SignInAsync(true, false, none) && login.DisplayName == "worker@example.org",
                "Copilot confirms the selected work account");
            first = login.AccountId;
            byte[] stored = File.ReadAllBytes(Directory.GetFiles(folder, "*.bin", SearchOption.AllDirectories).Single());
            Check(stored.AsSpan().IndexOf(Encoding.UTF8.GetBytes(synthetic)) == -1, "the saved Microsoft sign-in is protected on disk");
        }
        using (var other = NewClient(tenant, Guid.NewGuid().ToString()))
        using (var another = NewClient(Guid.NewGuid().ToString(), client))
            Check(!await other.SignInAsync(false, false, none) && !await another.SignInAsync(false, false, none),
                "a different tenant or registration cannot restore this connection");

        using var connection = NewClient(tenant, client);
        Check(await connection.SignInAsync(false, false, none) && connection.AccountId == first,
            "Copilot restores the scoped recipient from the Windows user's protected cache");
        for (int i = 0; i < 2; i++)
            Check(await connection.AskAsync(prompt, none, Verify, Dispatched) == "Mock answer",
                "Work IQ returns the final reply from a fresh conversation");
        Check(created == 2 && sent == 2 && chats == 2 &&
            calls.SequenceEqual(new[] { "check", "create", "check", "chat", "check", "create", "check", "chat" }),
            "both POSTs recheck sharing and each dispatched question has one receipt");

        using (var stop = new CancellationTokenSource())
        {
            int before = checks;
            try { await connection.AskAsync(prompt, stop.Token, () => { Verify(); if (checks == before + 2) stop.Cancel(); }, Dispatched); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            Check(created == 3 && sent == 2 && chats == 2, "Stop after create sends no question and reports no disclosure");
        }
        using (var stop = new CancellationTokenSource())
        {
            bool cancelled = false;
            try { await connection.AskAsync(prompt, stop.Token, Verify, () => { Dispatched(); stop.Cancel(); }); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && sent == 3, "Stop after chat dispatch still records the disclosure");
        }
        forbid = true;
        try { await connection.AskAsync(prompt, none, Verify, Dispatched); throw new Exception("Expected denied access."); }
        catch (InvalidOperationException ex)
        {
            Check(sent == 4 && !ex.ToString().Contains(synthetic) && !ex.ToString().Contains(prompt),
                "Work IQ denial keeps the receipt without leaking server diagnostics");
        }
        forbid = false;
        echo = true;
        try { await connection.AskAsync(prompt, none, Verify, Dispatched); throw new Exception("Expected missing answer."); }
        catch (InvalidOperationException) { Check(sent == 5, "an echoed prompt is never shown as the Copilot answer"); }

        // Every refresh may replace the saved sign-in, as Microsoft's does.
        int saved = 0;
        async Task<CopilotClient.Grant> Refresh(byte[] cache, bool interactive, CancellationToken token)
        {
            if (!interactive && Encoding.UTF8.GetString(cache) != "saved " + saved) throw new Exception("An old sign-in was refreshed.");
            await Task.Delay(40, token);
            return new(tenant, "synthetic-a", "worker@example.org", [CopilotClient.Scope], synthetic, Encoding.UTF8.GetBytes("saved " + ++saved));
        }
        echo = false;
        using (var refreshing = new CopilotClient(tenant, client, Path.Combine(folder, "refreshing"), new CopilotHttp(Respond), Refresh))
        {
            Check(await refreshing.SignInAsync(true, false, none), "the account whose sign-in is refreshed is connected");
            var question = refreshing.AskAsync(prompt, none, Verify, () => { });
            var together = await Task.WhenAll(refreshing.SignInAsync(false, false, none), refreshing.SignInAsync(false, false, none));
            Check(together.All(connected => connected) && await question == "Mock answer" && refreshing.AccountId != null && saved == 4,
                "a question and two account checks at the same moment all keep the Microsoft sign-in");
        }

        using var previous = NewClient(tenant, client);
        Check(await previous.SignInAsync(false, false, none), "another open window initially sees the same account");
        account = "synthetic-b";
        Check(await connection.SignInAsync(true, true, none) && connection.AccountId != first, "switching Microsoft accounts changes recipient");
        int posts = created;
        try { await previous.AskAsync(prompt, none, Verify, Dispatched); throw new Exception("Expected stale account rejection."); }
        catch (InvalidOperationException)
        {
            Check(previous.AccountId == null && created == posts && sent == 5, "a changed cached account cannot receive the earlier question");
        }
        await Reject(previous.SignOutAsync, "an old window cannot delete a newer Microsoft sign-in");
        Check(await previous.SignInAsync(false, false, none) && previous.AccountId == connection.AccountId,
            "the second account survives the stale sign-out and can be confirmed by the other window");
        afterCreate = previous.SignOutAsync;
        try { await connection.AskAsync(prompt, none, Verify, Dispatched); throw new Exception("Expected sign-out before chat."); }
        catch (InvalidOperationException)
        {
            Check(connection.AccountId == null && created == posts + 1 && sent == 5,
                "a sign-out in another window after create stops chat before the question leaves StatsDirect");
        }
        Check(connection.AccountId == null && !await connection.SignInAsync(false, false, none),
            "signing out removes the saved Microsoft selection");
    }
}

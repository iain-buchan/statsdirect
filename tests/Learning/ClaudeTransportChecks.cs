using StatsDirect.UI.Learning;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private sealed class ClaudeHttp(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => respond(request, token);
    }

    // Synthetic credentials, a fresh subdirectory of the test root and an in-memory HTTP handler only.
    private static async Task TestClaudeTransport()
    {
        string key = "sk-ant-api03-" + new string('A', 48);
        string replacement = "sk-ant-api03-" + new string('B', 48);
        TestClaudeKeyStore(key, replacement);
        using (var defaults = ClaudeClient.CreateHandler())
            Check(!defaults.AllowAutoRedirect && !defaults.UseCookies, "Claude does not follow redirects or reuse browser cookies");

        const string model = "claude-sonnet-4-6", haiku = "claude-haiku-4-5";
        const string system = "Synthetic system guidance.", question = "FICTIONAL_QUESTION_7431 α?";
        const string diagnostic = "PRIVATE_SERVER_DETAIL_96712";
        const string modelsPath = "https://api.anthropic.com/v1/models?limit=100";
        const string messagesPath = "https://api.anthropic.com/v1/messages";
        string sensitive = diagnostic + " " + key + " " + question;
        var events = new List<string>();
        int requests = 0, validated = 0, receipts = 0;
        var caller = SynchronizationContext.Current;
        string expectedKey = key;
        Func<HttpResponseMessage> respond = null;
        static HttpResponseMessage Reply(string json, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        static object Model(string id, string name, string line, string lifecycle = "active") =>
            new { type = "model", id, display_name = name, line, lifecycle, created_at = "2026-01-01T00:00:00Z" };
        static string Answer(string text, string role = "assistant", string stop = "end_turn", string type = "text") =>
            JsonSerializer.Serialize(new { type = "message", role, stop_reason = stop, content = new[] { new { type, text } } });

        void Verify()
        {
            if (SynchronizationContext.Current != caller) throw new Exception("Claude policy check left the calling context.");
            events.Add("check");
        }
        void Sent()
        {
            if (SynchronizationContext.Current != caller) throw new Exception("Claude receipt left the calling context.");
            receipts++;
            events.Add("sent");
        }
        async Task<HttpResponseMessage> Respond(HttpRequestMessage request, CancellationToken token)
        {
            requests++;
            string url = request.RequestUri!.AbsoluteUri;
            if (request.Headers.Authorization?.Scheme != "Bearer" || request.Headers.Authorization.Parameter != expectedKey ||
                !request.Headers.TryGetValues("anthropic-version", out var versions) || !versions.SequenceEqual(["2026-10-21"]) ||
                request.Headers.Any(pair => pair.Key != "Authorization" && pair.Value.Any(value => value.Contains(expectedKey))) ||
                url.Contains(expectedKey) || url.Contains(question))
                throw new Exception("Unexpected Claude authentication headers or URL.");

            if (request.Method == HttpMethod.Get)
            {
                if (request.Content != null || (url != modelsPath && url != modelsPath + "&after_id=" + haiku))
                    throw new Exception("Unexpected Claude model request.");
                events.Add(url == modelsPath ? "models" : "next");
            }
            else
            {
                events.Add("messages");
                if (request.Method != HttpMethod.Post || url != messagesPath || request.Content?.Headers.ContentType?.MediaType != "application/json")
                    throw new Exception("Expected a Claude Messages JSON POST.");
                string body = await request.Content.ReadAsStringAsync(token);
                var data = JsonNode.Parse(body);
                var messages = data.A("messages");
                if (body.Contains(expectedKey) || data.AsObject().Count != 5 || data["stream"]?.GetValueKind() != JsonValueKind.True || data.S("model") != model || data.S("system") != system || data.I("max_tokens") != ClaudeClient.MaxTokens || ClaudeClient.MaxTokens < 16_000
                    || data["tools"] != null || messages.Count != 1 || messages[0].S("role") != "user" || messages[0].S("content") != question)
                    throw new Exception("Claude Messages sent unexpected fields or content.");
            }
            validated++;
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            var response = respond();
            if (request.Method != HttpMethod.Post || response.StatusCode != HttpStatusCode.OK) return response;
            // A message written as its JSON is sent as the service streams it. Anything else stays as it is: not a stream.
            JsonNode message;
            try { message = JsonNode.Parse(await response.Content.ReadAsStringAsync(token)); }
            catch (JsonException) { return response; }
            return EventStream(ClaudeEvents(message));
        }

        using var client = new ClaudeClient(new ClaudeHttp(Respond));
        Task<ClaudeModel[]> Models() => client.ModelsAsync(expectedKey, CancellationToken.None, Verify);
        Task<string> Ask(CancellationToken token = default, Action check = null, Action sent = null) =>
            client.AskAsync(expectedKey, model, system, question, token, check ?? Verify, sent ?? Sent);
        async Task SafeFailure(Func<Task> action, string label, bool authentication = false)
        {
            try { await action(); }
            catch (InvalidOperationException error)
            {
                string details = error.ToString();
                Check((error is ClaudeAuthenticationException) == authentication
                    && new[] { key, replacement, diagnostic, question, system }.All(marker => !details.Contains(marker)), label);
                return;
            }
            throw new Exception("Expected Claude to refuse " + label);
        }

        string first = JsonSerializer.Serialize(new
        {
            data = new[] { Model("claude-retired", "Retired", "sonnet", "retired"), Model("claude-unsafe", key, "sonnet"),
                Model(haiku, "Claude Haiku 4.5", "haiku") },
            has_more = true, last_id = haiku
        });
        string second = JsonSerializer.Serialize(new { data = new[] { Model(model, "Claude Sonnet 4.6", "sonnet") }, has_more = false });
        respond = () => Reply(requests == 1 ? first : second);
        var models = await Models();
        Check(models.Select(item => item.Id).SequenceEqual([model, haiku]) && models[0].Name == "Claude Sonnet 4.6"
            && events.SequenceEqual(["check", "models", "check", "next"]) && receipts == 0,
            "Claude checks each model page, follows the cursor, omits retired or unsafe entries and sends no question");
        Check(models.All(item => item.Efforts.Count == 0 && item.MaxTokens == null), "a list without capabilities offers no choice of effort");

        // The effort levels and the limit are read from each model's own entry. Nothing unexpected there fails the list.
        respond = () => Reply("""
            {"data":[
            {"type":"model","id":"claude-sonnet-4-6","display_name":"Claude Sonnet 4.6","line":"sonnet","max_tokens":64000,
             "capabilities":{"effort":{"supported":true,"low":{"supported":true},"medium":{"supported":false},"high":{"supported":true},"xhigh":null,"max":{"supported":true},"ultra":{"supported":true}}}},
            {"type":"model","id":"claude-haiku-4-5","display_name":"Claude Haiku 4.5","line":"haiku","max_tokens":1.5,
             "capabilities":{"effort":{"supported":false,"low":{"supported":true},"high":{"supported":true}}}},
            {"type":"model","id":"claude-opus-z","display_name":"Claude Opus Z","line":"opus","max_tokens":"64000","capabilities":"unexpected"},
            {"type":"model","id":"claude-opus-y","display_name":"Claude Opus Y","line":"opus","capabilities":{"effort":{"supported":"true","low":{"supported":1},"high":{"supported":true}}}}
            ],"has_more":false}
            """);
        models = await Models();
        Check(models.Length == 4 && models[0].Efforts.SequenceEqual(["low", "high", "max"]) && models[0].MaxTokens == 64_000
            && models.Skip(1).All(item => item.Efforts.Count == 0 && item.MaxTokens == null),
            "Claude reads the levels each model accepts in order, and only levels and limits in the documented form");

        respond = () => Reply(JsonSerializer.Serialize(new
        {
            data = new[] { Model(model, "Claude Sonnet 4.6", "sonnet") }, has_more = true, last_id = key
        }));
        await SafeFailure(() => Models(), "a reflected credential cannot become a model page URL");
        await SafeFailure(() => client.AskAsync(key, model, system, question + key, CancellationToken.None, Verify, Sent),
            "a key pasted into the request is refused locally");
        Check(requests == 4 && receipts == 0, "neither a credential-bearing cursor nor a key pasted into a question reaches HTTP");

        events.Clear();
        const string text = "Synthetic answer β.";
        respond = () => Reply(JsonSerializer.Serialize(new
        {
            type = "message", role = "assistant", stop_reason = "end_turn",
            content = new[] { new { type = "text", text }, new { type = "thinking", text = diagnostic }, new { type = "text", text = "Second block." } }
        }));
        Check(await Ask() == text + "\n\nSecond block." && events.SequenceEqual(["check", "messages", "sent"]) && receipts == 1,
            "Claude records one dispatch before the reply and shows only the visible text blocks in order");

        // The next request must use only the replacement key. A denied request must leave no credential in its exception.
        expectedKey = replacement;
        respond = () => Reply(sensitive, HttpStatusCode.Unauthorized);
        await SafeFailure(() => Models(), "Claude identifies a rejected key without exposing it or server text", authentication: true);
        Check(receipts == 1, "a failed model lookup creates no message receipt");

        int before = requests;
        respond = () => Reply(first);
        int pages = 0;
        await SafeFailure(() => client.ModelsAsync(expectedKey, CancellationToken.None, () =>
        {
            if (++pages == 2) throw new InvalidOperationException("Policy changed.");
        }), "a policy change before page two stops model discovery");
        Check(requests == before + 1 && pages == 2, "no request is made for the disallowed page");

        before = requests;
        await SafeFailure(() => Ask(check: () => throw new InvalidOperationException("Policy changed.")),
            "a policy change at dispatch stops a Claude question");
        using (var stop = new CancellationTokenSource())
        {
            try { await Ask(stop.Token, stop.Cancel); throw new Exception("Expected cancellation before dispatch."); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }
        Check(requests == before && receipts == 1, "blocked and cancelled Claude questions never reach HTTP and have no receipt");
        respond = () => Reply(Answer(text));
        using (var stop = new CancellationTokenSource())
        {
            try { await Ask(stop.Token, sent: () => { Sent(); stop.Cancel(); }); throw new Exception("Expected cancellation after dispatch."); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }
        Check(requests == before + 1 && receipts == 2, "Stop after dispatch preserves the single Claude receipt");

        foreach (var status in new[] { HttpStatusCode.TemporaryRedirect, HttpStatusCode.BadRequest, HttpStatusCode.Unauthorized,
            HttpStatusCode.PaymentRequired, HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests, (HttpStatusCode)529 })
        {
            before = requests;
            int delivered = receipts;
            respond = () =>
            {
                var response = Reply(sensitive + replacement, status);
                response.Headers.Location = new Uri("https://redirect.invalid/" + diagnostic);
                return response;
            };
            await SafeFailure(() => Ask(), $"Claude HTTP {(int)status} returns a safe error", status == HttpStatusCode.Unauthorized);
            Check(requests == before + 1 && receipts == delivered + 1, $"Claude HTTP {(int)status} has one dispatch without redirect or retry");
        }
        foreach (var (name, body) in new[]
        {
            ("invalid JSON", "{" + sensitive), ("missing text", Answer("")), ("non-assistant reply", Answer(sensitive, role: "user")),
            ("tool call", Answer(sensitive, type: "tool_use")), ("truncated answer", Answer(sensitive, stop: "max_tokens")),
            ("reflected API key", Answer(replacement))
        })
        {
            respond = () => Reply(body);
            await SafeFailure(() => Ask(), "Claude rejects " + name + " without disclosing response contents");
        }
        respond = () => throw new HttpRequestException(sensitive);
        await SafeFailure(() => Ask(), "Claude does not relay network diagnostics or inner exceptions");
        // The transport deliberately translates HTTP exceptions. Check the fake even for expected failures.
        Check(requests == validated, "every Claude request used the expected endpoint and headers and kept credentials out of URLs and bodies");

        // A chosen level is sent as output_config.effort. The two highest have a larger limit, never above the model's own.
        var bodies = new List<JsonNode>();
        using var levels = new ClaudeClient(new ClaudeHttp(async (request, token) =>
        {
            bodies.Add(JsonNode.Parse(await request.Content!.ReadAsStringAsync(token)));
            return EventStream(ClaudeEvents(text));
        }));
        foreach (var (effort, maximum, limit) in new (string, int?, int)[]
        {
            (null, 128_000, ClaudeClient.MaxTokens), ("low", null, ClaudeClient.MaxTokens), ("medium", 128_000, ClaudeClient.MaxTokens),
            ("high", 128_000, ClaudeClient.MaxTokens), ("xhigh", 128_000, ClaudeClient.LargeMaxTokens), ("max", null, ClaudeClient.LargeMaxTokens),
            ("max", 32_000, 32_000)
        })
        {
            string answer = await levels.AskAsync(replacement, model, system, question, CancellationToken.None, () => { }, null, null, effort, maximum);
            var body = bodies[^1];
            Check(answer == text && body.I("max_tokens") == limit && (effort == null
                    ? body["output_config"] == null && body.AsObject().Count == 5
                    : body["output_config"]["effort"].GetValue<string>() == effort && body["output_config"].AsObject().Count == 1 && body.AsObject().Count == 6),
                $"Claude sends {(effort == null ? "no level" : "the level " + effort)} with a response limit of {limit} when the model allows {maximum?.ToString() ?? "an unstated maximum"}");
        }
        await SafeFailure(() => levels.AskAsync(replacement, model, system, question, CancellationToken.None, () => { }, null, null, "ultra", null),
            "a level StatsDirect does not know is refused before sending");
        Check(bodies.Count == 7, "the unknown level never reached Claude");
    }

    private static void TestClaudeKeyStore(string key, string replacement)
    {
        Check(ClaudeClient.ValidateKey("  " + key + "  ") == key, "Claude trims surrounding whitespace from a workspace key");
        foreach (string pasted in new[] { "\"" + key + "\"", "export ANTHROPIC_API_KEY='" + key + "'", "setx ANTHROPIC_API_KEY \"" + key + "\"", "Bearer " + key, "x-api-key: " + key })
            Check(ClaudeClient.ValidateKey(pasted) == key, "setup accepts one key copied with a supported prefix or quotation marks");
        const string otherFormat = "sk-ant-example-0123456789._-+/~==";
        Check(ClaudeClient.ValidateKey(otherFormat) == otherFormat, "the models endpoint verifies other bearer-safe Claude key formats");
        foreach (string invalid in new[] { null, "", "wrong-prefix-" + key, "sk-ant-api", key + " extra", key + "\r\nHeader", key + "α", key + new string('X', 512),
            "sk-ant-admin01-" + key, "sk-ant-oat01-" + key, "sk-ant-api01-" + key, key + "...", key + "…", key + "•", key + "*", key + "=more" })
        {
            try { ClaudeClient.ValidateKey(invalid); throw new Exception("Expected invalid Claude key rejection."); }
            catch (InvalidOperationException error)
            {
                if (error.ToString().Contains(key)) throw new Exception("Invalid key appeared in Claude validation diagnostics.");
            }
        }
        Check(true, "Claude rejects malformed credentials without quoting them");
        string folder = Path.Combine(root, "Claude key"), path = Path.Combine(folder, "claude-key.bin");
        var store = new ClaudeKeyStore(folder);
        Check(store.Load() == null, "a new Claude profile has no stored credential");
        store.Save(key);
        byte[] encrypted = File.ReadAllBytes(path);
        byte[] clear = ProtectedData.Unprotect(encrypted, Encoding.UTF8.GetBytes("StatsDirect Claude API key v1"), DataProtectionScope.CurrentUser);
        try
        {
            Check(encrypted.AsSpan().IndexOf(Encoding.UTF8.GetBytes(key)) < 0 && clear.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(key))
                && new ClaudeKeyStore(folder).Load() == key, "only the protected Claude credential is stored and Windows user DPAPI restores it");
        }
        finally { CryptographicOperations.ZeroMemory(clear); }

        try { store.Save("invalid"); throw new Exception("An invalid replacement was accepted."); }
        catch (InvalidOperationException) { Check(store.Load() == key, "an invalid replacement leaves the saved Claude key intact"); }
        new ClaudeKeyStore(folder).Save(replacement);
        Check(store.Load() == replacement && !File.ReadAllBytes(path).AsSpan().SequenceEqual(encrypted),
            "a replacement Claude key is visible to another window using the same profile");
        store.Remove();
        Check(!File.Exists(path) && new ClaudeKeyStore(folder).Load() == null, "removing the Claude credential survives reopening");
        store.Save(key);
        var damaged = File.ReadAllBytes(path);
        damaged[^1] ^= 1;
        File.WriteAllBytes(path, damaged);
        try { new ClaudeKeyStore(folder).Load(); throw new Exception("Damaged Claude credential accepted."); }
        catch (InvalidOperationException error)
        {
            Check(!error.ToString().Contains(key), "a corrupted DPAPI credential fails closed without exposing its contents");
        }
        store.Remove();
        Check(store.Load() == null, "a corrupted Claude credential can still be removed");
    }
}

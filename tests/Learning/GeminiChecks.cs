using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    // Replace the last hop (stdin/stdout) only. Inspect the wire, not a copy of the
    // application's projection. Never pass credentials or user documents to this fixture.
    private sealed class GeminiFixture
    {
        internal AISecurityLevel Level = AISecurityLevel.Unrestricted;
        internal AIProviderPolicy Policy = new("Gemini", null, null);
        internal string Workspace;
        internal int Starts, Closed, Sessions, WorkersStopped, Logins;
        internal List<string> Questions = [], Frames = [];
        internal TimeSpan IdleTimeout = TimeSpan.FromSeconds(60);
        private TaskCompletionSource blocked;
        internal Task PipeBlocked => blocked.Task;
        private string fault;
        internal string Fault
        {
            get => fault;
            set
            {
                fault = value;
                if (value is "blocked-read" or "blocked-write" or "idle-read")
                    blocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
        internal Action AtRead;
        internal ChatGPTTutor Start() => new("unused", Path.Combine(root, Guid.NewGuid().ToString("N")), "")
        {
            ReadSecurityLevel = () => Level, ReadProviderPolicy = () => Policy, ReadWorkspaceId = () => Workspace,
            GeminiIdleTimeout = IdleTimeout,
            GeminiPipe = () => { Starts++; return new FakePipe(this); }
        };

        private sealed class FakePipe(GeminiFixture f) : IAntigravityPipe
        {
            private readonly Queue<string> responses = new();
            public string Workspace => @"C:\SyntheticEmpty";
            // A Windows pipe operation already in progress may outlive its cancellation token.
            // Only stopping the worker or closing the connection releases this operation.
            private TaskCompletionSource<string> pendingIO;
            private Task<string> BlockPipe()
            {
                var operation = pendingIO = new(TaskCreationOptions.RunContinuationsAsynchronously);
                f.blocked.TrySetResult();
                return operation.Task;
            }
            public void Dispose() { pendingIO?.TrySetResult(null); f.Closed++; }
            public void StopAgent()
            {
                responses.Clear();
                f.WorkersStopped++;
                pendingIO?.TrySetResult(null);
                pendingIO = null;
            }
            public Task LoginAsync(Action check, CancellationToken token)
            {
                check();
                f.Logins++;
                return f.Fault == "login" ? Task.Delay(Timeout.Infinite, token) : Task.CompletedTask;
            }
            public async Task<string> ReadAsync(CancellationToken token)
            {
                f.AtRead?.Invoke();
                if (responses.Count == 0 && f.Fault is ("blocked-read" or "idle-read")) return await BlockPipe();
                if (responses.Count == 0) await Task.Delay(Timeout.Infinite, token);
                return responses.Dequeue();
            }
            private void Reply(JsonObject obj) { obj["jsonrpc"] = "2.0"; responses.Enqueue(obj.ToJsonString()); }
            public Task WriteAsync(string json, CancellationToken token)
            {
                f.Frames.Add(json);
                var request = JsonNode.Parse(json);
                var p = request["params"];
                int id = request.I("id");
                var model = new JsonObject { ["id"] = "model", ["currentValue"] = "helium", ["options"] = new JsonArray(
                    new JsonObject { ["value"] = "helium", ["name"] = f.Fault == "unavailable" ? "Other model" : "Gemini Helium" }) };
                JsonObject result = new();
                switch (request.S("method"))
                {
                    case "initialize":
                        if (p["clientCapabilities"].AsObject().Count != 0) throw new Exception("Unexpected client capability");
                        result["protocolVersion"] = 1;
                        result["agentInfo"] = new JsonObject { ["version"] = "1.6.1" };
                        result["authMethods"] = new JsonArray(new JsonObject { ["id"] = f.Fault == "key" ? "gemini-api-key" : "oauth-personal" });
                        break;
                    case "session/new":
                        if (p.S("cwd") != Workspace || p.A("mcpServers").Count != 0) throw new Exception("Unexpected workspace");
                        result["sessionId"] = (f.Fault == "repeat" ? 1 : ++f.Sessions).ToString();
                        if (f.Fault == "reordered" && f.Sessions > 1)
                            model.A("options").Insert(0, new JsonObject { ["value"] = "medium", ["name"] = "Gemini Helium (Medium)" });
                        result["configOptions"] = new JsonArray(model);
                        break;
                    case "session/set_config_option":
                        if (p.S("value") != "helium") throw new Exception("Fallback");
                        result["configOptions"] = new JsonArray(model);
                        break;
                    case "session/prompt":
                        var blocks = p.A("prompt");
                        if (p.AsObject().Count != 2 || blocks.Count != 1 || blocks[0].AsObject().Count != 2 || blocks[0].S("type") != "text")
                            throw new Exception("Unexpected prompt shape");
                        f.Questions.Add(blocks[0].S("text"));
                        if (f.Fault == "blocked-write") return BlockPipe();
                        if (f.Fault == "stall") return Task.CompletedTask;
                        if (f.Fault == "eof") { responses.Enqueue(null); return Task.CompletedTask; }
                        if (f.Fault == "malformed") { responses.Enqueue("{"); return Task.CompletedTask; }
                        if (f.Fault is "expired" or "busy")
                        {
                            Reply(new() { ["id"] = id, ["error"] = new JsonObject
                                { ["code"] = f.Fault == "expired" ? -32000 : 503, ["message"] = "PRIVATE service error" } });
                            return Task.CompletedTask;
                        }
                        if (f.Fault == "quota")
                        {
                            Reply(new() { ["id"] = id, ["error"] = new JsonObject { ["code"] = 429, ["message"] = "PRIVATE quota" } });
                            return Task.CompletedTask;
                        }
                        if (f.Fault is "fs/read_text_file" or "terminal/create" or "session/request_permission")
                            Reply(new() { ["method"] = f.Fault, ["id"] = 74 });
                        void Update(string kind, string text) => Reply(new() { ["method"] = "session/update", ["params"] = new JsonObject
                        {
                            ["sessionId"] = f.Fault == "other" ? "foreign" : p.S("sessionId"),
                            ["update"] = new JsonObject { ["sessionUpdate"] = kind,
                                ["content"] = new JsonObject { ["type"] = "text", ["text"] = text } }
                        }});
                        if (f.Fault == "changed" || (f.Fault == "late" && f.Sessions > 1))
                            Reply(new() { ["method"] = "session/update", ["params"] = new JsonObject
                            {
                                ["sessionId"] = f.Fault == "late" ? "1" : p.S("sessionId"),
                                ["update"] = new JsonObject { ["sessionUpdate"] = "config_option_update",
                                    ["configOptions"] = new JsonArray(new JsonObject { ["id"] = "model", ["currentValue"] = "other" }) }
                            }});
                        if (f.Fault == "tool") Update("tool_call", "PRIVATE");
                        Update("plan", "PRIVATE_PLAN");
                        Update("agent_thought_chunk", "PRIVATE");
                        Update("agent_message_chunk", "Synthetic ");
                        if (f.Fault is "blocked-read" or "idle-read") return Task.CompletedTask;
                        Update("agent_message_chunk", "answer.");
                        result["stopReason"] = f.Fault == "partial" ? "max_tokens" : "end_turn";
                        break;
                    default: throw new Exception("Unknown method");
                }
                Reply(new() { ["id"] = id, ["result"] = result });
                return Task.CompletedTask;
            }
        }
    }

    private static async Task TestGemini(frmMain main)
    {
        async Task Blocked(Func<Task> operation, string name)
        {
            try { await operation(); }
            catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException or IOException)
            {
                Check(!ex.Message.Contains("PRIVATE"), name);
                return;
            }
            throw new Exception("Expected refusal: " + name);
        }
        const string question = "How do I compare two independent groups? α = 0.05";
        var history = new JsonArray(new JsonObject { ["role"] = "user", ["text"] = "PRIVATE_PREVIOUS" },
            new JsonObject { ["role"] = "assistant", ["text"] = "PRIVATE_REPLY" },
            new JsonObject { ["role"] = "user", ["text"] = question, ["document"] = "PRIVATE_TITLE" });
        Task<ChatGPTTutor.Reply> Ask(ChatGPTTutor tutor, bool guidance = true, JsonArray rows = null, CancellationToken stop = default,
            Action<string> partial = null, string recipient = null) =>
            tutor.ConverseAsync("PRIVATE_LESSON", rows ?? history, new JsonArray("PRIVATE_TOOL"), false, partial,
                (_, _) => throw new Exception("Tool invoked"), stop, guidanceOnly: guidance,
                questionNote: "PRIVATE_NOTE", recipient: recipient ?? tutor.Account?.Recipient,
                approvedReport: new JsonObject { ["results"] = "PRIVATE_REPORT" }, checkReport: () => throw new Exception("Read report"),
                methodList: "PRIVATE_METHODS");

        foreach (var level in new[] { AISecurityLevel.Unrestricted, AISecurityLevel.DataSharingRestricted })
        {
            var f = new GeminiFixture { Level = level };
            using var t = f.Start();
            await t.RefreshAccountAsync();
            Check(t.IsGemini && t.DataSharingDisabled == (level == AISecurityLevel.DataSharingRestricted) && t.ProviderLocked && !t.Connected && f.Starts == 0, $"Level {level}: no passive sign-in and correct sharing policy");
            await t.SignInAsync();
            var recipient = t.Account.Recipient;
            var visible = new List<string>();
            var reply = await Ask(t, partial: visible.Add);
            Check(reply.Text == "Synthetic answer." && visible.SequenceEqual(["Synthetic ", "Synthetic answer."]), "Only visible answer text");
            await Ask(t);
            Check(f.Sessions == 2 && f.Questions.SequenceEqual([question, question]) && !f.Frames.Any(s => s.Contains("PRIVATE")),
                $"Level {level}: exactly one question per session and no canary at the ACP boundary");
            await Blocked(() => Ask(t, false), "No data-bearing request");
            foreach (string text in new[] { "/help", "@local", "", new string('x', 8001) })
                await Blocked(() => Ask(t, rows: new JsonArray(new JsonObject { ["role"] = "user", ["text"] = text })), "Invalid question rejected");
            foreach (string field in new[] { ChatGPTTutor.EarlierAccount, ChatGPTTutor.LocalReportPermissionAcknowledgement })
            {
                history[^1][field] = true;
                await Blocked(() => Ask(t), "No fallback to history for flagged final row");
                history[^1].AsObject().Remove(field);
            }
            Check(f.Questions.Count == 2, "Blocked turns wrote no additional prompts");
            await t.SignOutAsync();
            await t.SignInAsync();
            Check(t.Account.Recipient != recipient && f.Closed == 1, "Fresh recipient and no shared process after reconnect");
            await Blocked(() => Ask(t, recipient: recipient), "Obsolete recipient cannot send");
            f.Level = AISecurityLevel.AIRestricted;
            await Blocked(() => Ask(t), "Policy tightened after connection");
            Check(f.Questions.Count == 2, "No prompt after recipient or policy change");
        }
        foreach (var f in new[]
        {
            new GeminiFixture { Level = AISecurityLevel.AIRestricted },
            new GeminiFixture { Level = ChatGPTTutor.ResolveSecurityLevel("2", null, null) },
            new GeminiFixture { Level = ChatGPTTutor.ResolveSecurityLevel(1, null, 1) },
            new GeminiFixture { Level = AISecurityLevel.DataSharingRestricted, Workspace = Guid.NewGuid().ToString() },
            new GeminiFixture { Policy = new("Unknown", null, null) }
        })
        {
            using var t = f.Start();
            Check(t.Disabled, "Level 3, invalid setting, legacy ban or workspace conflict disables Gemini");
            await Blocked(() => t.SignInAsync(), "Disabled sign-in blocked");
            Check(f.Starts == 0 && !t.Connected, "No Antigravity process created");
        }
        Check(ChatGPTTutor.ResolveSecurityLevel(1, 1, 0) == AISecurityLevel.DataSharingRestricted, "Legacy sharing restriction retained");
        foreach (var variation in new[] { "reordered", "late" })
        {
            var f = new GeminiFixture { Fault = variation };
            using var t = f.Start();
            await t.SignInAsync();
            await Ask(t);
            var answer = await Ask(t);
            Check(t.Connected && f.Logins == 1 && f.Sessions == 2 && answer.Text == "Synthetic answer.",
                "Keep the selected Gemini model across sessions with " + variation + " model metadata");
        }
        foreach (var fault in new[] { "key", "unavailable", "login", "other", "changed", "fs/read_text_file", "terminal/create", "session/request_permission",
            "tool", "quota", "partial", "stall", "repeat", "policy", "eof", "malformed", "busy", "expired" })
        {
            var f = new GeminiFixture { Fault = fault };
            using var t = f.Start();
            if (fault == "login")
            {
                var waiting = t.SignInAsync();
                Check(t.State == AIConnectionState.SigningIn, "Cancellable browser sign-in");
                await t.CancelSignInAsync();
                await waiting;
            }
            else if (fault is "key" or "unavailable") await Blocked(() => t.SignInAsync(), "No fallback for " + fault);
            else
            {
                await t.SignInAsync();
                if (fault == "repeat") await Ask(t);
                if (fault == "policy") f.AtRead = () => f.Policy = new("Claude", null, null);
                using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                if (fault == "stall") stop.CancelAfter(50);
                await Blocked(() => Ask(t, stop: stop.Token), "Refused " + fault);
            }
            Check(f.Questions.Count <= 1 && !f.Frames.Any(s => s.Contains("PRIVATE")),
                "No replay, fallback or disclosure for " + fault);
            if (fault is "key" or "unavailable" or "login" or "other" or "changed" or "repeat" or "policy" or "expired")
            {
                Check(!t.Connected && f.Closed == 1, "Invalid connection withdrawn for " + fault);
                continue;
            }
            Check(t.Connected && f.Closed == 0 && f.Logins == 1 && f.Questions.Count == 1
                && f.WorkersStopped == (fault is "partial" or "quota" or "busy" ? 0 : 1),
                "Failed turn discarded while keeping sign-in for " + fault);
            f.Fault = null;
            var next = await Ask(t);
            Check(next.Text == "Synthetic answer." && f.Questions.Count == 2 && f.Sessions == 2
                && f.Logins == 1 && f.Starts == 1 && t.Connected,
                "Next explicit Send succeeds in a new session without browser login for " + fault);
        }
        foreach (string fault in new[] { "blocked-read", "blocked-write", "idle-read" })
        {
            var f = new GeminiFixture { Fault = fault };
            bool idle = fault == "idle-read";
            if (idle) f.IdleTimeout = TimeSpan.FromMilliseconds(250);
            using var t = f.Start();
            await t.SignInAsync();
            var recipient = t.Account.Recipient;
            var visible = new List<string>();
            using var stop = new CancellationTokenSource();
            // The test's own guard must never cancel the request. A broken Stop or idle timer
            // must fail the check even though the fake pipe ignores cancellation indefinitely.
            var guard = TimeSpan.FromSeconds(3);
            var pending = Ask(t, stop: stop.Token, partial: visible.Add);
            await f.PipeBlocked.WaitAsync(guard);
            Check(fault == "blocked-write" ? visible.Count == 0 : visible.SequenceEqual(["Synthetic "]),
                "The pipe stalls at the intended point for " + fault);
            if (!idle) stop.Cancel();
            try
            {
                await pending.WaitAsync(guard);
                throw new Exception("A stalled Gemini turn returned a completed answer for " + fault);
            }
            catch (OperationCanceledException) when (!idle && stop.IsCancellationRequested) { }
            catch (GeminiTurnException ex) when (idle)
            {
                Check(!stop.IsCancellationRequested && ex.Message.Contains("stopped responding", StringComparison.OrdinalIgnoreCase)
                    && !ex.Message.Contains("PRIVATE"), "The idle timer ends a silent partial reply without a manual Stop");
            }
            Check(t.Connected && t.Account.Recipient == recipient && f.WorkersStopped == 1 && f.Logins == 1
                && f.Closed == 0 && f.Sessions == 1 && f.Questions.SequenceEqual([question]),
                "Only the stalled worker is retired with no replay or sign-out for " + fault);
            f.Fault = null;
            const string fresh = "What is a confidence interval?";
            var next = await Ask(t, rows: new JsonArray(new JsonObject { ["role"] = "user", ["text"] = fresh })).WaitAsync(guard);
            Check(next.Text == "Synthetic answer." && t.Connected && t.Account.Recipient == recipient
                && f.Logins == 1 && f.Starts == 1 && f.Closed == 0 && f.WorkersStopped == 1 && f.Sessions == 2
                && f.Questions.SequenceEqual([question, fresh]) && !f.Frames.Any(frame => frame.Contains("PRIVATE")),
                "The next explicit Send uses a fresh session and the same account after " + fault);
        }
        // A crashed StatsDirect cannot remove its Antigravity folder. The next connection removes the abandoned ones only.
        var leftovers = Directory.CreateTempSubdirectory("StatsDirect-sweep-check-");
        try
        {
            string Left(string name, bool mark)
            {
                string path = leftovers.CreateSubdirectory(name).FullName;
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(path, "home", "conversations")).FullName, "kept.db"), "SYNTHETIC");
                if (mark) File.WriteAllText(Path.Combine(path, "owner.lock"), "");
                return path;
            }
            string owned = Left("StatsDirect-Gemini-owned", true), abandoned = Left("StatsDirect-Gemini-abandoned", true);
            string making = Left("StatsDirect-Gemini-making", false), old = Left("StatsDirect-Gemini-old", false);
            string other = Left("StatsDirect-other", false);
            Directory.SetCreationTimeUtc(old, DateTime.UtcNow.AddHours(-1));
            using (File.Open(Path.Combine(owned, "owner.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Check(AntigravityProcess.SweepAbandoned(leftovers.FullName, TimeSpan.FromMinutes(10)) == 2
                    && !Directory.Exists(abandoned) && !Directory.Exists(old) && Directory.Exists(making) && Directory.Exists(other)
                    && File.Exists(Path.Combine(owned, "home", "conversations", "kept.db")),
                    "Abandoned Antigravity folders are removed. One with a running owner, one being made and other folders stay");
            Check(AntigravityProcess.SweepAbandoned(leftovers.FullName, TimeSpan.FromMinutes(10)) == 1 && !Directory.Exists(owned)
                && Directory.Exists(making), "A folder goes once its owner has gone");
            Check(AntigravityProcess.SweepAbandoned(Path.Combine(leftovers.FullName, "missing"), TimeSpan.Zero) == 0,
                "A missing temporary folder is no error");
        }
        finally { leftovers.Delete(true); }
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STATSDIRECT_PROTOTYPE_AGY")))
        {
            string home;
            using (var process = new AntigravityProcess())
            {
                var start = process.StartInfo;
                home = process.Profile;
                string ownerFile = Path.Combine(Path.GetDirectoryName(home), "owner.lock");
                bool held = false;
                try { File.Open(ownerFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose(); }
                catch (IOException) { held = true; }
                Check(held && AntigravityProcess.SweepAbandoned(Path.GetTempPath(), TimeSpan.FromMinutes(10)) >= 0 && Directory.Exists(home),
                    "A live connection holds its folder's owner file, so a sweep leaves the folder alone");
                var login = process.LoginInfo();
                Check(login.Environment["LOCALAPPDATA"] == Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
                    && login.Environment["APPDATA"] == Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
                    && start.Environment["LOCALAPPDATA"] != login.Environment["LOCALAPPDATA"]
                    && start.Environment["APPDATA"] != login.Environment["APPDATA"]
                    && login.Environment["USERPROFILE"] == home && login.Environment["HOME"] == home
                    && login.ArgumentList.SequenceEqual(["login"]) && login.CreateNoWindow && !login.UseShellExecute
                    && login.RedirectStandardInput && login.RedirectStandardOutput && login.RedirectStandardError,
                    "Google sign-in uses the default browser folders without a terminal. The agent retains private folders");
                var restrictions = JsonNode.Parse(File.ReadAllText(process.SettingsFile));
                var denied = restrictions["permissions"].A("deny").Select(a => a.GetValue<string>()).ToHashSet();
                Check(start.Environment["HOME"] == home && start.Environment["USERPROFILE"] == home
                    && !new[] { "GEMINI_API_KEY", "GOOGLE_API_KEY", "AGY_ADC_AUTH", "GOOGLE_CLOUD_PROJECT",
                        "GOOGLE_APPLICATION_CREDENTIALS", "SPREADSHEETGEAR_LICENSE_STRING" }.Any(start.Environment.ContainsKey)
                    && start.ArgumentList.Contains("--include-default-customizations=false")
                    && start.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"] == "true" && login.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"] == "true"
                    && !start.ArgumentList.Contains("--dangerously-skip-permissions") && start.WorkingDirectory == process.Workspace,
                    "Isolated Google profile, no shared configuration, API or Cloud credentials");
                Check(!restrictions.B("useG1Credits") && !restrictions.B("allowNonWorkspaceAccess")
                    && restrictions.S("toolPermission") == "strict" && denied.SetEquals(["read_file(*)", "write_file(*)",
                        "read_url(*)", "execute_url(*)", "download_url(*)", "command(*)", "mcp(*)"]),
                    "Strict permissions deny file, command, URL and external tool actions and disable credit fallback");
                File.WriteAllText(Path.Combine(process.Workspace, "GEMINI.md"), "SYNTHETIC");
                await Blocked(() => process.WriteAsync("{}", CancellationToken.None), "Refuse nonempty workspace before writing");
            }
            Check(!Directory.Exists(home), "Disposable profile removed on clean shutdown");
        }
        await TestGeminiDocument(main, false);
        await TestGeminiOptionsAndLearning(main);
        await TestGeminiPanes(main);
    }
}

using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    /// <summary>Names a copy of Google's program for the checks. StatsDirect itself reads no such variable.</summary>
    private const string TestAntigravity = "STATSDIRECT_TEST_AGY";
    private static AntigravityProcess GooglesProgram() => GooglesProgram(null);
    private static AntigravityProcess GooglesProgram(GeminiSignInStore saved) => new(
        Environment.GetEnvironmentVariable(TestAntigravity) is { Length: > 0 } path ? path : AntigravityProcess.InstalledProgram, saved);

    // Replace the last hop (stdin/stdout) only. Inspect the wire, not a copy of the
    // application's projection. Never pass credentials or user documents to this fixture.
    private sealed class GeminiFixture
    {
        internal AISecurityLevel Level = AISecurityLevel.Unrestricted;
        internal AIProviderPolicy Policy = new("Gemini", null, null);
        internal string Workspace;
        internal int Starts, Closed, Sessions, WorkersStopped, Logins;
        /// <summary>The tutor's folder, for checks in which one session follows another. Otherwise each tutor has its own.</summary>
        internal string Folder;
        /// <summary>How often a connection was confirmed, and how many coming connections Google refuses as signed out.</summary>
        internal int Kept, RefuseSignIns;
        /// <summary>How often the stand-in went on to Google's sign-in page, and whether the kept sign-in cannot be put back.</summary>
        internal int Pages;
        internal bool KeptUnreadable;
        /// <summary>Google's command-line program is not installed: starting it fails as StatsDirect's own search for it does.</summary>
        internal bool ProgramAbsent;
        /// <summary>How the program is got when it is missing, as in StatsDirect itself. The stand-in starts only once it is there.</summary>
        internal AntigravityInstallation Setup;
        /// <summary>A file that the stand-in writes as its connection closes, for the check whose process ends with the main window.</summary>
        internal string ClosedMark;
        internal string KeptFile => Path.Combine(Folder, "gemini-sign-in.bin");
        internal List<string> Questions = [], Frames = [];
        internal TimeSpan IdleTimeout = TimeSpan.FromSeconds(60);
        /// <summary>The limit before the first sign of an answer: the one between signs, unless a check gives its own.</summary>
        internal TimeSpan? StartTimeout;
        internal TimeSpan QuietAfter = TimeSpan.FromSeconds(15);
        /// <summary>The pause before the first frame of a reply from the stand-in that begins late (Fault "slow-start").</summary>
        internal TimeSpan FirstPause = TimeSpan.FromMilliseconds(900);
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
        /// <summary>How the stand-in offers levels of thinking: null for a program without them, or one of the forms in the switch below.</summary>
        internal string Levels;
        /// <summary>The levels that StatsDirect asked for, one entry a request.</summary>
        internal List<string> LevelRequests = [];
        /// <summary>The pause before each frame of a reply from the stand-in that thinks first (Fault "thinking").</summary>
        internal TimeSpan ThinkingStep = TimeSpan.FromMilliseconds(300);
        /// <summary>What the stand-in for Google's program says of its version and protocol at connection.</summary>
        internal string AgentVersion = "1.6.1";
        internal int Protocol = 1;
        internal ChatGPTTutor Start() => new("unused", Folder ?? Path.Combine(root, Guid.NewGuid().ToString("N")), "")
        {
            ReadSecurityLevel = () => Level, ReadProviderPolicy = () => Policy, ReadWorkspaceId = () => Workspace,
            GeminiStartTimeout = StartTimeout ?? IdleTimeout, GeminiIdleTimeout = IdleTimeout, GeminiQuietAfter = QuietAfter, GeminiSetup = Setup,
            GeminiPipe = () =>
            {
                Starts++;
                if (ProgramAbsent || Setup is { IsInstalled: false }) throw new InvalidOperationException(AntigravityProcess.Missing);
                return new FakePipe(this);
            }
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
            public void Dispose()
            {
                pendingIO?.TrySetResult(null);
                f.Closed++;
                if (f.ClosedMark != null) File.WriteAllText(f.ClosedMark, "closed");
            }
            private bool savedOnly;
            public void SavedSignInOnly() => savedOnly = true;
            // Stands for the protected copy that Google's own program leaves: made-up text, and only its presence matters.
            public void KeepSignIn()
            {
                f.Kept++;
                if (f.Folder == null) return;
                Directory.CreateDirectory(f.Folder);
                File.WriteAllText(f.KeptFile, "MADE-UP-KEPT-" + f.Kept);
            }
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
                // As Google's own program: a kept sign-in that can be put back opens no page, and the check of a saved
                // sign-in never goes on to one.
                if (f.Folder == null || !File.Exists(f.KeptFile) || f.KeptUnreadable)
                {
                    if (savedOnly) throw new GeminiSavedSignInException();
                    f.Pages++;
                }
                f.Logins++;
                return f.Fault == "login" ? Task.Delay(Timeout.Infinite, token) : Task.CompletedTask;
            }
            public async Task<string> ReadAsync(CancellationToken token)
            {
                f.AtRead?.Invoke();
                if (responses.Count == 0 && f.Fault is ("blocked-read" or "idle-read")) return await BlockPipe();
                // A model that thinks before it answers: each of its frames arrives after a pause.
                if (slowReads > 0 && responses.Count > 0) { slowReads--; await Task.Delay(f.ThinkingStep, token); }
                if (lateStart && responses.Count > 0) { lateStart = false; await Task.Delay(f.FirstPause, token); }
                if (responses.Count == 0) await Task.Delay(Timeout.Infinite, token);
                return responses.Dequeue();
            }
            private int slowReads;
            private bool lateStart;
            private string modelNow = "helium", levelNow = "high";
            private void Reply(JsonObject obj) { obj["jsonrpc"] = "2.0"; responses.Enqueue(obj.ToJsonString()); }
            public Task WriteAsync(string json, CancellationToken token)
            {
                f.Frames.Add(json);
                var request = JsonNode.Parse(json);
                var p = request["params"];
                int id = request.I("id");
                var model = new JsonObject { ["id"] = "model", ["currentValue"] = modelNow, ["options"] = new JsonArray(
                    new JsonObject { ["value"] = "helium", ["name"] = f.Fault == "unavailable" ? "Other model" : "Gemini Helium" }) };
                if (f.Levels is "variant" or "other-model")
                    model.A("options").Add(new JsonObject { ["value"] = "variant", ["name"] = f.Levels == "variant" ? "Gemini Helium (Medium)" : "Gemini Flash" });
                // Every answer gives all the options as they stand, in the form of the agent client protocol's session options.
                JsonArray Options()
                {
                    model["currentValue"] = modelNow;
                    var all = new JsonArray(model.DeepClone());
                    if (f.Levels == null) return all;
                    var choices = new JsonArray(new[] { ("low", "Low"), ("medium", "Medium"), ("high", "High"), ("xhigh", "Extra") }
                        .Where(level => f.Levels != "no-medium" || level.Item1 != "medium")
                        .Select(level => (JsonNode)new JsonObject { ["value"] = level.Item1, ["name"] = level.Item2, ["description"] = "Thinks at " + level.Item2 }).ToArray());
                    if (f.Levels == "groups") choices = new JsonArray(new JsonObject { ["group"] = "all", ["name"] = "Levels", ["options"] = choices });
                    all.Insert(0, new JsonObject { ["id"] = f.Levels == "groups" ? "effort" : "thought_level", ["name"] = "Thinking level",
                        ["category"] = f.Levels == "no-category" ? null : "thought_level", ["type"] = "select", ["currentValue"] = levelNow, ["options"] = choices });
                    return all;
                }
                JsonObject result = new();
                switch (request.S("method"))
                {
                    case "initialize":
                        if (p["clientCapabilities"].AsObject().Count != 0) throw new Exception("Unexpected client capability");
                        if (p["clientInfo"].S("version") != System.Windows.Forms.Application.ProductVersion) throw new Exception("Unexpected client version");
                        result["protocolVersion"] = f.Protocol;
                        result["agentInfo"] = f.AgentVersion == null ? new JsonObject() : new JsonObject { ["version"] = f.AgentVersion };
                        result["authMethods"] = new JsonArray(new JsonObject { ["id"] = f.Fault == "key" ? "gemini-api-key" : "oauth-personal" });
                        break;
                    case "session/new":
                        if (p.S("cwd") != Workspace || p.A("mcpServers").Count != 0) throw new Exception("Unexpected workspace");
                        if (f.RefuseSignIns > 0)
                        {
                            f.RefuseSignIns--;
                            Reply(new() { ["id"] = id, ["error"] = new JsonObject { ["code"] = -32000, ["message"] = "PRIVATE authentication required" } });
                            return Task.CompletedTask;
                        }
                        result["sessionId"] = (f.Fault == "repeat" ? 1 : ++f.Sessions).ToString();
                        if (f.Fault == "reordered" && f.Sessions > 1)
                            model.A("options").Insert(0, new JsonObject { ["value"] = "medium", ["name"] = "Gemini Helium (Medium)" });
                        // Each chat starts at Google's own level.
                        modelNow = "helium"; levelNow = "high";
                        result["configOptions"] = Options();
                        break;
                    case "session/set_config_option":
                        if (p.S("sessionId") != f.Sessions.ToString() && f.Fault != "repeat") throw new Exception("Option of another chat");
                        if (p.S("configId") == "model")
                        {
                            if (p.S("value") != "helium") throw new Exception("Fallback");
                            modelNow = "helium";
                        }
                        else
                        {
                            if (f.Levels == null || p.S("configId") != (f.Levels == "groups" ? "effort" : "thought_level")) throw new Exception("Unknown option");
                            f.LevelRequests.Add(p.S("value"));
                            if (f.Levels == "refused")
                            {
                                Reply(new() { ["id"] = id, ["error"] = new JsonObject { ["code"] = -32602, ["message"] = "PRIVATE Thinking level is not offered" } });
                                return Task.CompletedTask;
                            }
                            if (f.Levels != "ignored") levelNow = p.S("value");
                            if (f.Levels is "variant" or "other-model") modelNow = "variant";
                        }
                        result["configOptions"] = Options();
                        break;
                    case "session/prompt":
                        var blocks = p.A("prompt");
                        if (p.AsObject().Count != 2 || blocks.Count != 1 || blocks[0].AsObject().Count != 2 || blocks[0].S("type") != "text")
                            throw new Exception("Unexpected prompt shape");
                        f.Questions.Add(blocks[0].S("text"));
                        lateStart = f.Fault == "slow-start";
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
                        // Google's program reports the options of the chat again while it answers.
                        if (f.Levels != null)
                            Reply(new() { ["method"] = "session/update", ["params"] = new JsonObject { ["sessionId"] = p.S("sessionId"),
                                ["update"] = new JsonObject { ["sessionUpdate"] = "config_option_update", ["configOptions"] = Options() } } });
                        if (f.Fault == "tool") Update("tool_call", "PRIVATE");
                        Update("plan", "PRIVATE_PLAN");
                        Update("agent_thought_chunk", "PRIVATE");
                        if (f.Fault == "thinking")
                        {
                            for (int thought = 0; thought < 6; thought++) Update("agent_thought_chunk", "PRIVATE");
                            slowReads = 8;
                        }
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
        // Google updates its program often: any version from the oldest that was tried is accepted, by the checks at connection.
        foreach (string version in new[] { "1.6.1", "1.6.2", "1.7.0", "2.0.0-beta.3", "v3.1", "1.6.1.4", "next", null })
        {
            var f = new GeminiFixture { AgentVersion = version };
            using var t = f.Start();
            await t.SignInAsync();
            var answer = await Ask(t);
            Check(t.Connected && f.Logins == 1 && answer.Text == "Synthetic answer.", "Antigravity " + (version ?? "without a version") + " is accepted");
        }
        foreach (var (version, protocol, said) in new[] { ("1.6.0", 1, GeminiAcp.TooOld), ("1.6", 1, GeminiAcp.TooOld), ("0.9.12", 1, GeminiAcp.TooOld),
            ("1.6.1", 2, GeminiAcp.NotSupported), ("2.0.0", 0, GeminiAcp.NotSupported) })
        {
            var f = new GeminiFixture { AgentVersion = version, Protocol = protocol };
            using var t = f.Start();
            await Blocked(() => t.SignInAsync(), "Antigravity " + version + " with protocol " + protocol + " is refused");
            Check(!t.Connected && f.Closed == 1 && f.Questions.Count == 0 && t.Detail == said && !said.Contains("prototype", StringComparison.OrdinalIgnoreCase),
                "Antigravity " + version + " with protocol " + protocol + " connects nothing and says what to do (" + t.Detail + ")");
        }
        Check(GeminiAcp.ReadVersion("1.7.0") == new Version(1, 7, 0) && GeminiAcp.ReadVersion(" v2.0.0-beta.3") == new Version(2, 0, 0)
            && GeminiAcp.ReadVersion("") == null && GeminiAcp.ReadVersion(null) == null && GeminiAcp.ReadVersion("7") == null
            && GeminiAcp.ReadVersion("99999999999.1") == null, "The version is read from the numbers at the start of the text");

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
        {
            // Eight frames of plan and thoughts, 300 ms apart, come before the first word: 2.4 seconds, longer than the
            // inactivity limit of 1.5 seconds. Each one shows that Gemini is working, so the reply is waited for.
            var f = new GeminiFixture { Fault = "thinking", IdleTimeout = TimeSpan.FromMilliseconds(1500) };
            using var t = f.Start();
            await t.SignInAsync();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var thoughtful = await Ask(t).WaitAsync(TimeSpan.FromSeconds(30));
            Check(thoughtful.Text == "Synthetic answer." && clock.Elapsed > f.IdleTimeout && t.Connected
                && !f.Frames.Any(frame => frame.Contains("PRIVATE")),
                "A reply that Gemini thinks about for longer than the inactivity limit is waited for, and its thoughts are not shown or sent back");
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
        // Only a program that Google signed is started. A file with another publisher's valid signature and one with none are refused.
        string othersProgram = typeof(object).Assembly.Location, unsigned = typeof(Program).Assembly.Location;
        Check(UpdateInstallerCheck.Signer(othersProgram) is string publisher && publisher != AntigravityProcess.Publisher
            && UpdateInstallerCheck.Signer(unsigned) == null, "The checks have a file signed by another publisher and one that is not signed");
        foreach (string notGoogles in new[] { othersProgram, unsigned })
            using (var refused = new AntigravityProcess(notGoogles))
            {
                string said = null;
                bool asked = false;
                try { await refused.LoginAsync(() => asked = true, CancellationToken.None); }
                catch (InvalidOperationException error) { said = error.Message; }
                Check(asked && said == AntigravityProcess.NotGoogles, "A program that Google did not sign is not started: " + Path.GetFileName(notGoogles));
                await Blocked(() => refused.WriteAsync("{}", CancellationToken.None), "Nothing is written to a program that was not checked");
            }
        string absent = null;
        try { new AntigravityProcess(Path.Combine(leftovers.FullName, "agy.exe")).Dispose(); }
        catch (InvalidOperationException error) { absent = error.Message; }
        // The prototype read an environment variable that named the program. No such variable reaches StatsDirect now.
        string named = Environment.GetEnvironmentVariable("STATSDIRECT_PROTOTYPE_AGY"), used;
        Environment.SetEnvironmentVariable("STATSDIRECT_PROTOTYPE_AGY", unsigned);
        try { using var installed = new AntigravityProcess(); used = installed.StartInfo.FileName; }
        catch (InvalidOperationException error) { used = error.Message; }
        finally { Environment.SetEnvironmentVariable("STATSDIRECT_PROTOTYPE_AGY", named); }
        Check(absent == AntigravityProcess.Missing && absent.StartsWith("The Antigravity CLI is not installed for this Windows account.", StringComparison.Ordinal)
            && absent.Contains("choose Antigravity CLI, not the Antigravity app, which StatsDirect cannot use") && AntigravityProcess.InstalledProgram.EndsWith(@"\agy\bin\agy.exe", StringComparison.Ordinal)
            && Path.IsPathFullyQualified(AntigravityProcess.InstalledProgram)
            && (used == AntigravityProcess.InstalledProgram || used == AntigravityProcess.Missing),
            "Without Google's program the connection says how to get it, and StatsDirect looks only where Google's installer puts it");
        // A user's report of 22 December 2026. Google's Antigravity app keeps a .gemini folder in the user's profile, above
        // every temporary folder, and until 5.4.13 Continue with Google refused every such user. Google's program reads
        // GEMINI.md, AGENTS.md and a Git repository from the folders above its working folder: only those refuse.
        var profile = Directory.CreateTempSubdirectory("StatsDirect-profile-check-");
        string tmp = Environment.GetEnvironmentVariable("TMP"), temp = Environment.GetEnvironmentVariable("TEMP");
        try
        {
            var temporary = profile.CreateSubdirectory(@"AppData\Local\Temp");
            var made = temporary.CreateSubdirectory("private-folder");
            // As a profile looks with Google's Antigravity app, Google's CLI used by hand and other tools' shared skills.
            File.WriteAllText(Path.Combine(profile.CreateSubdirectory(".gemini").FullName, "GEMINI.md"), "SYNTHETIC");
            File.WriteAllText(Path.Combine(profile.CreateSubdirectory(@".gemini\antigravity-cli").FullName, "settings.json"), "{}");
            File.WriteAllText(Path.Combine(profile.CreateSubdirectory(@".agents\rules").FullName, "AGENTS.md"), "SYNTHETIC");
            profile.CreateSubdirectory(@".agent\skills");
            Check(AntigravityProcess.InheritedInstructions(made) == null,
                "The folders .gemini, .agents and .agent in the user's profile are no obstacle to Continue with Google");
            Environment.SetEnvironmentVariable("TMP", temporary.FullName);
            Environment.SetEnvironmentVariable("TEMP", temporary.FullName);
            string workspace;
            using (var started = new AntigravityProcess(unsigned)) workspace = started.Workspace;
            Check(workspace.StartsWith(temporary.FullName + @"\StatsDirect-Gemini-", StringComparison.OrdinalIgnoreCase) && workspace.EndsWith(@"\empty", StringComparison.Ordinal)
                && Directory.GetFileSystemEntries(temporary.FullName).Length == 1,
                "With such a profile the connection gets its private folder in the temporary folder, and removes it when it closes");
            foreach (var (place, name, folder) in new[] { (profile.FullName, "AGENTS.md", false), (Path.Combine(profile.FullName, "AppData"), "GEMINI.md", false),
                (profile.FullName, ".git", true), (Path.Combine(profile.FullName, "AppData", "Local"), ".git", false) })
            {
                string path = Path.Combine(place, name), said = null;
                if (folder) Directory.CreateDirectory(path); else File.WriteAllText(path, "SYNTHETIC");
                try
                {
                    string found = AntigravityProcess.InheritedInstructions(made);
                    try { new AntigravityProcess(unsigned).Dispose(); }
                    catch (InvalidOperationException error) { said = error.Message; }
                    Check(string.Equals(found, path, StringComparison.OrdinalIgnoreCase) && said == AntigravityProcess.Inherits(found)
                        && said.StartsWith("Google Gemini was not started, because ", StringComparison.Ordinal)
                        && said.EndsWith(", then choose Continue with Google again.", StringComparison.Ordinal)
                        && said.Contains(name == ".git" ? "inside the Git repository " + place + "," : "would read " + path + " as instructions")
                        && said.Contains(name == ".git" ? "Set the Windows temporary folder (TEMP) outside it" : "Move or rename that file, or set the Windows temporary folder (TEMP) outside " + place + ",")
                        && !said.Contains("inherits", StringComparison.OrdinalIgnoreCase) && !said.Contains("isolated", StringComparison.OrdinalIgnoreCase)
                        && Directory.GetFileSystemEntries(temporary.FullName).Length == 1,
                        "Instructions that Google's program would read from above the temporary folder stop the connection, and the user is told which and what to do: " + name + (folder ? " folder" : " file"));
                }
                finally { if (folder) Directory.Delete(path); else File.Delete(path); }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("TMP", tmp);
            Environment.SetEnvironmentVariable("TEMP", temp);
            profile.Delete(true);
        }
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(TestAntigravity)) && !File.Exists(AntigravityProcess.InstalledProgram))
            Console.WriteLine("NOTE Google Antigravity is not installed for this account: the checks with Google's own program did not run");
        else
        {
            string home;
            using (var process = GooglesProgram())
            {
                string googles = process.StartInfo.FileName;
                bool Held()
                {
                    try { File.Open(googles, FileMode.Open, FileAccess.Read, FileShare.None).Dispose(); return false; }
                    catch (IOException) { return true; }
                }
                await process.HoldGooglesProgramAsync(CancellationToken.None);
                Check(UpdateInstallerCheck.Signer(googles) == AntigravityProcess.Publisher && Held(),
                    "Google's own program passes the signature check and is held open while the connection lives");
                var start = process.StartInfo;
                home = process.Profile;
                string ownerFile = Path.Combine(Path.GetDirectoryName(home), "owner.lock");
                bool held = false;
                try { File.Open(ownerFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose(); }
                catch (IOException) { held = true; }
                Check(held && AntigravityProcess.SweepAbandoned(Path.GetTempPath(), TimeSpan.FromMinutes(10)) >= 0 && Directory.Exists(home),
                    "A live connection holds its folder's owner file, so a sweep leaves the folder alone");
                var login = process.LoginInfo();
                string privateFolder = Path.GetDirectoryName(home) + Path.DirectorySeparatorChar;
                Check(new[] { "LOCALAPPDATA", "APPDATA", "TEMP", "TMP", "USERPROFILE", "HOME" }.All(name =>
                        login.Environment[name] == start.Environment[name] && login.Environment[name].StartsWith(privateFolder, StringComparison.OrdinalIgnoreCase))
                    && login.Environment["USERPROFILE"] == home && login.Environment["HOME"] == home
                    && login.ArgumentList.SequenceEqual(["login"]) && login.CreateNoWindow && !login.UseShellExecute
                    && login.RedirectStandardInput && login.RedirectStandardOutput && login.RedirectStandardError,
                    "Google sign-in runs without a terminal, in the same private folders as the agent");
                Check(login.Environment["PATH"] == process.Workspace && !Directory.EnumerateFileSystemEntries(process.Workspace).Any()
                    && !login.Environment.ContainsKey("ComSpec") && start.Environment["PATH"].Contains(Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase),
                    "The sign-in step has no program on its PATH with which to start a browser inside the private environment");
                Check(start.Environment["AGY_CLI_FORCE_FILE_TOKEN_STORAGE"] == "true" && login.Environment["AGY_CLI_FORCE_FILE_TOKEN_STORAGE"] == "true",
                    "Google's program is asked to keep the sign-in in its private home, not in Windows Credential Manager");
                const string google = "https://accounts.google.com/o/oauth2/auth?access_type=offline&client_id=1-a.apps.googleusercontent.com&code_challenge=Zx_9-k&code_challenge_method=S256&prompt=consent&redirect_uri=http%3A%2F%2Flocalhost%3A49152%2Fauth%2Fcallback&response_type=code&scope=openid+https%3A%2F%2Fwww.googleapis.com%2Fauth%2Fuserinfo.email&state=q7";
                Check(AntigravityProcess.SignInAddressIn("  " + google) == google
                    && AntigravityProcess.SignInAddressIn(google.Replace("localhost", "127.0.0.1")) == google.Replace("localhost", "127.0.0.1")
                    && new[]
                    {
                        google.Replace("https://", "http://"), google.Replace("accounts.google.com", "accounts.google.com.example.org"),
                        google.Replace("accounts.google.com", "accounts.google.com@example.org"), google.Replace("accounts.google.com", "accounts.google.com:8443"),
                        google.Replace("localhost", "example.org"), google.Replace("http%3A%2F%2Flocalhost", "https%3A%2F%2Flocalhost"),
                        google.Replace("&redirect_uri=http%3A%2F%2Flocalhost%3A49152%2Fauth%2Fcallback", ""), google.Replace("/o/oauth2/auth", "/signin"),
                        "https://example.org/?next=" + google, "Visit " + google, google + " now", "", null, new string(' ', 9000) + google
                    }.All(other => AntigravityProcess.SignInAddressIn(other) == null),
                    "Only Google's own sign-in page, answering to this computer, is taken from what the sign-in step prints");
                string[] printed =
                [
                    "Opening your browser to sign in with Google...", "If the browser doesn't open automatically, visit:", "", "  " + google, "",
                    "Waiting for sign-in to complete...",
                    "Could not open a browser automatically (exec: \"rundll32\": executable file not found in %PATH%). Open the URL above in your browser, or re-run with --no-browser.",
                    "  " + google.Replace("state=q7", "state=second")
                ];
                var openedPages = new List<string>();
                await AntigravityProcess.FollowSignInAsync(new StringReader(string.Join("\n", printed)), openedPages.Add);
                var none = new List<string>();
                await AntigravityProcess.FollowSignInAsync(new StringReader("Signed in.\nhttps://example.org/o/oauth2/auth?redirect_uri=http%3A%2F%2Flocalhost%3A1%2F\n"), none.Add);
                await AntigravityProcess.FollowSignInAsync(new StringReader(google), _ => throw new System.ComponentModel.Win32Exception(1155));
                Check(openedPages.SequenceEqual([google]) && none.Count == 0,
                    "StatsDirect opens the sign-in page itself, once, and nothing else that the sign-in step prints");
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
        await TestGeminiSignIn();
        await TestGeminiDocument(main, false);
        await TestAntigravityInstall();
        await TestGeminiOptionsAndLearning(main);
        await TestGeminiPanes(main);
        await TestLocalAnswers(main, AIProvider.Gemini);
        await TestAnswerReport(main);
    }
}

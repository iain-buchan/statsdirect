using StatsDirect.R;
using StatsDirect.UI.Learning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Use my AI: a saved sign-in that survives restarts and updates, what each failure says, the key that stands for one person in
/// one workspace, and a question that goes to the account beside Send or not at all. Nothing here opens a browser.
/// </summary>
internal static partial class Program
{
    private sealed record MockAccount(string Email, string UserId, string WorkspaceId, string WorkspaceName = null, string Plan = null);
    private static readonly MockAccount Ada = new("ada@example.invalid", "user-ada", "workspace-university", "Example University"),
        AdaAtHospital = Ada with { WorkspaceId = "workspace-hospital", WorkspaceName = "Example Hospital" },
        Ben = new("ben@example.invalid", "user-ben", "workspace-university", "Example University");
    private static readonly string[] PersonalWords =
        ["ada@", "ben@", "example.invalid", "user-ada", "user-ben", "workspace-university", "workspace-hospital", "Example University", "Example Hospital", "PRIVATE_ADDRESS", "mock-test"];

    /// <summary>
    /// A provider whose accounts outlive a run of the connection component, as its own saved sign-in does. The test says how it
    /// answers and reads every line that StatsDirect sent it.
    /// </summary>
    private sealed class MockProvider
    {
        private readonly string folder;
        private readonly JsonObject control = new();
        private int notices;
        internal string Storage { get; }
        internal string Trace { get; }
        internal MockProvider(string name)
        {
            folder = Path.Combine(root, name);
            Storage = Path.Combine(folder, "component");
            Trace = Path.Combine(folder, "wire.jsonl");
            Directory.CreateDirectory(Storage);
            File.WriteAllText(Trace, "");
        }
        /// <summary>The account that the component has saved, changed as if from outside StatsDirect.</summary>
        internal MockAccount Saved { set => Write("saved.json", JsonSerializer.Serialize(value, JsonSerializerOptions.Web)); }
        /// <summary>"read" is how the saved sign-in is answered and "login" is who the browser signs in, or nobody yet.</summary>
        internal void Set(string name, object value)
        {
            control[name] = JsonSerializer.SerializeToNode(value, JsonSerializerOptions.Web);
            Write("control.json", control.ToJsonString());
        }
        /// <summary>The provider says that something about the account changed.</summary>
        internal void Notify() => Set("notify", ++notices);
        internal void StopComponent() => Set("stop", JsonNode.Parse(Runs.Last()).I("pid"));
        internal ChatGPTTutor Start(Func<AISecurityLevel> level = null, Func<object> workspace = null) =>
            new(Environment.GetEnvironmentVariable("STATSDIRECT_TEST_NODE"), Storage, Path.Combine(AppContext.BaseDirectory, "Tutor"),
                Path.Combine(AppContext.BaseDirectory, "mock-server.mjs"), "--accounts", folder)
            { ReadSecurityLevel = level ?? (() => AISecurityLevel.Unrestricted), ReadWorkspaceId = workspace ?? (() => null) };
        // The stand-in component adds a line each time it starts, so the file can be open for writing while it is read
        // here: it is read without refusing the writer, and a line that is still being written is not counted yet.
        private string[] Runs
        {
            get
            {
                string path = Path.Combine(folder, "launches.jsonl");
                if (!File.Exists(path)) return [];
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                string text = reader.ReadToEnd();
                int whole = text.LastIndexOf('\n');
                return whole < 0 ? [] : text[..whole].Split('\n', StringSplitOptions.RemoveEmptyEntries);
            }
        }
        internal int Launches => Runs.Length;
        internal string[] Lines => ReadWorksheetTrace(Trace).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        internal int Requests(string method) => Lines.Count(line => JsonNode.Parse(line).S("method") == method);
        internal int Questions => Requests("turn/start");
        internal int SignIns => Requests("account/login/start");
        /// <summary>Everything that StatsDirect keeps about the connection.</summary>
        internal string Kept => string.Join("\n", Directory.EnumerateFiles(Storage, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetFileName(file) + "\n" + Encoding.UTF8.GetString(File.ReadAllBytes(file))));
        private void Write(string name, string text)
        {
            string path = Path.Combine(folder, name), next = path + ".next";
            File.WriteAllText(next, text);
            for (int attempt = 0; ; attempt++)   // the mock may be reading the file at this moment
                try { File.Move(next, path, overwrite: true); return; }
                catch (Exception ex) when (attempt < 100 && ex is IOException or UnauthorizedAccessException) { Thread.Sleep(5); }
        }
    }

    private static async Task TestAIConnection()
    {
        await TestSavedSignIn();
        await TestMissingComponent();
        await TestConnectionFailures();
        await TestRecipientKeys();
        await TestRecipientAtSend();
        await TestRecipientUnderWorkspacePolicy();
        await TestChatGPTBoundaries();
    }
    private static async Task TestChatGPTBoundaries()
    {
        foreach (string phase in new[] { "account", "thread", "pipe", "turn", "late-ack" })
        {
            var provider = new MockProvider("cancel-" + phase) { Saved = Ada };
            using var tutor = provider.Start();
            await tutor.RefreshAccountAsync();
            int reads = provider.Requests("account/read");
            provider.Set("stall", phase);
            using var stop = new CancellationTokenSource();
            bool writing = false;
            var reply = tutor.ConverseAsync(new string('π', 30000), Message("Check cancellation"), new JsonArray(), true,
                null, (_, _) => Task.FromResult<JsonNode>(new JsonObject()), stop.Token,
                recipient: tutor.Account.Recipient, sent: () => writing = true);
            await Wait(() => phase switch
            {
                "account" => provider.Requests("account/read") > reads,
                "thread" => provider.Requests("thread/start") == 1,
                "pipe" => writing,
                "late-ack" => File.Exists(Path.Combine(Path.GetDirectoryName(provider.Trace), "turn-accepted")),
                _ => provider.Questions == 1
            }, "the component reached " + phase);
            if (phase == "pipe") await Task.Delay(150);
            stop.Cancel();
            bool cancelled = false;
            try { await reply.WaitAsync(TimeSpan.FromSeconds(2)); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && provider.Questions == (phase is "turn" or "late-ack" ? 1 : 0),
                "Stop finishes promptly during " + phase + " without completing a withheld question");
            provider.Set("stall", null);
            await tutor.RefreshAccountAsync();
            await AskAs(tutor, tutor.Account.Recipient, "New question after Stop");
            Check(provider.Questions == (phase is "turn" or "late-ack" ? 2 : 1), "only the new question follows Stop during " + phase);
            if (phase == "late-ack") Check(provider.Launches == 2, "Stop retires the component that began a turn without returning its ID");
        }
        await TestQueuedReportResponse();
        foreach (object length in new object[] { 1000000, 1000001, "unterminated" })
        {
            var provider = new MockProvider("length-" + length) { Saved = Ada };
            using var tutor = provider.Start();
            await tutor.RefreshAccountAsync();
            provider.Set("longAnswer", length);
            string failure = null;
            try { await AskAs(tutor, tutor.Account.Recipient, "Check reply length").WaitAsync(TimeSpan.FromSeconds(10)); }
            catch (IOException ex) { failure = ex.Message; }
            Check(length is 1000000 ? failure == null : failure?.Contains("shorter answer") == true,
                "a bounded reply succeeds and an oversized reply explains the limit " + length);
            provider.Set("longAnswer", null);
            await tutor.RefreshAccountAsync();
            await AskAs(tutor, tutor.Account.Recipient, "Short follow-up");
            Check(provider.Questions == 2, "a smaller question works after the reply size check");
        }
    }

    // Hold only the tool response. The question and the read both ran, but Stop
    // must still prevent the queued answer leaving for the component.
    private static async Task TestQueuedReportResponse()
    {
        foreach (bool cancel in new[] { false, true })
        {
            const string tool = "statsdirect_read_report_results", marker = "REPORT_AWAITING_DELIVERY";
            var provider = new MockProvider("queued-report-" + cancel) { Saved = Ada };
            using var tutor = provider.Start();
            await tutor.RefreshAccountAsync();
            using var stop = new CancellationTokenSource();
            var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var gate = (SemaphoreSlim)Field(tutor, "writer");
            async Task<JsonNode> Read(string name, JsonObject arguments)
            {
                if (name != tool || arguments.Count != 0) throw new InvalidOperationException("Unexpected request");
                await gate.WaitAsync(stop.Token);
                held.TrySetResult();
                return new JsonObject { ["result"] = marker };
            }
            var reply = tutor.ConverseAsync("", Message("TRE_WORKSHEET_REPORT_INTERPRET"),
                new JsonArray(new JsonObject { ["name"] = tool }), false, null, Read, stop.Token,
                worksheet: true, recipient: tutor.Account.Recipient);
            await held.Task.WaitAsync(TimeSpan.FromSeconds(6));
            try
            {
                if (cancel)
                {
                    stop.Cancel();
                    bool stopped = false;
                    try { await reply.WaitAsync(TimeSpan.FromSeconds(2)); }
                    catch (OperationCanceledException) { stopped = true; }
                    Check(stopped, "Stop does not wait for a queued report result");
                }
            }
            finally { gate.Release(); }
            if (!cancel) await reply.WaitAsync(TimeSpan.FromSeconds(6));
            await AskAs(tutor, tutor.Account.Recipient, "Question after a report").WaitAsync(TimeSpan.FromSeconds(6));
            Check(provider.Questions == 2 && provider.Lines.Count(line => line.Contains(marker)) == (cancel ? 0 : 1),
                cancel ? "Stop prevents a queued report result reaching the component" : "the permitted report result reaches the component once");
        }
    }

    private static Task<ChatGPTTutor.Reply> AskAs(ChatGPTTutor tutor, string recipient, string question, Func<string, JsonObject, Task<JsonNode>> call = null) =>
        tutor.ConverseAsync("", Message(question), new QuestionContext([], true, CancellationToken.None).Tools, true, null,
            call ?? ((_, _) => Task.FromResult<JsonNode>(new JsonObject())), CancellationToken.None, recipient: recipient);

    private static async Task ExpectRecipientChanged(Func<Task> action, string label)
    {
        try { await action().WaitAsync(TimeSpan.FromSeconds(20)); }
        catch (AIRecipientChangedException) { Check(true, label); return; }
        throw new Exception("Expected the question to stay with its own account: " + label);
    }

    private static async Task TestSavedSignIn()
    {
        var provider = new MockProvider("ai-saved-sign-in");
        string recipient;
        using (var tutor = provider.Start())
        {
            await tutor.RefreshAccountAsync();
            Check(tutor.State == AIConnectionState.SignedOut && !tutor.Connected && provider.SignIns == 0,
                "with no saved sign-in, the first check leaves nobody connected and starts no sign-in");
            var page = await tutor.SignInAsync();
            Check(tutor.State == AIConnectionState.SigningIn && await tutor.SignInAsync() == page && provider.SignIns == 1,
                "asking to sign in again returns the page that is already open");
            provider.Set("login", Ada);
            await Wait(() => tutor.State == AIConnectionState.Connected, "finishing in the browser connects StatsDirect");
            recipient = tutor.Account.Recipient;
            Check(tutor.Account.Name == "ada@example.invalid (Example University)" && recipient.Length == 64,
                "the account has a name for the screen and a key for everything else");
        }
        using (var tutor = provider.Start())
        {
            var check = tutor.RefreshAccountAsync();
            Check(tutor.State == AIConnectionState.Restoring && ReferenceEquals(check, tutor.RefreshAccountAsync()),
                "after a restart the saved sign-in is being checked, and everyone who asks shares that one check");
            await check;
            Check(tutor.State == AIConnectionState.Connected && tutor.Account.Recipient == recipient && provider.Launches == 2
                && provider.SignIns == 1 && provider.Questions == 0,
                "a second, separate start is connected as the same account without a sign-in page and without sending anything");
            var late = tutor.RefreshAccountAsync();
            await tutor.SignOutAsync();
            await late;
            await Task.Delay(300);
            Check(tutor.State == AIConnectionState.SignedOut && !tutor.Connected && tutor.Detail == "Signed out of ChatGPT" && provider.Requests("account/logout") == 1 && provider.Launches == 2,
                "signing out, even during a check, ends the connection, tells the component to forget the sign-in and looks no further");
        }
        using (var tutor = provider.Start())
        {
            await tutor.RefreshAccountAsync();
            Check(tutor.State == AIConnectionState.SignedOut && tutor.Detail == null && provider.SignIns == 1,
                "after signing out, the next start stays signed out and starts no sign-in");
            await tutor.SignInAsync();
            await Wait(() => tutor.State == AIConnectionState.Connected, "the same person signs in again");
            Check(tutor.Account.Recipient == recipient, "the same person in the same workspace keeps the same key");
        }
        string kept = provider.Kept;
        Check(kept.Contains("ai-connection.json") && kept.Contains("sign-in finished") && PersonalWords.All(word => !kept.Contains(word, StringComparison.OrdinalIgnoreCase)),
            "what StatsDirect keeps about the connection names no person, address, workspace or sign-in link");
    }

    private static async Task TestMissingComponent()
    {
        var missing = new TutorRuntimeInstallation(Path.Combine(root, "ai-no-component"), Path.Combine(AppContext.BaseDirectory, "Licenses", "OpenAI"));
        static void Component(string storage)
        {
            Directory.CreateDirectory(Path.Combine(storage, "ChatGPT Tutor", "secrets"));
            File.WriteAllText(Path.Combine(storage, "ChatGPT Tutor", "secrets", "codex_auth.age"), "");
        }
        static void Record(string storage, bool signedIn) => File.WriteAllText(Path.Combine(storage, "ai-connection.json"),
            new JsonObject { ["schemaVersion"] = 1, ["provider"] = "chatgpt", ["signInChecked"] = signedIn }.ToJsonString());
        foreach (var (name, prepare, expected, because) in new (string, Action<string>, AIConnectionState, string)[]
        {
            ("new", _ => { }, AIConnectionState.SignedOut, "a computer that has not used ChatGPT is asked to choose an AI"),
            ("upgraded", Component, AIConnectionState.Setup, "after an update from a version that kept no record, a signed-in computer is asked for the component, not for a sign-in"),
            ("component-changed", storage => { Component(storage); Record(storage, true); }, AIConnectionState.Setup, "a changed component is asked for before the saved sign-in is judged"),
            ("signed-out", storage => { Component(storage); Record(storage, false); }, AIConnectionState.SignedOut, "a sign-out is remembered, whatever the component left behind")
        })
        {
            string storage = Path.Combine(root, "ai-component-" + name);
            Directory.CreateDirectory(storage);
            prepare(storage);
            using var tutor = ChatGPTTutor.OnDemand(storage, missing);
            var before = tutor.State;
            await tutor.RefreshAccountAsync();
            Check(before == expected && tutor.State == expected && !Directory.Exists(Path.GetDirectoryName(missing.DirectoryPath)),
                because + ", and looking downloads nothing");
        }
    }

    private static async Task TestConnectionFailures()
    {
        var provider = new MockProvider("ai-failures") { Saved = Ada };
        string recipient;
        using (var tutor = provider.Start())
        {
            bool Silent() => provider.SignIns == 0 && provider.Questions == 0 && !(tutor.Status + tutor.Detail).Contains("PRIVATE", StringComparison.Ordinal);
            provider.Set("read", "unreachable");
            await Reject(() => tutor.RefreshAccountAsync(), "a check that cannot reach the provider fails");
            Check(tutor.State == AIConnectionState.Offline && !tutor.Connected && Silent(), "it says that ChatGPT could not be reached, shows no account and starts no sign-in");
            provider.Set("read", null);
            await tutor.RefreshAccountAsync();
            recipient = tutor.Account.Recipient;
            Check(tutor.State == AIConnectionState.Connected && Silent(), "Retry finds the saved sign-in again");

            int runs = provider.Launches;
            provider.StopComponent();
            await Wait(() => provider.Launches == runs + 1 && tutor.State == AIConnectionState.Connected, "a component that stops by itself is started again once and the account is confirmed");
            Check(tutor.Account.Recipient == recipient && Silent(), "it is the same account, with no sign-in and nothing sent");
            provider.StopComponent();
            await Wait(() => tutor.State == AIConnectionState.Offline, "a component that soon stops again waits for Retry");
            await Task.Delay(300);
            Check(provider.Launches == runs + 1 && !tutor.Connected && Silent(), "and it is not started over and over");
            await tutor.RefreshAccountAsync();
            Check(tutor.State == AIConnectionState.Connected && tutor.Account.Recipient == recipient, "Retry connects it again");
        }
        foreach (string refusal in new[] { "expired", "relogin" })
        {
            provider.Set("login", null);
            provider.Set("read", refusal);
            using var tutor = provider.Start();
            int signIns = provider.SignIns;
            await tutor.RefreshAccountAsync();
            Check(tutor.State == AIConnectionState.SignedOut && tutor.Detail == ChatGPTTutor.SignInRefusedMessage && provider.SignIns == signIns,
                "a saved sign-in that the provider refuses (" + refusal + ") asks for a new one in StatsDirect's own words, and opens nothing by itself");
            provider.Set("read", null);
            await tutor.SignInAsync();
            await tutor.CancelSignInAsync();
            Check(tutor.State == AIConnectionState.SignedOut && tutor.LoginUrl == null && provider.SignIns == signIns + 1, "a sign-in can be cancelled");
            provider.Set("login", new { });
            await tutor.SignInAsync();
            await Wait(() => tutor.LoginUrl == null, "a sign-in that fails in the browser ends");
            Check(tutor.State == AIConnectionState.SignedOut && tutor.Detail == "Sign-in was not completed. Please try again.", "and says so");
            provider.Set("login", Ada);
            await tutor.SignInAsync();
            await Wait(() => tutor.State == AIConnectionState.Connected, "signing in again connects");
            Check(tutor.Account.Recipient == recipient && tutor.Detail == null, "the same person is the same account after an expired sign-in");
        }
        foreach (var (answer, because) in new[]
        {
            ("changing", "a check that meets the provider changing the account is asked again at once"),
            ("blank", "a component that loses sight of its saved sign-in is started afresh and asked once more before anyone has to sign in")
        })
        {
            provider.Set("read", answer);
            using var tutor = provider.Start();
            int signIns = provider.SignIns;
            await tutor.RefreshAccountAsync();
            Check(tutor.State == AIConnectionState.Connected && tutor.Account.Recipient == recipient && provider.SignIns == signIns, because);
        }
        Check(PersonalWords.All(word => !provider.Kept.Contains(word, StringComparison.OrdinalIgnoreCase)), "no failure leaves the provider's own words on the computer");
    }

    private static async Task TestRecipientKeys()
    {
        var provider = new MockProvider("ai-recipients");
        async Task<AIAccount> As(ChatGPTTutor tutor, MockAccount account) { provider.Saved = account; await tutor.RefreshAccountAsync(); return tutor.Account; }
        var unidentified = new MockAccount("ada@example.invalid", null, null);
        string unknown;
        using (var tutor = provider.Start())
        {
            string university = (await As(tutor, Ada)).Recipient;
            Check(new[] { university, (await As(tutor, AdaAtHospital)).Recipient, (await As(tutor, Ben)).Recipient }.Distinct().Count() == 3,
                "another person has another key, and so has the same address in another workspace");
            Check((await As(tutor, Ada with { Email = "ada.new@example.invalid", WorkspaceName = "Renamed" })).Recipient == university,
                "a new address or workspace name leaves the key as it was");
            var unnamed = await As(tutor, Ada with { Email = null, WorkspaceName = null });
            Check(unnamed.Recipient == university && AIConnectionText.SendHelp(AIConnectionState.Connected, unnamed) == "Send to ChatGPT. Account details unavailable."
                && AIConnectionText.ConnectionHelp(AIConnectionState.Connected, unnamed) == "Connected to ChatGPT. Account details unavailable.",
                "an account that the provider does not name can be used, and the buttons say that its details are unavailable");
            Check((await As(tutor, Ada with { Email = "ada‮\u0007@example.invalid\n", WorkspaceName = " " })).Name == "ada@example.invalid",
                "control characters and invisible marks are left out of the name");
            unknown = (await As(tutor, unidentified)).Recipient;
            Check(unknown.StartsWith("once-", StringComparison.Ordinal) && (await As(tutor, unidentified)).Recipient == unknown,
                "an account without the provider's own ids has a key for this session only");

            // The same address throughout. Only what else the provider says can show that the account is another one.
            MockAccount noUser = Ada with { UserId = null }, noWorkspace = Ada with { WorkspaceId = null };
            foreach (var (first, next, because) in new[]
            {
                (noUser, noUser with { WorkspaceId = AdaAtHospital.WorkspaceId }, "without a user id, another workspace id"),
                (noWorkspace, noWorkspace with { UserId = Ben.UserId }, "without a workspace id, another user id"),
                (noUser, noUser with { WorkspaceName = AdaAtHospital.WorkspaceName }, "without a user id, another workspace name"),
                (noWorkspace, noWorkspace with { Plan = "team" }, "without a workspace id, another plan"),
                (unidentified, unidentified with { WorkspaceName = "Example Hospital" }, "without either id, a workspace name"),
                (noUser, Ada, "a missing user id that appears"),
                (Ada, noWorkspace, "a workspace id that goes")
            })
            {
                string key = (await As(tutor, first)).Recipient;
                bool steady = (await As(tutor, first)).Recipient == key;
                string other = (await As(tutor, next)).Recipient, back = (await As(tutor, first)).Recipient;
                Check(steady && other != key && (back == key) == (first == Ada), because + " makes another account, and only a fully identified one is known again when it comes back");
            }
            string partial = (await As(tutor, noUser)).Recipient;
            provider.Set("read", "unreachable");
            await Reject(() => tutor.RefreshAccountAsync(), "the provider cannot be reached");
            provider.Set("read", null);
            Check((await As(tutor, noUser)).Recipient == partial, "Retry finds a partly identified account again while the provider says the same about it");
            await tutor.SignOutAsync();
            Check((await As(tutor, noUser)).Recipient != partial, "after signing out it is not known again");
        }
        using (var tutor = provider.Start())
            Check((await As(tutor, unidentified)).Recipient is var next && next.StartsWith("once-", StringComparison.Ordinal) && next != unknown,
                "after a restart nothing saved matches such an account");
    }

    private static async Task TestRecipientAtSend()
    {
        var provider = new MockProvider("ai-recipient-at-send") { Saved = Ada };
        using var tutor = provider.Start();
        await tutor.RefreshAccountAsync();
        string ada = tutor.Account.Recipient;
        await AskAs(tutor, ada, "A question as Ada");
        Check(provider.Questions == 1, "a question goes once to the account beside Send");
        MockAccount noUser = Ada with { UserId = null }, noWorkspace = Ada with { WorkspaceId = null };

        provider.Saved = Ben;   // without a word from the provider
        await ExpectRecipientChanged(() => AskAs(tutor, ada, "MARKER_FOR_ADA_ONLY"), "a question is not sent when another account has taken over unannounced");
        Check(tutor.Account.Email == Ben.Email && provider.Questions == 1 && provider.Requests("thread/start") == 1, "the other account is shown, and it received nothing");

        provider.Set("read", "unreachable");
        await ExpectRecipientChanged(() => AskAs(tutor, tutor.Account.Recipient, "MARKER_WHILE_UNCONFIRMED"), "a question is not sent while the account cannot be confirmed");
        Check(tutor.State == AIConnectionState.Offline && provider.Questions == 1, "the connection waits for Retry");
        provider.Set("read", null);
        provider.Saved = Ada;
        await tutor.RefreshAccountAsync();

        // One id is missing and the other one changes, without a word from the provider.
        foreach (var (before, after, because) in new[]
        {
            (noUser, noUser with { WorkspaceId = AdaAtHospital.WorkspaceId }, "without a user id, the workspace changed"),
            (noWorkspace, noWorkspace with { UserId = Ben.UserId }, "without a workspace id, the user changed")
        })
        {
            provider.Saved = before;
            await tutor.RefreshAccountAsync();
            string shown = tutor.Account.Recipient;
            int questions = provider.Questions;
            await AskAs(tutor, shown, "A question with one id missing");
            Check(provider.Questions == questions + 1 && tutor.Account.Recipient == shown, "a partly identified account can be asked while the provider says the same about it");
            provider.Saved = after;
            await ExpectRecipientChanged(() => AskAs(tutor, shown, "MARKER_PARTLY_IDENTIFIED"), "a question is not sent when, " + because);
            Check(provider.Questions == questions + 1, "and nothing has gone out");
        }

        // The account changes while the assistant waits for a document.
        foreach (var (before, after, because) in new[]
        {
            (Ada, AdaAtHospital, "the same address moves to another workspace"),
            (noUser, noUser with { WorkspaceId = AdaAtHospital.WorkspaceId }, "the workspace changes and there is no user id"),
            (noWorkspace, noWorkspace with { UserId = Ben.UserId }, "the user changes and there is no workspace id")
        })
        {
            provider.Saved = before;
            await tutor.RefreshAccountAsync();
            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var document = new TaskCompletionSource<JsonNode>(TaskCreationOptions.RunContinuationsAsynchronously);
            var reply = AskAs(tutor, tutor.Account.Recipient, "WORKSPACE_POLICY_TOOL_PROBE", (_, _) => { asked.TrySetResult(); return document.Task; });
            await asked.Task.WaitAsync(TimeSpan.FromSeconds(15));
            int interrupted = provider.Requests("turn/interrupt");
            provider.Saved = after;
            provider.Notify();
            await ExpectRecipientChanged(() => reply, "a reply stops when " + because);
            document.SetResult(new JsonObject { ["text"] = "MARKER_LATE_DOCUMENT" });
            await Task.Delay(400);
            string sent = string.Join("\n", provider.Lines);
            Check(provider.Requests("turn/interrupt") == interrupted + 1
                && new[] { "MARKER_FOR_ADA_ONLY", "MARKER_WHILE_UNCONFIRMED", "MARKER_PARTLY_IDENTIFIED", "MARKER_LATE_DOCUMENT" }.All(marker => !sent.Contains(marker, StringComparison.Ordinal)),
                "the reply is interrupted, and neither the late document nor any unsent question has left StatsDirect");
            int questions = provider.Questions;
            await AskAs(tutor, tutor.Account.Recipient, "A question as the next account");
            Check(provider.Questions == questions + 1 && provider.SignIns == 0, "the next question goes once to the new account");
        }
    }

    private static async Task TestRecipientUnderWorkspacePolicy()
    {
        var approved = Ada with { WorkspaceId = TrustWorkspace };
        var provider = new MockProvider("ai-workspace-policy") { Saved = approved };
        using var tutor = provider.Start(() => AISecurityLevel.DataSharingRestricted, () => TrustWorkspace);
        await tutor.RefreshAccountAsync();
        string recipient = tutor.Account.Recipient;
        provider.Saved = AdaAtHospital;
        provider.Notify();
        await Wait(() => tutor.State == AIConnectionState.SignedOut, "under a workspace policy, moving to another workspace ends the connection");
        await Reject(() => tutor.ConverseAsync("", Message("MARKER_OUTSIDE_WORKSPACE"), new(), true, null, (_, _) => Task.FromResult<JsonNode>(new JsonObject()),
            CancellationToken.None, guidanceOnly: true, recipient: recipient), "a question cannot go round the approved workspace");
        Check(tutor.Detail == ChatGPTTutor.WorkspaceSignInMessage && provider.Questions == 0, "StatsDirect asks for the approved workspace, and nothing was sent");
        provider.Set("login", AdaAtHospital);
        await tutor.SignInAsync();
        await Wait(() => tutor.LoginUrl == null && tutor.State == AIConnectionState.SignedOut, "a sign-in that ends in another workspace does not connect");
        Check(tutor.Detail == ChatGPTTutor.WorkspaceSignInMessage, "and says which workspace is needed");
        provider.Set("login", approved);
        await tutor.SignInAsync();
        await Wait(() => tutor.State == AIConnectionState.Connected, "signing in to the approved workspace connects");
        Check(tutor.Account.Recipient == recipient, "as the same account as before");
    }
}

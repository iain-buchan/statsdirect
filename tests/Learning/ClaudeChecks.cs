using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;

internal static partial class Program
{
    // Real tutor and Windows credential protection. The only Anthropic endpoint here is an in-memory handler.
    private sealed class ClaudeFixture(string name)
    {
        internal static readonly string Key = "sk-ant-api03-" + new string('X', 60);
        internal static readonly string Second = "sk-ant-api03-" + new string('Y', 60);
        internal readonly MockProvider ChatGPT = new(name);
        internal readonly List<string> Prompts = [];
        internal readonly List<Uri> Pages = [];
        internal readonly List<string> Models = [];
        // Every question's request as it was sent, to check the effort and the response limit.
        internal readonly List<JsonNode> Bodies = [];
        internal string ModelList = """
            {"data":[{"id":"claude-haiku-x","type":"model","display_name":"Claude Haiku X","line":"haiku"},
            {"id":"claude-sonnet-y","type":"model","display_name":"Claude Sonnet Y","line":"sonnet"}],"has_more":false}
            """;
        internal AIProviderPolicy Policy = new(null, null, null);
        internal AISecurityLevel Level = AISecurityLevel.Unrestricted;
        internal string Workspace;
        internal int Checks;
        internal bool FailCheck, BlockCheck, BlockAnswer, RejectReply;
        internal HttpStatusCode? CheckStatus;
        internal Action OnCheck;
        internal Action OnReply;
        internal string ReplyText { get; set; } = "Synthetic Claude reply.";
        // The next answer, when a check paces its stream itself.
        internal Streamed Next;
        internal ClaudeClient Client() => new(new ClaudeHttp(Handle));
        internal ChatGPTTutor Start() => new(Environment.GetEnvironmentVariable("STATSDIRECT_TEST_NODE"),
            ChatGPT.Storage, Path.Combine(AppContext.BaseDirectory, "Tutor"),
            Path.Combine(AppContext.BaseDirectory, "mock-server.mjs"), "--accounts", Path.GetDirectoryName(ChatGPT.Trace))
        {
            ReadSecurityLevel = () => Level, ReadWorkspaceId = () => Workspace, ReadProviderPolicy = () => Policy,
            CopilotFactory = (_, _, _) => throw new Exception("Unexpected Microsoft connection"),
            ClaudeFactory = Client
        };

        private async Task<HttpResponseMessage> Handle(HttpRequestMessage request, CancellationToken token)
        {
            string key = request.Headers.Authorization?.Parameter;
            static HttpResponseMessage Response(string body, HttpStatusCode status = HttpStatusCode.OK) =>
                new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            await Task.Yield();
            if (request.Method == HttpMethod.Get && request.RequestUri.AbsolutePath == "/v1/models" && request.Content == null)
            {
                Checks++;
                OnCheck?.Invoke();
                if (BlockCheck) await Task.Delay(TimeSpan.FromSeconds(20), token);
                if (FailCheck) throw new HttpRequestException("PRIVATE_NETWORK_DIAGNOSTIC");
                if (CheckStatus is { } refused) return Response("INVALID_SECRET_MESSAGE", refused);
                if (key != Key && key != Second) return Response("INVALID_SECRET_MESSAGE", HttpStatusCode.Unauthorized);
                return Response(ModelList);
            }
            if (request.Method != HttpMethod.Post || request.RequestUri.AbsolutePath != "/v1/messages" || key != Key && key != Second)
                throw new Exception("Unexpected request");
            var body = JsonNode.Parse(await request.Content.ReadAsStringAsync(token));
            Models.Add(body.S("model"));
            Bodies.Add(body);
            Prompts.Add(body.A("messages").Single().S("content"));
            OnReply?.Invoke();
            if (BlockAnswer) await Task.Delay(TimeSpan.FromSeconds(20), token);
            if (RejectReply) return Response("INVALID_SECRET_MESSAGE", HttpStatusCode.Unauthorized);
            if (Next is { } next) { Next = null; return next.Serve(null, Prompts[^1]); }
            return EventStream(ClaudeEvents(ReplyText));
        }
    }

    private static async Task TestClaude(frmMain main)
    {
        try
        {
            await TestClaudeOptions(main);
            await TestClaudeEffort(main);
            await TestClaudePolicies(main);
            await TestClaudeSwitch(main);
            await TestClaudeConcurrentChanges(main);
            await TestClaudePanes(main);
            await TestLocalAnswers(main, AIProvider.Claude);
            await TestSnapshotReports(main, AIProvider.Claude);
        }
        finally { typeof(frmMain).GetField("learning", Members)!.SetValue(main, null); }
    }

    private static async Task TestClaudeOptions(frmMain main)
    {
        var fixture = new ClaudeFixture("claude-options");
        LearningService Start() => UseService(main, "Claude options Learning", fixture.Start(), fixture.Pages);
        string recipient;
        using (var service = Start())
        {
            var tutor = service.Tutor;
            var options = InAIOptions(async form =>
            {
                var provider = Part<ComboBox>(form, "aiProvider");
                var primary = Part<Button>(form, "aiPrimary");
                var secondary = Part<Button>(form, "aiSecondary");
                string Label(Button button) => button.Text.Replace("&", "");
                await Wait(() => tutor.Checked && provider.Enabled, "AI Options ready for a provider choice");
                provider.SelectedIndex = provider.FindStringExact("Claude (API key)");
                await Wait(() => tutor.IsClaude && primary.Enabled && Label(primary) == "Set up Claude…", "Claude offers the guided setup");
                Check(!secondary.Visible && !tutor.HasClaudeKey && fixture.Checks == 0 && !tutor.Connected
                    && Part<Label>(form, "aiGuidance").Text.Contains("separately"), "unconfigured Claude explains billing without making any API request");
                async Task SetUp(Func<frmClaudeSetup, Task> use)
                {
                    var setup = InDialog(use);
                    primary.PerformClick();
                    await setup;
                }
                await SetUp(async dialog =>
                {
                    var input = Part<TextBox>(dialog, "aiClaudeKey");
                    var verify = Part<Button>(dialog, "aiClaudeConnect");
                    var status = Part<Label>(dialog, "aiClaudeStatus");
                    var console = Part<Button>(dialog, "aiClaudeConsole");
                    string copied = "";
                    int clipboardReads = 0;
                    dialog.ReadClipboard = () => { clipboardReads++; return copied; };
                    Check(dialog.ActiveControl == console, "the guide opens with the keyboard on its first step");
                    Check(input.UseSystemPasswordChar && input.TextLength == 0 && Label(verify) == "Paste key and connect" && verify.Enabled,
                        "the API key field is empty and masked, and one button pastes and connects");
                    Check(dialog.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Label>().Any(label =>
                        label.Text.Contains("Somewhere else") && label.Text.Contains("Continue with an API key")
                        && label.Text.StartsWith("1. ")), "the first step says what to choose when Claude Console asks where the key is used");
                    void Capture(string name)
                    {
                        if (Environment.GetEnvironmentVariable("STATSDIRECT_LEARNING_ARTIFACTS") is not { Length: > 0 } folder) return;
                        Directory.CreateDirectory(folder);
                        using var image = new Bitmap(dialog.Width, dialog.Height);
                        dialog.DrawToBitmap(image, new Rectangle(Point.Empty, dialog.Size));
                        image.Save(Path.Combine(folder, name + ".png"));
                    }
                    Capture("claude-setup");
                    ((IButtonControl)Part<LinkLabel>(dialog, "aiClaudeCredits")).PerformClick();
                    console.PerformClick();
                    Check(verify.Focused, "after the browser opens, the next step has the keyboard");
                    Check(fixture.Pages.Count == 2 && fixture.Pages[0].Host == "support.claude.com"
                        && fixture.Pages[1].AbsoluteUri == "https://platform.claude.com/keys/api-keys", "the guide opens only the official credits and API key pages");
                    foreach (string other in new[] { "", "Patient notes copied earlier" })
                    {
                        copied = other;
                        verify.PerformClick();
                        Check(status.Text.StartsWith("No Claude API key has been copied.") && input.TextLength == 0 && verify.Enabled && fixture.Checks == 0,
                            "with no key copied, nothing is sent and the button stays ready");
                    }
                    Capture("claude-setup-no-key");
                    Check(dialog.ClientRectangle.Contains(dialog.RectangleToClient(verify.RectangleToScreen(verify.ClientRectangle))), "the message leaves Paste key and connect in view");
                    int readsBeforeManualEntry = clipboardReads;
                    copied = ClaudeFixture.Second;
                    input.Text = "   ";
                    Check(Label(verify) == "Connect", "spaces in the masked box still mean manual entry");
                    verify.PerformClick();
                    Check(clipboardReads == readsBeforeManualEntry && fixture.Checks == 0 && !tutor.HasClaudeKey
                        && input.TextLength == 0 && !input.CanUndo && status.Visible && status.Text.Contains("only spaces")
                        && Label(verify) == "Paste key and connect" && verify.Enabled,
                        "manual spaces never read or verify a copied Claude key and leave an explicit paste action");
                    input.Text = "sk-ant-admin01-" + new string('A', 48);
                    Check(Label(verify) == "Connect" && !status.Visible, "a key in the box is connected without reading the clipboard");
                    verify.PerformClick();
                    await Wait(() => !input.ReadOnly && input.TextLength == 0 && fixture.Checks == 0 && status.Text.Contains("developer"),
                        "an administrator key is rejected locally and removed from the box");
                    input.Text = "sk-ant-api03-" + new string('Z', 60);
                    verify.PerformClick();
                    await Wait(() => !input.ReadOnly && input.TextLength == 0 && !input.CanUndo && status.Text.Contains("did not accept"),
                        "a rejected key cannot be recovered through Undo and raw server text stays out of the dialog");
                    Check(!tutor.HasClaudeKey && !tutor.Connected && fixture.Prompts.Count == 0, "a refused key was never saved or used for a question");
                    Check(Label(verify) == "Paste key and connect" && verify.Enabled && verify.Focused && console.Enabled, "after a refused key both steps are ready again"
                        + $" ({Label(verify)}; enabled {verify.Enabled}, {console.Enabled}; keyboard in {dialog.ActiveControl?.Name}, focused {verify.Focused}, window active {Form.ActiveForm == dialog})");
                    copied = " " + ClaudeFixture.Key + "\r\n";
                    verify.PerformClick();
                    Check(clipboardReads == readsBeforeManualEntry + 1, "only the explicit paste action reads the clipboard, once");
                    await Wait(() => tutor.Connected, "one click pastes the copied key, verifies it with just the model list and connects Claude");
                });
                var model = Part<Button>(form, "aiModel");
                Check(tutor.HasClaudeKey && tutor.ProviderName == "Claude" && tutor.ProviderId == "claude"
                    && Part<Label>(form, "aiAccount").Text == "Key verified" && tutor.Email == null
                    && Label(primary) == "Change API key…" && Label(secondary) == "Remove key"
                    && !Part<Button>(form, "aiAdvanced").Visible && !Part<Label>(form, "aiAllowance").Visible,
                    "AI Options shows verified key controls without claiming to know an account or ChatGPT allowance");
                Check(model.Visible && model.Text == "Claude Sonnet Y" && tutor.Models.Count == 2 && fixture.Prompts.Count == 0,
                    "the catalogued Sonnet model is initially selected without sending data");
                model.PerformClick();
                var menu = (ContextMenuStrip)Field(form, "modelList");
                var haiku = menu.Items.OfType<ToolStripMenuItem>().Single(m => m.Text == "Claude Haiku X");
                haiku.PerformClick();
                menu.Close();
                Check(model.Text == "Claude Haiku X", "the model menu updates the selected Claude model");
                fixture.BlockCheck = true;
                await SetUp(async dialog =>
                {
                    var input = Part<TextBox>(dialog, "aiClaudeKey");
                    Check(input.TextLength == 0, "Change API key never reveals the saved key");
                    input.Text = ClaudeFixture.Second;
                    Part<Button>(dialog, "aiClaudeConnect").PerformClick();
                    await Wait(() => fixture.Checks == 3 && Part<ProgressBar>(dialog, "aiClaudeProgress").Visible,
                        "checking the replacement shows progress");
                    Part<Button>(dialog, "aiClaudeCancel").PerformClick();
                });
                fixture.BlockCheck = false;
                Check(tutor.Connected && new ClaudeKeyStore(fixture.ChatGPT.Storage).Load() == ClaudeFixture.Key,
                    "cancelling key replacement keeps the working key");
            });
            service.ShowAIOptions(main);
            await options;
            recipient = tutor.Account.Recipient;
            Check(!fixture.ChatGPT.Kept.Contains(ClaudeFixture.Key) && !service.Settings().ToJsonString().Contains(ClaudeFixture.Key),
                "the settings, local files and connection history have no clear API key");
        }

        int launches = fixture.ChatGPT.Launches;
        using (var service = Start())
        {
            var tutor = service.Tutor;
            await service.CheckConnectionAsync();
            Check(tutor.IsClaude && tutor.Account?.Recipient == recipient && tutor.Choice?.Id == "claude-haiku-x"
                && fixture.Prompts.Count == 0 && fixture.ChatGPT.Launches == launches, "restart verifies the saved key and restores its own model without a ChatGPT launch");
            var answer = await AskAs(tutor, recipient, "Synthetic question");
            Check(answer.Text == "Synthetic Claude reply." && fixture.Models.Single() == "claude-haiku-x", "a question uses the model chosen before restart");
            int before = fixture.Checks;
            await Reject(() => tutor.ConnectClaudeAsync("sk-ant-api03-" + new string('Z', 60), CancellationToken.None), "failed replacement is reported");
            Check(tutor.Account.Recipient == recipient && fixture.Checks == before + 1 && tutor.Choice?.Id == "claude-haiku-x",
                "failed key replacement keeps the verified recipient and model");
            var stale = tutor.Models.Last();
            await tutor.ConnectClaudeAsync(ClaudeFixture.Second, CancellationToken.None);
            tutor.ChooseModel(stale);
            Check(tutor.Account.Recipient != recipient && tutor.Choice.Id == "claude-sonnet-y", "a second key cannot inherit the first key's pin or menu actions");
            await ExpectRecipientChanged(() => AskAs(tutor, recipient, "NEVER_SEND"), "old-recipient question rejected after key replacement");
            fixture.RejectReply = true;
            await Reject(() => AskAs(tutor, tutor.Account.Recipient, "AUTH_REVOKED"), "revoked API key stops the answer");
            Check(!tutor.Connected && tutor.HasClaudeKey && !tutor.Detail.Contains("INVALID_SECRET_MESSAGE") && fixture.Prompts.Count == 2,
                "a revoked key disconnects without retries or fallback");
        }
        fixture.FailCheck = true;
        using (var service = Start())
        {
            await service.CheckConnectionAsync();
            Check(service.Tutor.State == AIConnectionState.Offline && service.Tutor.HasClaudeKey, "temporary offline state keeps a saved key available to retry");
            fixture.FailCheck = false;
            foreach (var (status, retry) in new[] { (HttpStatusCode.TooManyRequests, true), (HttpStatusCode.InternalServerError, true),
                ((HttpStatusCode)529, true), (HttpStatusCode.Unauthorized, false), (HttpStatusCode.Forbidden, false) })
            {
                fixture.CheckStatus = status;
                await service.CheckConnectionAsync();
                string account = null, first = null, message = null;
                var options = InAIOptions(form =>
                {
                    account = Part<Control>(form, "aiAccount").Text;
                    first = Part<Button>(form, "aiPrimary").Text;
                    message = service.Tutor.Detail;
                    return Task.CompletedTask;
                });
                service.ShowAIOptions(main);
                await options;
                Check(service.Tutor.HasClaudeKey && !message.Contains("INVALID_SECRET_MESSAGE") && (retry
                        ? service.Tutor.State == AIConnectionState.Offline && account == "Unable to connect" && first == "&Retry"
                        : service.Tutor.State != AIConnectionState.Offline && account == "Key not verified" && first == "&Change API key…"),
                    $"a saved key answered with HTTP {(int)status} offers {(retry ? "Retry" : "a change of key")} in AI Options ({account}; {first})");
            }
            fixture.CheckStatus = null;
            await service.CheckConnectionAsync();
            var dialog = InAIOptions(form =>
            {
                Part<Button>(form, "aiSecondary").PerformClick();
                return Task.CompletedTask;
            });
            service.ShowAIOptions(main);
            await dialog;
            Check(!service.Tutor.Connected && !service.Tutor.HasClaudeKey, "Remove key clears the local key and disconnects");
        }
        using (var service = Start())
        {
            await service.CheckConnectionAsync();
            Check(service.Tutor.IsClaude && !service.Tutor.Connected && fixture.ChatGPT.Launches == launches,
                "a restart after removal does not reconnect or fall back");
        }
    }

    private static async Task TestClaudePolicies(frmMain main)
    {
        var fixture = new ClaudeFixture("claude-managed") { Policy = new("Claude", null, null) };
        using (var service = UseService(main, "Managed Claude", fixture.Start(), fixture.Pages))
        {
            var tutor = service.Tutor;
            var locked = InAIOptions(async form =>
            {
                await Wait(() => tutor.Checked && tutor.ProviderLocked, "the managed Claude profile is checked");
                var combo = Part<ComboBox>(form, "aiProvider");
                Check(!combo.Enabled && combo.Text == "Claude (API key)" && Part<Label>(form, "aiRestriction").Text.Contains("requires Claude")
                    && Part<Button>(form, "aiPrimary").Enabled, "an administrator can require Claude and leave key setup available");
            });
            service.ShowAIOptions(main);
            await locked;
            await Reject(() => service.ChangeProviderAsync(AIProvider.MicrosoftCopilot), "a managed Claude profile blocks switching to Copilot");
            await Reject(() => service.ChangeProviderAsync(AIProvider.ChatGPT), "a managed Claude profile blocks switching to ChatGPT");
            fixture.OnCheck = () => fixture.Level = AISecurityLevel.AIRestricted;
            await Reject(() => tutor.ConnectClaudeAsync(ClaudeFixture.Key, CancellationToken.None), "a policy change during validation blocks saving the key");
            Check(!tutor.Connected && !tutor.HasClaudeKey, "blocked validation leaves no key");
            fixture.OnCheck = null;
            fixture.Level = AISecurityLevel.Unrestricted;
            await tutor.ConnectClaudeAsync(ClaudeFixture.Key, CancellationToken.None);
            Check(AIConnectionText.SendHelp(AIConnectionState.SignedOut, null, AIProvider.ChatGPT, managed: true) == "Sign in to use AI. Your draft is kept."
                && AIConnectionText.SendHelp(AIConnectionState.SignedOut, null).StartsWith("Choose an AI provider"), "a fixed provider is not described as a choice");
            fixture.Policy = new("ChatGPT", null, null);
            await Reject(() => AskAs(tutor, tutor.Account.Recipient, "NEVER_DELIVER"), "a provider restriction changed after setup blocks Send");
        }
        int baseline = fixture.Checks;
        fixture.Policy = new("Claude", null, null);
        fixture.Level = AISecurityLevel.DataSharingRestricted;
        fixture.Workspace = TrustWorkspace;
        using (var tutor = fixture.Start())
        {
            Check(tutor.Disabled && tutor.ProviderRestriction == AIProviderPolicy.Conflict, "a required ChatGPT workspace cannot be used to send to Claude");
            await Reject(() => tutor.RefreshAccountAsync(), "conflicting policy blocks verification of the saved key");
        }
        fixture.Workspace = null;
        fixture.Level = AISecurityLevel.AIRestricted;
        using (var tutor = fixture.Start())
        {
            await Reject(() => tutor.ConnectClaudeAsync(ClaudeFixture.Key, CancellationToken.None), "level 3 also blocks manual key verification");
            Check(tutor.Disabled && fixture.Checks == baseline && fixture.Prompts.Count == 0 && fixture.ChatGPT.Launches == 0, "blocked Claude settings send nothing to any provider");
        }
    }

    private static async Task TestClaudeSwitch(frmMain main)
    {
        var endpoint = new ClaudeFixture("claude-switch-wire");
        var fixture = new CopilotFixture("claude-switch") { Saved = true, ClaudeEndpoint = endpoint.Client };
        fixture.ChatGPT.Saved = Ada;
        LearningService Open() => UseService(main, "Claude provider switch", fixture.Start(), fixture.Pages);
        string recipient;
        using (var service = Open())
        {
            var tutor = service.Tutor;
            await service.CheckConnectionAsync();
            string first = tutor.Account.Recipient;
            await service.ChangeProviderAsync(AIProvider.MicrosoftCopilot);
            string microsoft = tutor.Account.Recipient;
            service.Sharing.Approve(["previous"]);
            await service.ChangeProviderAsync(AIProvider.Claude);
            Check(!service.Sharing.Accepts(["previous"]) && !tutor.Connected, "switching from Copilot to Claude withdraws the workbook grant before setup");
            await tutor.ConnectClaudeAsync(ClaudeFixture.Key, CancellationToken.None);
            recipient = tutor.Account.Recipient;
            Check(new[] { first, microsoft, recipient }.Distinct().Count() == 3, "all three providers have isolated recipients");
            await ExpectRecipientChanged(() => AskAs(tutor, microsoft, "OLD_COPILOT"), "an earlier Copilot turn cannot go to Claude");
            service.Sharing.Approve(["claude-workbook"]);
            await service.ChangeProviderAsync(AIProvider.ChatGPT);
            Check(tutor.IsChatGPT && tutor.Account.Recipient == first && !service.Sharing.Accepts(["claude-workbook"]),
                "switching from Claude to ChatGPT restores the saved account without its predecessor's permissions");
            await ExpectRecipientChanged(() => AskAs(tutor, recipient, "OLD_CLAUDE"), "an earlier Claude turn cannot go to ChatGPT");
            await service.ChangeProviderAsync(AIProvider.Claude);
            Check(tutor.Account.Recipient == recipient, "switching back verifies the saved Claude connection");
        }
        int before = endpoint.Checks;
        fixture.Policy = new("MicrosoftCopilot", "11111111-2222-4333-8444-555555555555", "66666666-7777-4888-8999-aaaaaaaaaaaa");
        using (var service = Open())
        {
            await service.CheckConnectionAsync();
            await Reject(() => service.ChangeProviderAsync(AIProvider.Claude), "Copilot-only enforcement blocks Claude selection");
            Check(service.Tutor.IsCopilot && service.Tutor.Connected && endpoint.Checks == before
                && endpoint.Prompts.Count == 0 && fixture.ChatGPT.Questions == 0 && fixture.Prompts.Count == 0,
                "Copilot-only start ignores the saved Claude credential and contacts no other provider");
        }
        fixture.Policy = new(null, null, null);
        using (var service = Open())
        {
            await service.CheckConnectionAsync();
            Check(service.Tutor.IsClaude && service.Tutor.Account?.Recipient == recipient && endpoint.Checks == before + 1,
                "removing the IT lock restores the user's own Claude choice and rechecks the saved key");
        }
    }

    private static async Task TestClaudeConcurrentChanges(frmMain main)
    {
        var fixture = new ClaudeFixture("claude-concurrent") { Policy = new("Claude", null, null) };
        using var service = UseService(main, "Claude concurrent", fixture.Start(), fixture.Pages);
        var tutor = service.Tutor;
        var otherWindow = new ClaudeKeyStore(fixture.ChatGPT.Storage);
        await tutor.ConnectClaudeAsync(ClaudeFixture.Key, CancellationToken.None);
        fixture.OnCheck = () => otherWindow.Remove();
        await Reject(() => tutor.ConnectClaudeAsync(ClaudeFixture.Second, CancellationToken.None),
            "a pending replacement cannot resurrect a key after removal elsewhere");
        Check(!otherWindow.Exists && !tutor.Connected && service.Recipient == null, "the removed connection is retired immediately");
        fixture.OnCheck = null;
        await tutor.ConnectClaudeAsync(ClaudeFixture.Key, CancellationToken.None);
        string first = tutor.Account.Recipient;
        string stale = otherWindow.Version();
        fixture.OnCheck = () => otherWindow.Save(ClaudeFixture.Second);
        await Reject(() => tutor.ConnectClaudeAsync(ClaudeFixture.Key, CancellationToken.None),
            "a pending verification cannot overwrite a later replacement in another window");
        await Reject(() => Task.Run(() => otherWindow.Save(ClaudeFixture.Key, stale)), "a stale write fails inside the credential lock");
        await Reject(() => Task.Run(() => otherWindow.Remove(stale)), "a stale removal fails inside the credential lock");
        Check(otherWindow.Load() == ClaudeFixture.Second && !tutor.Connected, "the newer credential remains intact");
        fixture.OnCheck = null;
        await service.CheckConnectionAsync();
        Check(tutor.Account.Recipient != first, "reconnecting verifies the newer recipient");
        service.Sharing.Approve(["previous"]);
        fixture.OnReply = () => otherWindow.Remove();
        await ExpectRecipientChanged(() => AskAs(tutor, tutor.Account.Recipient, "synthetic late response"),
            "external removal during a pending reply discards the late answer");
        Check(!tutor.Connected && service.Recipient == null && !service.Sharing.Accepts(["previous"]),
            "the retired account and its approvals are cleared before the next question");
        fixture.OnReply = null;
        otherWindow.Save(ClaudeFixture.Key);
        fixture.FailCheck = true;
        await service.CheckConnectionAsync();
        Check(tutor.HasClaudeKey && !tutor.Connected && tutor.State == AIConnectionState.Offline,
            "an offline key can be managed without an active account");
        otherWindow.Save(ClaudeFixture.Second);
        await Reject(tutor.SignOutAsync, "Remove on an offline key cannot delete a newer credential");
        Check(otherWindow.Load() == ClaudeFixture.Second, "a saved replacement survives stale offline removal");
        fixture.FailCheck = false;
        await service.CheckConnectionAsync();
        fixture.RejectReply = true;
        await Reject(() => AskAs(tutor, tutor.Account.Recipient, "REVOKED_TEST"), "the server rejects this connection");
        otherWindow.Save(ClaudeFixture.Key);
        await Reject(() => tutor.ConnectClaudeAsync(ClaudeFixture.Second, CancellationToken.None),
            "Change after a revoked key cannot overwrite a newer credential");
        Check(otherWindow.Load() == ClaudeFixture.Key, "the newer working credential is still saved");
        File.WriteAllBytes(Path.Combine(fixture.ChatGPT.Storage, "claude-key.bin"), [3, 2, 1]);
        await service.CheckConnectionAsync();
        Check(!tutor.Connected && tutor.HasClaudeKey, "a damaged file is available for deliberate removal");
        await tutor.SignOutAsync();
        Check(!otherWindow.Exists, "an unchanged damaged key is removable");
    }

    private static void TestLearningProviderReplay(LearningService service)
    {
        var transcript = service.State.A("conversation");
        var contexts = (JsonObject)Field(service, "rContexts");
        const string lesson = "synthetic-provider-test";
        string fence = new string((char)96, 3);
        foreach (var (id, recipient) in new[] { ("first", "a"), ("next", "a"), ("other", "b"), ("back", "a") })
        {
            transcript.Add(new JsonObject { ["lessonId"] = lesson, ["id"] = id + "-user", ["role"] = "user", ["recipient"] = recipient, ["text"] = "Example" });
            transcript.Add(new JsonObject { ["lessonId"] = lesson, ["id"] = id, ["role"] = "assistant", ["recipient"] = recipient,
                ["text"] = fence + "r\n" + id + "_code <- 2\n" + fence });
            contexts[id] = new JsonObject { ["userMessageID"] = id + "-user", ["rSource"] = id + "_source <- 1", ["rData"] = id + "_value <- 3" };
        }
        string earlier = service.LearningRScript("next", lesson, 0);
        string other = service.LearningRScript("other", lesson, 0);
        string back = service.LearningRScript("back", lesson, 0);
        foreach (string part in new[] { "_code", "_source", "_value" })
        {
            Check(earlier.Contains("first" + part) && earlier.Contains("next" + part) && !earlier.Contains("other" + part),
                "opening an older Learning reply keeps its own earlier context " + part);
            Check(other.Contains("other" + part) && !other.Contains("first" + part) && !other.Contains("next" + part)
                && back.Contains("back" + part) && !back.Contains("first" + part) && !back.Contains("other" + part),
                "Learning Open in R separates consecutive recipients even on switching back " + part);
        }
    }

    private static async Task TestClaudePanes(frmMain main)
    {
        var fixture = new ClaudeFixture("claude-panes");
        using var service = UseService(main, "Claude panes", fixture.Start(), fixture.Pages);
        var tutor = service.Tutor;
        await service.ChangeProviderAsync(AIProvider.Claude);
        await tutor.ConnectClaudeAsync(ClaudeFixture.Key, CancellationToken.None);
        var grid = (frmSpreadsheetGear)main.CreateGrid("PRIVATE_CELL_BOOK");
        grid.LoadLearningExample(new JsonArray(new JsonObject { ["title"] = "PRIVATE_CELL_HEADING", ["values"] = new JsonArray(312123, 480147, 550119) }));
        var view = (WorkbookView)Field(grid, "workbookView");
        WithWorksheet(view, sheet => { sheet.Name = "PRIVATE_CELL_SHEET"; view.RangeSelection = sheet.Cells["A2:A3"]; return true; });
        var script = service.OpenScript("private_r_value <- 420133\n", "Synthetic script", false);
        var report = (frmReportWebView)main.CreateReport();
        try
        {
            await report.LearningReport.Ready.WaitAsync(TimeSpan.FromSeconds(40));
            await report.LearningReport.AppendAsync("<p>PRIVATE_ANALYSIS_1183</p>", "Synthetic result", "TUnpaired", 0);
            service.Show(false);
            var learning = service.View;
            await learning.Ready.Task.WaitAsync(TimeSpan.FromSeconds(40));
            await JS(learning, "document.querySelector('[data-lesson=precision]').click()");
            learning.SourceId = "__none__";
            await LearningAsk(service, learning, "FIRST_KEY learning question");
            Check(JsonNode.Parse(fixture.Prompts.Single()).S("pane") == "Learning"
                && !fixture.Prompts[0].Contains("PRIVATE_") && !fixture.Prompts[0].Contains("private_r_value")
                && service.State.A("conversation").Last().S("text") == "Synthetic Claude reply.", "Learning sends the lesson with no unapproved documents");

            service.ConfirmSharing = _ => LearningService.SharingDecision.Share;
            learning.SourceId = script.Id();
            fixture.ReplyText = "The script contains private_r_value.";
            await LearningAsk(service, learning, "FIRST_KEY tutor reads the script");
            Check(fixture.Prompts.Last().Contains("private_r_value"), "Learning receives the confirmed script");
            fixture.ReplyText = "Synthetic Claude reply.";
            await LearningAsk(service, learning, "Explain the script answer.");
            Check(JsonNode.Parse(fixture.Prompts.Last()).A("conversation").Any(m => m.S("text").Contains("private_r_value")),
                "the tutor retains follow-up context while the same script is approved");
            learning.SourceId = "__none__";
            await LearningAsk(service, learning, "Explain a median in one sentence.");
            Check(!fixture.Prompts.Last().Contains("private_r_value") && !fixture.Prompts.Last().Contains("tutor reads the script"),
                "Lessons only excludes messages quoting the previously approved script");
            await LearningAsk(service, learning, "Continue the median explanation.");
            Check(!fixture.Prompts.Last().Contains("private_r_value") && fixture.Prompts.Last().Contains("Explain a median"),
                "the tutor can follow up in Lessons only without bringing the withdrawn history back");

            service.ShowScriptAI(script);
            var pane = (ScriptAIPane)Field(service, "ai");
            async Task<JsonNode> Ask(string text, string surface)
            {
                int before = fixture.Prompts.Count;
                pane.Composer.Text = text;
                await pane.SendAsync();
                await pane.Transcript.SettledAsync();
                Check(fixture.Prompts.Count == before + 1 && fixture.Prompts.Last().Contains(text)
                    && JsonNode.Parse(fixture.Prompts.Last()).S("pane") == surface
                    && (await pane.Transcript.TextAsync()).Contains(fixture.ReplyText), "one Claude reply in " + surface + " for " + text);
                return JsonNode.Parse(fixture.Prompts.Last());
            }
            async Task CheckDocumentHistory(string surface, string marker, string excluded)
            {
                pane.ShareScript.Checked = true;
                pane.ShareWorkbook.Checked = false;
                pane.Acknowledge.Checked = true;
                string first = "FIRST_KEY " + surface + " question";
                string quoted = surface == "Script" ? "The script assigns 420133." : "The report displays result 1183.";
                fixture.ReplyText = quoted;
                var shared = await Ask(first, surface);
                Check(shared.S("referenceContext").Contains(marker) && !fixture.Prompts.Last().Contains(excluded),
                    surface + " AI sends the approved document alone");
                fixture.ReplyText = "Synthetic Claude reply.";
                var history = (await Ask("Explain that answer.", surface)).A("conversation");
                Check(history.Any(row => row.S("role") == "user" && row.S("text") == first)
                    && history.Any(row => row.S("role") == "assistant" && row.S("text") == quoted),
                    surface + " AI preserves the question and quoted answer while sharing stays unchanged");

                pane.ShareScript.Checked = false;
                var unshared = await Ask("What is a quantile?", surface);
                Check(!fixture.Prompts.Last().Contains(marker) && !fixture.Prompts.Last().Contains(first) && !fixture.Prompts.Last().Contains(quoted)
                    && unshared["selectedData"] == null && unshared["approvedReportResults"] == null,
                    surface + " AI excludes both the dropped document and the conversation quoting it");
            }
            await CheckDocumentHistory("Script", "private_r_value", "PRIVATE_CELL_");

            pane.ShareScript.Checked = true;
            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            fixture.ReplyText = "The selected value is 312123.";
            var combined = await Ask("FIRST_KEY combined workbook and script", "Script");
            Check(combined["selectedData"] != null && combined.S("referenceContext").Contains("private_r_value")
                && fixture.Prompts.Last().Contains("312123"), "Script AI receives both approved sources before the workbook is removed");
            fixture.ReplyText = "Synthetic Claude reply.";
            pane.ShareWorkbook.Checked = false;
            pane.Acknowledge.Checked = true;
            var scriptOnly = await Ask("Explain the script alone.", "Script");
            Check(scriptOnly.S("referenceContext").Contains("private_r_value") && scriptOnly["selectedData"] == null
                && !fixture.Prompts.Last().Contains("312123") && !fixture.Prompts.Last().Contains("FIRST_KEY combined"),
                "retaining the script excludes the dropped workbook and its quoted value");
            EnsureWorksheetMethodMenus(main);
            Check(!fixture.Bodies.Last().S("system").Contains(ChatGPTTutor.MethodListHeading, StringComparison.Ordinal),
                "a Script AI question carries no list of StatsDirect's methods");
            service.ShowReportAI(report);
            await CheckDocumentHistory("Report", "PRIVATE_ANALYSIS_1183", "private_r_value");

            pane = await OpenWorksheetAssistant(main, service, grid);
            Check(pane.Send.AccessibleDescription == "Send to Claude using the saved API key." && pane.ShareWorkbook.Text.Contains("Claude"),
                "the worksheet names Claude without inventing an account");
            pane.ShareWorkbook.Checked = false;
            await Ask("FIRST_KEY general question", "Worksheet");
            Check(!fixture.Prompts.Last().Contains("PRIVATE_CELL_") && !fixture.Prompts.Last().Contains("312123"),
                "an unshared worksheet stays out of the request");
            Check(!fixture.Bodies.Last().S("system").Contains(ChatGPTTutor.MethodListHeading, StringComparison.Ordinal)
                && fixture.Bodies.Last().S("system").StartsWith("Answer the last user question briefly", StringComparison.Ordinal)
                && fixture.Bodies.Last().S("system").Length < 1000 && !fixture.Bodies.Last().S("system").Contains("Microsoft", StringComparison.Ordinal),
                "a worksheet question to Claude that asks for no method goes with a few sentences, not the guidance and the list of menus");
            await Ask("FIRST_KEY Which StatsDirect method should I use?", "Worksheet");
            // Claude has no tool to look a method up: a worksheet question that asks for a method carries StatsDirect's own list, in the menus' words.
            string methodList = fixture.Bodies.Last().S("system");
            methodList = methodList[(methodList.IndexOf(ChatGPTTutor.MethodListHeading, StringComparison.Ordinal) + ChatGPTTutor.MethodListHeading.Length)..];
            Check(fixture.Bodies.Last().S("system").Contains(ChatGPTTutor.MethodListHeading + "\nAnalysis › ", StringComparison.Ordinal)
                && methodList.Contains("\nAnalysis › Analysis of Variance: One Way; Two Way; Replicate Two Way; Fully Nested; Latin Square; Crossover; Kruskal-Wallis; Friedman\n", StringComparison.Ordinal)
                && methodList.Contains("\nAnalysis › Parametric: Paired t; Single Sample t; Unpaired t; ", StringComparison.Ordinal)
                && methodList.Contains("Split Combined Groups", StringComparison.Ordinal) && methodList.Contains("\nGraphics: ", StringComparison.Ordinal)
                && !methodList.Contains("...", StringComparison.Ordinal) && !methodList.Contains("PRIVATE_", StringComparison.Ordinal) && methodList.Length is > 3000 and < 9000,
                "a worksheet method question to Claude carries the list of StatsDirect's methods by menu, and nothing of the user's is in it");
            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            var cells = await Ask("FIRST_KEY describe the selected values", "Worksheet");
            Check(new[] { "rowCoverage", "lastDataRow", "hasLaterRows", "blankRowsOmitted", "documentId", "rCode", "headerRow" }
                .All(field => cells["selectedData"][field] == null), "Claude receives no information on rows outside the selection or internal replay metadata");
            var column = cells["selectedData"].A("columns").Single();
            Check(column.S("title") == "PRIVATE_CELL_HEADING" && cells["selectedData"]["columnTitles"] == null && column.A("values").Select(v => v.GetValue<double>()).SequenceEqual([312123, 480147])
                && !fixture.Prompts.Last().Contains("550119") && !await LatestReplyOmitsWorksheetEvidence(pane),
                "Claude gets only approved selected rows and heading with a local receipt");
            int count = fixture.Prompts.Count;
            WithWorksheet(view, sheet => { sheet.Cells["A2"].EntireRow.Hidden = true; return true; });
            pane.Composer.Text = "HIDDEN_REFUSED";
            await pane.SendAsync();
            Check(fixture.Prompts.Count == count, "hidden values cannot go to Claude");
            Check(pane.StatusWarns && pane.StatusWarning.Contains("hidden cells"), "a Send that Claude was not sent says why in the warning style");
            WithWorksheet(view, sheet => { sheet.Cells["A2"].EntireRow.Hidden = false; return true; });
            Check(pane.Composer.Text == "HIDDEN_REFUSED", "Claude leaves the rejected question in the composer");
            await Ask("FIRST_KEY unrelated replacement", "Worksheet");
            Check(!pane.StatusWarns, "the warning goes when the next question is sent");
            Check(!fixture.Prompts.Last().Contains("HIDDEN_REFUSED") && fixture.Prompts.Last().Contains("FIRST_KEY describe"),
                "a failed Claude question stays out of future messages while earlier delivered questions remain");
            // A question that was sent and brought no answer is not sent, and paid for, a second time in front of the retry.
            fixture.Next = new Streamed(held: false) { Events = (_, _) => ClaudeSteps([], complete: false), Failure = new System.IO.IOException("PRIVATE_NETWORK_DETAIL") };
            int lost = fixture.Prompts.Count;
            pane.Composer.Text = "FIRST_KEY lost question";
            await pane.SendAsync();
            Check(fixture.Prompts.Count == lost + 1 && pane.Composer.Text == "FIRST_KEY lost question"
                && !(await pane.Transcript.TextAsync()).Contains("PRIVATE_NETWORK_DETAIL"),
                "a question whose reply from Claude was lost is put back in the box to send again");
            var retried = await Ask("FIRST_KEY lost question", "Worksheet");
            Check(retried.A("conversation").Count(m => m.S("text") == "FIRST_KEY lost question") == 1
                && !fixture.Prompts.Last().Contains("No reply was received") && fixture.Prompts.Last().Contains("FIRST_KEY describe"),
                "the question that Claude never answered goes once with the retry, not twice, and the earlier exchanges still go");
            // Claude is paid for by the token, and every question carries the earlier ones again: they get half the room.
            var longTalk = new JsonArray();
            for (int i = 0; i < 12; i++)
                longTalk.Add(new JsonObject { ["role"] = i % 2 == 0 ? "user" : "assistant", ["text"] = $"ROW_{i:00} " + new string('x', 6993) });
            longTalk.Add(new JsonObject { ["role"] = "user", ["text"] = "FIRST_KEY latest question" });
            await tutor.ConverseAsync("", longTalk, new JsonArray(), false, null, null, CancellationToken.None);
            var kept = JsonNode.Parse(fixture.Prompts.Last()).A("conversation");
            int room = kept.Sum(m => m.S("text").Length);
            Check(ChatGPTTutor.ClaudeHistoryLimit == 30_000 && kept[^1].S("text") == "FIRST_KEY latest question" && room == ChatGPTTutor.ClaudeHistoryLimit
                && kept[^2].S("text").StartsWith("ROW_11 ", StringComparison.Ordinal) && kept.Count == 6 && !fixture.Prompts.Last().Contains("ROW_06"),
                "Claude is sent the latest 30,000 characters of a long conversation, the question first, and no more");
            pane.ShareWorkbook.Checked = false;
            await Ask("FIRST_KEY Follow-up one", "Worksheet");
            var followUp = await Ask("FIRST_KEY Follow-up two", "Worksheet");
            Check(followUp.A("conversation").Count == 1 && !fixture.Prompts.Last().Contains("Follow-up one")
                && !fixture.Prompts.Last().Contains("PRIVATE_CELL_"),
                "the second unshared Claude follow-up contains only the current question");
            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;

            fixture.Level = AISecurityLevel.DataSharingRestricted;
            pane.UpdateConnection();
            var only = await Ask("LIMITED explain variance", "Worksheet");
            Check(!pane.ShareWorkbook.Enabled && pane.SharingOptions.Text.Contains("Claude") && only.A("conversation").Count == 1
                && only["selectedData"] == null && only["approvedReportResults"] == null
                && !fixture.Prompts.Last().Contains("FIRST_KEY") && !fixture.Prompts.Last().Contains("PRIVATE_CELL_"),
                "level 2 permits the new question alone with teaching material");
            fixture.Level = AISecurityLevel.Unrestricted;
            pane.UpdateConnection();
            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            string old = tutor.Account.Recipient;
            fixture.BlockAnswer = true;
            int beforeStop = fixture.Prompts.Count;
            pane.Composer.Text = "FIRST_KEY delayed";
            var waiting = pane.SendAsync();
            await Wait(() => fixture.Prompts.Count == beforeStop + 1, "a synthetic Claude reply is pending");
            await tutor.ConnectClaudeAsync(ClaudeFixture.Second, CancellationToken.None);
            await waiting.WaitAsync(TimeSpan.FromSeconds(5));
            fixture.BlockAnswer = false;
            Check(tutor.Account.Recipient != old && !pane.ShareWorkbook.Checked && !service.Sharing.Accepts([grid.Id()]),
                "changing the key stops an active reply and retires consent");
            await Ask("SECOND_KEY follow up", "Worksheet");
            Check(new[] { "FIRST_KEY", "LIMITED", "PRIVATE_", "312123", "480147", "420133", ClaudeFixture.Key, ClaudeFixture.Second }
                .All(word => !fixture.Prompts.Last().Contains(word)), "old questions, documents, credentials and values do not reach the new Claude key");
            service.Show(false);
            learning.SourceId = "__none__";
            await LearningAsk(service, learning, "SECOND_KEY learning question");
            Check(!fixture.Prompts.Last().Contains("FIRST_KEY") && !fixture.Prompts.Last().Contains("PRIVATE_"), "Learning history stays with its original key");
            Check(fixture.ChatGPT.Launches == 0 && fixture.Prompts.All(p => !p.Contains("statsdirect_workspace") && !p.Contains(ClaudeFixture.Key)
                && !p.Contains(ClaudeFixture.Second)), "Claude uses no ChatGPT component, credentials in messages or model-initiated local reads");
            TestLearningProviderReplay(service);
        }
        finally { CloseTestDocument(report); CloseTestDocument(script); CloseTestDocument(grid); }
    }
}

using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    // Both providers report Ada's address. Only the provider and its account identifiers distinguish the recipients.
    private sealed class CopilotFixture(string name)
    {
        internal readonly MockProvider ChatGPT = new(name);
        internal readonly List<string> Prompts = [];
        internal readonly List<Uri> Pages = [];
        internal const string OrganisationTenant = "11111111-2222-4333-8444-555555555555", OrganisationClient = "66666666-7777-4888-8999-aaaaaaaaaaaa";
        internal AIProviderPolicy Policy = new(null, OrganisationTenant, OrganisationClient);
        internal AISecurityLevel Level = AISecurityLevel.Unrestricted;
        internal string Workspace;
        internal Func<string, string> Answer;
        internal bool Saved;
        internal int Interactive, Silent, SignOuts;
        internal Action BeforeInteractiveSignInCompletes, BeforeSend;
        internal (string Tenant, string Client)? Registration;
        // The real connection over an in-memory service, when a check needs the real reading of a stream.
        internal Func<string, string, string, ICopilotClient> Connection;

        internal Func<object> RequestLimit = () => null;
        internal Func<ClaudeClient> ClaudeEndpoint = () => throw new Exception("Unexpected Claude connection");
        internal ChatGPTTutor Start() => new(Environment.GetEnvironmentVariable("STATSDIRECT_TEST_NODE"),
            ChatGPT.Storage, Path.Combine(AppContext.BaseDirectory, "Tutor"),
            Path.Combine(AppContext.BaseDirectory, "mock-server.mjs"), "--accounts", Path.GetDirectoryName(ChatGPT.Trace))
        {
            ReadSecurityLevel = () => Level,
            ReadWorkspaceId = () => Workspace,
            ReadProviderPolicy = () => Policy,
            ReadCopilotRequestLimit = RequestLimit,
            ClaudeFactory = ClaudeEndpoint,
            CopilotFactory = (tenant, client, storage) =>
            {
                Registration = (tenant, client);
                return Connection?.Invoke(tenant, client, storage) ?? new Client(this);
            }
        };

        // Only the fake's saved sign-in survives a restart. Each tutor gets a new client and must confirm the account.
        private sealed class Client(CopilotFixture fixture) : ICopilotClient
        {
            public string AccountId => fixture.Saved ? Ada.UserId : null;
            public string DisplayName => fixture.Saved ? Ada.Email : null;

            public async Task<bool> SignInAsync(bool interactive, bool switchAccount, CancellationToken token)
            {
                if (interactive) fixture.Interactive++; else fixture.Silent++;
                await Task.Yield();
                token.ThrowIfCancellationRequested();
                if (interactive)
                {
                    fixture.Saved = true;
                    fixture.BeforeInteractiveSignInCompletes?.Invoke();
                }
                return fixture.Saved;
            }

            public Task SignOutAsync()
            {
                fixture.SignOuts++;
                fixture.Saved = false;
                return Task.CompletedTask;
            }

            public Task<string> AskAsync(string prompt, CancellationToken token, Action checkBeforeSend, Action sent, Action<string> progress = null)
            {
                token.ThrowIfCancellationRequested();
                fixture.BeforeSend?.Invoke();
                checkBeforeSend();
                fixture.Prompts.Add(prompt);
                sent?.Invoke();
                return Task.FromResult(fixture.Answer?.Invoke(prompt) ?? "COPILOT_ONLY synthetic reply");
            }

            public void Dispose() { }
        }
    }

    private static async Task TestCopilot(frmMain main)
    {
        try
        {
            await TestCopilotOptions(main);
            await TestCopilotPolicy(main);
            await TestCopilotRequest(main);
            await TestCopilotWorksheet(main);
            await TestSnapshotReports(main, AIProvider.MicrosoftCopilot);
            TestEarlierProviderRCode();
            TestSplitBrackets();
        }
        finally { typeof(frmMain).GetField("learning", Members)!.SetValue(main, null); }
    }

    private static void TestSplitBrackets()
    {
        const string fence = "```", id = "ab0123456789abcdef0123456789abcd";
        static string Joined(string reply) => ConversationRScript.JoinSplitBrackets(reply);
        string wrapped = $"Text [\n[kept]\n\n{fence}r\ndat <- .statsdirect_data[\n  [\"{id}\"]\n]\nx <- dat[ [\"column_0\"]]\n{fence}\nAfter [ [kept]";
        string expected = $"Text [\n[kept]\n\n{fence}r\ndat <- .statsdirect_data[[\"{id}\"]\n]\nx <- dat[[\"column_0\"]]\n{fence}\nAfter [ [kept]";
        Check(Joined(wrapped) == expected && Joined(wrapped.Replace("\n", "\r\n")) == expected, "split opening brackets are joined in R code and nowhere else in the reply");
        var ids = ConversationRScript.ReferencedDatasets(ConversationRScript.Blocks(expected));
        Check(ids.UsesData && ids.Ids.SetEquals([id]), "a lookup whose closing brackets stay on two lines still names its own data");
        string list = $"1. Run this:\n\n   {fence}r\n   a <- x[\n     [1]\n   ][\n\n     [2]]\n   b <- 1\n   {fence}\n\n> {fence}r\n> y[\n>   ['k']]\n> {fence}";
        Check(ConversationRScript.Blocks(Joined(list)).SequenceEqual(["a <- x[[1]\n][[2]]\nb <- 1", "y[['k']]"]), "the same holds under a numbered step and in a quotation");
        foreach (string same in new[] { null, "", "No code.", $"{fence}r\nx[c(1, 2)][1]\ny <- \"[\n [\" # [ [\nz <- x[[1]]\n{fence}", $"{fence}python\na = [\n  [1]\n]\n{fence}", $"{fence}r\nx[\n [1]]" })
            Check(Joined(same) == same, "valid R, strings, comments, other languages and unfinished blocks are left alone");
    }

    private static void TestEarlierProviderRCode()
    {
        string fence = new string((char)96, 3);
        var turns = new JsonArray(
            new JsonObject { ["role"] = "assistant", [ChatGPTTutor.EarlierAccount] = true, ["rSource"] = "OLD_SOURCE",
                ["rData"] = "OLD_VALUES", ["text"] = fence + "r\nOLD_CODE\n" + fence },
            new JsonObject { ["role"] = "assistant", ["rData"] = "NEW_VALUES", ["text"] = fence + "r\nNEW_CODE\n" + fence });
        foreach (var code in new[] { ConversationRScript.Build(turns, 1), ConversationRScript.BuildForCurrentSession(turns, 1) })
            Check(code.Contains("NEW_VALUES") && code.Contains("NEW_CODE") && !code.Contains("OLD_"),
                "an R action on a new provider's reply cannot include code, source or values from the previous one");
        Check(ConversationRScript.Build(turns, 0).Contains("OLD_CODE"), "an earlier reply can still be reviewed explicitly");
    }

    private static async Task TestCopilotOptions(frmMain main)
    {
        var fixture = new CopilotFixture("copilot-options");
        LearningService Start() => UseService(main, "Copilot options Learning", fixture.Start(), fixture.Pages);
        string recipient;
        using (var service = Start())
        {
            var tutor = service.Tutor;
            var options = InAIOptions(async form =>
            {
                var combo = Part<ComboBox>(form, "aiProvider");
                var signIn = Part<Button>(form, "aiPrimary");
                await Wait(() => tutor.Checked && combo.Enabled, "AI Options checks the initial ChatGPT connection before a provider change");
                Check(combo.DropDownStyle == ComboBoxStyle.DropDownList && combo.Text == "ChatGPT"
                    && combo.Items.Count == 4 && !tutor.ProviderLocked, "AI Options offers a choice of four providers");
                combo.SelectedIndex = combo.FindStringExact("Microsoft Copilot (work or school)");
                Check(combo.Text == "Microsoft Copilot (work or school)", "the provider picker identifies the work or school account requirement");
                await Wait(() => tutor.IsCopilot && tutor.State == AIConnectionState.SignedOut && signIn.Enabled
                    && signIn.Text.Replace("&", "") == "Sign in to Microsoft Copilot…", "choosing Copilot offers its own sign-in");
                Check(fixture.Interactive == 0, "choosing a provider does not start an interactive sign-in");
                signIn.PerformClick();
                await Wait(() => tutor.Connected && Part<Label>(form, "aiAccount").Text == Ada.Email, "Copilot confirms Ada's account");
                string guidance = Part<Label>(form, "aiGuidance").Text;
                Check(tutor.ProviderName == "Microsoft Copilot" && Part<Label>(form, "aiConnection").Text == "Connected to Microsoft Copilot as ada@example.invalid."
                    && guidance.Contains("Microsoft 365") && !guidance.Contains("ChatGPT"), "the advice and connection description name the selected service");
                Check(!Part<Button>(form, "aiModel").Visible && !Part<Label>(form, "aiAllowance").Visible
                    && !Part<Button>(form, "aiAdvanced").Visible && !Part<Button>(form, "aiEffort").Visible,
                    "the Copilot account has no ChatGPT model, effort or allowance controls");
                Check(service.Settings()["provider"].S("name") == tutor.ProviderName, "Learning names the same provider as AI Options");
            });
            service.ShowAIOptions(main);
            await options;
            recipient = tutor.Account.Recipient;
            Check(fixture.Interactive == 1 && fixture.Pages.Count == 0 && fixture.ChatGPT.SignIns == 0,
                "only the fake Microsoft sign-in ran");
        }

        int launches = fixture.ChatGPT.Launches, checksBefore = fixture.Silent;
        using (var service = Start())
        {
            var tutor = service.Tutor;
            var restore = service.CheckConnectionAsync();
            Check(tutor.State == AIConnectionState.Restoring && tutor.Status == "Connecting to Microsoft Copilot…",
                "the saved account check names Copilot while it is in progress");
            await restore;
            Check(tutor.IsCopilot && tutor.Account?.Recipient == recipient && fixture.Silent > checksBefore && fixture.Interactive == 1,
                "a new session restores the selected Copilot account silently and retains its recipient key");
            await tutor.SignOutAsync();
            Check(tutor.State == AIConnectionState.SignedOut && fixture.SignOuts == 1 && !fixture.Saved, "sign-out clears the saved Copilot account");
        }
        using (var service = Start())
        {
            await service.CheckConnectionAsync();
            Check(service.Tutor.IsCopilot && service.Tutor.State == AIConnectionState.SignedOut && fixture.Interactive == 1
                && fixture.ChatGPT.Launches == launches && fixture.Prompts.Count == 0,
                "after sign-out the selected provider remains Copilot without another sign-in, ChatGPT launch or question");
        }
        string kept = fixture.ChatGPT.Kept;
        Check(PersonalWords.All(word => !kept.Contains(word, StringComparison.OrdinalIgnoreCase)),
            "the connection record and diagnostics contain no account name or user ID");
        fixture.Policy = new("ChatGPT", null, null);
        using (var tutor = fixture.Start())
            Check(tutor.ProviderLocked && !tutor.IsCopilot, "a ChatGPT lock takes precedence over the saved Copilot selection");
        fixture.Policy = new(null, CopilotFixture.OrganisationTenant, CopilotFixture.OrganisationClient);
        using (var tutor = fixture.Start())
            Check(!tutor.ProviderLocked && tutor.IsCopilot, "removing the lock restores the user's own provider choice");
        fixture.Policy = new(null, null, null);
        int launched = fixture.ChatGPT.Launches, silent = fixture.Silent;
        using (var service = UseService(main, "Copilot no longer set up", fixture.Start(), fixture.Pages))
        {
            var tutor = service.Tutor;
            var options = InAIOptions(async form =>
            {
                await Wait(() => Part<Label>(form, "aiGuidance").Text.Length != 0, "AI Options explains the missing provider");
                var combo = Part<ComboBox>(form, "aiProvider");
                var block = Part<Control>(form, "aiCopilotRequest");
                Check(combo.Items.Count == 4 && combo.SelectedIndex < 0 && !block.Visible
                    && Part<Label>(form, "aiGuidance").Text == AIProviderPolicy.CopilotNotSetUp + " Choose a provider above.",
                    "without an organisation's set-up a saved Copilot choice asks for another provider");
                await Wait(() => combo.Enabled, "a provider can be chosen where Copilot is no longer set up");
                combo.SelectedIndex = combo.FindStringExact("Microsoft Copilot (work or school)");
                Check(block.Visible && Part<Label>(form, "aiInUse").Text == CopilotRequest.NoneChosen && !Part<Label>(form, "aiGuidance").Visible
                    && !Part<Button>(form, "aiPrimary").Visible && tutor.NeedsProviderChoice,
                    "there Microsoft Copilot is listed for the request to IT: choosing it shows the request and chooses no provider");
            });
            service.ShowAIOptions(main);
            await options;
            await Reject(() => service.ChangeProviderAsync(AIProvider.MicrosoftCopilot), "Copilot cannot be chosen where no organisation has set it up");
            Check(tutor.NeedsProviderChoice && !tutor.Connected && fixture.ChatGPT.Launches == launched && fixture.Silent == silent,
                "a saved Copilot choice without a set-up contacts neither Microsoft nor ChatGPT");
        }
        fixture.Policy = new(null, CopilotFixture.OrganisationTenant, CopilotFixture.OrganisationClient);
        File.WriteAllText(Path.Combine(fixture.ChatGPT.Storage, "ai-provider.json"), "{");
        var prior = fixture.ChatGPT.Launches;
        using (var tutor = fixture.Start())
        {
            await Reject(() => tutor.RefreshAccountAsync(), "a damaged preference needs an explicit provider selection");
            Check(tutor.NeedsProviderChoice && !tutor.Connected && fixture.ChatGPT.Launches == prior,
                "a damaged preference never launches the ChatGPT component as a fallback");
            await tutor.ChangeProviderAsync(AIProvider.MicrosoftCopilot, () => { });
            Check(!tutor.NeedsProviderChoice && tutor.IsCopilot, "an explicit choice repairs the provider preference");
        }
    }

    private static async Task TestCopilotPolicy(frmMain main)
    {
        const string tenant = CopilotFixture.OrganisationTenant, client = CopilotFixture.OrganisationClient;
        var locked = new AIProviderPolicy("MicrosoftCopilot", tenant, client);
        var fixture = new CopilotFixture("copilot-locked") { Policy = locked };
        using (var service = UseService(main, "Managed Copilot Learning", fixture.Start(), fixture.Pages))
        {
            var tutor = service.Tutor;
            var options = InAIOptions(async form =>
            {
                await Wait(() => tutor.Checked, "the managed provider is checked");
                var combo = Part<ComboBox>(form, "aiProvider");
                Check(tutor.ProviderLocked && tutor.IsCopilot && !combo.Enabled && combo.Text == "Microsoft Copilot (work or school)"
                    && !string.IsNullOrWhiteSpace(tutor.ProviderRestriction) && Part<Label>(form, "aiRestriction").Visible,
                    "AI Options shows and locks the managed Copilot choice");
                Check(!Part<Label>(form, "aiConnection").Text.Contains("Choose an AI provider")
                    && !Part<Label>(form, "aiGuidance").Text.Contains("StatsDirect Ltd"),
                    "a locked provider asks for the organisation's sign-in");
            });
            service.ShowAIOptions(main);
            await options;
            await Reject(() => service.ChangeProviderAsync(AIProvider.ChatGPT), "the managed Copilot lock also rejects a direct provider change");
            await service.SignInAsync(main);
            Check(tutor.Connected && fixture.Registration == (tenant, client) && fixture.ChatGPT.Launches == 0,
                "managed sign-in uses exactly the configured tenant and client");
            bool reachedDispatch = false;
            fixture.BeforeSend = () =>
            {
                reachedDispatch = true;
                fixture.Policy = new("ChatGPT", null, null);
            };
            await Reject(() => AskAs(tutor, tutor.Account.Recipient, "STALE_POLICY"), "a provider change at dispatch blocks the question");
            Check(reachedDispatch && fixture.Prompts.Count == 0 && fixture.ChatGPT.Questions == 0, "neither provider receives a stale question");
        }

        var changed = new CopilotFixture("copilot-change") { Policy = locked };
        using (var service = UseService(main, "Changed Copilot Learning", changed.Start(), changed.Pages))
        {
            await service.CheckConnectionAsync();
            changed.BeforeInteractiveSignInCompletes = () => changed.Policy = new("MicrosoftCopilot", ReplacementWorkspace, client);
            await Reject(() => service.SignInAsync(main), "changing the tenant while the browser is open rejects the sign-in");
            Check(changed.Interactive == 1 && !service.Tutor.Connected && changed.ChatGPT.Launches == 0
                && service.Tutor.ProviderRestriction == AIProviderPolicy.Changed,
                "an account confirmed for the previous tenant cannot connect after a policy change during sign-in");
        }

        foreach (var (name, policy, level, workspace) in new[]
        {
            ("unknown", new AIProviderPolicy("Other", null, null), AISecurityLevel.Unrestricted, (string)null),
            ("unconfigured", new AIProviderPolicy("MicrosoftCopilot", null, null), AISecurityLevel.Unrestricted, null),
            ("invalid-client", new AIProviderPolicy("MicrosoftCopilot", tenant, Guid.Empty.ToString()), AISecurityLevel.Unrestricted, null),
            ("conflict", locked, AISecurityLevel.DataSharingRestricted, TrustWorkspace),
            ("disabled", locked, AISecurityLevel.AIRestricted, null)
        })
        {
            var blocked = new CopilotFixture("copilot-" + name) { Policy = policy, Level = level, Workspace = workspace };
            using var tutor = blocked.Start();
            Check(tutor.State == AIConnectionState.Disabled && (level == AISecurityLevel.AIRestricted || !string.IsNullOrWhiteSpace(tutor.ProviderRestriction)),
                "the " + name + " policy disables the connection");
            await Reject(() => tutor.SignInAsync(), "the " + name + " policy refuses a direct sign-in");
            Check(blocked.Interactive == 0 && blocked.Silent == 0 && blocked.ChatGPT.Launches == 0, "neither provider is contacted under the " + name + " policy");
        }

        var pinned = new CopilotFixture("copilot-workspace") { Level = AISecurityLevel.DataSharingRestricted, Workspace = TrustWorkspace };
        pinned.ChatGPT.Saved = Ada with { WorkspaceId = TrustWorkspace };
        using (var tutor = pinned.Start())
        {
            await tutor.RefreshAccountAsync();
            Check(tutor.ProviderLocked && !tutor.IsCopilot && tutor.Connected && tutor.DataSharingDisabled && pinned.Registration == null,
                "a managed ChatGPT workspace selects ChatGPT alone and keeps the sharing restriction");
        }
    }

    private static async Task TestCopilotWorksheet(frmMain main)
    {
        var fixture = new CopilotFixture("copilot-worksheet");
        var chatGPT = fixture.ChatGPT;
        chatGPT.Saved = Ada;
        using var service = UseService(main, "Copilot worksheet Learning", fixture.Start(), fixture.Pages);
        var tutor = service.Tutor;
        var grid = (frmSpreadsheetGear)main.CreateGrid("TRE_PRIVATE_WORKBOOK");
        try
        {
            grid.LoadLearningExample(new JsonArray(new JsonObject { ["title"] = "TRE_PRIVATE_COLUMN", ["values"] = new JsonArray(271828, 314159, 161803) }));
            var view = (WorkbookView)Field(grid, "workbookView");
            WithWorksheet(view, sheet => { sheet.Name = "TRE_PRIVATE_SHEET"; return true; });
            void Select(string address) => WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells[address]; return true; });
            Select("A2:A3");
            await service.CheckConnectionAsync();
            string initial = tutor.Account.Recipient;
            var pane = await OpenWorksheetAssistant(main, service, grid);
            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            var before = await WorksheetReply(pane, "TRE_GUIDANCE_PROBE CHATGPT_ONLY");
            Check(before.B("canReadData") && before.I("value") == 271828 && service.Sharing.Accepts([grid.Id()]),
                "the first recipient really read a value from the shared worksheet");

            await service.ChangeProviderAsync(AIProvider.MicrosoftCopilot);
            await service.SignInAsync(main);
            Check(tutor.IsCopilot && tutor.Connected && tutor.Account.Recipient != initial && tutor.Account.Email == Ada.Email,
                "the same address with another provider is another recipient");
            Check(!pane.ShareWorkbook.Checked && !pane.Acknowledge.Checked && !service.Sharing.Accepts([grid.Id()])
                && pane.Send.AccessibleDescription == "Send to Microsoft Copilot as ada@example.invalid.", "the pane names Copilot and withdraws the old approval");
            const string question = "COPILOT_ONLY What is a median?";
            pane.Composer.Text = question;
            await pane.SendAsync();
            await pane.Transcript.SettledAsync();
            string prompt = fixture.Prompts.Single();
            Check(prompt.Contains(question) && (await pane.Transcript.TextAsync()).Contains("COPILOT_ONLY synthetic reply"),
                "the worksheet sends one Copilot question and shows its reply");
            Check(new[] { "CHATGPT_ONLY", "TRE_PRIVATE_", "271828", "314159", "161803", "A2:A3", "$A$2:$A$3", Ada.Email, Ada.UserId }.All(word => !prompt.Contains(word))
                && chatGPT.Questions == 1, "the Copilot request contains no earlier question, workbook details, values or account identifiers");

            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            Check(service.Sharing.Accepts([grid.Id()]), "the workbook has been confirmed separately for Copilot");

            async Task<string> Ask(string text)
            {
                int count = fixture.Prompts.Count;
                pane.Composer.Text = text;
                await pane.SendAsync();
                await pane.Transcript.SettledAsync();
                Check(fixture.Prompts.Count == count + 1 && fixture.Prompts[^1].Contains(text), "one Copilot request for " + text);
                return fixture.Prompts[^1];
            }
            static JsonNode Payload(string request) => JsonNode.Parse(request[(request.LastIndexOf('\n') + 1)..]);

            Select("A4");
            EnsureWorksheetMethodMenus(main);
            string cursor = await Ask("COPILOT_ONLY Which StatsDirect method should I use?");
            Check(cursor.Contains(ChatGPTTutor.MethodListHeading + "\nAnalysis › ", StringComparison.Ordinal)
                && cursor.Contains("\nAnalysis › Analysis of Variance: One Way; Two Way; Replicate Two Way; Fully Nested; Latin Square; Crossover; Kruskal-Wallis; Friedman\n", StringComparison.Ordinal)
                && Payload(cursor).S("pane") == "Worksheet",
                "a worksheet method question to Copilot carries the list of StatsDirect's methods by menu, ahead of the question's own material");
            // Iain, 21 December 2026: with no block selected the whole worksheet in view goes, for the assistant to work out.
            Check(Payload(cursor)["selectedData"] is JsonNode whole && whole.S("scope") == "worksheet" && whole["highlighted"] == null
                && whole.I("firstRow") == 1 && cursor.Contains("161803") && cursor.Contains("271828") && cursor.Contains("314159")
                && cursor.Contains("When its scope is \"worksheet\" the user selected no block and it holds the whole worksheet in view")
                && !await LatestReplyOmitsWorksheetEvidence(pane) && !pane.StatusWarns,
                "with a lone cursor the whole worksheet in view goes to Copilot, marked as that, with a Data used receipt");

            Select("A2:A3");
            string shared = await Ask("COPILOT_ONLY Describe the selected values.");
            var selection = Payload(shared)["selectedData"];
            Check(selection["rowCoverage"] == null && selection["blankRowsOmitted"] == null && selection["sheetIndex"] == null
                && selection["headerRow"] == null,
                "the Copilot snapshot excludes row coverage outside the selection, the internal sheet index and the read's header marker");
            var column = selection.A("columns").Single();
            Check(selection.I("firstRow") == 2 && selection.I("lastRow") == 3 && column.S("title") == "TRE_PRIVATE_COLUMN"
                && column.A("values").Select(value => value.GetValue<double>()).SequenceEqual([271828, 314159])
                && !shared.Contains("161803") && !shared.Contains("CHATGPT_ONLY"),
                "the confirmed selection sends its two values and heading, excluding the next row and earlier provider");
            string receipt = await pane.Transcript.Browser.CoreWebView2.ExecuteScriptAsync("""
                (() => {
                    const data = [...document.querySelectorAll('.message.assistant')].at(-1)?.querySelector('details.worksheet-evidence');
                    return data?.querySelector('summary')?.textContent === 'Data used' &&
                        data.querySelector('li')?.textContent.includes('TRE_PRIVATE_SHEET · A1 (headings), A2:A3');
                })()
                """);
            Check(receipt == "true", "the Copilot reply shows Data used for the actual heading and selected rows");

            var messages = (JsonArray)Field(Field(pane, "chat"), "Messages");
            // Copilot has wrapped the lookup between its two opening brackets, which R cannot read.
            fixture.Answer = request => "```r\ndat <- .statsdirect_data[\n  [\"" + Payload(request)["selectedData"].S("datasetId") + "\"]\n]\nvalues <- suppressWarnings(as.numeric(dat$column_0))\n```";
            await Ask("COPILOT_ONLY Give me R for the selected values.");
            fixture.Answer = null;
            string code = await pane.Transcript.Browser.CoreWebView2.ExecuteScriptAsync("[...document.querySelectorAll('.message.assistant')].at(-1).querySelector('pre').textContent");
            Check(JsonNode.Parse(code).GetValue<string>().StartsWith("dat <- .statsdirect_data[[\"", StringComparison.Ordinal), "the pane shows the lookup that R can read");
            await RunConversationR(ConversationRScript.Build(messages, messages.Count - 1, currentReplyOnly: true), "copilot-split-brackets",
                "stopifnot(identical(values[is.finite(values)], c(271828, 314159)))\ncat('SPLIT_BRACKETS_OK\\n')", "SPLIT_BRACKETS_OK");

            // Change the selection after the client has the prompt, immediately before transport.
            int beforeStale = messages.Count, delivered = fixture.Prompts.Count;
            bool moved = false;
            fixture.BeforeSend = () => { Select("A3:A4"); moved = true; };
            pane.Composer.Text = "COPILOT_ONLY Stale range";
            await pane.SendAsync();
            fixture.BeforeSend = null;
            Check(moved && fixture.Prompts.Count == delivered && messages.Skip(beforeStale).All(row => row.A("worksheetReads").Count == 0),
                "a change to the prepared selection stops dispatch without adding a receipt");

            Select("A2:A4");
            fixture.BeforeSend = () => WithWorksheet(view, sheet => { sheet.Cells["A3"].EntireRow.Hidden = true; return true; });
            pane.Composer.Text = "COPILOT_ONLY Hide during dispatch";
            await pane.SendAsync();
            fixture.BeforeSend = null;
            Check(fixture.Prompts.Count == delivered, "hiding a row after preparing the prompt stops its dispatch");
            var hidden = new QuestionContext([grid], true, CancellationToken.None, service.Sharing, tutor, trackWorksheetReads: true);
            await Reject(() => hidden.SnapshotSelectionAsync(), "Copilot refuses a selection containing a hidden row");
            WithWorksheet(view, sheet => { sheet.Cells["A3"].EntireRow.Hidden = false; return true; });
            Select("A2:A3");

            string recovered = await Ask("COPILOT_ONLY What is a percentile?");
            Check(!recovered.Contains("Stale range") && !recovered.Contains("Hide during dispatch")
                && recovered.Contains("COPILOT_ONLY Describe the selected values."),
                "Copilot keeps delivered turns but excludes both withheld questions on a later send");

            pane.ShareWorkbook.Checked = false;
            await Ask("COPILOT_ONLY First unshared follow-up");
            string followUp = await Ask("COPILOT_ONLY Second unshared follow-up");
            Check(Payload(followUp).A("conversation").Count == 1 && !followUp.Contains("First unshared")
                && !followUp.Contains("TRE_PRIVATE_") && !followUp.Contains("271828"),
                "the second Copilot follow-up after withdrawal still sends only the current question");
            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            await Ask("COPILOT_ONLY Sharing restored");
            var again = await Ask("COPILOT_ONLY Shared follow-up");
            Check(again.Contains("Sharing restored") && !again.Contains("Describe the selected values."),
                "reconfirming permits new history without reviving the previously shared conversation");

            // Keep a real approval and a turn for this very account in place when the policy changes.
            fixture.Level = AISecurityLevel.DataSharingRestricted;
            pane.UpdateConnection();
            Check(!pane.ShareWorkbook.Enabled && !pane.SharingOptions.Enabled && pane.Send.Enabled,
                "restricted sharing still allows a question for Copilot");
            string limited = await Ask("LIMITED_QUESTION Explain a percentile.");
            var restricted = Payload(limited);
            Check(restricted.A("conversation").Count == 1 && restricted["selectedData"] == null && restricted["tools"] == null,
                "restricted Copilot receives only the new question, no selected data or tools");
            foreach (string marker in new[] { "COPILOT_ONLY", "CHATGPT_ONLY", "TRE_PRIVATE_", "271828", "314159", "161803", "A2:A3", "$A$2:$A$3",
                         "statsdirect_workspace", "statsdirect_read_", "statsdirect_propose_" })
                Check(!limited.Contains(marker), "no private fixture or tool marker in restricted request: " + marker);
            Check(await LatestReplyOmitsWorksheetEvidence(pane), "a restricted reply has no worksheet receipt");
            fixture.Level = AISecurityLevel.Unrestricted;
            int previous = chatGPT.Lines.Length, copilotCount = fixture.Prompts.Count;
            await service.ChangeProviderAsync(AIProvider.ChatGPT);
            await service.CheckConnectionAsync();
            Check(!tutor.IsCopilot && tutor.Account?.Recipient == initial, "the original ChatGPT account reconnects");
            var after = await WorksheetReply(pane, "TRE_GUIDANCE_PROBE RETURN_TO_CHATGPT");
            string wire = string.Join("\n", chatGPT.Lines.Skip(previous));
            Check(wire.Contains("RETURN_TO_CHATGPT") && !wire.Contains("COPILOT_ONLY") && !wire.Contains("LIMITED_QUESTION")
                && !after.B("canReadData") && fixture.Prompts.Count == copilotCount,
                "switching back sends no Copilot messages and cannot restore the old workbook grant");
        }
        finally { CloseTestDocument(grid); }
    }
}

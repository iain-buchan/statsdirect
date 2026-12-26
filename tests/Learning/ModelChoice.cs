using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private const long EarlierReset = 1807105500L, LaterReset = 1807364700L;
    private static string ResetAt(long seconds)
    {
        var time = DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime;
        return time.ToString("dddd " + CultureInfo.CurrentCulture.DateTimeFormat.MonthDayPattern) + " at " + time.ToString("t");
    }

    private static void TestAllowanceWindows()
    {
        var allowance = new AIAllowance();
        var shown = new HashSet<(string, bool, long?)>();
        void Read(object rateLimits, bool update = false) =>
            allowance.Read(JsonSerializer.SerializeToNode(new { rateLimits }), update);
        void One(double used, int? minutes) => Read(new { primary = new { usedPercent = used, windowDurationMins = minutes } });
        Read(new { limitId = "other", primary = new { usedPercent = 80 } }, true);
        Check(allowance.Display == "", "an unrelated allowance is ignored before any full read");
        Read(new { limitId = "codex", primary = new { usedPercent = 80 } }, true);
        Check(allowance.Display == "80% used", "the main allowance can arrive before AI Options opens");
        Read(new { limitId = "special", primary = new { usedPercent = 40 } });
        Read(new { limitId = "codex", primary = new { usedPercent = 85 } }, true);
        Check(allowance.Display == "40% used", "after a read only its own allowance id can update the window");
        Read(new { limitId = "special", primary = new { usedPercent = 41 } }, true);
        Check(allowance.Display == "41% used", "the provider can name the current allowance");
        foreach (var (minutes, prefix) in new (int?, string)[] { (null, ""), (20, "1-hour: "), (300, "5-hour: "), (1440, "Daily: "),
            (2500, "2-day: "), (3600, "3-day: "), (2880, "2-day: "), (10080, "Weekly: "), (40320, "Monthly: "), (43200, "Monthly: "), (44640, "Monthly: "), (46080, "32-day: ") })
        {
            One(42.95, minutes);
            Check(allowance.Display == prefix + "42% used", "allowance duration and percentage " + prefix);
        }
        Read(new { primary = new { usedPercent = 42.95, windowDurationMins = 0.5 } });
        Check(allowance.Display == "42% used", "a period shorter than a minute is not named");
        One(-1, 300);
        Check(allowance.Display == "5-hour: 0% used", "usage has a lower bound");
        One(102, null);
        Check(allowance.Display == "100% used" && allowance.TakeWarning("one", shown) == null, "full usage is not an early warning");
        One(89.99, 300);
        Check(allowance.TakeWarning("one", shown) == null, "no early warning before 90 percent");
        One(90, null);
        const string end = " A smaller model may use less of it: choose one in AI Options.";
        Check(allowance.TakeWarning("one", shown) == "You have used 90% of your ChatGPT allowance." + end &&
            allowance.TakeWarning("one", shown) == null, "a window without a reset is mentioned once");
        static object Period(double usedPercent, int windowDurationMins, long resetsAt) => new { usedPercent, windowDurationMins, resetsAt };
        Read(new { primary = Period(91, 10080, LaterReset), secondary = Period(95.7, 300, EarlierReset) });
        Check(allowance.Display == $"5-hour: 95% used, resets on {ResetAt(EarlierReset)}{Environment.NewLine}Weekly: 91% used, resets on {ResetAt(LaterReset)}",
            "the shorter window comes first, using local time");
        Check(allowance.TakeWarning("one", shown) == "You have used 95% of your ChatGPT allowance. ChatGPT reports that it resets on " + ResetAt(EarlierReset) + "." + end,
            "the higher of two qualifying percentages wins");
        Read(new { primary = new { usedPercent = 95.7 }, secondary = (object)null }, true);
        Check(allowance.Display.Contains("5-hour: 95%") && allowance.TakeWarning("one", shown) == null,
            "a null window leaves it alone and the previous warning covered both windows");
        Check(allowance.TakeWarning("new account", shown).Contains(ResetAt(LaterReset)), "equal percentages use the later reset");
        Read(new { primary = new { usedPercent = 100 }, secondary = new { usedPercent = 100 } }, true);
        Check(allowance.ExhaustedMessage == AIAllowance.Exhausted + " ChatGPT reports that it resets on " + ResetAt(LaterReset) + ".",
            "both full windows use the later reset");
        Read(new { primary = new { usedPercent = 80 } }, true);
        Check(allowance.ExhaustedMessage.EndsWith(ResetAt(EarlierReset) + "."), "only full windows supply the reset");
        Read(new { secondary = new { usedPercent = 91 } }, true);
        Check(allowance.ExhaustedMessage == AIAllowance.Exhausted && allowance.TakeWarning("one", shown) == null,
            "percentages and dates never imply recovery or re-arm the warning");
        Read(new { secondary = new { resetsAt = EarlierReset + 300 } }, true);
        Check(allowance.TakeWarning("one", shown) != null && allowance.TakeWarning("two", shown) != null,
            "a new reset or another account has its own warning");
        Read(new { primary = new { usedPercent = "unknown" }, secondary = new { resetsAt = EarlierReset } });
        Check(allowance.Display == "", "no line without a reported percentage");
    }

    private static async Task TestModelsAndAllowance(frmMain main)
    {
        TestAllowanceWindows();
        await TestOptionsBoundaries();
        await TestThreadsForHelpers();
        await TestModelSignOut(main);
        var provider = new MockProvider("model-choice") { Saved = Ada };
        static object Model(string id, string displayName, bool isDefault = false, bool hidden = false) =>
            new { id, model = "wire-" + id, displayName, description = id == "third" ? "" : "Description for " + displayName, isDefault, hidden };
        var pages = new
        {
            first = new { data = new[] { Model("small", "Compact"), Model("private", "Hidden", hidden: true) }, nextCursor = "more" },
            more = new { data = new[] { Model("normal", "Standard", true), Model("third", "Another") } }
        };
        provider.Set("models", pages);
        provider.Set("allowance", new
        {
            rateLimits = new
            {
                limitId = "codex", ordinaryUsageAllowed = (bool?)null,
                primary = new { usedPercent = 43.9, windowDurationMins = 300, resetsAt = EarlierReset },
                secondary = new { usedPercent = 10, windowDurationMins = 10080 }
            },
            rateLimitsByLimitId = new { other = new { primary = new { usedPercent = 100 } } }
        });
        JsonNode Thread() => provider.Lines.Select(line => JsonNode.Parse(line)).Last(x => x.S("method") == "thread/start")["params"];
        async Task Open(LearningService service, Func<frmAIOptions, Task> inspect)
        {
            var done = InAIOptions(inspect);
            service.ShowAIOptions(main);
            await done;
        }
        static ToolStripMenuItem[] Choices(frmAIOptions form)
        {
            Part<Button>(form, "aiModel").PerformClick();
            return ((ContextMenuStrip)Field(form, "modelList")).Items.Cast<ToolStripMenuItem>().ToArray();
        }
        static void Pick(frmAIOptions form, ToolStripMenuItem choice)
        {
            choice.PerformClick();
            ((ContextMenuStrip)Field(form, "modelList")).Close();
        }
        static void Capture(frmAIOptions form)
        {
            using var image = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
            image.Save(Path.Combine(artifacts, "ai-model-and-allowance.png"));
        }

        try
        {
            var level = AISecurityLevel.Unrestricted;
            using (var tutor = provider.Start(() => level))
            using (var service = UseService(main, "Model choice", tutor, new List<Uri>()))
            {
                await service.CheckConnectionAsync();
                await AskAs(tutor, tutor.Account.Recipient, "first default");
                Check(!Thread().AsObject().ContainsKey("model") && provider.Requests("model/list") == 0 && provider.Requests("account/rateLimits/read") == 0,
                    "an unpinned question sends no model and does not fetch the options");
                await Open(service, async form =>
                {
                    var model = Part<Button>(form, "aiModel");
                    var allowance = Part<Label>(form, "aiAllowance");
                    await Wait(() => model.Text == "ChatGPT's default (Standard)" && allowance.Text.StartsWith("5-hour: 43%") && allowance.Visible, "the connected options receive the default model and allowance");
                    Check(allowance.Text == "5-hour: 43% used, resets on " + ResetAt(EarlierReset) + Environment.NewLine + "Weekly: 10% used",
                        "only the primary account allowance is shown in AI Options");
                    Check(form.Bounds.Height <= Screen.FromControl(form).WorkingArea.Height &&
                        (form.AutoScroll || form.ClientRectangle.Height >= Part<Button>(form, "aiClose").Bottom),
                        "the connected dialog fits the screen or permits scrolling");
                    Capture(form);
                    var choices = Choices(form);
                    Check(choices.Select(x => x.Text).SequenceEqual(["ChatGPT's default (Standard)", "Compact", "Standard", "Another"])
                        && choices[0].Checked && choices[1].ToolTipText == "Description for Compact" && choices[1].AccessibleDescription == choices[1].ToolTipText,
                        "ordered, paged, visible models have help and an accessible description");
                    Check(choices[0].ToolTipText == "The model ChatGPT uses for this account unless you choose another."
                        && choices[0].AccessibleDescription == choices[0].ToolTipText && string.IsNullOrEmpty(choices[3].ToolTipText),
                        "the default explains following the account and a model without a description has no tooltip");
                    Pick(form, choices[2]);
                    Check(model.Text == "Standard" && tutor.Choice?.Id == "normal" && provider.Questions == 1, "pinning today's default sends no question");
                    await AskAs(tutor, tutor.Account.Recipient, "pinned default");
                    Check(Thread().S("model") == "wire-normal", "a pin sends the listed model string even when the account currently defaults to it");
                    Pick(form, Choices(form)[0]);
                    await AskAs(tutor, tutor.Account.Recipient, "dynamic default");
                    Check(!Thread().AsObject().ContainsKey("model"), "returning to ChatGPT's default omits the model");
                    Pick(form, Choices(form)[1]);
                    provider.Set("allowanceUpdate", new { serial = 1, limits = new { limitId = "codex", primary = new { usedPercent = 91.9 } } });
                    await Wait(() => allowance.Text.StartsWith("5-hour: 91%") && allowance.Text.Contains("Weekly: 10%"), "sparse updates keep the other window, duration and date");
                    provider.Set("allowanceUpdate", new { serial = 2, limits = new { limitId = "other", primary = new { usedPercent = 98 } } });
                    await Task.Delay(150);
                    Check(allowance.Text.StartsWith("5-hour: 91%") && !form.Text.Contains("91%") &&
                        provider.Requests("model/list") == 2 && provider.Requests("account/rateLimits/read") == 1, "no other allowance, no polling or duplicate model requests");
                    level = AISecurityLevel.AIRestricted;
                    form.UpdateConnection();
                    Check(!model.Visible && !allowance.Visible, "blocked online AI hides the new controls");
                    level = AISecurityLevel.Unrestricted;
                });
                var record = JsonNode.Parse(File.ReadAllText(Path.Combine(provider.Storage, "ai-connection.json")));
                Check(record.S("modelId") == "small" && record.S("modelDisplayName") == "Compact"
                    && record.AsObject().Count == 5 && !provider.Kept.Contains("Description for") && !provider.Kept.Contains("wire-small"), "only the model id and display name join the saved sign-in state");
            }

            using (var tutor = provider.Start())
            using (var service = UseService(main, "Model choice again", tutor, new List<Uri>()))
            {
                await service.CheckConnectionAsync();
                int lists = provider.Requests("model/list");
                provider.Set("replyModel", "actual-model");
                var response = await AskAs(tutor, tutor.Account.Recipient, "restored pin");
                Check(provider.Requests("model/list") == lists + 2 && Thread().S("model") == "wire-small" && response.Model == "actual-model",
                    "the first question after restart validates the saved choice and accepts the model that actually answered");
                await AskAs(tutor, tutor.Account.Recipient, "second pin");
                Check(provider.Requests("model/list") == lists + 2, "the list is cached until the recipient changes");
                provider.Set("models", new { first = pages.first, more = "fail" });
                provider.Set("allowance", "fail");
                await Open(service, async form =>
                {
                    await Wait(() => !tutor.LoadingModels && provider.Requests("model/list") == lists + 4, "the second page of a fresh list fails");
                    await AskAs(tutor, tutor.Account.Recipient, "follow a failed refresh");
                    Check(Thread().S("model") == "small" && tutor.Models.Count == 2 && Part<Button>(form, "aiModel").Text == "Compact",
                        "a failed refresh stops using the old catalogue name for requests and keeps the saved id");
                });
                lists += 2;
                provider.Saved = Ben;
                provider.Notify();
                await Wait(() => tutor.Account?.Email == Ben.Email, "switch to Ben for a different catalogue");
                await AskAs(tutor, tutor.Account.Recipient, "failed model page");
                Check(provider.Requests("model/list") == lists + 4 && Thread().S("model") == "small", "a failed continuation preserves the saved id across accounts");
                await Open(service, async form =>
                {
                    await Wait(() => !tutor.LoadingModels && !tutor.LoadingAllowance && provider.Requests("model/list") == lists + 6 && provider.Requests("account/rateLimits/read") == 3, "the list is requested again in Options");
                    var choices = Choices(form);
                    Check(choices.Select(x => x.Text).SequenceEqual(["ChatGPT's default", "Compact"]) && choices[1].Checked
                        && !Part<Label>(form, "aiAllowance").Visible, "failed list and allowance reads keep just the saved choice and unnamed default");
                    ((ContextMenuStrip)Field(form, "modelList")).Close();
                });
                provider.Set("models", new { first = new { data = new[] { Model("normal", "Standard") } } });
                await Open(service, async form =>
                {
                    await Wait(() => tutor.Choice == null, "a complete list confirms withdrawal");
                    Check(Part<Label>(form, "aiModelNotice").Text == AIModelChoice.Withdrawn("Compact") && Part<Button>(form, "aiModel").Text == AIModelChoice.Default,
                        "Options explains the withdrawal using the saved name even when the list has no default");
                });
                await AskAs(tutor, tutor.Account.Recipient, "after removal");
                Check(!Thread().AsObject().ContainsKey("model") && tutor.AllowanceText == "", "the next question uses the account default without stale allowance data");
                provider.Set("models", pages);
                provider.Set("replyModel", null);
                await TestModelNotices(main, service, tutor, provider);
            }
        }
        finally { typeof(frmMain).GetField("learning", Members)!.SetValue(main, null); }
    }


    /// <summary>
    /// The output of each program that works for StatsDirect is read by two threads of the pool that only wait. With as many of them as
    /// the pool kept ready, every further step waited for a new thread: on GitHub's busy computer AI Options once went on only as the
    /// provider's answers came. Here four readers more wait than there are processors, as with a few programs on a small computer.
    /// </summary>
    private static async Task TestThreadsForHelpers()
    {
        using var written = new ManualResetEventSlim();
        Task[] readers = Enumerable.Range(0, Environment.ProcessorCount + 4).Select(_ => Task.Run(() => written.Wait())).ToArray();
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int step = 0; step < 3; step++) await Task.Delay(30);
            Console.WriteLine($"      {readers.Length} readers wait, {Environment.ProcessorCount} processors: three steps of 30 ms took {watch.ElapsedMilliseconds} ms");
            Check(watch.ElapsedMilliseconds < 1500, "the programs that work for StatsDirect leave threads for its own next steps, on a computer with few processors too");
        }
        finally { written.Set(); await Task.WhenAll(readers); }
    }

    private static async Task TestModelSignOut(frmMain main)
    {
        var provider = new MockProvider("options-log-out") { Saved = Ada };
        // Both answers are held until the sign-out has gone through, so that nothing here depends on how soon the window opens.
        // With answers after one second and after five, GitHub's computer twice opened the window only once they had come (runs
        // 50695251374 and 52008969512): see TestThreadsForHelpers.
        provider.Set("models", new { first = "hold" });
        provider.Set("allowance", "hold");
        using (var tutor = provider.Start())
        using (var service = UseService(main, "Options sign-out", tutor, new List<Uri>()))
        {
            await service.CheckConnectionAsync();
            var done = InAIOptions(async form =>
            {
                bool InFlight() => tutor.LoadingModels && provider.Requests("model/list") == 1 && provider.Requests("account/rateLimits/read") == 1;
                const string inFlight = "sign-out starts while both AI Options reads are in flight";
                try { await Wait(InFlight, inFlight); }
                catch (Exception) when (!InFlight())
                {
                    // Say what was seen, so that a failure here can be told from a slow machine.
                    throw new Exception($"{inFlight} (models loading {tutor.LoadingModels}, model/list {provider.Requests("model/list")}, account/rateLimits/read {provider.Requests("account/rateLimits/read")})");
                }
                Part<Button>(form, "aiSecondary").PerformClick();
                await Wait(() => !tutor.Connected && provider.Requests("account/logout") == 1, "Sign out remains available while the list is loading");
                provider.Set("models", new { first = new { data = Array.Empty<object>(), nextCursor = "must-not-load" } });
                provider.Set("allowance", new { rateLimits = new { primary = new { usedPercent = 94 } } });
                await Task.Delay(300);   // both answers come now, too late
                Check(!Part<ProgressBar>(form, "aiProgress").Visible && !Part<Button>(form, "aiModel").Visible && !Part<Label>(form, "aiAllowance").Visible &&
                    provider.Requests("model/list") == 1 && tutor.AllowanceText == "", "sign-out hides both rows and never asks for the next page");
            });
            service.ShowAIOptions(main);
            await done;
        }
        provider.Saved = Ada;
        using (var tutor = provider.Start())
        {
            await tutor.RefreshAccountAsync();
            // Hold the pipe writer so both requests are queued but neither has been sent.
            var gate = (SemaphoreSlim)Field(tutor, "writer");
            await gate.WaitAsync();
            Task logout;
            try
            {
                Task pending = tutor.ReadOptionsAsync();
                Check(!pending.IsCompleted, "the two reads are waiting for the writer");
                logout = tutor.SignOutAsync();
                await pending.WaitAsync(TimeSpan.FromSeconds(3));
            }
            finally { gate.Release(); }
            await logout;
            Check(provider.Requests("model/list") == 1 && provider.Requests("account/rateLimits/read") == 1
                && provider.Requests("account/logout") == 2, "a sign-out cancels queued options reads before they reach the provider");
        }
    }

    private static async Task TestOptionsBoundaries()
    {
        var provider = new MockProvider("model-boundaries") { Saved = Ada };
        var models = new { first = new { data = new[] { new { id = "normal", displayName = "Normal", isDefault = true } } } };
        provider.Set("models", models);
        provider.Set("allowance", new
        {
            rateLimits = new { primary = new { usedPercent = 43, windowDurationMins = 300 }, secondary = new { usedPercent = 35 } },
            immediatelyAfter = new { primary = new { usedPercent = 73.8 } }
        });
        using (var tutor = provider.Start())
        {
            await tutor.RefreshAccountAsync();
            await tutor.ReadOptionsAsync();
            await Wait(() => tutor.AllowanceText == "5-hour: 73% used" + Environment.NewLine + "35% used",
                "a notification in the same write as the response is applied after the snapshot");
            await Task.Delay(100);
            Check(tutor.AllowanceText.Contains("73% used"), "a buffered update survives the read continuation");
            tutor.ChooseModel(tutor.Models[1]);
            provider.Set("models", new { first = new { delay = 1000, data = new[] { new { id = "old", displayName = "Old account only" } } } });
            provider.Set("allowance", new { delay = 1000, rateLimits = new { primary = new { usedPercent = 99 } } });
            var late = tutor.ReadOptionsAsync();
            await Wait(() => provider.Requests("model/list") == 2 && provider.Requests("account/rateLimits/read") == 2,
                "the old profile's two reads have started");
            provider.Saved = Ben;
            provider.Notify();
            await Wait(() => tutor.Account?.Email == Ben.Email, "Ben takes over with both Ada requests still pending");
            provider.Set("models", "fail");
            provider.Set("allowance", "fail");
            await tutor.ReadOptionsAsync();
            await late;
            Check(tutor.Models.Count == 2 && tutor.Models[0].Name == AIModelChoice.Default && tutor.Choice?.Name == "Normal"
                && tutor.AllowanceText.Length == 0 && tutor.ModelNotice == null, "late data from another account neither erase the model nor show the old allowance");
            await tutor.SignOutAsync();
            Check(tutor.AllowanceText == "" && tutor.TakeAllowanceWarning(Ada.Email) == null, "sign-out removes usage data");
        }
        provider.Saved = Ada;
        provider.Set("models", models);
        using (var tutor = provider.Start())
        {
            await tutor.RefreshAccountAsync();
            await AskAs(tutor, tutor.Account.Recipient, "first question after signing back in");
            var start = provider.Lines.Select(line => JsonNode.Parse(line)).Last(x => x.S("method") == "thread/start");
            Check(start["params"].S("model") == "normal" && provider.Requests("model/list") == 4,
                "the Windows user's choice survives signing out and is validated on their next connection");
            Check(!provider.Lines.Any(line => line.Contains("supportsLunaReserve") || line.Contains("includeHidden")),
                "the client never requests hidden or reserve models");
        }
    }

    private static async Task TestModelNotices(frmMain main, LearningService service, ChatGPTTutor tutor, MockProvider provider)
    {
        var grid = (frmSpreadsheetGear)main.CreateGrid("Model tests");
        grid.LoadLearningExample(new JsonArray(new JsonObject { ["title"] = "Example", ["values"] = new JsonArray(1, 2, 3) }));
        try
        {
            provider.Set("allowance", new { rateLimits = new { primary = new { usedPercent = 92.8, resetsAt = LaterReset } } });
            await tutor.ReadOptionsAsync();
            tutor.ChooseModel(tutor.Models[1]);
            var pane = await OpenWorksheetAssistant(main, service, grid);
            string Status() => ((Label)Field(pane, "status")).Text;
            async Task Send(string text)
            {
                pane.Composer.Text = text;
                await pane.SendAsync();
                await pane.Transcript.SettledAsync();
            }
            provider.Set("replyModel", "answered-by-one");
            await Send("MODEL_FIRST_REPLY");
            Check(Status() == "You have used 92% of your ChatGPT allowance. ChatGPT reports that it resets on " + ResetAt(LaterReset)
                + ". A smaller model may use less of it: choose one in AI Options.", "the first eligible pane reply gives the warning and the local reset");
            provider.Set("replyModel", "answered-by-two");
            await Send("MODEL_SECOND_REPLY");
            string history = await pane.Transcript.TextAsync();
            Check(history.Contains("StatsDirect AI · answered-by-one") && history.Contains("StatsDirect AI · answered-by-two")
                && !Status().Contains("allowance") && tutor.Choice.Id == "small",
                "a new reply leaves the previous model label alone and does not repeat the warning or change the choice");
            Check(!provider.Lines.Last(line => JsonNode.Parse(line).S("method") == "turn/start").Contains("answered-by-one"),
                "the reply label is not sent with the conversation");

            int reads = provider.Requests("account/rateLimits/read");
            async Task Failure(string kind, string message, bool withDraft = false, object info = null)
            {
                int turns = provider.Questions;
                provider.Set("turnFailure", info ?? kind);
                string question = "MODEL_FAIL_" + kind;
                var send = Send(question);
                if (withDraft)
                {
                    await Wait(() => provider.Questions == turns + 1, "a second draft is typed while the first question waits");
                    pane.Composer.Text = "another draft";
                }
                await send;
                Check(Status() == message + (withDraft || kind == "modelNotFound" ? "" : " " + AIConnectionText.QuestionBack)
                    && pane.Composer.Text == (withDraft ? "another draft" : question) && provider.Questions == turns + 1,
                    kind + " shows the right reason, keeps what is in the box and never resends [" + Status() + "]");
            }
            await Failure("rateLimitExceeded", ChatGPTTutor.BusyMessage);
            await Failure("serverOverloaded", ChatGPTTutor.BusyMessage, withDraft: true);
            await Failure("policyCapacityUnavailable", ChatGPTTutor.BusyMessage);
            await Failure("responseTooManyFailedAttempts", ChatGPTTutor.BusyMessage,
                info: new { responseTooManyFailedAttempts = new { httpStatusCode = 429 } });
            provider.Set("turnFailure", new { responseTooManyFailedAttempts = new { httpStatusCode = 503 } });
            await Send("MODEL_FAIL_OTHER_STATUS");
            Check(Status() == "ChatGPT could not complete the reply. Check your connection and account access, then try again.",
                "retries that ended on another status are not called a busy service [" + Status() + "]");
            static string Sentence(string error) => ChatGPTTutor.ProviderError(JsonNode.Parse(error)).Message;
            Check(Sentence("{\"message\":\"refused\",\"codexErrorInfo\":\"unauthorized\"}")
                == "Your ChatGPT sign-in needs refreshing. Open AI Options, sign out and sign in again.",
                "the component's own word for an unaccepted sign-in asks for a new sign-in");
            foreach (string words in new[] { "HTTP 401 Unauthorized", "login required", "authentication failed", "HTTP 403 Forbidden",
                "no access to this workspace", "your plan does not include this", "see the explanation",
                "workspace routing discovery unauthorized (401)" })
                Check(Sentence(JsonSerializer.Serialize(new { message = words, codexErrorInfo = "other" }))
                    == "ChatGPT could not complete the reply. Check your connection and account access, then try again."
                    && Sentence(JsonSerializer.Serialize(new { message = words }))
                    == "ChatGPT could not complete the reply. Check your connection and account access, then try again.",
                    "words in a failure's message never choose its sentence [" + words + "]");
            foreach (string ended in new[] { "because your refresh token has expired. Please log out and sign in again.",
                "because your refresh token was already used. Please log out and sign in again.", "because your refresh token was revoked. Please log out and sign in again.",
                "because you have since logged out or signed in to another account. Please sign in again.", ". Please log out and sign in again." })
                Check(Sentence(JsonSerializer.Serialize(new { message = "Your access token could not be refreshed" + (ended[0] == '.' ? "" : " ") + ended })) == ChatGPTTutor.SignInRefusedMessage,
                    "each of the component's sentences for a sign-in it cannot renew asks for a new sign-in [" + ended + "]");
            Check(Sentence("{\"message\":\"kept private\",\"data\":{\"action\":\"relogin\"}}") == ChatGPTTutor.SignInRefusedMessage, "and so does its instruction to sign in again");
            foreach (string passing in new[] { "Your access token could not be refreshed because the service is temporarily unavailable.",
                "Your access token could not be refreshed", "Your access token could not be refreshed. Try again later.", "The access token could not be refreshed because your refresh token has expired." })
                Check(Sentence(JsonSerializer.Serialize(new { message = passing })) == "ChatGPT could not complete the reply. Check your connection and account access, then try again.",
                    "a renewal that failed for another reason is not a refused sign-in [" + passing + "]");
            Check(provider.Requests("account/rateLimits/read") == reads, "temporary limits never request a reset time");
            provider.Set("allowance", new { rateLimits = new { primary = new { usedPercent = 100, resetsAt = EarlierReset },
                secondary = new { usedPercent = 100, resetsAt = LaterReset } } });
            await Failure("usageLimitExceeded", AIAllowance.Exhausted + " ChatGPT reports that it resets on " + ResetAt(LaterReset) + ".");
            provider.Set("allowance", "fail");
            await Failure("usageLimitExceeded", AIAllowance.Exhausted);
            Check(provider.Requests("account/rateLimits/read") == reads + 2 && tutor.Choice.Id == "small",
                "only explicit exhaustion refreshes the snapshot, without changing model or using a stale reset");
            await Failure("modelNotFound", AIModelChoice.Withdrawn("Compact") + " Choose Send again.");
            Check(tutor.Choice == null && !File.ReadAllText(Path.Combine(provider.Storage, "ai-connection.json")).Contains("Compact"),
                "a missing model clears the saved choice");
            await Failure("modelNotFound", "ChatGPT could not complete the reply. Check your connection and account access, then try again.");
            provider.Set("turnFailure", null);
            await tutor.ReadOptionsAsync();
            tutor.ChooseModel(tutor.Models[1]);
            provider.Set("missingAtStart", true);
            int previous = provider.Questions;
            await Send("MODEL_MISSING_AT_START");
            Check(tutor.Choice == null && provider.Questions == previous && Status() == AIModelChoice.Withdrawn("Compact") + " Choose Send again.",
                "the model can be withdrawn before a turn starts and no fallback question is sent");
            provider.Set("missingAtStart", false);
            provider.Set("turnFailure", "other");
            await Send("MODEL_UNKNOWN");
            Check(!Status().Contains("PRIVATE") && !Status().Contains("allowance") && !Status().Contains("busy"),
                "incidental usage, quota, limit and 429 in unrelated provider text cannot diagnose an allowance or expose it");

            provider.Set("turnFailure", null);
            provider.Set("allowance", new { rateLimits = new { primary = new { usedPercent = 96, resetsAt = LaterReset } } });
            await tutor.ReadOptionsAsync();
            service.Show(false);
            var view = service.View;
            await view.Ready.Task.WaitAsync(TimeSpan.FromSeconds(40));
            await JS(view, "document.querySelector('[data-lesson=precision]').click()");
            async Task<string> Notice() => (await JS(view, "document.getElementById('notice').textContent")).GetValue<string>();
            await LearningAsk(service, view, "MODEL_SAME_WINDOW");
            Check(!(await Notice()).Contains("allowance") && (await JS(view, "document.getElementById('messages').innerText")).GetValue<string>().Contains("answered-by-two"),
                "Learning names the reported model without repeating a pane's warning");
            provider.Set("allowanceUpdate", new { serial = 3, limits = new { primary = new { usedPercent = 90, resetsAt = (long?)null } } });
            await Wait(() => tutor.AllowanceText == "90% used", "a later window reports no reset");
            await LearningAsk(service, view, "MODEL_NEW_WINDOW");
            Check(await Notice() == "You have used 90% of your ChatGPT allowance. A smaller model may use less of it: choose one in AI Options.",
                "Learning shows the early notice without inventing a date");
            provider.Set("turnFailure", "usageLimitExceeded");
            provider.Set("allowance", "fail");
            await JS(view, "document.getElementById('question').value='MODEL_LEARNING_FAILURE';document.getElementById('send').click()");
            await Wait(() => provider.Questions >= previous + 4 && Field(service, "requestId") == null, "the Learning failure returns");
            await Task.Delay(150);
            Check(await Notice() == AIAllowance.Exhausted && (await JS(view, "document.getElementById('question').value")).GetValue<string>() == "",
                "Learning does not claim that the question is back in the box");
            view.Close();
        }
        finally { CloseTestDocument(grid); }
    }
}

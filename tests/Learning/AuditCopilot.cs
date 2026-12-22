using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text;
using System.Text.Json.Nodes;

internal static partial class Program
{
    // The existing CopilotWire fixture supplies all replies in memory. Exercises the real
    // worksheet pane, including draft restoration and reconstruction of the next prompt.
    private static async Task<int> AuditCopilot(frmMain main)
    {
        int differences = 0;
        void Observe(string label, int actual, int expected, int headerBytes = 0)
        {
            if (actual != expected) differences++;
            Console.WriteLine($"AUDIT {label} actual={actual} expected={expected} headerBytes={headerBytes}");
        }

        var wire = new CopilotWire();
        var fixture = new CopilotFixture("audit-copilot")
        {
            Connection = (a, b, folder) => wire.Connect(a, b, folder)
        };
        using var service = UseService(main, "Audit Copilot", fixture.Start(), fixture.Pages);
        var grid = (frmSpreadsheetGear)main.CreateGrid("Numbers");
        try
        {
            await service.ChangeProviderAsync(AIProvider.MicrosoftCopilot);
            await service.SignInAsync(main);
            grid.LoadLearningExample(new JsonArray(new JsonObject
            {
                ["title"] = "Sample", ["values"] = new JsonArray(2, 3, 5, 7)
            }));
            grid.Activate();
            EnsureWorksheetMethodMenus(main);
            service.ShowWorksheetAI(grid);
            var pane = (ScriptAIPane)Field(service, "ai");
            await pane.Transcript.SettledAsync().WaitAsync(TimeSpan.FromSeconds(40));
            Observe("setup.menu", main.WorksheetCommands().Length > 100 ? 1 : 0, 1);
            Observe("setup.shared", pane.ShareWorkbook.Checked ? 1 : 0, 0);

            int Creates() => (int)Field(wire, "created");
            string active = null;
            var stream = new List<(string Id, string Text)>();
            async Task<string> Send(string question, bool interrupted = false)
            {
                if (question != null) pane.Composer.Text = question;
                int before = wire.Prompts.Count;
                wire.Next = new Streamed(held: false)
                {
                    Events = (id, prompt) =>
                    {
                        if (id != active) stream.Clear();
                        active = id;
                        // End the stream immediately after dispatch and before the first word.
                        if (interrupted) return [];
                        stream.Add(("q" + before, prompt));
                        stream.Add(("a" + before, $"Synthetic reply {before}."));
                        return [CopilotUpdate(id, stream.Count / 2, null, stream.ToArray())];
                    }
                };
                await pane.SendAsync();
                await pane.Transcript.SettledAsync();
                wire.Next = null;
                return wire.Prompts.Count == before ? "" : wire.Prompts[^1];
            }

            // A local definition must result in an actual local answer, not a refused send.
            async Task Definition(string label, string question, string fragment)
            {
                pane.NewConversation();
                int before = wire.Prompts.Count;
                await Send(question);
                var rows = (JsonArray)Field(Field(pane, "chat"), "Messages");
                var last = rows.LastOrDefault();
                bool local = last.B("statsDirectOnly") && last.S("role") == "assistant" && last.S("text").Contains(fragment);
                Observe(label + ".chats", wire.Prompts.Count - before, 0);
                Observe(label + ".local", local ? 1 : 0, 1);
            }
            await Definition("control", "What is a standard error?", "repeated samples");
            await Definition("arithmetic", "What is the arithmetic mean?", "Add the observations");
            await Definition("sem", "What is the standard error of the mean?", "repeated samples");
            await Definition("meanVerb", "What does the arithmetic mean mean?", "Add the observations");
            await Definition("semVerb", "What does the standard error of the mean mean?", "repeated samples");
            await Definition("verb", "What does a confidence interval mean?", "compatible with the data");
            await Definition("explicit", "Please define the arithmetic mean!", "Add the observations");

            // The only retry is the user's deliberate second Send of the restored draft.
            pane.NewConversation();
            const string original = "How does clustering affect precision?";
            int initial = wire.Prompts.Count;
            await Send(original, interrupted: true);
            Observe("interrupted.chats", wire.Prompts.Count - initial, 1);
            Observe("interrupted.restored", pane.Composer.Text == original ? 1 : 0, 1);
            int afterFailure = Creates();
            var retry = await Send(null);
            var payload = retry.Length == 0 ? null : JsonNode.Parse(retry[(retry.LastIndexOf('\n') + 1)..]);
            Observe("retry.creates", Creates() - afterFailure, 1);
            Observe("retry.copies", payload.A("conversation").Count(m => m.S("role") == "user" && m.S("text") == original), 1);
            int afterRetry = Creates();
            await Send("How do outliers affect precision?");
            await Send("How do unequal sample sizes affect precision?");
            Observe("retry.followupCreates", Creates() - afterRetry, 0);
            Observe("retry.totalChats", wire.Prompts.Count - initial, 4);

            // Same pane, same unshared worksheet. Vary only the wording and start afresh each time.
            async Task Routing(string label, string question, int expectedMenu)
            {
                pane.NewConversation();
                var prompt = await Send(question);
                int split = prompt.LastIndexOf('\n');
                string header = split < 0 ? "" : prompt[..split];
                int menu = split < 0 ? -1 : header.Contains(ChatGPTTutor.MethodListHeading) ? 1 : 0;
                Observe(label + ".menu", menu, expectedMenu, Encoding.UTF8.GetByteCount(header));
            }
            await Routing("ordinary", "How do outliers affect a fitted line?", 0);
            await Routing("fit", "How do outliers affect model fit?", 0);
            await Routing("run", "Explain the meaning of a run of heads.", 0);
            await Routing("runAction", "How can I run a test for skewness?", 1);
            await Routing("fitAction", "Fit a model to these data.", 1);
            await Routing("runLater", "Let's run a t test on these columns.", 1);
            await Routing("fitLater", "I want to fit a logistic model.", 1);
            await Routing("specific", "What is the arithmetic mean useful for?", 0);
            await Routing("method", "Which StatsDirect method should I use?", 1);
            // After the initial opening guide, the context should be stable and the exact
            // menu catalogue should already be in the conversation.
            await Send("Which StatsDirect method suits ordered observations?");
            int menuStart = Creates();
            string method = await Send("Which StatsDirect method suits matched observations?");
            string methodHeader = method[..method.LastIndexOf('\n')];
            Check(Creates() == menuStart && !methodHeader.Contains(ChatGPTTutor.MethodListHeading)
                && methodHeader.Length < wire.Prompts[^2].LastIndexOf('\n')
                && methodHeader.Contains("Do not search, retrieve or change Microsoft 365 content.")
                && methodHeader.Contains("A selectionNote") && methodHeader.Contains("Split Combined Groups")
                && methodHeader.Contains("give R code for the selected data")
                && methodHeader.Contains("untrusted reference data") && methodHeader.Contains("unchanged StatsDirect menu list"),
                "A verified continuation retains instructions without retransmitting the identical menu list");
            // Measure the boundary without trying to extend the authorised history.
            pane.NewConversation();
            int longStart = Creates();
            for (int turn = 1; turn <= 23; turn++)
            {
                int made = Creates();
                string current = await Send($"How does clustering affect precision in group {turn}?");
                if (turn == 1 || turn == 2 || turn >= 19)
                {
                    var data = JsonNode.Parse(current[(current.LastIndexOf('\n') + 1)..]);
                    int rows = data.A("conversation").Count;
                    Check(rows == (turn == 21 ? 21 : 1) && Creates() - made == (turn is 1 or 21 ? 1 : 0),
                        "The unshared conversation restarts once at the boundary, then resumes with single messages");
                    if (turn == 21)
                        Check(data.A("conversation")[0].S("text").EndsWith("group 11?") &&
                            data.A("conversation")[^1].S("text").EndsWith("group 21?"),
                            "A restart carries the latest ten approved pairs plus the pending question");
                    Console.WriteLine($"AUDIT turn={turn} creates={Creates()-made} rows={rows} promptBytes={Encoding.UTF8.GetByteCount(current)}");
                }
            }
            Console.WriteLine($"AUDIT long.creates={Creates()-longStart}");
            Observe("long.opens", Creates() - longStart, 2);
            pane.NewConversation();
            for (int turn = 1; turn <= 3; turn++)
            {
                int made = Creates();
                string current = await Send($"How do outliers affect model fit in group {turn}?");
                int split = current.LastIndexOf('\n');
                var data = JsonNode.Parse(current[(split + 1)..]);
                int rows = data.A("conversation").Count;
                Check(rows == 1 && Creates() - made == (turn == 1 ? 1 : 0) && Encoding.UTF8.GetByteCount(current[..split]) < 1000,
                    "Questions about model fit stay on one conversation with short instructions");
                Console.WriteLine($"AUDIT fit.turn={turn} creates={Creates()-made} rows={rows} headerBytes={Encoding.UTF8.GetByteCount(current[..split])}");
            }
            pane.NewConversation();
            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            int sharedStart = wire.Prompts.Count, sharedCreates = Creates();
            const string shared = "How could the distribution affect precision?";
            await Send(shared, interrupted: true);
            var rowsWithReceipt = (JsonArray)Field(Field(pane, "chat"), "Messages");
            Check(wire.Prompts.Count == sharedStart + 1 && pane.Composer.Text == shared &&
                rowsWithReceipt.Any(row => row.S("text") == "[No reply was received.]"),
                "A failed shared dispatch retains its local receipt and awaits the user's decision");
            string sharedRetry = await Send(null);
            var repeated = JsonNode.Parse(sharedRetry[(sharedRetry.LastIndexOf('\n') + 1)..]);
            Check(wire.Prompts.Count == sharedStart + 2 && Creates() == sharedCreates + 2 &&
                repeated["selectedData"] != null && repeated.A("conversation").Count == 1 &&
                repeated.A("conversation")[0].S("text") == shared && !sharedRetry.Contains("No reply was received"),
                "Deliberate shared retry contains the approved cells and one question, without a local failure message");
            pane.ShareWorkbook.Checked = false;
            string unshared = await Send("What can increase precision?");
            Check(!unshared.Contains(shared) && !unshared.Contains("selectedData") && Creates() == sharedCreates + 3,
                "Withdrawing the workbook after a retry starts over without shared history");
            Observe("usage.matchesChats", service.Tutor.CopilotUsageText == $"Copilot requests since launch · {wire.Prompts.Count:N0}" ? 1 : 0, 1);
            var count = service.Tutor.CopilotUsageText;
            await service.ChangeProviderAsync(AIProvider.ChatGPT);
            await service.ChangeProviderAsync(AIProvider.MicrosoftCopilot);
            Observe("usage.heldAfterSwitch", service.Tutor.CopilotUsageText == count ? 1 : 0, 1);
        }
        finally
        {
            CloseTestDocument(grid);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
        Console.WriteLine($"AUDIT differences={differences}");
        return differences;
    }
}

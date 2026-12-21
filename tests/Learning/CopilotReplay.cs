using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class Program
{
    // Identical input for the pre-change and redesigned app. Questions reach the Windows pane,
    // including normal consent and selection checks. Only the final transport is synthetic.
    private static async Task TestCopilotReplay(frmMain main, bool expectLocal)
    {
        // Record the two different POSTs separately. A prompt byte is not a billable unit.
        int creates = 0, createBytes = 0, chatBytes = 0;
        List<string> prompts = [];
        List<(string Id, string Text)> stream = [];
        async Task<HttpResponseMessage> Respond(HttpRequestMessage request, CancellationToken token)
        {
            if (request.Method != HttpMethod.Post) throw new InvalidOperationException("Unexpected HTTP method.");
            string body = await request.Content.ReadAsStringAsync(token);
            if (request.RequestUri.AbsolutePath == "/rest/conversations")
            {
                if (body != "{}") throw new InvalidOperationException("Unexpected create payload.");
                createBytes += Encoding.UTF8.GetByteCount(body);
                stream.Clear();
                return new(HttpStatusCode.Created) { Content = new StringContent(JsonSerializer.Serialize(new { id = $"replay-{++creates}", turnCount = 0 })) };
            }
            if (request.RequestUri.AbsolutePath != $"/rest/conversations/replay-{creates}/chatOverStream")
                throw new InvalidOperationException("Unexpected chat address.");
            chatBytes += Encoding.UTF8.GetByteCount(body);
            string prompt = JsonNode.Parse(body)["message"].S("text");
            prompts.Add(prompt);
            stream.Add(("q" + stream.Count, prompt));
            stream.Add(("a" + stream.Count, $"Synthetic answer {stream.Count}."));
            return EventStream([CopilotUpdate($"replay-{creates}", stream.Count / 2, null, stream.ToArray())]);
        }
        var fixture = new CopilotFixture("copilot-replay")
        {
            Connection = (tenant, client, storage) => new CopilotClient(tenant, client, storage,
                new CopilotHttp(Respond), (_, _, _) => Task.FromResult(new CopilotClient.Grant(tenant, Ada.UserId, Ada.Email,
                    [CopilotClient.Scope], "SYNTHETIC", "SYNTHETIC_CACHE"u8.ToArray())))
        };
        using var service = UseService(main, "Copilot offline replay", fixture.Start(), []);
        var grid = (frmSpreadsheetGear)main.CreateGrid("Synthetic data");
        try
        {
            await service.ChangeProviderAsync(AIProvider.MicrosoftCopilot);
            await service.SignInAsync(main);
            EnsureWorksheetMethodMenus(main);
            Check(main.WorksheetCommands().Length > 100, "the replay loads the released StatsDirect method catalogue");
            grid.LoadLearningExample(new JsonArray(new JsonObject { ["title"] = "Response", ["values"] = new JsonArray(12, 15, 21, 24, 987654) }));
            var view = (WorkbookView)Field(grid, "workbookView");
            WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells["A2:A5"]; return true; });
            var pane = await OpenWorksheetAssistant(main, service, grid);
            async Task Replay(string label, params (string Question, string LocalMatch)[] cases)
            {
                pane.NewConversation();
                bool sharing = label != "unshared";
                pane.ShareWorkbook.Checked = sharing;
                if (sharing) pane.Acknowledge.Checked = true;
                int start = prompts.Count, began = creates;
                var messages = (JsonArray)Field(Field(pane, "chat"), "Messages");
                foreach (var (question, local) in cases)
                {
                    int calls = prompts.Count, newId = creates, emptyBody = createBytes, body = chatBytes;
                    pane.Composer.Text = question;
                    await pane.SendAsync();
                    bool handled = expectLocal && local != null;
                    string answer = messages.LastOrDefault().S("text");
                    Check(prompts.Count == calls + (handled ? 0 : 1) &&
                        messages.LastOrDefault().S("role") == "assistant" &&
                        (handled ? answer.Contains(local, StringComparison.OrdinalIgnoreCase) : prompts[^1].Contains(question)),
                        $"replay {label} / {question} / {(handled ? "local" : "remote")}");
                    var prompt = handled ? "" : prompts[^1];
                    int delimiter = prompt.LastIndexOf('\n');
                    int instructions = handled ? 0 : Encoding.UTF8.GetByteCount(prompt[..delimiter]);
                    int data = handled ? 0 : Encoding.UTF8.GetByteCount(prompt[(delimiter + 1)..]);
                    if (handled && creates != newId || label == "method" && !prompt.Contains(ChatGPTTutor.MethodListHeading)
                        || !expectLocal && !prompt.Contains(ChatGPTTutor.MethodListHeading))
                        throw new Exception("Unexpected creation or missing released method list in " + label);
                    Console.WriteLine($"WIRE\t{label}\t{question}\t{creates-newId}\t{prompts.Count-calls}\t{instructions}\t{data}\t{Encoding.UTF8.GetByteCount(prompt)}\t{createBytes-emptyBody}\t{chatBytes-body}");
                }
                int size = prompts.Skip(start).Sum(p => Encoding.UTF8.GetByteCount(p));
                Console.WriteLine($"MEASURE {label} questions={cases.Length} creates={creates-began} requests={prompts.Count-start} promptBytes={size}");
                if (label == "unshared")
                    Check(creates - began == (expectLocal ? 1 : cases.Length), "unshared conversation count agrees with the tested version");
            }
            await Replay("routine",
                ("What is a paired t test?", "difference within each pair"),
                ("How many observations are needed for stable inference with this design?", null),
                ("Summarise the selection.", "count = 4"),
                ("What is the mean of the selected values?", "mean = 18"),
                ("Median of the selection", "median = 18"),
                ("What is a standard deviation?", "spread"),
                ("What is a standard error?", "repeated samples"),
                ("What is a confidence interval?", "compatible"),
                ("What is a P value?", "null hypothesis"),
                ("Define statistical power.", "probability"));
            await Replay("mixed",
                ("What is the median of the selected data?", "median = 18"),
                ("How should I investigate influential observations?", null),
                ("Define standard error.", "repeated samples"),
                ("Compare permutation and bootstrap strategies.", null),
                ("Interpret a small P value in an exploratory study.", null),
                ("Count the selected cells.", "count = 4"));
            await Replay("specialist",
                ("Discuss robust inference with repeated measurements.", null),
                ("Give R code for a bootstrap of my observations.", null),
                ("How would clustering affect that estimate?", null),
                ("Describe a Bayesian alternative with a sensitivity analysis.", null));
            // Keep these controls separate from the original 20-question comparison.
            await Replay("method", ("Which StatsDirect method should I use?", null));
            await Replay("unshared",
                ("How should I investigate influential observations?", null),
                ("How could clustering affect precision?", null),
                ("How do outliers affect precision?", null));
            Check(fixture.ChatGPT.Questions == 0 && prompts.All(p => !p.Contains("987654")),
                "all replays use only synthetic Copilot and exclude the unselected row");
        }
        finally
        {
            CloseTestDocument(grid);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }
}

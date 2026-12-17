using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;

internal static partial class Program
{
    /// <summary>The real Microsoft Copilot client, which also keeps each reply as Copilot wrote it.</summary>
    private sealed class RecordedCopilot(CopilotClient client, List<string> replies) : ICopilotClient
    {
        public string AccountId => client.AccountId;
        public string DisplayName => client.DisplayName;
        public Task<bool> SignInAsync(bool interactive, bool switchAccount, CancellationToken token) => client.SignInAsync(interactive, switchAccount, token);
        public Task SignOutAsync() => client.SignOutAsync();
        public async Task<string> AskAsync(string prompt, CancellationToken token, Action checkBeforeSend, Action sent)
        {
            string reply = await client.AskAsync(prompt, token, checkBeforeSend, sent);
            replies.Add(reply);
            return reply;
        }
        public void Dispose() => client.Dispose();
    }

    /// <summary>Keeps the text of each answer as Claude wrote it. Requests, and so the key, are never kept.</summary>
    private sealed class RecordedClaude(List<string> replies) : DelegatingHandler(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var response = await base.SendAsync(request, token);
            if (request.Method != HttpMethod.Post || !response.IsSuccessStatusCode) return response;
            await response.Content.LoadIntoBufferAsync(token);
            if (JsonNode.Parse(await response.Content.ReadAsStringAsync(token))?["content"] is JsonArray parts)
                replies.Add(string.Concat(parts.Where(part => part.S("type") == "text").Select(part => part.S("text"))));
            return response;
        }
    }

    /// <summary>
    /// Asks the real Microsoft Copilot, or Claude, for R about made-up figures, through the worksheet pane, and runs what Open in R would hold.
    /// Copilot needs the policy of this computer and one Microsoft sign-in; Claude needs the key that StatsDirect saved.
    /// Either is kept in STATSDIRECT_LIVE_STORAGE for the next run.
    /// STATSDIRECT_LIVE_SIGNIN=1 opens the sign-in page when there is none. The account is never written out.
    /// </summary>
    private static async Task RunLiveAI(frmMain main, AIProvider provider)
    {
        string storage = Environment.GetEnvironmentVariable("STATSDIRECT_LIVE_STORAGE")
            ?? throw new Exception("STATSDIRECT_LIVE_STORAGE must name the folder that keeps the test sign-in.");
        Directory.CreateDirectory(storage);
        var replies = new List<string>();
        string live = provider == AIProvider.Claude ? "claude-live" : "copilot-live";
        var mock = new MockProvider(live);
        using var tutor = new ChatGPTTutor(Environment.GetEnvironmentVariable("STATSDIRECT_TEST_NODE"), provider == AIProvider.Claude ? storage : mock.Storage,
            Path.Combine(AppContext.BaseDirectory, "Tutor"), Path.Combine(AppContext.BaseDirectory, "mock-server.mjs"), "--accounts", Path.GetDirectoryName(mock.Trace))
        {
            ReadSecurityLevel = () => AISecurityLevel.Unrestricted,
            ReadWorkspaceId = () => null,
            ClaudeFactory = () => new ClaudeClient(new RecordedClaude(replies)),
            CopilotFactory = (tenant, client, _) => new RecordedCopilot(new CopilotClient(tenant, client, storage), replies)
        };
        using var service = UseService(main, live + " Learning", tutor, []);
        var grid = (frmSpreadsheetGear)main.CreateGrid("Made-up peak flow");
        try
        {
            double[] before = [310, 242, 340, 388, 294, 253, 391, 401, 287], after = [212, 188, 260, 371, 271, 238, 285, 310, 266];
            grid.LoadLearningExample(new JsonArray(
                new JsonObject { ["title"] = "Before", ["values"] = new JsonArray([.. before.Select(v => (JsonNode)v)]) },
                new JsonObject { ["title"] = "After", ["values"] = new JsonArray([.. after.Select(v => (JsonNode)v)]) }));
            var view = (WorkbookView)Field(grid, "workbookView");
            await service.ChangeProviderAsync(provider);
            await service.CheckConnectionAsync();
            if (!tutor.Connected && provider == AIProvider.MicrosoftCopilot && Environment.GetEnvironmentVariable("STATSDIRECT_LIVE_SIGNIN") == "1") await service.SignInAsync(main);
            Check(tutor.Provider == provider && tutor.Connected, "the real " + tutor.ProviderName + " is connected");
            var pane = await OpenWorksheetAssistant(main, service, grid);
            WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells["A2:B10"]; return true; });
            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            var messages = (JsonArray)Field(Field(pane, "chat"), "Messages");
            string[] questions =
            [
                "These are paired measurements before and after treatment. Give me R code for a paired t test and a 95% confidence interval.",
                "Suggest a Bayesian alternative to the paired t test for these data, with R code.",
                "Give me R code for limits of agreement between the two columns, with a plot.",
                "Give me R code that reshapes the two columns to long format and draws a box plot for each.",
                "Give me R code for a bootstrap confidence interval for the mean difference, using base R only.",
                "Give me R code for a Wilcoxon signed ranks test and its confidence interval."
            ];
            int failed = 0, joined = 0;
            for (int i = 0; i < questions.Length; i++)
            {
                string name = live + "-" + (i + 1);
                try
                {
                    int had = messages.Count, asked = replies.Count;
                    pane.Composer.Text = questions[i];
                    await pane.SendAsync();
                    await pane.Transcript.SettledAsync();
                    if (replies.Count != asked + 1 || messages.Count <= had) throw new Exception("No reply: " + ((Label)Field(pane, "status")).Text);
                    string shown = messages.Last(message => message.S("role") == "assistant").S("text");
                    string folder = Path.Combine(artifacts, name);
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(Path.Combine(folder, "reply.md"), replies[^1]);
                    if (shown != replies[^1]) { joined++; File.WriteAllText(Path.Combine(folder, "shown.md"), shown); }
                    if (ConversationRScript.Blocks(shown).Length == 0) throw new Exception("The reply has no R code.");
                    await RunConversationR(ConversationRScript.Build(messages, messages.Count - 1, currentReplyOnly: true), name, "cat('LIVE_OK\\n')", "LIVE_OK");
                }
                catch (Exception ex) { failed++; Console.WriteLine($"LIVE FAULT {name}: {ex.Message}"); }
            }
            Console.WriteLine($"LIVE {questions.Length} questions, {failed} failed, {joined} replies with brackets joined");
            Check(failed == 0, "every script that the real " + tutor.ProviderName + " wrote runs in R");
        }
        finally
        {
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }
}

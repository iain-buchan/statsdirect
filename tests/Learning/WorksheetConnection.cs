using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private static async Task TestWorksheetConnectionWait(frmMain main)
    {
        string directory = Path.Combine(root, "worksheet-connection");
        Directory.CreateDirectory(directory);
        string trace = Path.Combine(directory, "wire.jsonl");
        File.WriteAllText(trace, "");
        string gate = Path.Combine(directory, "account-release");
        string node = Environment.GetEnvironmentVariable("STATSDIRECT_TEST_NODE")
            ?? throw new InvalidOperationException("Set STATSDIRECT_TEST_NODE to the Node executable.");
        using var tutor = new ChatGPTTutor(node, Path.Combine(directory, "account"), Path.Combine(AppContext.BaseDirectory, "Tutor"),
            Path.Combine(AppContext.BaseDirectory, "mock-server.mjs"), "--worksheet-analysis-probe", trace, "--account-gate=" + gate)
        {
            ReadSecurityLevel = () => AISecurityLevel.Unrestricted,
            ReadWorkspaceId = () => null
        };
        using var service = new LearningService(main, directory, tutor);
        typeof(frmMain).GetField("learning", Members)!.SetValue(main, service);
        var grid = (frmSpreadsheetGear)main.CreateGrid("Worksheet connection test");
        var configuration = service.ConfigureTutorAsync(main);
        const string draft = "Does my draft stay here while ChatGPT connects?";
        int Requests(string method) => ReadWorksheetTrace(trace).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Count(line => JsonNode.Parse(line).S("method") == method);
        try
        {
            await Wait(() => Requests("account/read") == 1, "the explicit ChatGPT connection starts one account check");
            var pane = await OpenWorksheetAssistant(main, service, grid);
            var connect = (ToolStripMenuItem)Field(pane, "connection");
            pane.Composer.Text = draft;
            await CheckWaiting(pane, connect, 1);

            File.WriteAllText(gate + "-1", "");
            try { await configuration; throw new InvalidOperationException("The mock connection should fail."); }
            catch (IOException) { }
            Check(connect.Enabled && connect.Text == "Use my ChatGPT" && pane.Send.Enabled && pane.Composer.Text == draft,
                "a failed connection restores the sign-in controls and preserves the worksheet draft");

            service.ShowWorksheetAI(grid);
            await Wait(() => Requests("account/read") == 2, "opening AI Assist checks the saved account again");
            await CheckWaiting(pane, connect, 2);
            File.WriteAllText(gate + "-2", "");
            await Wait(() => tutor.Email == "mock@example.invalid" && pane.Send.Enabled && pane.Send.Text == "Send",
                "the cached account restores Send automatically when it connects");
            Check(connect.Enabled && connect.Text == "ChatGPT connection…" && pane.Composer.Text == draft
                && Requests("account/login/start") == 0 && Requests("turn/start") == 0,
                "a successful connection preserves the draft without opening sign-in or sending a question");

            async Task CheckWaiting(ScriptAIPane assistant, ToolStripMenuItem button, int accountReads)
            {
                Check(!button.Enabled && button.Text == "Connecting to ChatGPT…" &&
                    !assistant.Send.Enabled && assistant.Send.Text == "Connecting…",
                    "AI Assist shows connection progress and disables both ways of starting it again");
                button.PerformClick();
                assistant.Send.PerformClick();
                Check(assistant.ComposerKey(Keys.Enter), "Enter is handled in the draft while connecting");
                await assistant.SendAsync().WaitAsync(TimeSpan.FromSeconds(2));
                await Task.Delay(100);
                Check(Requests("account/read") == accountReads && Requests("account/login/start") == 0 && Requests("turn/start") == 0,
                    "repeat connection clicks and Enter do not start another read, sign-in or question");
            }
        }
        finally
        {
            CloseTestDocument(grid);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }
}

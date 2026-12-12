using StatsDirect.UI;
using StatsDirect.UI.Learning;

internal static partial class Program
{
    private static async Task TestWorksheetConnectionWait(frmMain main)
    {
        var provider = new MockProvider("worksheet-connection") { Saved = Ada };
        provider.Set("read", "hold");
        var pages = new List<Uri>();
        using var tutor = provider.Start();
        using var service = UseService(main, "Worksheet Connection Learning", tutor, pages);
        var grid = (frmSpreadsheetGear)main.CreateGrid("Worksheet connection test");
        const string draft = "Does my draft stay here while ChatGPT connects?";
        try
        {
            var pane = await OpenWorksheetAssistant(main, service, grid);
            await Wait(() => provider.Requests("account/read") == 1, "opening AI Assist checks the saved sign-in once");
            pane.Composer.Text = draft;
            await CheckWaiting(1);

            provider.Set("read", "unreachable");
            await Wait(() => tutor.State == AIConnectionState.Offline && pane.Send.Enabled, "the check fails");
            Check(pane.Send.Text == "Retry" && pane.Composer.Text == draft && ((Label)Field(pane, "status")).Text == AIConnectionText.Offline,
                "a failed check offers Retry, says why and preserves the worksheet draft");

            provider.Set("read", "hold");
            service.ShowWorksheetAI(grid);
            await Wait(() => provider.Requests("account/read") == 2, "opening AI Assist again checks the saved sign-in again");
            await CheckWaiting(2);
            provider.Set("read", null);
            await Wait(() => tutor.Connected && pane.Send.Enabled && pane.Send.Text == "Send", "the saved account restores Send by itself when it connects");
            Check(pane.Composer.Text == draft && provider.SignIns == 0 && provider.Questions == 0 && pages.Count == 0,
                "a successful connection preserves the draft without opening a sign-in page or sending a question");

            async Task CheckWaiting(int reads)
            {
                Check(!pane.Send.Enabled && pane.Send.Text == "Connecting to ChatGPT…", "AI Assist shows that it is connecting");
                pane.Send.PerformClick();
                Check(pane.ComposerKey(Keys.Enter), "Enter is handled in the draft while connecting");
                await pane.SendAsync().WaitAsync(TimeSpan.FromSeconds(2));
                await Task.Delay(100);
                Check(provider.Requests("account/read") == reads && provider.SignIns == 0 && provider.Questions == 0 && pane.Composer.Text == draft,
                    "repeated clicks and Enter do not start another check, a sign-in or a question");
            }
        }
        finally
        {
            CloseTestDocument(grid);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }
}

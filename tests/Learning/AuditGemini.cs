using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;
using System.Windows.Forms;

internal static partial class Program
{
    private static async Task AuditGemini(frmMain main)
    {
        var previous = Field(main, "learning");
        var fixture = new GeminiFixture();
        using var service = UseService(main, nameof(AuditGemini), fixture.Start(), []);
        frmSpreadsheetGear grid = null;
        ScriptAIPane pane = null;
        Task sending = null;
        var guard = TimeSpan.FromSeconds(8);
        string stage = "setup";
        bool draftPassed = false, closePassed = false;
        try
        {
            // Only the existing in-memory fake pipe can handle this fixture's connection.
            Check(service.Tutor.IsGemini, "Synthetic Gemini connected");
            await service.Tutor.SignInAsync().WaitAsync(guard);
            grid = (frmSpreadsheetGear)main.CreateGrid(nameof(AuditGemini));
            pane = await OpenWorksheetAssistant(main, service, grid);
            pane.ShareWorkbook.Checked = false;

            stage = "draft";
            string first = nameof(AuditGemini) + nameof(Math.Round);
            string second = nameof(AuditGemini) + nameof(Math.Sqrt);
            fixture.Fault = "blocked-write";
            pane.Composer.Text = first;
            sending = pane.SendAsync();
            await fixture.PipeBlocked.WaitAsync(guard);
            var stop = (Button)Field(pane, "stop");
            bool editable = pane.Composer.Visible && pane.Composer.Enabled && !pane.Composer.ReadOnly;
            bool canStop = stop.Visible && stop.Enabled;
            if (editable) pane.Composer.Text = second;
            if (canStop) stop.PerformClick(); else pane.Stop();
            await sending.WaitAsync(guard);
            await pane.Transcript.SettledAsync().WaitAsync(guard);
            var chat = Field(pane, "chat");
            bool originalVisible = pane.Composer.Text == first
                || (await pane.Transcript.TextAsync()).Contains(first, StringComparison.Ordinal);
            var history = (JsonArray)Field(chat, "Messages");
            bool originalStored = history.Any(m => m.S("role") == "user" && m.S("text") == "Unsent draft\n" + first
                && m.B("statsDirectOnly") && m["rSource"] == null);
            bool nextVisible = pane.Composer.Text == second;
            bool claimsKept = ((Label)Field(pane, "status")).Text.Contains("kept here", StringComparison.OrdinalIgnoreCase);
            bool ready = pane.Send.Enabled && !stop.Visible && Field(pane, "pending") == null;
            bool pass = canStop && editable && ready && nextVisible && originalVisible && originalStored;
            draftPassed = pass;
            Console.WriteLine($"AUDIT draft pass={pass} editable={editable} stop={canStop} ready={ready} firstVisible={originalVisible} firstStored={originalStored} nextVisible={nextVisible} claimsKept={claimsKept}");

            // A deliberate Send of the newer draft must never revive the unsent one.
            stage = "next";
            fixture.Fault = null;
            int prior = fixture.Questions.Count;
            await pane.SendAsync().WaitAsync(guard);
            Check(fixture.Questions.Count == prior + 1 && fixture.Questions.Last() == second,
                "Resuming after Stop sends only the chosen new question");

            // With no competing draft the original question belongs in the composer.
            stage = "restore";
            fixture.Fault = "blocked-write";
            string third = nameof(AuditGemini) + nameof(Math.Min);
            pane.Composer.Text = third;
            sending = pane.SendAsync();
            await fixture.PipeBlocked.WaitAsync(guard);
            stop.PerformClick();
            await sending.WaitAsync(guard);
            Check(pane.Composer.Text == third && !history.Any(m => m.S("text").Contains(third)),
                "Ordinary Stop restores a single draft with no duplicate transcript row");

            // Exercise the same exit hook as FormClosed without ending the test process.
            stage = "close";
            int before = fixture.Questions.Count, closed = fixture.Closed;
            fixture.Fault = "blocked-read";
            pane.Composer.Text = nameof(AuditGemini) + nameof(Math.Max);
            sending = pane.SendAsync();
            await fixture.PipeBlocked.WaitAsync(guard);
            bool pending = Field(pane, "pending") != null && !sending.IsCompleted;
            service.CloseAtExit();
            await sending.WaitAsync(guard);
            bool released = Field(pane, "pending") == null;
            bool once = fixture.Closed == closed + 1;
            bool noReplay = fixture.Questions.Count == before + 1;
            closePassed = pending && released && once && noReplay;
            Console.WriteLine($"AUDIT close pass={pending && released && once && noReplay} pendingBefore={pending} released={released} closedOnce={once} noReplay={noReplay}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"AUDIT {stage} pass=False timeout={ex is TimeoutException} cancelled={ex is OperationCanceledException}");
        }
        finally
        {
            fixture.Fault = null;
            try
            {
                pane?.Stop();
                service.CloseAtExit();
                if (sending != null) await sending.WaitAsync(guard);
            }
            catch (Exception) { Console.WriteLine("AUDIT settle pass=False"); }
            try { if (grid is { IsDisposed: false }) CloseTestDocument(grid); }
            finally { typeof(frmMain).GetField("learning", Members)!.SetValue(main, previous); }
        }
        Check(closePassed, "Close releases the pending mock reply once without retrying");
        Check(draftPassed, "Stopping an unsent question retains it alongside the new draft");
    }
}

using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    /// <summary>
    /// Claude and Gemini answer on this computer what Copilot does: what a common term means and what the selected
    /// numbers come to. Nothing is sent for such a question, and the user can still send it to the provider.
    /// </summary>
    private static async Task TestLocalAnswers(frmMain main, AIProvider provider)
    {
        string name = provider == AIProvider.Claude ? "Claude" : "Gemini";
        var claude = provider == AIProvider.Claude ? new ClaudeFixture("claude-local") : null;
        var gemini = claude == null ? new GeminiFixture() : null;
        var pages = claude?.Pages ?? [];
        using var service = UseService(main, name + " local answers", claude?.Start() ?? gemini.Start(), pages);
        int Requests() => claude?.Prompts.Count ?? gemini.Questions.Count;
        string LastRequest() => claude != null ? claude.Prompts.Last() : gemini.Questions.Last();
        var grid = (frmSpreadsheetGear)main.CreateGrid("Private workbook");
        try
        {
            if (claude != null)
            {
                await service.ChangeProviderAsync(AIProvider.Claude);
                await service.Tutor.ConnectClaudeAsync(ClaudeFixture.Key, CancellationToken.None);
            }
            else await service.Tutor.SignInAsync();
            Check(service.Tutor.Connected && service.Tutor.UsesSnapshots && (claude != null ? service.Tutor.IsClaude : service.Tutor.IsGemini),
                name + " is connected for the answers on this computer");
            grid.LoadLearningExample(new JsonArray(new JsonObject { ["title"] = "PRIVATE_LABEL", ["values"] = new JsonArray(10, 20, 30, 999666) }));
            var view = (WorkbookView)Field(grid, "workbookView");
            WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells["A2:A4"]; return true; });
            var pane = await OpenWorksheetAssistant(main, service, grid);
            var messages = (JsonArray)Field(Field(pane, "chat"), "Messages");
            var status = (Label)Field(pane, "status");
            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            async Task Ask(string question)
            {
                pane.Composer.Text = question;
                await pane.SendAsync();
            }
            var more = ((Control)Field(pane, "view")).Controls.OfType<ToolStrip>().Single().Items.OfType<ToolStripDropDownButton>().Single();
            // The menu sets its items as it opens.
            void OpenMore() => typeof(ToolStripDropDownItem).GetMethod("OnDropDownShow", Members)!.Invoke(more, [EventArgs.Empty]);
            var quick = (ToolStripMenuItem)more.DropDownItems["copilotQuick"];
            var draft = (ToolStripMenuItem)more.DropDownItems["copilotDraft"];
            ToolStripMenuItem Quick(string label) => quick.DropDownItems.OfType<ToolStripMenuItem>().Single(x => x.Text == label);
            OpenMore();
            Check(quick.Available && quick.Enabled && draft.Available && !draft.Enabled && draft.Text == "Prepare draft for " + name
                && !more.DropDownItems["copilotUsage"].Available && Quick("Summarise the selection").Available
                && !Quick("Explain the latest paired t test").Available && Quick("P value").Available,
                $"the More menu offers {name} the quick answers and a draft for {name}, without Copilot's credits line or its paired t test explanation");

            Quick("Standard deviation").PerformClick();
            Check(pane.Composer.Text == "What is a standard deviation?" && Requests() == 0
                && status.Text.Contains("stay on this computer"), $"choosing a quick answer with {name} prepares a draft without sending");
            pane.Composer.Text += " How should I handle clustering?";
            await pane.SendAsync();
            Check(Requests() == 0 && pane.Composer.Text.EndsWith("clustering?") && status.Text.Contains("draft has changed"),
                $"an edited quick draft does not silently become a request to {name}");
            await Ask("What is a standard deviation?");
            Check(Requests() == 0 && messages.Last().B("statsDirectOnly") && messages.Last().S("text").StartsWith("**StatsDirect · on this computer**")
                && messages.Last().S("text").Contains("spread of individual observations")
                && status.Text == $"Answered on this computer. Nothing was sent to {name}." && pane.Composer.TextLength == 0,
                $"a definition is answered on this computer, sends nothing to {name} and says so");
            await Ask("Summarise my selection.");
            string summary = messages.Last().S("text");
            Check(Requests() == 0 && summary.Contains("mean = 20") && !summary.Contains("999666") && !summary.Contains("PRIVATE_LABEL")
                && messages.Last().B("statsDirectOnly"), $"the selected numbers are summarised on this computer with {name}, and nothing is sent");
            pane.ShareWorkbook.Checked = false;
            await Ask("Summarise my selection.");
            Check(Requests() == 0 && !messages.Last().S("text").Contains("mean = 20") && messages.Last().S("text").Contains("available selection"),
                $"with the workbook no longer shared no summary is made, and nothing is sent to {name}");
            if (claude != null)
            {
                await Ask("Help me choose a statistical method.");
                var guide = await WaitForWorksheetAction(pane, "clarify");
                Check(Requests() == 0 && guide.A("choices").Count > 1, "the typed request for a method opens the method guide with Claude and sends nothing");
                pane.NewConversation();
                messages = (JsonArray)Field(Field(pane, "chat"), "Messages");
            }

            // The same question goes to the provider when the user asks for that.
            pane.Composer.Text = "What is a median?";
            OpenMore();
            Check(draft.Enabled && !quick.Enabled, $"a typed question can be prepared as a draft for {name}");
            draft.PerformClick();
            Check(pane.Composer.Text == $"Ask {name}: What is a median?" && Requests() == 0
                && status.Text == "Review sharing before pressing Send. " + (claude != null
                    ? "This request is charged to your Claude API key." : "This request counts towards Google's usage limits."),
                $"the draft for {name} names the provider and says what a request costs");
            OpenMore();
            Check(!draft.Enabled, $"a draft for {name} is not prepared twice");
            await pane.SendAsync();
            await Wait(() => Field(pane, "pending") == null && Requests() == 1, $"the prepared draft is sent to {name}");
            Check(LastRequest().Contains("What is a median?") && messages.Last().S("role") == "assistant" && !messages.Last().B("statsDirectOnly")
                && new[] { "standard deviation", "mean = 20", "999666", "PRIVATE_LABEL", "Summarise my selection", "on this computer" }
                    .All(m => !LastRequest().Contains(m, StringComparison.OrdinalIgnoreCase)),
                $"the question sent to {name} carries none of the exchanges that stayed on this computer");

            if (claude != null) claude.Level = AISecurityLevel.DataSharingRestricted; else gemini.Level = AISecurityLevel.DataSharingRestricted;
            pane.UpdateConnection();
            await Ask("Summarise my selection.");
            Check(Requests() == 1 && messages.Last().S("text").Contains("restricts document access"),
                $"restricted sharing blocks the summary on this computer with {name} too");
            if (claude != null) claude.Level = AISecurityLevel.AIRestricted; else gemini.Level = AISecurityLevel.AIRestricted;
            pane.UpdateConnection();
            int old = messages.Count;
            await Ask("What is a median?");
            Check(Requests() == 1 && messages.Count == old, $"with AI disabled no answer is made on this computer for {name}");
        }
        finally
        {
            CloseTestDocument(grid);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }
}

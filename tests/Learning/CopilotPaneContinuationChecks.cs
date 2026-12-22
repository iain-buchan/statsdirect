using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private static async Task TestCopilotPaneContinuation(frmMain main)
    {
        // The real worksheet, sharing controls, projection and transport over fake sign-in and HTTP.
        var wire = new CopilotWire();
        var fixture = new CopilotFixture("copilot-pane-continuation")
        {
            Connection = (tenant, client, storage) => wire.Connect(tenant, client, storage)
        };
        using var service = UseService(main, "Copilot pane continuation", fixture.Start(), fixture.Pages);
        var grid = (frmSpreadsheetGear)main.CreateGrid("PANE_PRIVATE_WORKBOOK");
        try
        {
            await service.ChangeProviderAsync(AIProvider.MicrosoftCopilot);
            await service.SignInAsync(main);
            grid.LoadLearningExample(new JsonArray(new JsonObject
            {
                ["title"] = "PANE_PRIVATE_COLUMN", ["values"] = new JsonArray(917313, 283819, 427279)
            }));
            var view = (WorkbookView)Field(grid, "workbookView");
            WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells["A2:A3"]; return true; });
            var pane = await OpenWorksheetAssistant(main, service, grid);
            var messages = (JsonArray)Field(Field(pane, "chat"), "Messages");
            var ids = new List<string>();
            var remote = new List<(string Id, string Text)>();
            async Task<JsonNode> Ask(string question, string answer)
            {
                int before = wire.Prompts.Count;
                wire.Next = new Streamed(held: false)
                {
                    Events = (id, prompt) =>
                    {
                        if (id != ids.LastOrDefault()) remote.Clear();
                        ids.Add(id);
                        remote.Add(("q" + before, prompt));
                        remote.Add(("a" + before, answer));
                        return [CopilotUpdate(id, remote.Count / 2, null, remote.ToArray())];
                    }
                };
                pane.Composer.Text = question;
                await pane.SendAsync();
                await pane.Transcript.SettledAsync();
                Check(wire.Prompts.Count == before + 1 && wire.Prompts[^1].Contains(question) &&
                    messages.LastOrDefault().S("role") == "assistant" && messages.LastOrDefault().S("text") == answer,
                    "the pane receives one synthetic Copilot answer for " + question);
                string prompt = wire.Prompts[^1];
                return JsonNode.Parse(prompt[(prompt.LastIndexOf('\n') + 1)..]);
            }

            Check(!pane.ShareWorkbook.Checked && !service.Sharing.Accepts([grid.Id()]),
                "the worksheet starts with no workbook grant");
            await Ask("How should I investigate influential observations?", "FIRST_UNSHARED_ANSWER");
            var next = await Ask("How could clustering affect precision?", "SECOND_UNSHARED_ANSWER");
            Check(ids.SequenceEqual(["wire-1", "wire-1"]) && next.A("conversation").Count == 1 &&
                !wire.Prompts[1].Contains("influential observations") && !wire.Prompts[1].Contains("FIRST_UNSHARED_ANSWER") &&
                wire.Prompts.All(p => !p.Contains("PANE_PRIVATE_") && !p.Contains("917313") && !p.Contains("283819")),
                "two unshared pane questions use one Copilot conversation without resending the history or worksheet");

            pane.ShareWorkbook.Checked = true;
            pane.Acknowledge.Checked = true;
            var shared = await Ask("SHARED_PROBE Discuss skewness in the selected values.", "SHARED_REPLY_917313");
            Check(ids[^1] == "wire-2" && shared["selectedData"].A("columns").Single().S("title") == "PANE_PRIVATE_COLUMN"
                && wire.Prompts[^1].Contains("917313") && wire.Prompts[^1].Contains("283819") && !wire.Prompts[^1].Contains("427279"),
                "granting access opens a separate conversation with the selected values and no adjacent row");

            pane.ShareWorkbook.Checked = false;
            var withdrawn = await Ask("WITHDRAWN_FIRST Explain robustness in small samples.", "WITHDRAWN_ANSWER");
            var later = await Ask("WITHDRAWN_NEXT How do outliers affect precision?", "FINAL_ANSWER");
            Check(ids.Skip(3).SequenceEqual(["wire-3", "wire-4"]) &&
                new[] { withdrawn, later }.All(p => p.A("conversation").Count == 1 && p["selectedData"] == null) &&
                wire.Prompts.Skip(3).All(p => !p.Contains("PANE_PRIVATE_") && !p.Contains("917313") && !p.Contains("283819") &&
                    !p.Contains("SHARED_PROBE") && !p.Contains("SHARED_REPLY")) &&
                !wire.Prompts[^1].Contains("WITHDRAWN_FIRST") && !wire.Prompts[^1].Contains("WITHDRAWN_ANSWER"),
                "after withdrawal each question stands alone, with no shared conversation, values or previous reply");
        }
        finally
        {
            CloseTestDocument(grid);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }
}

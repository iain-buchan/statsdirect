using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private static async Task<int> AuditLearningNotice(frmMain main)
    {
        int issues = 0;
        foreach (var provider in new[] { AIProvider.Claude, AIProvider.MicrosoftCopilot, AIProvider.Gemini })
        {
            var claude = provider == AIProvider.Claude ? new ClaudeFixture("learning-size-claude") : null;
            var ms = provider == AIProvider.MicrosoftCopilot ? new CopilotFixture("learning-size-ms") { Saved = true } : null;
            var google = provider == AIProvider.Gemini ? new GeminiFixture() : null;
            using var service = UseService(main, "AuditLearning-" + provider, claude?.Start() ?? ms?.Start() ?? google.Start(), []);
            var prompts = claude?.Prompts ?? ms?.Prompts ?? google.Questions;
            var grid = (frmSpreadsheetGear)main.CreateGrid("AuditCounts");
            try
            {
                if (google != null) await service.Tutor.SignInAsync();
                else await service.ChangeProviderAsync(provider);
                if (claude != null) await service.Tutor.ConnectClaudeAsync(ClaudeFixture.Key, default);
                Check(service.Tutor.Connected && service.Tutor.Provider == provider, "synthetic provider is active");
                grid.LoadLearningExample(new JsonArray(new JsonObject { ["title"]="Measure", ["values"]=new JsonArray(5,9) }));
                var workbook = (WorkbookView)Field(grid, "workbookView");
                WithWorksheet(workbook, sheet => { sheet.Cells["A2:A4001"].Value=3; workbook.RangeSelection=sheet.Cells["A2"]; return true; });
                service.Show(false);
                var page=service.View;
                await page.Ready.Task.WaitAsync(TimeSpan.FromSeconds(40));
                await JS(page, "document.querySelector('[data-lesson=precision]').click()");
                service.ConfirmSharing = _ => LearningService.SharingDecision.Share;
                page.SourceId = grid.Id();
                service.RefreshWorkspace();
                await LearningAsk(service, page, "Describe my data briefly.");
                var prompt = prompts.Single();
                string body = prompt[(prompt.LastIndexOf('\n') + 1)..];
                var payload = body.StartsWith('{') ? JsonNode.Parse(body) : null;
                bool cells = payload?["selectedData"] != null;
                Check(prompt.Contains("Describe my data briefly."), "Question reached the test fixture");
                var names = service.State.A("conversation").Last().A("workspaceSources");
                bool flagged = names.Count == 1 && names[0].GetValue<string>() == grid.Text + " (no cells sent)";
                bool notice = (await JS(page, "document.body.innerText.includes('No cells went') || document.body.innerText.includes('too large to send')")).GetValue<bool>();
                Console.WriteLine($"AUDIT Learning {provider} calls={prompts.Count} cells={cells} flagged={flagged} notice={notice}");
                if (cells || !flagged || !notice) issues++;

                // A fresh, valid selection should not inherit the omission label or
                // incorporate the warning into its provider-visible history.
                WithWorksheet(workbook, sheet => { workbook.RangeSelection=sheet.Cells["A2:A3"]; return true; });
                page.SourceId = grid.Id();
                service.RefreshWorkspace();
                await LearningAsk(service, page, "Describe just those selected cells.");
                var next = prompts.Last();
                var sent = JsonNode.Parse(next[(next.LastIndexOf('\n') + 1)..]);
                var receipt = service.State.A("conversation").Last().A("workspaceSources");
                Check(prompts.Count == 2 && sent["selectedData"]?.A("columns").Single().A("values").Count == 2
                    && !next.Contains("(no cells sent)") && !next.Contains("No cells went") &&
                    receipt.Count == 1 && receipt[0].GetValue<string>() == grid.Text,
                    "A valid selection after omission sends two cells with an ordinary receipt for " + provider);
            }
            finally
            {
                CloseTestDocument(grid);
                typeof(frmMain).GetField("learning", Members)!.SetValue(main,null);
            }
        }
        return issues;
    }
}

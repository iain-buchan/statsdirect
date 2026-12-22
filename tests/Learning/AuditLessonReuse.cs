using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private static async Task AuditLessonReuse(frmMain main)
    {
        var wire = new CopilotWire();
        var fixture = new CopilotFixture("lesson-reuse")
        {
            Connection = (a, b, folder) => wire.Connect(a, b, folder)
        };
        using var service = UseService(main, "Lesson reuse", fixture.Start(), fixture.Pages);
        var grid = (frmSpreadsheetGear)main.CreateGrid("LESSON_PRIVATE_BOOK");
        try
        {
            await service.ChangeProviderAsync(AIProvider.MicrosoftCopilot);
            await service.SignInAsync(main);
            grid.LoadLearningExample(new JsonArray(new JsonObject
            {
                ["title"] = "LESSON_PRIVATE_COLUMN", ["values"] = new JsonArray(718235, 631873, 928511)
            }));
            var book = (WorkbookView)Field(grid, "workbookView");
            void SelectCells(string range) => WithWorksheet(book, sheet => { book.RangeSelection = sheet.Cells[range]; return true; });
            SelectCells("A2:A3");
            int grants = 0;
            service.ConfirmSharing = selected =>
            {
                Check(selected.Length == 1 && selected[0] == grid, "Only the chosen worksheet needs a grant");
                grants++;
                return LearningService.SharingDecision.Share;
            };
            service.Show(false);
            var page = service.View;
            await page.Ready.Task.WaitAsync(TimeSpan.FromSeconds(40));
            await JS(page, "document.querySelector('[data-lesson=precision]').click()");
            service.RefreshWorkspace();
            async Task Choose(string source)
            {
                var ready = await JS(page, "(()=>{const p=document.getElementById('workspaceChoice');if(!p||p.disabled)return false;p.value=" +
                    JsonSerializer.Serialize(source) + ";if(p.selectedIndex<0)return false;p.dispatchEvent(new Event('change'));return true;})()");
                Check(ready.GetValue<bool>(), "The lesson source is available in the picker");
                await Wait(() => page.SourceId == source, "The selected lesson source reaches the host");
            }

            var ids = new List<string>();
            var history = new List<(string Id, string Text)>();
            async Task<JsonNode> Ask(string question, string reply)
            {
                int before = wire.Prompts.Count, shown = service.State.A("conversation").Count;
                wire.Next = new Streamed(held: false)
                {
                    Events = (id, prompt) =>
                    {
                        if (id != ids.LastOrDefault()) history.Clear();
                        ids.Add(id);
                        history.Add(("q" + before, prompt));
                        history.Add(("a" + before, reply));
                        return [CopilotUpdate(id, history.Count / 2, null, history.ToArray())];
                    }
                };
                await JS(page, "document.getElementById('question').value=" + JsonSerializer.Serialize(question) +
                    ";document.getElementById('send').click()");
                await Wait(() => Field(service, "requestId") == null &&
                    service.State.A("conversation").Skip(shown).Any(m => m.S("role") == "assistant" && m.S("text") == reply),
                    "The synthetic lesson reply reached the learning record");
                await Task.Delay(100);
                Check(wire.Prompts.Count == before + 1 && ids.Count == before + 1, "One lesson chat per send");
                string prompt = wire.Prompts[^1];
                var data = JsonNode.Parse(prompt[(prompt.LastIndexOf('\n') + 1)..]);
                var turns = data.A("conversation");
                bool reused = before > 0 && ids[^1] == ids[^2];
                Console.WriteLine($"AUDIT lesson turn={ids.Count} reused={reused} rows={turns.Count} assistantFirst={turns.FirstOrDefault().S("role") == "assistant"} context={data["referenceContext"] != null} cells={data["selectedData"] != null}");
                string last = turns.LastOrDefault().S("text");
                Check(data.S("pane") == "Learning" && (last == question ||
                    page.SourceId != "__none__" && last.StartsWith("[Lesson context: ") && last.EndsWith("]\n" + question)),
                    "The lesson sends the latest user question");
                if (page.SourceId == "__none__")
                    Check(data["selectedData"] == null && !new[] { "LESSON_PRIVATE", "718235", "631873", "928511" }.Any(prompt.Contains),
                        "The lesson-only prompt excludes the workbook, shared questions, and any reply quoting its cells");
                return data;
            }

            await Choose("__none__");
            var first = await Ask("Explain precision in example one.", "Synthetic lesson one.");
            var second = await Ask("Explain precision in example two.", "Synthetic lesson two.");
            var third = await Ask("Explain precision in example three.", "Synthetic lesson three.");
            bool LatestOnly(JsonNode data) => data.A("conversation").Count == 1 && data["referenceContext"] == null;
            Check(grants == 0 && first.S("referenceContext").Length > 0 && ids.Distinct().Count() == 1 &&
                LatestOnly(second) && LatestOnly(third) && !wire.Prompts[1].Contains("example one") &&
                !wire.Prompts[2].Contains("example two"), "Three lessons-only questions use one conversation and send the lesson once");

            await Choose(grid.Id());
            var shared = await Ask("LESSON_PRIVATE describe this selection.", "Synthetic shared answer.");
            Check(grants > 0 && ids[3] != ids[2] && shared["selectedData"].A("columns").Single().A("values").ToJsonString() == "[718235,631873]"
                && !wire.Prompts[3].Contains("928511"), "Sharing creates a separate conversation for precisely the approved block");
            SelectCells("A3:A4");
            var changed = await Ask("LESSON_PRIVATE describe the changed selection.", "LESSON_PRIVATE answer quotes 928511.");
            Check(ids[4] != ids[3] && changed["selectedData"].A("columns").Single().A("values").ToJsonString() == "[631873,928511]"
                && !wire.Prompts[4].Contains("718235"), "Changing the selection opens a fresh conversation with only the new cells");
            await Choose("__none__");
            var again = await Ask("Explain precision in example four.", "Synthetic lesson four.");
            var later = await Ask("Explain precision in example five.", "Synthetic lesson five.");
            Check(ids[5] != ids[4] && ids[5] != ids[0] && again.S("referenceContext").Length > 0 &&
                ids[6] == ids[5] && LatestOnly(later) && fixture.Pages.Count == 0,
                "Withdrawal starts a fresh lesson-only conversation and only its clean follow-ups can continue");

            // The first lesson's rows begin with the page's welcome and then the lesson's opening: two rows of the page's own text.
            await JS(page, "document.querySelector('[data-lesson=epidemiology]').click()");
            service.RefreshWorkspace();
            await Choose("__none__");
            var lessonRows = service.State.A("conversation").Where(row => row.S("lessonId") is "" or "epidemiology").ToArray();
            Check(lessonRows.Length == 2 && lessonRows.All(row => row.S("role") == "assistant" && row.S("source") == "Study guide")
                && lessonRows[0].S("lessonId").Length == 0 && lessonRows[1].B("lessonPrompt"),
                "The first lesson opens with the welcome and then its own opening");
            int opening = ids.Count;
            var opened = await Ask("Explain the first lesson in example one.", "Synthetic first lesson one.");
            var continued = await Ask("Explain the first lesson in example two.", "Synthetic first lesson two.");
            var ended = await Ask("Explain the first lesson in example three.", "Synthetic first lesson three.");
            Check(ids[opening] != ids[opening - 1] && ids[opening + 1] == ids[opening] && ids[opening + 2] == ids[opening]
                && opened.S("referenceContext").Length > 0 && opened.A("conversation").Count == 1 && LatestOnly(continued) && LatestOnly(ended)
                && !wire.Prompts[opening].Contains("Welcome. We can start"),
                "Three lessons-only questions on the first lesson use one conversation and send the lesson once");
        }
        finally
        {
            CloseTestDocument(grid);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }
}

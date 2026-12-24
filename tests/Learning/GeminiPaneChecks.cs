using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    // Real Windows panes and documents. Only the Antigravity pipe is synthetic.
    internal static async Task TestGeminiPanes(frmMain main)
    {
        var fixture = new GeminiFixture { IdleTimeout = TimeSpan.FromMilliseconds(1500) };
        var pages = new List<Uri>();
        using var service = UseService(main, "Gemini panes", fixture.Start(), pages);
        var documents = new List<StatsDirectForm>();
        try
        {
            var grid = (frmSpreadsheetGear)main.CreateGrid("PRIVATE_GEMINI_BOOK");
            documents.Add(grid);
            grid.LoadLearningExample(new JsonArray(
                new JsonObject { ["title"] = "PRIVATE_GEMINI_HEADING", ["values"] = new JsonArray(314151, 271824, 161803) },
                new JsonObject { ["title"] = "EXCLUDED_HEADING", ["values"] = new JsonArray(903428, 590302, 750326) }));
            var view = (WorkbookView)Field(grid, "workbookView");
            WithWorksheet(view, sheet => { sheet.Name = "PRIVATE_GEMINI_SHEET"; view.RangeSelection = sheet.Cells["A2:A3"]; return true; });
            var script = service.OpenScript("private_gemini_value <- 451920\n", "PRIVATE_GEMINI_SCRIPT", false);
            documents.Add(script);
            var report = (frmReportWebView)main.CreateReport();
            documents.Add(report);
            await report.LearningReport.Ready.WaitAsync(TimeSpan.FromSeconds(40));
            await report.LearningReport.AppendAsync("<p>PRIVATE_GEMINI_RESULT_9084</p>", "Synthetic result", "TUnpaired", 0);
            await report.LearningReport.AppendAsync("<p>PRIVATE_GEMINI_FREE_TEXT</p>", "Notes", "", 0);
            report.Text = "PRIVATE_GEMINI_REPORT";

            var blank = (frmSpreadsheetGear)main.CreateGrid("PRIVATE_BLANK_GEMINI_BOOK");
            documents.Add(blank);
            var pane = await OpenWorksheetAssistant(main, service, blank);
            var empty = await WaitForWorksheetAction(pane, "empty", ["example", "help"]);
            Check(empty.S("text").Contains("Open example workbook") && empty.S("text").Contains("Workbook help")
                && (await pane.Transcript.TextAsync()).Contains("This workbook is empty.")
                && fixture.Starts == 0 && pages.Count == 0, "a blank workbook offers the local Example card before sign-in");
            var blankView = (WorkbookView)Field(blank, "workbookView");
            WithWorksheet(blankView, sheet => { sheet.Cells["B2"].Value = 0; return true; });
            await WaitForWorksheetAction(pane, "compare", ["guide", "browse"]);
            WithWorksheet(blankView, sheet => { sheet.Cells["B2"].ClearContents(); return true; });
            await WaitForWorksheetAction(pane, "empty", ["example", "help"]);
            await ClickWorksheetAction(pane, "example");
            await Wait(() => main.ActiveMdiChild is frmSpreadsheetGear { IsDistributedExample: true },
                "the distributed Example opens from the blank Gemini workbook card");
            var example = (frmSpreadsheetGear)main.ActiveMdiChild;
            documents.Add(example);
            await Wait(() => ReferenceEquals(Field(pane, "script"), example), "the worksheet pane follows the new Example");
            await WaitForWorksheetAction(pane, "compare", ["guide", "browse"]);
            Check(fixture.Starts == 0 && fixture.Frames.Count == 0 && pages.Count == 0 && !service.Sharing.Accepts([blank.Id()]),
                "checking for data and opening the Example never starts Gemini, opens sign-in or sends a request");
            await Wait(() => PublicExampleOnly(example), "the unchanged public Example is shared in its own conversation only");
            EnsureWorksheetMethodMenus(main);
            const string guide = "Help me choose a statistical method.";
            string[] goals = ["independent", "within", "association", "agreement", "unsure"];
            string[] scales = ["interval", "ordinal", "nominal-ordered", "nominal", "dichotomous", "unsure"];
            var exampleView = (WorkbookView)Field(example, "workbookView");
            SelectExample("A:B");
            await WaitForWorksheetAction(pane, "compare", ["guide", "browse"]);
            await ClickWorksheetAction(pane, "guide");
            await WaitForWorksheetAction(pane, "clarify", goals);
            await ClickWorksheetAction(pane, "within");
            await WaitForWorksheetAction(pane, "clarify", scales);
            await ClickWorksheetAction(pane, "interval");
            await CheckPairedDifferenceCard(pane, 9, expectShapiroWilk: true);
            var pairedCard = await WaitForWorksheetAction(pane, "paired-interval");
            var recommendation = pairedCard.A("recommended").Single();
            Check(recommendation.S("choice") == "normal"
                && recommendation.S("label") == "Suggested · Small to medium sample from a normal distribution",
                "the nine PEFR pairs on Parametric A:B highlight the normal branch");
            await ClickWorksheetAction(pane, "normal");
            var confirmation = await WaitForWorksheetAction(pane, "confirm");
            Check(confirmation.S("text").Contains("Paired Student t test") && confirmation.S("text").Contains("Parametric")
                && confirmation.S("text").Contains("A:B") && confirmation.S("text").Contains("Continue to analysis")
                && !main.InOperation && PublicExampleOnly(example), "the suggested branch stages the paired Student t test for review");
            Check(service.Tutor.IsGemini && !service.Tutor.Connected && fixture.Starts == 0 && fixture.Frames.Count == 0 && pages.Count == 0,
                "Gemini method cards work while signed out without starting Google or a browser");
            await service.Tutor.SignInAsync();
            Check(service.Tutor.IsGemini && service.Tutor.Connected && PublicExampleOnly(example) && fixture.Questions.Count == 0,
                "sign-in alone sends no question and creates no session grant for the Example");
            SelectExample("A2:B10");
            const string pefrQuestion = "Describe these paired observations.";
            string examplePrompt = await Ask(pefrQuestion);
            var examplePayload = Payload(examplePrompt);
            var selection = examplePayload["selectedData"];
            var columns = selection.A("columns");
            Check(examplePayload.A("conversation").Single().S("text") == pefrQuestion
                && selection.S("sheet") == "Parametric" && selection.I("firstRow") == 2 && selection.I("lastRow") == 10
                && columns.Count == 2 && columns[0].S("title") == "PEFR Before" && columns[1].S("title") == "PEFR After"
                && columns[0].A("values").Select(v => v.GetValue<double>()).SequenceEqual([312, 242, 340, 388, 296, 254, 391, 402, 290])
                && columns[1].A("values").Select(v => v.GetValue<double>()).SequenceEqual([300, 201, 232, 312, 220, 256, 328, 330, 231])
                && !examplePrompt.Contains("Systolic BP") && !examplePrompt.Contains("PRIVATE_GEMINI")
                && !examplePrompt.Contains(ChatGPTTutor.MethodListHeading) && !examplePrompt.Contains("Microsoft 365")
                && examplePrompt.StartsWith("Answer the last user question briefly", StringComparison.Ordinal)
                && !await LatestReplyOmitsWorksheetEvidence(pane) && PublicExampleOnly(example),
                "explicit Send shares only the bounded public PEFR selection and headings, with a local receipt");

            await CheckStalledExplanation();
            pane.ShareWorkbook.Checked = false;
            SelectExample("B2");
            int unsharedTurns = fixture.Questions.Count;
            await StartGuide();
            await ClickWorksheetAction(pane, "within");
            await WaitForWorksheetAction(pane, "clarify", scales);
            pane.Composer.Text = "continuous";
            await pane.SendAsync();
            await WaitForWorksheetAction(pane, "paired-interval", ["large", "normal", "non-normal", "back"]);
            await ClickWorksheetAction(pane, "normal");
            await WaitForWorksheetAction(pane, "confirm");
            Check(fixture.Questions.Count == unsharedTurns && !pane.ShareWorkbook.Checked && !pane.Acknowledge.Checked
                && !service.Sharing.Accepts([example.Id()]) && !main.InOperation,
                "the unshared Example reaches a local review card without sending, sharing or running an analysis");

            // The built-in phrase must work after the opening buttons have gone away.
            await StartGuide();
            await ClickWorksheetAction(pane, "agreement");
            await WaitForWorksheetAction(pane, "clarify", scales);
            await ClickWorksheetAction(pane, "ordinal");
            await WaitForWorksheetAction(pane, "clarify", ["paired", "independent", "repeated", "unsure"]);
            await ClickWorksheetAction(pane, "paired");
            await Wait(() => pane.Composer.Text.Contains("matched on the same people"), "the chosen design is editable");
            string review = pane.Composer.Text;
            Check(review.Contains("assess agreement") && review.Contains("ordinal scale")
                && !review.Contains(example.Text) && fixture.Questions.Count == unsharedTurns && await WorksheetActionSnapshot(pane) == null,
                "Gemini offers the selected answers as one draft, with no workbook details or automatic request");
            string edited = review + " Explain the assumptions.";
            Check(await Ask(edited) == edited, "Send passes the edited question once without restarting the guide");
            await CheckToolRefusal();
            await CheckUnsharedExampleReport();
            await Exercise(example, "Example");

            pane = await OpenWorksheetAssistant(main, service, grid);
            int beforeCard = fixture.Questions.Count;
            await pane.SendAsync("PRIVATE_GEMINI_STALE_CARD", isClarificationReply: true);
            Check(fixture.Questions.Count == beforeCard, "a delayed card answer cannot start a Gemini turn");
            await Exercise(grid, "Worksheet");
            service.ShowScriptAI(script);
            await Exercise(script, "Script");
            service.ShowReportAI(report);
            await Exercise(report, "Report");
            await CheckPairedResultOffer();

            int priorFrames = fixture.Frames.Count;
            blank.Activate();
            await WaitForWorksheetAction(pane, "empty", ["example", "help"]);
            pane.Composer.Text = guide;
            await pane.SendAsync();
            await WaitForWorksheetAction(pane, "empty", ["example", "help"]);
            Check(pane.Composer.Text == guide && fixture.Frames.Count == priorFrames,
                "the typed guide on a blank workbook keeps the draft and Example card without contacting Gemini");
            await ClickWorksheetAction(pane, "example");
            await Wait(() => main.ActiveMdiChild is frmSpreadsheetGear { IsDistributedExample: true },
                "the Example card also works with Gemini already connected");
            var second = (frmSpreadsheetGear)main.ActiveMdiChild;
            if (second != example) documents.Add(second);
            await Wait(() => ReferenceEquals(Field(pane, "script"), second), "the connected pane follows the Example");
            await pane.Transcript.SettledAsync().WaitAsync(TimeSpan.FromSeconds(40));
            await Wait(() => PublicExampleOnly(second), "a fresh public Example also starts shared when connected");
            Check(!service.Sharing.Accepts([blank.Id()]) && fixture.Frames.Count == priorFrames,
                "opening the Example while connected sends no protocol messages and grants no other workbook access");
            await CheckExampleRevocation(second);
            Check(pages.Count == 0, "the fixture never opens a sign-in page");

            static JsonNode Payload(string prompt) => JsonNode.Parse(prompt[(prompt.LastIndexOf('\n') + 1)..]);

            bool PublicExampleOnly(frmSpreadsheetGear book) => book.IsDistributedExample && pane.ShareWorkbook.Checked
                && pane.Acknowledge.Checked && pane.SharingOptions.Text == "Sharing the public Example workbook"
                && !service.Sharing.Accepts([book.Id()]) && !service.Sharing.Accepts([grid.Id()]);

            void SelectExample(string address) => WithWorksheet(exampleView, sheet =>
            {
                var parametric = sheet.Workbook.Worksheets["Parametric"];
                exampleView.ActiveWorksheet = parametric;
                exampleView.RangeSelection = parametric.Cells[address];
                return true;
            });

            async Task CheckExampleRevocation(frmSpreadsheetGear book)
            {
                int before = fixture.Frames.Count;
                const string change = "PRIVATE_EDIT_OF_PUBLIC_EXAMPLE";
                var workbook = (WorkbookView)Field(book, "workbookView");
                WithWorksheet(workbook, sheet =>
                {
                    workbook.RangeSelection = sheet.Cells["A2:B3"];
                    sheet.Cells["A2"].Value = change;
                    return true;
                });
                await Wait(() => !book.IsDistributedExample && !pane.ShareWorkbook.Checked && !pane.Acknowledge.Checked,
                    "editing the Example withdraws its automatic sharing");
                Check(!service.Sharing.Accepts([book.Id()]) && fixture.Frames.Count == before,
                    "editing the public copy creates no session consent or Gemini traffic");
                pane.ShareWorkbook.Checked = true;
                pane.Composer.Text = "Describe my edited data.";
                await pane.SendAsync();
                Check(!pane.Acknowledge.Checked && !pane.Send.Enabled && fixture.Frames.Count == before,
                    "sharing the changed Example requires a separate confirmation");
                pane.ShareWorkbook.Checked = false;
                // Not a definition: StatsDirect answers what a median is on this computer.
                const string plain = "When is a median more useful than a mean?";
                Check(await Ask(plain) == plain && !fixture.Frames.Any(frame => frame.Contains(change)),
                    "the next question sends none of the edited workbook");

                fixture.Level = AISecurityLevel.DataSharingRestricted;
                pane.UpdateConnection();
                before = fixture.Frames.Count;
                main.OpenExampleWorkbook();
                await Wait(() => main.ActiveMdiChild is frmSpreadsheetGear { IsDistributedExample: true },
                    "an untouched Example opens under level 2");
                var restricted = (frmSpreadsheetGear)main.ActiveMdiChild;
                documents.Add(restricted);
                await Wait(() => ReferenceEquals(Field(pane, "script"), restricted), "the restricted pane follows the Example");
                await WaitForWorksheetAction(pane, "compare", ["guide", "browse"]);
                Check(!pane.ShareWorkbook.Checked && !pane.ShareWorkbook.Enabled && !pane.Acknowledge.Checked
                    && !service.Sharing.Accepts([restricted.Id()]) && fixture.Frames.Count == before
                    && await Ask(plain) == plain, "level 2 overrides automatic Example sharing and sends only the typed question");
                fixture.Level = AISecurityLevel.AIRestricted;
                pane.UpdateConnection();
                before = fixture.Frames.Count;
                pane.Composer.Text = plain;
                await pane.SendAsync();
                Check(!pane.Send.Enabled && !pane.ShareWorkbook.Checked && !pane.Acknowledge.Checked && fixture.Frames.Count == before,
                    "level 3 prevents sending even from a public Example");
                fixture.Level = AISecurityLevel.Unrestricted;
                pane.UpdateConnection();
            }

            async Task StartGuide()
            {
                int before = fixture.Questions.Count;
                pane.Composer.Text = guide;
                await pane.SendAsync();
                await WaitForWorksheetAction(pane, "clarify", goals);
                Check(fixture.Questions.Count == before && pane.Composer.Text.Length == 0, "the typed guide opens the local goal card");
            }

            async Task CheckSelectionCards()
            {
                int before = fixture.Questions.Count;
                WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells["A2:B4"]; return true; });
                await StartGuide();
                await ClickWorksheetAction(pane, "within");
                await WaitForWorksheetAction(pane, "clarify", scales);
                await ClickWorksheetAction(pane, "interval");
                var card = await WaitForWorksheetAction(pane, "paired-interval");
                Check(card.S("text").Contains("3 complete pairs") && fixture.Questions.Count == before,
                    "the approved selection can be checked on the computer without sending a Gemini prompt");
                pane.Acknowledge.Checked = false;
                var local = await WaitForWorksheetAction(pane, "paired-interval", ["large", "normal", "non-normal", "back"]);
                Check(!local.S("text").Contains("3 complete pairs") && fixture.Questions.Count == before,
                    "withdrawing approval removes the checks even with two populated columns selected");
                WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells["A2:A3"]; return true; });
                pane.Acknowledge.Checked = true;
            }

            async Task<string> Ask(string question)
            {
                int before = fixture.Questions.Count;
                pane.Composer.Text = question;
                await pane.SendAsync();
                await pane.Transcript.SettledAsync().WaitAsync(TimeSpan.FromSeconds(40));
                Check(fixture.Questions.Count == before + 1 && (await pane.Transcript.TextAsync()).Contains("Synthetic answer."),
                    "one Gemini exchange for " + question);
                return fixture.Questions.Last();
            }

            async Task Exercise(StatsDirectForm document, string surface)
            {
                bool worksheet = pane.WorksheetMode;
                pane.ShareWorkbook.Checked = pane.ShareScript.Checked = false;
                string first = $"Unshared {surface} question.";
                Check(await Ask(first) == first && (!worksheet || await LatestReplyOmitsWorksheetEvidence(pane)),
                    surface + " sends just the typed question with no grant or receipt");

                var share = worksheet ? pane.ShareWorkbook : pane.ShareScript;
                Check(share.Enabled && pane.SharingOptions.Enabled, surface + " allows review at level 1");
                share.Checked = true;
                int before = fixture.Questions.Count;
                pane.Composer.Text = "Waiting for consent";
                await pane.SendAsync();
                Check(!pane.Send.Enabled && !pane.Acknowledge.Checked && fixture.Questions.Count == before
                    && pane.Composer.Text == "Waiting for consent", surface + " selection alone cannot send data");
                pane.Acknowledge.Checked = true;
                Check(pane.Send.Enabled && service.Sharing.Accepts([document.Id()]), surface + " requires explicit consent");
                if (document == grid) await CheckSelectionCards();

                // A worksheet question that asks for a method carries the guidance and the list of menus. Any other goes with a few sentences.
                string question = worksheet ? $"Which StatsDirect method fits this approved {surface} example?" : $"Describe this approved {surface} example.";
                string prompt = await Ask(question);
                var payload = Payload(prompt);
                Check(payload.S("pane") == (worksheet ? "Worksheet" : surface)
                    && payload.A("conversation").Single().S("text") == question && !prompt.Contains(first)
                    && !prompt.Contains("Synthetic answer.") && !prompt.Contains("Waiting for consent")
                    && prompt.Contains(ChatGPTTutor.MethodListHeading) == worksheet
                    && prompt.StartsWith("Answer the last user question briefly", StringComparison.Ordinal) != worksheet,
                    surface + " sends one current question and reserves the guidance and the method list for a method question on an approved worksheet");
                if (document == grid)
                {
                    var selected = payload["selectedData"];
                    var column = selected.A("columns").Single();
                    Check(column.S("title") == "PRIVATE_GEMINI_HEADING"
                        && column.A("values").Select(v => v.GetValue<double>()).SequenceEqual([314151, 271824])
                        && new[] { "161803", "EXCLUDED_HEADING", "903428", "590302", "750326", "private_gemini_value",
                            "PRIVATE_GEMINI_RESULT", "rowCoverage", "lastDataRow", "hasLaterRows", "headerRow" }.All(marker => !prompt.Contains(marker))
                        && !await LatestReplyOmitsWorksheetEvidence(pane),
                        "Gemini gets A2:A3 and the heading, excluding adjacent rows, columns and other documents");
                    await WorksheetReportPermission();
                }
                else if (document == example)
                    Check(payload["selectedData"] == null && payload.S("referenceContext").Contains(example.Text)
                        && await LatestReplyOmitsWorksheetEvidence(pane) && pane.StatusWarning == frmSpreadsheetGear.SnapshotTooLarge,
                        "a cursor on the approved Example sends no cells, as its worksheet is too large to send whole, and the pane says so");
                else
                    Check(payload["selectedData"] == null && !prompt.Contains("PRIVATE_GEMINI_HEADING")
                        && prompt.Contains("private_gemini_value") == (document == script)
                        && prompt.Contains("PRIVATE_GEMINI_RESULT_9084") == (document == report),
                        surface + " includes only the approved document");

                foreach (var level in new[] { AISecurityLevel.DataSharingRestricted, AISecurityLevel.AIRestricted })
                {
                    fixture.Level = level;
                    pane.UpdateConnection();
                    before = fixture.Questions.Count;
                    if (document == example && level == AISecurityLevel.DataSharingRestricted)
                    {
                        await StartGuide();
                        await ClickWorksheetAction(pane, "independent");
                        await WaitForWorksheetAction(pane, "clarify", scales);
                        await ClickWorksheetAction(pane, "dichotomous");
                        await Wait(() => pane.Composer.Text.Contains("dichotomous"), "Level 2 proposes a draft for review");
                        Check(fixture.Questions.Count == before, "a Level 2 choice never sends earlier answers implicitly");
                    }
                    string text = document == example && level == AISecurityLevel.AIRestricted
                        ? guide : $"A fresh {surface} question at level {(int)level}.";
                    pane.Composer.Text = text;
                    Check(!pane.ShareWorkbook.Enabled && !pane.ShareScript.Enabled && !pane.Acknowledge.Enabled
                        && !pane.SharedWorkbooks.Any() && !service.Sharing.Accepts([document.Id()]),
                        $"{surface} Gemini sharing controls and prior consent are inactive at {level}");
                    await pane.SendAsync();
                    if (level == AISecurityLevel.AIRestricted)
                    {
                        Check(!pane.Send.Enabled && fixture.Questions.Count == before && pane.Composer.Text == text
                            && (!worksheet || await WorksheetActionSnapshot(pane) == null),
                            $"{surface} Gemini keeps the draft and sends nothing at level 3");
                        continue;
                    }
                    await pane.Transcript.SettledAsync().WaitAsync(TimeSpan.FromSeconds(40));
                    Check(pane.SharingOptions.Text == AIConnectionText.SharingPolicy(AIProvider.Gemini)
                        && fixture.Questions.Count == before + 1 && fixture.Questions.Last() == text
                        && (await pane.Transcript.TextAsync()).Contains("Synthetic answer."),
                        $"{surface} Gemini sends exactly the current question at {level}, with no context or history");
                }
                fixture.Level = AISecurityLevel.Unrestricted;
                pane.UpdateConnection();
                share.Checked = true;
                Check(!pane.Acknowledge.Checked && !pane.Send.Enabled && !service.Sharing.Accepts([document.Id()]),
                    surface + " requires fresh consent after returning to level 1");
                share.Checked = false;
                string after = $"Fresh unshared {surface} question.";
                Check(await Ask(after) == after, surface + " does not send previous answers or data after withdrawal");
            }

            async Task CheckPairedResultOffer()
            {
                // Run the same native paired analysis as the user. This existing report contains
                // another test and free text so that an overbroad snapshot is detectable.
                var pref = SdApplication.SoleInstance.Preferences;
                bool saved = pref.CanDefaultConfidenceInterval;
                try
                {
                    pref.CanDefaultConfidenceInterval = false;
                    var paired = PairedWorksheet(main, "EXCLUDED_PAIRED_BOOK", true);
                    documents.Add(paired);
                    pane = await OpenWorksheetAssistant(main, service, paired);
                    var view = (WorkbookView)Field(paired, "workbookView");
                    WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells[PairedSelection]; return true; });
                    int before = fixture.Questions.Count, entries = await WorksheetAnalysisResultCount(report);
                    await WaitForWorksheetAction(pane, "compare", ["guide", "browse"]);
                    await ClickWorksheetAction(pane, "guide");
                    await WaitForWorksheetAction(pane, "clarify", goals);
                    await ClickWorksheetAction(pane, "within");
                    await WaitForWorksheetAction(pane, "clarify", scales);
                    await ClickWorksheetAction(pane, "interval");
                    await WaitForWorksheetAction(pane, "paired-interval");
                    await ClickWorksheetAction(pane, "normal");
                    await WaitForWorksheetAction(pane, "confirm");
                    await ContinueWorksheetAnalysis(main, pane, "Paired Student t test");
                    await CheckWorksheetPairedResult(report, entries + 1);
                    var offer = await WaitForWorksheetAction(pane, "clarify", ["yes", "no"]);
                    Check(offer.S("text").Contains("Google Gemini") && offer.S("text").Contains(report.Text)
                        && !pane.ShareWorkbook.Checked && fixture.Questions.Count == before,
                        "a paired t test opens the local latest-result offer without sharing any worksheet");
                    await ClickWorksheetAction(pane, "yes");
                    await Wait(() => Field(pane, "pending") == null && fixture.Questions.Count == before + 1,
                        "one Yes sends the latest result once after the native paired test");
                    string prompt = fixture.Questions.Last();
                    var data = Payload(prompt);
                    var latest = data["approvedReportResults"];
                    Check(latest.A("results").Single().S("operation") == "TPaired" && latest["total"] == null
                        && data["selectedData"] == null && !service.Sharing.Accepts([paired.Id()])
                        && !service.Sharing.Accepts([report.Id()]) && !pane.ShareWorkbook.Checked
                        && new[] { "PRIVATE_GEMINI", "PRIVATE_LATE_NOTE", "EXCLUDED_PAIRED_BOOK", PrivateCell,
                            ChatGPTTutor.MethodListHeading }.All(marker => !prompt.Contains(marker)),
                        "only the paired result reaches Gemini, excluding older results, notes, raw cells and workbook identity");
                }
                finally { pref.CanDefaultConfidenceInterval = saved; }
            }

            async Task CheckStalledExplanation()
            {
                SelectExample("A:B");
                report.Activate();
                await Wait(() => main.ActiveMdiChild == report && PublicExampleOnly(example),
                    "the report is active above the automatically shared public Example");
                int logins = fixture.Logins, before = fixture.Questions.Count, workers = fixture.WorkersStopped;
                const string question = "explain";
                await AskForReport(question, reportOnly: false);
                await ClickWorksheetAction(pane, "no");
                await Wait(() => Field(pane, "worksheetAction") == null && Field(pane, "pending") == null,
                    "No dismisses the Explain request locally");
                Check(before == fixture.Questions.Count, "Explain cannot send a question or read the active report on No");
                await AskForReport(question, reportOnly: false);
                fixture.Fault = "idle-read";
                try
                {
                    await ClickWorksheetAction(pane, "yes");
                    await fixture.PipeBlocked.WaitAsync(TimeSpan.FromSeconds(5));
                    await Wait(() => Field(pane, "pending") == null, "the stalled partial interpretation returns control", 6000);
                }
                finally { fixture.Fault = null; }
                var request = fixture.Questions.Last();
                var payload = Payload(request);
                var approved = payload["approvedReportResults"];
                Check(payload.A("conversation").Single().S("text") == question
                    && approved.A("results").Single().S("text").Contains("PRIVATE_GEMINI_RESULT_9084")
                    && approved["total"] == null && !request.Contains("PRIVATE_GEMINI_FREE_TEXT")
                    && !request.Contains(ChatGPTTutor.MethodListHeading) && !request.Contains("bayesian_level")
                    && request.Contains("Explain the latest approved StatsDirect result"),
                    "a short Explain request uses the permitted result without generic menu or R instructions");
                await pane.Transcript.SettledAsync().WaitAsync(TimeSpan.FromSeconds(5));
                var messages = (JsonArray)Field(Field(pane, "chat"), "Messages");
                Check(messages.Last().B("incomplete") && messages.Last().S("text").Contains("Synthetic")
                    && (await pane.Transcript.TextAsync()).Contains("Gemini stopped responding")
                    && pane.Composer.Text == question && pane.Send.Enabled && !((Button)Field(pane, "stop")).Visible
                    && service.Tutor.Connected && fixture.Questions.Count == before + 1 && fixture.WorkersStopped == workers + 1,
                    "a timed-out interpretation marks the partial text, restores the draft and Send and retains sign-in without replay");
                var retry = await Ask(question);
                Check(fixture.Logins == logins && fixture.Questions.Count == before + 2
                    && !retry.Contains("stopped responding") && !retry.Contains("Synthetic answer.")
                    && !retry.Contains("before completion"), "explicit retry has no partial answer or error in the next request");

                fixture.Fault = "blocked-read";
                try
                {
                    pane.Composer.Text = "Explain normality";
                    var inFlight = pane.SendAsync();
                    await fixture.PipeBlocked.WaitAsync(TimeSpan.FromSeconds(5));
                    pane.Stop();
                    await inFlight.WaitAsync(TimeSpan.FromSeconds(5));
                }
                finally { fixture.Fault = null; }
                Check(pane.Send.Enabled && pane.Composer.Text == "Explain normality" && service.Tutor.Connected
                    && !fixture.Questions.Last().Contains("PRIVATE_GEMINI_RESULT_9084")
                    && ((Label)Field(pane, "status")).Text.Contains("Reply stopped"),
                    "Stop works on a blocked read and a general explanation cannot include a report by implication");
                example.Activate();
                await Wait(() => main.ActiveMdiChild == example, "return to the Example after the timed-out interpretation");
            }

            async Task CheckToolRefusal()
            {
                const string text = "How do I calculate a median?";
                int before = fixture.Questions.Count, logins = fixture.Logins;
                pane.Composer.Text = text;
                fixture.Fault = "tool";
                try { await pane.SendAsync(); }
                finally { fixture.Fault = null; }
                await pane.Transcript.SettledAsync().WaitAsync(TimeSpan.FromSeconds(40));
                Check(fixture.Questions.Count == before + 1 && fixture.Questions.Last() == text
                    && (await pane.Transcript.TextAsync()).Contains("Gemini requested")
                    && pane.Composer.Text == text && pane.Send.Enabled && service.Tutor.Connected,
                    "a refused tool request explains the missing answer in the transcript and restores the unshared draft");
                // A user's selection with the workbook not shared, 23 December 2026: the message did not say how to share.
                string shown = await pane.Transcript.TextAsync();
                Check(pane.WorksheetMode && !pane.ShareWorkbook.Checked && shown.Contains(GeminiAcp.ToolBlocked
                        + " To let Gemini see this workbook, choose Workbook not shared below, tick Share open workbook data and confirm, then send your question again.")
                    && pane.SharingOptions.Text.StartsWith("Workbook not shared", StringComparison.Ordinal)
                    && pane.ShareWorkbook.Text.StartsWith("Share open workbook data", StringComparison.Ordinal),
                    "a tool request refused while the workbook is not shared names the sharing step in the words on the pane");
                // The line under the question box said less than the conversation above it (noted 23 December 2026).
                string line = ((Control)Field(pane, "view")).Controls.Find("aiStatus", true).Single().Text;
                Check(line.StartsWith(GeminiAcp.ToolBlocked + " To let Gemini see this workbook, choose Workbook not shared below, tick Share open workbook data and confirm, then send your question again.", StringComparison.Ordinal),
                    "the status line under the question box names the same sharing step as the conversation");
                // Gemini has no tool to search the Help: a how-to question got no answer (seen on screen, 23 December 2026).
                string Page(string asked, bool questionOnly = true, string message = GeminiAcp.ToolBlocked) =>
                    ScriptAIPane.GeminiHelpLink(message, questionOnly, asked, StatsDirect.Configuration.SDConfiguration.HelpDirectory);
                const string mayAnswer = "\n\nThis StatsDirect Help page may answer your question: [";
                Check(Page("How do I run a propensity score analysis in StatsDirect?")
                        == mayAnswer + "Propensity Scores and Regression](https://www.statsdirect.com/help/regression_and_correlation/propensity_scores.htm)"
                    && Page("How do I draw a causal diagram?").StartsWith(mayAnswer + "Graphical Model Designer (Causal Diagrams)](", StringComparison.Ordinal)
                    && Page("How do I do a paired t test?").StartsWith(mayAnswer + "Paired Student t Test](", StringComparison.Ordinal),
                    "a blocked how-to question names the closest Help page, with its link");
                Check(new[] { "How do I do inverse probability weighting?", "How do I fit inverse-probability weighted regression?",
                              "How do I use IPTW?", "How do I check covariate balance?", "How can I check balance with an SMD?",
                              "How do I balance covariates after matching?", "How do I use standardised mean differences in matching?",
                              "How do I choose a caliper?", "Check balance after weighting", "How do I check the balance of the weighted groups?" }.All(s => Page(s) == Page("Propensity scores"))
                    && Page("How do I draw a DAG?") == Page("Graphical models")
                    && Page("How do I draw a directed acyclic graph?") == Page("Graphical models")
                    && Page(null) == "" && Page("   ") == ""
                    && Page("How do I use an SMD?") != Page("Propensity scores")
                    && Page("How do I use an SMD for meta-analysis?") != Page("Propensity scores")
                    && Page("How do I use inverse variance weighting for SMD in a meta-analysis?") != Page("Propensity scores")
                    && new[] { "How do I use IPW for missing data?", "IPW for censoring", "Inverse probability weighting for nonresponse", "IPW for non-response",
                               "IPW for attrition", "IPW for drop-out", "IPW for loss to follow-up" }.All(s => Page(s) != Page("Propensity scores"))
                    && Page("How do I check scale?").Contains("Check Scale", StringComparison.Ordinal)
                    && new[] { "Check my data", "How do I check weights?", "Check balance" }.All(s => !Page(s).Contains("Check Scale", StringComparison.Ordinal))
                    && Page("How do I use IPW?", questionOnly: false) == ""
                    && Page("How do I draw a DAG?", message: "Gemini timed out.") == "",
                    "blocked question-only Help links recognise the names used for weighting, matching and causal diagrams");
                Check(new[] { "What is the mean of my data?", "Can you see my data?", "Which test should I use for my two columns?", "Analyse this", "" }
                        .All(asked => Page(asked) == "")
                    && Page("How do I calculate a median?", questionOnly: false) == ""
                    && Page("How do I calculate a median?", message: "Gemini timed out. You can try again.") == ""
                    && ScriptAIPane.GeminiHelpLink(GeminiAcp.ToolBlocked, true, text, Path.Combine(Path.GetTempPath(), "no-help-here")) == "",
                    "no page is named for a question about the user's data, a shared document, another failure or a missing Help");
                Check(shown.Contains("This StatsDirect Help page may answer your question: Central Tendency (Mean, Median, Mode)")
                    && !line.Contains("Help page", StringComparison.Ordinal) && fixture.Questions.Last() == text,
                    "the conversation shows the page for the refused question, which Gemini still received alone");
                const string timedOut = "Gemini timed out. You can try again.";
                Check(ScriptAIPane.GeminiFailureText(GeminiAcp.ToolBlocked, false, true, false) == GeminiAcp.ToolBlocked
                    && ScriptAIPane.GeminiFailureText(timedOut, true, true, false) == timedOut
                    && ScriptAIPane.GeminiFailureText(GeminiAcp.ToolBlocked, true, false, true).EndsWith(
                        " To let Gemini see your report or data, choose Sharing options below, tick what to share and confirm, then send your question again.", StringComparison.Ordinal)
                    && ScriptAIPane.GeminiFailureText(GeminiAcp.ToolBlocked, true, false, false).Contains(" To let Gemini see your script or data, choose Sharing options below,"),
                    "the sharing step is named only for a blocked request with nothing shared, in each pane's own words");
                await pane.SendAsync();
                await pane.Transcript.SettledAsync().WaitAsync(TimeSpan.FromSeconds(40));
                var messages = (JsonArray)Field(Field(pane, "chat"), "Messages");
                Check(fixture.Questions.Count == before + 2 && fixture.Questions.Last() == text
                    && messages.Last().S("text") == "Synthetic answer." && pane.Composer.Text.Length == 0
                    && fixture.Logins == logins, "an explicit retry answers the restored question without a new sign-in or earlier turns");
            }

            async Task AskForReport(string question, bool reportOnly)
            {
                int before = fixture.Questions.Count;
                pane.Composer.Text = question;
                await pane.SendAsync();
                var card = await WaitForWorksheetAction(pane, "clarify", ["yes", "no"]);
                Check(card.S("text").Contains(report.Text) && (!reportOnly || card.S("text").Contains("Gemini"))
                    && !card.S("text").Contains("PRIVATE_GEMINI_RESULT_9084")
                    && fixture.Questions.Count == before && pane.Composer.Text.Length == 0,
                    "the permission card identifies the active report locally before sending anything");
            }

            async Task CheckUnsharedExampleReport()
            {
                const string question = "help me interpret", draft = "PRIVATE_UNSENT_EXAMPLE_DRAFT";
                report.Activate();
                await Wait(() => main.ActiveMdiChild == report && pane.WorksheetMode && ReferenceEquals(Field(pane, "script"), example),
                    "the report is in front while Worksheet AI remains on the unshared Example");
                var conversation = Field(pane, "chat");
                bool NoGrant() => !pane.ShareWorkbook.Checked && !pane.Acknowledge.Checked
                    && !service.Sharing.Accepts([example.Id()]) && !service.Sharing.Accepts([report.Id()])
                    && !((HashSet<string>)Field(conversation, "ReportsAllowed")).Contains(report.Id());
                Check(NoGrant(), "neither the Example nor the report has a sharing grant");
                int before = fixture.Questions.Count;
                await AskForReport("explain", reportOnly: true);
                await ClickWorksheetAction(pane, "no");
                await Wait(() => Field(pane, "worksheetAction") == null && Field(pane, "pending") == null,
                    "No closes the report card locally");
                Check(fixture.Questions.Count == before && NoGrant() && await WorksheetActionSnapshot(pane) == null,
                    "No sends neither the question nor the report and creates no grant");

                await AskForReport(question, reportOnly: true);
                pane.Composer.Text = draft;
                await ClickWorksheetAction(pane, "yes");
                await Wait(() => fixture.Questions.Count == before + 1 && Field(pane, "pending") == null,
                    "the one-time Yes resumes the original question once");
                string prompt = fixture.Questions.Last();
                var payload = Payload(prompt);
                var row = payload["approvedReportResults"].A("results").Single();
                Check(payload.A("conversation").Single().S("text") == question && row.S("operation") == "TUnpaired"
                    && row.S("text").Contains("PRIVATE_GEMINI_RESULT_9084") && payload["selectedData"] == null
                    && new[] { draft, example.Text, report.Text, "PRIVATE_GEMINI_FREE_TEXT", "PRIVATE_GEMINI_HEADING",
                        "private_gemini_value", "Synthetic answer.", ReportNotReadReply, "Yes, read the report.",
                        ChatGPTTutor.MethodListHeading }.All(marker => !prompt.Contains(marker))
                    && pane.Composer.Text == draft && NoGrant() && await LatestReplyOmitsWorksheetEvidence(pane),
                    "one-time interpretation sends only the requested results and original question, preserving the draft and workbook privacy");

                // A repeat needs its own Yes, and modifying the report invalidates even the pending card.
                await AskForReport(question, reportOnly: true);
                long revision = report.LearningReport.Revision;
                await report.LearningReport.AppendAsync("<p>PRIVATE_LATE_NOTE</p>", "Later note", "", 0);
                await Wait(() => report.LearningReport.Revision != revision, "the report revision changes before Yes");
                await ClickWorksheetAction(pane, "yes");
                await Wait(() => Field(pane, "worksheetAction") == null && Field(pane, "pending") == null,
                    "a stale report Yes is retired");
                Check(fixture.Questions.Count == before + 1 && NoGrant(), "a stale Yes cannot send the edited report");

                fixture.Level = AISecurityLevel.DataSharingRestricted;
                pane.UpdateConnection();
                Check(await Ask(question) == question && await WorksheetActionSnapshot(pane) == null && NoGrant(),
                    "Level 2 permits only the typed interpretation question, without a report permission card");
                fixture.Level = AISecurityLevel.Unrestricted;
                pane.UpdateConnection();
                example.Activate();
                await Wait(() => main.ActiveMdiChild == example && pane.WorksheetMode, "the Example is active again");
            }

            async Task WorksheetReportPermission()
            {
                report.Activate();
                await Wait(() => main.ActiveMdiChild == report && pane.WorksheetMode, "the report is in front of the confirmed workbook");
                int before = fixture.Questions.Count;
                const string question = "Please interpret the report results.";
                await AskForReport(question, reportOnly: false);
                Check(fixture.Questions.Count == before, "the report permission card stays local");
                pane.Composer.Text = "UNSENT_NEW_DRAFT";
                await ClickWorksheetAction(pane, "yes");
                await Wait(() => fixture.Questions.Count == before + 1 && Field(pane, "pending") == null,
                    "Yes resumes the original Gemini question once");
                string prompt = fixture.Questions.Last();
                var payload = Payload(prompt);
                Check(payload.A("conversation").Single().S("text") == question && pane.Composer.Text == "UNSENT_NEW_DRAFT"
                    && payload["approvedReportResults"].A("results").Single().S("text").Contains("PRIVATE_GEMINI_RESULT_9084")
                    && !prompt.Contains("PRIVATE_GEMINI_FREE_TEXT") && !prompt.Contains("UNSENT_NEW_DRAFT")
                    && !prompt.Contains("Yes, read the report."), "only approved results accompany the original question");
            }
        }
        finally
        {
            foreach (var document in documents.AsEnumerable().Reverse()) CloseTestDocument(document);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }
}

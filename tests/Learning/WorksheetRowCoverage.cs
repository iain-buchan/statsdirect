using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private static async Task TestRequestedColumnBounds(frmMain main)
    {
        var grid = (frmSpreadsheetGear)main.CreateGrid("Row coverage");
        var view = (WorkbookView)Field(grid, "workbookView");
        try
        {
            WithWorksheet(view, sheet =>
            {
                sheet.Cells["A1"].Value = "Group A";
                sheet.Cells["A2"].Value = 17;
                sheet.Cells["A4"].Value = 18;
                sheet.Cells["B90"].Value = "UNREQUESTED_COLUMN";
                sheet.Cells["C1"].Value = "Group C";
                sheet.Cells["C4"].Value = 19;
                sheet.Cells["C9"].Value = 42;
                sheet.Cells["D1"].Value = 123;
                sheet.Cells["D4"].Value = 456;
                sheet.Cells["E2"].Value = 1;
                sheet.Cells["E2501"].Value = 2;
                return true;
            });
            Task<JsonNode> Read(int first, int last, params int[] columns) =>
                new QuestionContext([grid], true, CancellationToken.None, trackWorksheetReads: true)
                    .CallAsync("statsdirect_read_data", new JsonObject { ["documentId"] = grid.Id(),
                        ["firstRow"] = first, ["lastRow"] = last, ["columns"] = new JsonArray(columns.Select(c => (JsonNode)c).ToArray()) });
            var middle = await Read(3, 5, 2, 0);
            var rows = middle["rowCoverage"];
            Check(rows.I("firstDataRow") == 2 && rows.I("lastDataRow") == 9 && rows.B("hasEarlierRows") && rows.B("hasLaterRows")
                && middle.I("lastRow") == 4 && middle.A("columns")[0].A("values")[0] == null
                && !middle.ToJsonString().Contains("UNREQUESTED_COLUMN") && middle.A("columns")[0].A("values").Count == 2
                && middle.A("columns")[0].A("values")[1].GetValue<double>() == 19
                && middle.S("rCode").Contains("A3:A4, C3:C4"),
                "coverage crosses gaps in just the requested columns without reading extra values into the R binding");
            var full = await Read(2, 90, 0, 2);
            Check(full.I("lastRow") == 9 && !full["rowCoverage"].B("hasLaterRows") && !full["rowCoverage"].B("hasEarlierRows")
                && !full.S("rCode").Contains("Check the rows") && full.A("columns")[0].A("values").Count == 8,
                "a longer neighbouring column does not make a complete read partial and internal blanks stay aligned");
            var numeric = await Read(2, 4, 3);
            Check(numeric["rowCoverage"].I("firstDataRow") == 1 && numeric["rowCoverage"].B("hasEarlierRows"),
                "a numeric first row remains an observation");
            var empty = (await Read(1, 8, 5))["rowCoverage"];
            Check(empty is JsonObject bounds && bounds.ContainsKey("firstDataRow") && bounds.ContainsKey("lastDataRow")
                && bounds["firstDataRow"] == null && bounds["lastDataRow"] == null && !bounds.B("hasEarlierRows") && !bounds.B("hasLaterRows"),
                "empty columns have no invented data rows");
            var distant = await Read(2, 4, 0, 4);
            Check(distant["rowCoverage"].I("lastDataRow") == 2501 && distant["rowCoverage"].B("hasLaterRows"),
                "an observation after a long gap is visible in coverage");
            await Reject(() => Read(2, 2501, 0, 4), "row coverage does not expand or bypass the 4,000 cell read limit");
            Select(grid, "C2:D4");
            bool MatchesSelection()
            {
                JsonObject evidence = null;
                grid.LearningRead(new JsonObject { ["firstRow"] = 1, ["lastRow"] = 4 }, read => evidence = read);
                return evidence.B("selectedRows");
            }
            Check(!MatchesSelection(), "a heading in C1 cannot hide an extra numeric observation in D1");
            WithWorksheet(view, sheet => { sheet.Cells["D1"].Value = null; return true; });
            Check(!MatchesSelection(), "a blank D1 is not a second heading");
            WithWorksheet(view, sheet => { sheet.Cells["D1"].Value = "   "; return true; });
            Check(!MatchesSelection(), "white space in D1 is not a second heading");
            WithWorksheet(view, sheet =>
            {
                sheet.Cells["C1:C9"].AutoFilter(0, "<>42", SpreadsheetGear.AutoFilterOperator.And, null, true);
                return true;
            });
            var filtered = await Read(2, 4, 2);
            Check(WithWorksheet(view, sheet => sheet.Cells["C9"].EntireRow.Hidden)
                && filtered["rowCoverage"].I("lastDataRow") == 4 && !filtered["rowCoverage"].B("hasLaterRows")
                && grid.LearningInfo().S("hidden").StartsWith("Row 9 is hidden."),
                "a row that a filter leaves out is not data still to be read, and the workbook's summary names it");
        }
        finally { CloseTestDocument(grid); }
    }

    private static async Task TestRecordedRowSubset(frmSpreadsheetGear workbook)
    {
        var record = JsonNode.Parse(RunOnGrid(workbook, "TPaired",
            new() { ["data"] = "A1:B6", ["gamma"] = .95, ["doAgreement"] = true }).run.Record);
        Select(workbook, "H20");
        async Task<JsonObject> Snapshot(bool consent, int end, int first = 2, bool reverse = false)
        {
            var context = new QuestionContext([workbook], true, CancellationToken.None, trackWorksheetReads: true);
            if (consent) Check(context.ReportSourceNote(record)?.Contains("rows 2 to 6") == true,
                "the permitted report identifies the exact five-pair subset of the saved workbook");
            var data = await context.CallAsync("statsdirect_read_data", new JsonObject
                { ["documentId"] = workbook.Id(), ["columns"] = reverse ? new JsonArray(1, 0) : new JsonArray(0, 1),
                    ["firstRow"] = first, ["lastRow"] = end });
            context.WorksheetReadSent(data);
            var reply = new JsonObject { ["text"] = "```r\nprint(.statsdirect_data[[1]])\n```" };
            context.AttachWorksheetReads(reply);
            return reply;
        }
        Check((await Snapshot(false, 6)).B("confirmWorksheetRows"),
            "without a permitted report the five-row read still requires confirmation");
        var recorded = await Snapshot(true, 6);
        Check(!recorded.B("confirmWorksheetRows") && recorded.S("worksheetRowNotice").Contains("A2:B6"),
            "a permitted report's exact five-row subset is labelled but can reopen directly");
        Check((await Snapshot(true, 5)).B("confirmWorksheetRows"),
            "a shorter read cannot inherit the approved report's intended range");
        Check((await Snapshot(false, 6, first: 1)).B("confirmWorksheetRows"),
            "including headings does not replace report permission");
        Check((await Snapshot(true, 5, first: 1)).B("confirmWorksheetRows")
            && (await Snapshot(true, 6, first: 1, reverse: true)).B("confirmWorksheetRows"),
            "including headings still requires the recorded last row and column order");
        var withHeadings = await Snapshot(true, 6, first: 1);
        Check(!withHeadings.B("confirmWorksheetRows") && withHeadings.S("worksheetRowNotice").Contains("A1:B6")
            && withHeadings.A("worksheetReads").Single().A("ranges").Single().GetValue<string>() == "A1:B6",
            "a permitted report for rows 2 to 6 matches A1:B6 with both headings and keeps the literal receipt");

        // The selection at Send bounds the reads; an exact reproduction of the approved report's recorded range may go outside
        // it unless the question names the selection (Codex's rule of 9 December 2026, as on the Mac).
        Select(workbook, "A2:B4");
        var bounds = workbook.LearningSelectionBounds();
        string refusal = bounds?.Refusal;
        async Task<string> BoundedRead(bool namesSelection, int first, int last, bool reverse = false, bool report = true)
        {
            var context = new QuestionContext([workbook], true, CancellationToken.None, trackWorksheetReads: true);
            if (report) context.ReportSourceNote(record);
            context.BoundBySelection(bounds, namesSelection);
            try
            {
                return (await context.CallAsync("statsdirect_read_data", new JsonObject { ["documentId"] = workbook.Id(),
                    ["columns"] = reverse ? new JsonArray(1, 0) : new JsonArray(0, 1), ["firstRow"] = first, ["lastRow"] = last })).S("range");
            }
            catch (InvalidOperationException error) { return error.Message; }
        }
        Check(bounds is { FirstRow: 2, LastRow: 4, FirstColumn: 0, LastColumn: 1, DataRows: 3 }
            && refusal == "The selection covers rows 2 to 4. Use only the selected cells. Pass just documentId to read the selection, or request a smaller range inside it. Do not include other rows from rowCoverage.",
            "a bounded selection gives its rows, columns, data rows and the refusal");
        Check(await BoundedRead(false, 2, 6) == "$A$2:$B$6" && await BoundedRead(false, 1, 6) == "$A$1:$B$6",
            "the approved report's exact range may be reproduced outside the selection, with or without its headings");
        Check(await BoundedRead(true, 2, 6) == refusal, "a question that names the selection is not widened by the report's range");
        Check(await BoundedRead(false, 2, 7) == refusal && await BoundedRead(false, 2, 6, reverse: true) == refusal
            && await BoundedRead(false, 2, 6, report: false) == refusal,
            "a read that is not exactly the report's range, with its columns in order, stays bounded");
        Check(await BoundedRead(true, 3, 4) == "$A$3:$B$4" && await BoundedRead(true, 1, 4) == "$A$1:$B$4",
            "a smaller range inside the selection, or the selection with its headings, is read");
        Select(workbook, "A2:B10");
        var sent = new QuestionContext([workbook], true, CancellationToken.None, trackWorksheetReads: true);
        sent.BoundBySelection(bounds, false);
        string selectionRead;
        try { selectionRead = (await sent.CallAsync("statsdirect_read_data", new JsonObject { ["documentId"] = workbook.Id() })).S("range"); }
        catch (InvalidOperationException error) { selectionRead = error.Message; }
        Check(selectionRead == refusal, "a selection widened after Send cannot widen the reads of the question already sent");
        Select(workbook, "2:4");
        Check(workbook.LearningSelectionBounds() is { FirstRow: 2, LastRow: 4, FirstColumn: null, LastColumn: null },
            "whole rows bound the rows but not the columns");
        foreach (string unbounded in new[] { "A1", "A:B" })
        {
            Select(workbook, unbounded);
            Check(workbook.LearningSelectionBounds() == null, $"a selection of {unbounded} leaves the reads unbounded");
        }
        Check(SelectionBounds.AsksBeyond("Please use all nine pairs.", 5) && SelectionBounds.AsksBeyond("Use all 9 pairs", 5)
            && SelectionBounds.AsksBeyond("Use all the rows in these columns.", 5) && SelectionBounds.AsksBeyond("Analyse the whole columns.", 5)
            && !SelectionBounds.AsksBeyond("Use all five pairs.", 5) && !SelectionBounds.AsksBeyond("Use all selected rows.", 5)
            && !SelectionBounds.AsksBeyond("Do not use all nine pairs.", 5) && !SelectionBounds.AsksBeyond("Use all the rows I have selected.", 5)
            && !SelectionBounds.AsksBeyond("Use all rows in my selection.", 5) && !SelectionBounds.AsksBeyond("Don't use all rows.", 5)
            && !SelectionBounds.AsksBeyond("using only the rows I have selected", 5),
            "only the user's express request for all the rows, or for more pairs than are selected, lifts the bound");
        Check(SelectionBounds.NamesSelection("using only the rows I have selected") && SelectionBounds.NamesSelection("my selection")
            && !SelectionBounds.NamesSelection("Reproduce the paired t test in Report 1."),
            "a question names the selection in its own words");
        Select(workbook, "A1");
    }

    private static async Task TestExampleRowCoverage(frmSpreadsheetGear example, ScriptAIPane pane, LearningService service, string trace)
    {
        var view = (WorkbookView)Field(example, "workbookView");
        void Select(string address) => WithWorksheet(view, sheet =>
        {
            var pefr = sheet.Workbook.Worksheets["Parametric"];
            view.ActiveWorksheet = pefr;
            view.RangeSelection = pefr.Cells[address];
            return true;
        });
        var browser = pane.Transcript.Browser.CoreWebView2;
        var messages = (JsonArray)Field(Field(pane, "chat"), "Messages");
        async Task<JsonNode> Send(string scenario)
        {
            pane.Composer.Text = "PEFR_ROWS_" + scenario;
            await pane.SendAsync();
            await pane.Transcript.SettledAsync();
            return messages.Last();
        }
        Task<string> VisibleNotice() => browser.ExecuteScriptAsync("""
            (() => {
                const section = [...document.querySelectorAll('.message.assistant .r-code-disclosure')].at(-1);
                const note = section?.previousElementSibling;
                return !section?.open && note?.matches('.worksheet-row-notice') && note.getClientRects().length &&
                    note.textContent.includes('This snapshot covers only A2:B6. Data in these columns span rows 2 to 10.');
            })()
            """);
        // The selection at Send bounds every read of the question, from the first: a forced wider retry is refused with the
        // selected rows and no values, and leaves no receipt or R binding. Codex's rule of 9 December 2026, as on the Mac.
        const string refusal = "The selection covers rows 2 to 6. Use only the selected cells. Pass just documentId to read the selection, or request a smaller range inside it. Do not include other rows from rowCoverage.";
        async Task<JsonNode> Bound(string scenario, string words)
        {
            pane.Composer.Text = "PEFR_BOUND_" + scenario + ": " + words;
            await pane.SendAsync();
            await pane.Transcript.SettledAsync();
            return messages.Last();
        }
        static string Outcome(JsonNode reply) => reply.S("text").Split('\n')[0];
        bool Refused(JsonNode reply) => Outcome(reply).Contains("\"second\":{\"refused\":\"" + refusal + "\"}");
        bool ServedNine(JsonNode reply) => Outcome(reply).Contains("\"second\":{\"served\":\"$A$2:$B$10\",\"rows\":9}");
        Select("A2:B6");
        var retry = await Bound("SELECTION", "Please run a paired t test on PEFR Before and After using only the rows I have selected, and give the R code.");
        string replyScript = ConversationRScript.Build(messages, messages.Count - 1, currentReplyOnly: true);
        string conversationScript = ConversationRScript.Build(messages, messages.Count - 1);
        var receipts = retry.A("worksheetReads");
        Console.WriteLine("BOUND_RETRY " + Outcome(retry) + " receipts=" + receipts.ToJsonString()
            + " nineRowsInReplyR=" + replyScript.Contains("296, 254") + " nineRowsInConversationR=" + conversationScript.Contains("296, 254"));
        await RunConversationR(replyScript, "pefr-bound-observed",
            "cat('BOUND_R df', fit$parameter, 'mean', format(unname(fit$estimate), digits = 8), 't', format(unname(fit$statistic), digits = 8), 'p', format(fit$p.value, digits = 6), '\\n')\ncat('PEFR_BOUND_OBSERVED\\n')",
            "PEFR_BOUND_OBSERVED");
        Check(Refused(retry) && receipts.Count == 1 && receipts[0].A("ranges").Last().GetValue<string>() == "A2:B6"
            && !retry.S("rData").Contains("296, 254") && replyScript.Contains("388, 296")
            && !replyScript.Contains("296, 254") && !conversationScript.Contains("296, 254"),
            "with A2:B6 selected, a wider retry for A2:B10 is refused with the selected rows, and leaves no receipt or R binding in either scope");
        await RunConversationR(replyScript, "pefr-bound-reply",
            "stopifnot(fit$parameter==4, abs(unname(fit$estimate)-62.6)<1e-10)\ncat('PEFR_BOUND_REPLY_OK\\n')", "PEFR_BOUND_REPLY_OK");
        await RunConversationR(conversationScript, "pefr-bound-conversation",
            "stopifnot(fit$parameter==4, abs(unname(fit$estimate)-62.6)<1e-10)\ncat('PEFR_BOUND_CONVERSATION_OK\\n')", "PEFR_BOUND_CONVERSATION_OK");
        var plain = await Bound("EXPLICIT", "Paired t test on PEFR Before and After, with R code.");
        Check(Refused(plain) && plain.A("worksheetReads").Count == 1, "an unqualified question is bounded by the selected rows too");
        var headed = await Bound("HEADINGS", "Paired t test on these rows with their column names, with R code.");
        Check(Refused(headed) && headed.A("worksheetReads").Single().A("ranges").Single().GetValue<string>() == "A1:B6",
            "the row-1 headings above the selection may be read with it, while the wider retry is still refused");
        await RunConversationR(ConversationRScript.Build(messages, messages.Count - 1, currentReplyOnly: true), "pefr-bound-headings",
            "stopifnot(fit$parameter==4, abs(unname(fit$estimate)-62.6)<1e-10)\ncat('PEFR_BOUND_HEADINGS_OK\\n')", "PEFR_BOUND_HEADINGS_OK");
        foreach (string words in new[] { "Use all five pairs.", "Use all selected rows.", "Do not use all nine pairs.", "Use all the rows I have selected." })
            Check(Refused(await Bound("EXPLICIT", words)), $"\"{words}\" does not lift the selection's bound");
        var allNine = await Bound("EXPLICIT", "Please use all nine pairs in PEFR Before and After, and give the R code.");
        Check(ServedNine(allNine) && allNine.A("worksheetReads").Count == 2, "the user's own request for all nine pairs lifts the bound");
        await RunConversationR(ConversationRScript.Build(messages, messages.Count - 1, currentReplyOnly: true), "pefr-bound-all-nine",
            "stopifnot(fit$parameter==8, abs(unname(fit$estimate)-505/9)<1e-10)\ncat('PEFR_BOUND_NINE_OK\\n')", "PEFR_BOUND_NINE_OK");
        Check(ServedNine(await Bound("EXPLICIT", "Use all the rows in these columns.")), "a request for all the rows lifts the bound");
        Select("A:B");
        Check(ServedNine(await Bound("EXPLICIT", "Paired t test, with R code.")), "whole columns leave the reads unbounded");
        Select("A1");
        Check(ServedNine(await Bound("EXPLICIT", "Paired t test, with R code.")), "a lone cursor leaves the reads unbounded");

        Select("A1");
        var partial = await Send("PREVIEW");
        Check(partial.B("confirmWorksheetRows") && await VisibleNotice() == "true"
            && partial.A("worksheetReads").Single().A("ranges").Last().GetValue<string>() == "A2:B6"
            && partial.S("rData").Contains("# Check the rows.") && partial.S("rData").Contains("2 to 10"),
            "an unselected five-pair PEFR preview is flagged outside the closed R section and in the script");
        int before = service.Documents.OfType<frmScript>().Count();
        Task<string> OpenLatest() => browser.ExecuteScriptAsync("""
            (() => {
                const section = [...document.querySelectorAll('.message.assistant .r-code-disclosure')].at(-1);
                section.open = true;
                section.querySelector('[data-code=open]').click();
            })()
            """);
        var decline = AnswerMessageBox("Check the data rows", 7 /* IDNO */);
        await OpenLatest();
        Check(await decline && service.Documents.OfType<frmScript>().Count() == before,
            "declining a partial PEFR snapshot opens no R script");
        var accept = AnswerMessageBox("Check the data rows", 6 /* IDYES */);
        await OpenLatest();
        Check(await accept, "a repeated request to open the partial PEFR snapshot asks again");
        await Wait(() => service.Documents.OfType<frmScript>().Count() == before + 1, "confirming opens one R script for review");
        async Task<string> ReviewedScript(string range)
        {
            var script = (frmScript)example.MdiParent.ActiveMdiChild;
            try
            {
                Check(!script.LearningRunning && script.LearningOutput.Length == 0 && script.LearningScript.Contains($"This snapshot covers only {range}."),
                    $"the {range} script retains its row note and does not run automatically");
                return script.LearningScript;
            }
            finally
            {
                CloseTestDocument(script);
                await Wait(() => script.IsDisposed && Field(example.MdiParent, "mostRecentlySelectedWindow") == null,
                    "the reviewed partial script closes and its tab change settles");
                example.Activate();
            }
        }
        await RunConversationR(await ReviewedScript("A2:B6"), "pefr-five-reviewed",
            "stopifnot(fit$parameter==4, abs(unname(fit$estimate)-62.6)<1e-10)\ncat('PEFR_REVIEWED_OK\\n')", "PEFR_REVIEWED_OK");
        var full = await Send("FULL_REREAD");
        Check(full.A("worksheetReads").Count == 2 && full.S("worksheetRowNotice") == "" && !full.B("confirmWorksheetRows")
            && !full.S("rData").Contains("Check the rows") && await VisibleNotice() == "false",
            "a later full PEFR read used by the code supersedes the preview but both receipts remain");
        await RunConversationR(ConversationRScript.Build(messages, messages.Count - 1, currentReplyOnly: true), "pefr-nine-rows",
            "stopifnot(length(.statsdirect_data)==1, fit$parameter==8, abs(unname(fit$estimate)-505/9)<1e-10, abs(unname(fit$statistic)-4.9257744860354)<1e-11)\ncat('PEFR_NINE_OK\\n')", "PEFR_NINE_OK");
        var earlier = await Send("PREVIEW_REREAD");
        Check(earlier.B("confirmWorksheetRows") && await VisibleNotice() == "true" && earlier.A("worksheetReads").Count == 2,
            "a full second read cannot clear the warning when the code still refers to the preview");
        var positional = await Send("POSITIONAL_REREAD");
        Check(positional.B("confirmWorksheetRows") && await VisibleNotice() == "true",
            "a commented-out full binding cannot hide a positional reference to the first read");
        await RunConversationR(ConversationRScript.Build(messages, messages.Count - 1, currentReplyOnly: true), "pefr-positional",
            "stopifnot(length(.statsdirect_data)==2, fit$parameter==4)\ncat('PEFR_POSITIONAL_OK\\n')", "PEFR_POSITIONAL_OK");
        var independent = await Send("INDEPENDENT");
        Check(!independent.B("confirmWorksheetRows") && await VisibleNotice() == "true",
            "standalone R code after a discovery read keeps the scope visible without an unnecessary confirmation");
        const string key = "ab0123456789abcdef0123456789abcd";
        var direct = ConversationRScript.ReferencedDatasets([$"x <- .statsdirect_data[[ '{key}' ]]\n# .statsdirect_data[[1]]"]);
        var indirect = ConversationRScript.ReferencedDatasets(["x <- get(\".statsdirect_data\")[[1]]"]);
        Check(direct.UsesData && direct.Ids.SetEquals([key]) && indirect.UsesData && indirect.Ids.Count == 0
            && !ConversationRScript.ReferencedDatasets([$"# .statsdirect_data[['{key}']]\nmean(2:4)"]).UsesData,
            "only explicit dataset keys select a binding, while indirect lookup remains ambiguous and comments are ignored");
        Select("A:B");
        Check((await Send("PREVIEW")).B("confirmWorksheetRows"), "choosing whole columns does not authorise a five-row preview");
        Select("A3:B6");
        var above = await Send("WITH_HEADINGS");
        Check(above.S("text") == "READ_REFUSED" && above.A("worksheetReads").Count == 0 && !above.B("confirmWorksheetRows"),
            "a read including headings cannot add the observation above the selection: it is refused and leaves no receipt");
        Select("A2:B6");
        var chosen = await Send("PREVIEW");
        Check(!chosen.B("confirmWorksheetRows") && await VisibleNotice() == "true",
            "a deliberately selected five-pair range is labelled and remains available for review");
        await RunConversationR(ConversationRScript.Build(messages, messages.Count - 1, currentReplyOnly: true), "pefr-five-selected",
            "stopifnot(fit$parameter==4, abs(unname(fit$estimate)-62.6)<1e-10)\ncat('PEFR_FIVE_OK\\n')", "PEFR_FIVE_OK");
        var withHeadings = await Send("WITH_HEADINGS");
        Check(!withHeadings.B("confirmWorksheetRows") && withHeadings.S("worksheetRowNotice").Contains("A1:B6")
            && withHeadings.A("worksheetReads").Single().A("ranges").Single().GetValue<string>() == "A1:B6",
            "selecting A2:B6 matches a read of A1:B6 with both PEFR headings and keeps the literal receipt");
        await OpenLatest();
        await Wait(() => service.Documents.OfType<frmScript>().Count() == before + 1,
            "Open in R opens the selected data with headings directly for review");
        await RunConversationR(await ReviewedScript("A1:B6"), "pefr-five-with-headings",
            "stopifnot(pair$column_0[1]=='PEFR Before', pair$column_1[1]=='PEFR After', fit$parameter==4, " +
            "abs(unname(fit$estimate)-62.6)<1e-10, abs(unname(fit$statistic)-3.79317317372)<1e-10)\ncat('PEFR_HEADINGS_OK\\n')", "PEFR_HEADINGS_OK");
        Check(LastWorksheetRequest(trace).A("conversation").All(row => row["worksheetRowNotice"] == null && row["confirmWorksheetRows"] == null
            && row["worksheetReads"] == null && row["rData"] == null && !row.S("text").Contains("This snapshot covers only")),
            "later requests do not receive local warnings, confirmations or snapshot metadata");
        Select("A1");
    }
}

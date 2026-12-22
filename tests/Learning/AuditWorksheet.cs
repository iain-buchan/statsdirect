using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    // Exercise the actual pane. Only counts and diagnostic flags leave the test.
    private static async Task AuditWorksheet(frmMain main)
    {
        int headingPasses = 0;
        foreach (var which in new[] { AIProvider.MicrosoftCopilot, AIProvider.Claude, AIProvider.Gemini })
        {
            var ms = which == AIProvider.MicrosoftCopilot ? new CopilotFixture("audit-sheet-ms") { Saved = true } : null;
            var claude = which == AIProvider.Claude ? new ClaudeFixture("audit-sheet-claude") : null;
            var google = which == AIProvider.Gemini ? new GeminiFixture() : null;
            var prompts = ms?.Prompts ?? claude?.Prompts ?? google.Questions;
            var pages = new List<Uri>();
            using var service = UseService(main, "audit-sheet-" + which, ms?.Start() ?? claude?.Start() ?? google.Start(), pages);
            var spare = (frmSpreadsheetGear)main.CreateGrid("Other book");
            var grid = (frmSpreadsheetGear)main.CreateGrid("Measurements");
            try
            {
                spare.LoadLearningExample(new JsonArray(new JsonObject { ["title"] = "OutOfScopeBook", ["values"] = new JsonArray(771933) }));
                grid.LoadLearningExample(new JsonArray(new JsonObject { ["title"] = "SeparateSheet", ["values"] = new JsonArray(883944) }));
                if (google == null) await service.ChangeProviderAsync(which);
                if (claude != null) await service.Tutor.ConnectClaudeAsync(ClaudeFixture.Key, default);
                if (google != null) await service.Tutor.SignInAsync();
                Check(service.Tutor.Provider == which && service.Tutor.Connected && pages.Count == 0, "in-memory worksheet service connected");
                var view = (WorkbookView)Field(grid, "workbookView");
                var pane = await OpenWorksheetAssistant(main, service, grid);
                var status = (Label)Field(pane, "status");
                int series = 0;
                async Task Case(string name, string range, Action<SpreadsheetGear.IWorksheet> prepare = null,
                    bool share = true, bool summary = false, bool multi = false)
                {
                    var sheetName = "Case" + ++series;
                    WithWorksheet(view, prior =>
                    {
                        var sheet = prior.Workbook.Worksheets.Add();
                        sheet.Name = sheetName;
                        view.ActiveWorksheet = sheet;
                        sheet.Cells["A1"].Value = "Response";
                        sheet.Cells["A2"].Value = 2;
                        sheet.Cells["A3"].Value = 4;
                        prepare?.Invoke(sheet);
                        if (range != null)
                            view.RangeSelection = multi ? sheet.Cells["A2"].Union(sheet.Cells["A4"]) : sheet.Cells[range];
                        return true;
                    });
                    await Task.Delay(35);
                    pane.NewConversation();
                    pane.ShareWorkbook.Checked = share;
                    if (share) pane.Acknowledge.Checked = true;
                    int before = prompts.Count;
                    pane.Composer.Text = summary ? "Summarise my selection." : "Describe the observations in simple terms.";
                    await pane.SendAsync().WaitAsync(TimeSpan.FromSeconds(25));
                    await pane.Transcript.SettledAsync().WaitAsync(TimeSpan.FromSeconds(25));
                    int calls = prompts.Count - before;
                    string sent = calls == 0 ? "" : prompts[^1];
                    string end = sent[(sent.LastIndexOf('\n')+1)..];
                    JsonNode payload = end.StartsWith('{') ? JsonNode.Parse(end) : null;
                    JsonNode data = payload?["selectedData"];
                    var columns = data.A("columns");
                    var first = columns.FirstOrDefault();
                    var values = first.A("values");
                    string stat = status.Text;
                    string msg = ((JsonArray)Field(Field(pane,"chat"),"Messages")).LastOrDefault().S("text");
                    string visible = !status.Visible || string.IsNullOrEmpty(stat) ? "none" :
                        stat.Contains("No cells went") ? "omitted" :
                        stat.Contains("4,000") ? "size" : stat.Contains("32 columns") ? "width" :
                        stat.Contains("hidden") ? "hidden" : stat.Contains("too much") ? "bytes" :
                        stat.Contains("on this computer") ? "local" : "other";
                    string kind = data == null ? "none" : data.S("scope") == "worksheet" ? "whole" : "block";
                    string extra = name switch
                    {
                        "date" => "rawDate=" + values.ToJsonString().Contains("45293") + " formatted=" + sent.Contains("2024-01-02"),
                        "percent" => "fraction=" + values.ToJsonString().Contains("0.25") + " formatted=" + first.B("valuesAreFractions"),
                        "formula" => "correct=" + (values.ToJsonString()=="[4,8]") + " formulaText=" + sent.Contains("A2*2"),
                        "error" => "errorFlag=" + data.B("hasErrors"),
                        "multi" => "indexGapValue=" + values.ToJsonString().Contains("664812") + " highlight=" + (data.S("highlighted").Length>0),
                        "block" or "one" or "default" or "blankCursor" => "adjacent=" + sent.Contains("522481"),
                        "longHeader" or "shortHeader" => "headingChars=" + first.S("title").Length,
                        "longValue" => "valueChars=" + (values.FirstOrDefault()?.ToString().Length ?? 0),
                        _ => ""
                    };
                    if (summary) extra = "mean3=" + msg.Contains("mean = 3") + " invalid=" + msg.Contains("could not summarise") +
                        " calendar=" + msg.Contains("2024-01-03") + " percent=" + msg.Contains($"mean = {37.5:G15}%");
                    bool outside = new[] { "OutOfScopeBook", "771933", "SeparateSheet", "883944", "914641", "NOT_A_LABEL" }.Any(sent.Contains);
                    Console.WriteLine($"AUDIT SHEET {which} {name} calls={calls} scope={kind} columns={columns.Count} rows={values.Count} cells={columns.Sum(c=>c.A("values").Count)} sheet={data.S("sheet")==sheetName} row1={first.S("title")=="Response"} other={outside} status={visible} draft={pane.Composer.TextLength>0} {extra}");
                    Check(!outside, "No unrelated worksheet or workbook marker in " + name);
                    bool refused = name is "hiddenRow" or "hiddenColumn" or "filteredBlock" or "textBudget" or "4001block"
                        or "33block" or "wholeColumnsDataTail" or "wholeColumnsHidden" or "wholeRowWide" or "wholeRowHidden";
                    bool omitted = name is "wholeHidden" or "filteredWhole" or "4001whole" or "33whole"
                        or "largeWithValue" or "largeWithFilter" or "largeWithHidden";
                    if (refused)
                    {
                        Check(calls == 0 && visible is ("hidden" or "size" or "width" or "bytes") && pane.Composer.TextLength > 0,
                            name + " is refused before dispatch with the draft and explanation");
                        return;
                    }
                    if (omitted)
                    {
                        Check(calls == 1 && data == null && visible == "omitted", name + " omits the whole sheet and warns");
                        return;
                    }
                    if (!share)
                    {
                        Check(calls == 1 && data == null && !sent.Contains("522481") && !sent.Contains(sheetName),
                            "No grant keeps both the selected cells and their neighbour out of the prompt");
                        return;
                    }
                    if (summary)
                    {
                        Check(calls == 0 && visible == "local", name + " stays on the computer");
                        if (name.StartsWith("local20") && msg.Contains("mean = 3")) headingPasses++;
                        if (name == "localDate") Check(msg.Contains("mean = 2024-01-03") && !msg.Contains("45294"), "Local date retains its calendar unit");
                        if (name == "localPercent") Check(msg.Contains($"mean = {37.5:G15}%"), "Local percent retains its unit");
                        if (name == "localInvalidDate") Check(msg.Contains("invalid date") && msg.Contains("1900")
                            && !msg.Contains("mean ="), "An invalid calendar date gets an explanation without a numeric mean");
                    }
                    else
                    {
                        bool whole = name is "one" or "default" or "blankCursor" or "formatSmall" or "formatLarge" or "formatExtreme"
                            or "sparseColumns" or "whitespace" or "multi" or "4000whole" or "32whole";
                        Check(calls == 1 && kind == (whole ? "whole" : "block") && data.S("sheet") == sheetName
                            && columns.Count is > 0 and <= 32 && values.Count > 0 && columns.Count * values.Count <= 4000,
                            name + " sends the bounded data for the intended sheet");
                        bool correct = name switch
                        {
                            "block" => values.ToJsonString() == "[2,4]" && first.S("title") == "Response" && !sent.Contains("522481"),
                            "one" or "default" or "blankCursor" => columns.Count == 2 && values.Count == 3 && sent.Contains("522481"),
                            "wholeColumn" => columns.Count == 1 && values.Count == 3 && !sent.Contains("522481"),
                            "wholeRow" => columns.Count == 2 && values.Count == 1 && !sent.Contains("522481"),
                            "wholeRowTail" => columns.Count == 2 && values.Count == 1 && sent.Contains("522481"),
                            "wholeColumnsTail" or "wholeColumnsControl" => columns.Count == 2 && values.Count == 3 && sent.Contains("522481"),
                            "formatSmall" or "formatLarge" or "formatExtreme" => columns.Count == 1 && values.Count == 3,
                            "sparseColumns" => columns.Count == 2 && columns[1].I("index") == 16383 && values.Count == 3 && sent.Contains("522481"),
                            "whitespace" => columns.Count == 2 && values.Count == 5 && columns[1].A("values")[4].GetValue<string>() == "  ",
                            "4000whole" or "4000block" => columns.Count == 1 && values.Count == 4000,
                            "32whole" => columns.Count == 32 && values.Count == 3,
                            "32block" => columns.Count == 32 && values.Count == 125,
                            "multi" => values.ToJsonString().Contains("664812") && data.S("highlighted").Length > 0,
                            "formula" => values.ToJsonString() == "[4,8]" && !sent.Contains("A2*2"),
                            "error" => data.B("hasErrors"),
                            "longValue" => values[0].GetValue<string>().Length == 32000,
                            "longHeader" or "shortHeader" => first.S("title").Length == 200,
                            "date" => values.ToJsonString() == "[45293,45295]" && first.A("isoDates").ToJsonString() == "[\"2024-01-02\",\"2024-01-04\"]"
                                && first.S("unit") == "dateSerial" && first.S("dateSystem") == "1900",
                            "invalidDate" => values.ToJsonString() == "[60,61]" && first["isoDates"] == null
                                && first.S("unit") == "dateSerial" && first.S("dateSystem") == "1900" && first.B("hasInvalidDates"),
                            "percent" => values.ToJsonString() == "[0.25,0.5]" && first.S("unit") == "percent" && first.B("valuesAreFractions"),
                            "mixed" or "custom" => first["unit"] == null && first["isoDates"] == null && first["valuesAreFractions"] == null,
                            _ => false
                        };
                        Check(correct, "Expected snapshot for " + name);
                    }
                    if (name is "localCursor" or "local201Data" or "localAreas")
                    {
                        // Inspect the same block-only projection independently, after real pane consent.
                        Check(service.Sharing.Accepts([grid.Id()]), "User approved this test workbook");
                        var q = new QuestionContext([grid], true, default, service.Sharing, service.Tutor, trackWorksheetReads:true);
                        var dataForSummary = await q.SnapshotSelectionAsync(blockOnly:true);
                        q.CheckSnapshot(blockOnly:true);
                        Check(q.SnapshotNotice == null && q.RData.Length == 0 && !q.HasWorksheetReads, "No whole-sheet fallback or binding in " + name);
                        if (name == "local201Data")
                            Check(dataForSummary?["rowCoverage"] == null && dataForSummary?["rCode"] == null
                                && dataForSummary.A("columns").Single().S("title") == "Column A", "No heading lookup outside the selection");
                        else
                            Check(dataForSummary == null && msg.Contains("one available selection"), "A local summary requires a single block");
                    }
                }
                static void Neighbour(SpreadsheetGear.IWorksheet s) => s.Cells["B3"].Value = 522481;
                static void Date(SpreadsheetGear.IWorksheet s)
                {
                    s.Cells["A2"].Value = 45293;
                    s.Cells["A3"].Value = 45295;
                    s.Cells["A2:A3"].NumberFormat = "yyyy-mm-dd";
                }
                static void InvalidDate(SpreadsheetGear.IWorksheet s)
                {
                    s.Cells["A2"].Value = 60;
                    s.Cells["A3"].Value = 61;
                    s.Cells["A2:A3"].NumberFormat = "yyyy-mm-dd";
                }
                static void Percent(SpreadsheetGear.IWorksheet s)
                {
                    s.Cells["A2"].Value = 0.25;
                    s.Cells["A3"].Value = 0.5;
                    s.Cells["A2:A3"].NumberFormat = "0%";
                }
                static void Filter(SpreadsheetGear.IWorksheet s) => s.Cells["A1:A3"].AutoFilter(0, "<>2", SpreadsheetGear.AutoFilterOperator.And, null, true);
                await Case("block", "A2:A3", Neighbour);
                await Case("default", null, Neighbour);
                await Case("one", "A2", Neighbour);
                await Case("blankCursor", "Z90", Neighbour);
                await Case("noGrant", "A2:A3", Neighbour, false);
                await Case("wholeColumn", "A:A", Neighbour);
                await Case("wholeRow", "2:2", Neighbour);
                await Case("hiddenRow", "A2:A3", s=> s.Cells["A2"].EntireRow.Hidden=true);
                await Case("hiddenColumn", "A2:B3", s=> { Neighbour(s); s.Cells["B3"].EntireColumn.Hidden=true; });
                await Case("wholeHidden", "A1", s=>s.Cells["A2"].EntireRow.Hidden=true);
                await Case("filteredBlock", "A2:A3", Filter);
                await Case("filteredWhole", "A1", Filter);
                await Case("formatSmall", "A2", s=>s.Cells["A4001"].NumberFormat="0.00");
                await Case("formatLarge", "A2", s=>s.Cells["A40001"].NumberFormat="0.00");
                await Case("formatExtreme", "A2", s=>s.Cells["XFD1048576"].NumberFormat="0.00");
                await Case("sparseColumns", "A2", s=>s.Cells["XFD3"].Value=522481);
                await Case("whitespace", "A2", s=> { s.Cells["D5"].Value="  "; s.Cells["D20000"].NumberFormat="0.00"; });
                await Case("largeWithValue", "A2", s=>s.Cells["A40001"].Value=914641);
                await Case("largeWithFilter", "A2", s=> { Filter(s); s.Cells["A40001"].NumberFormat="0.00"; });
                await Case("largeWithHidden", "A2", s=> { s.Cells["A40001"].NumberFormat="0.00"; s.Cells["A3"].EntireRow.Hidden=true; });
                await Case("wholeColumnsTail", "A:B", s=> { Neighbour(s); s.Cells["C2001"].Value=914641; });
                await Case("wholeColumnsControl", "A1:B3", s=> { Neighbour(s); s.Cells["C2001"].Value=914641; });
                await Case("wholeColumnsDataTail", "A:B", s=>s.Cells["B2001"].Value=914641);
                await Case("wholeColumnsHidden", "A:B", s=> { s.Cells["C2001"].Value=914641; s.Cells["A3"].EntireRow.Hidden=true; });
                await Case("wholeRowTail", "2:2", s=> { s.Cells["B2"].Value=522481; s.Cells["AG3"].Value=914641; });
                await Case("wholeRowWide", "2:2", s=>s.Cells["AG2"].Value=914641);
                await Case("wholeRowHidden", "2:2", s=> { s.Cells["B2"].Value=522481; s.Cells["B2"].EntireColumn.Hidden=true; s.Cells["AG3"].Value=914641; });
                await Case("multi", "A2", s=> { s.Cells["A3"].Value=664812;s.Cells["A4"].Value=5; }, multi:true);
                await Case("date","A2:A3",Date);
                await Case("invalidDate","A2:A3",InvalidDate);
                await Case("percent","A2:A3",Percent);
                await Case("mixed","A2:A3",s=> { Percent(s); s.Cells["A3"].NumberFormat="General"; });
                await Case("custom","A2:A3",s=>s.Cells["A2:A3"].NumberFormat="0\"NOT_A_LABEL\"");
                await Case("formula","B2:B3",s=>{s.Cells["B2"].Formula="=A2*2";s.Cells["B3"].Formula="=A3*2";});
                await Case("error","A2:A3",s=>s.Cells["A3"].Formula="=1/0");
                await Case("longValue","A2:A3",s=>s.Cells["A2"].Value=new string('x',32000));
                await Case("textBudget","A2:A8",s=>s.Cells["A2:A8"].Value=new string('x',32000));
                await Case("shortHeader","A2:A3",s=>s.Cells["A1"].Value=new string('x',200));
                await Case("longHeader","A2:A3",s=>s.Cells["A1"].Value=new string('x',201));
                await Case("4000block","A2:A4001",s=>s.Cells["A2:A4001"].Value=1);
                await Case("4001block","A2:A4002",s=>s.Cells["A2:A4002"].Value=1);
                await Case("4000whole","A1",s=>s.Cells["A2:A4000"].Value=1);
                await Case("4001whole","A1",s=>s.Cells["A2:A4001"].Value=1);
                await Case("32block","A2:AF126",s=>s.Cells["A2:AF126"].Value=1);
                await Case("33block","A2:AG3",s=>s.Cells["A2:AG3"].Value=1);
                await Case("32whole","A1",s=>s.Cells["A2:AF3"].Value=1);
                await Case("33whole","A1",s=>s.Cells["A2:AG3"].Value=1);
                if (ms != null)
                {
                    await Case("local200","A1:A3",s=>s.Cells["A1"].Value=new string('x',200),summary:true);
                    await Case("local201","A1:A3",s=>s.Cells["A1"].Value=new string('x',201),summary:true);
                    await Case("local201Data","A2:A3",s=>s.Cells["A1"].Value=new string('x',201),summary:true);
                    await Case("localDate","A2:A3",Date,summary:true);
                    await Case("localInvalidDate","A2:A3",InvalidDate,summary:true);
                    await Case("localPercent","A2:A3",Percent,summary:true);
                    await Case("localCursor","A2",s=>s.Cells["A2:A4001"].Value=1,summary:true);
                    await Case("localAreas","A2",s=>s.Cells["A2:A4001"].Value=1,summary:true,multi:true);
                }
                Check(pages.Count == 0, "mock provider never opens a page");
                pane.Hide();
            }
            finally
            {
                CloseTestDocument(grid);
                CloseTestDocument(spare);
                typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
            }
        }
        Console.WriteLine($"AUDIT localHeading passes={headingPasses} expected=3");
        Check(headingPasses == 3, "Local summary handles both heading lengths");
    }
}

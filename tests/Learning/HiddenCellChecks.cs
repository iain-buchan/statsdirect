using SpreadsheetGear;
using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

// Hidden rows and columns (5.4.22): StatsDirect's analyses leave them out, and Claude, Copilot and Gemini get none. An assistant that reads
// the workbook with tools read them as well, without a word: a real ChatGPT counted 30 rows where the user saw 29.
internal static partial class Program
{
    private static async Task TestHiddenCellsAreNotRead(frmMain main)
    {
        var grid = (frmSpreadsheetGear)main.CreateGrid("Hidden cells");
        var view = (WorkbookView)Field(grid, "workbookView");
        try
        {
            WithWorksheet(view, sheet =>
            {
                sheet.Name = "Trial";
                string[] headings = { "Before", "After", "SECRET HEADING", "Site" };
                for (int c = 0; c < headings.Length; c++) sheet.Cells[0, c].Value = headings[c];
                double[] before = { 10, 12, 9, 777.5, 14, 11, 13, 8, 15, 12, 888.5 }, after = { 12, 13, 12, 1, 15, 14, 15, 9, 18, 15, 2 };
                for (int i = 0; i < before.Length; i++)
                {
                    sheet.Cells[i + 1, 0].Value = before[i]; sheet.Cells[i + 1, 1].Value = after[i];
                    sheet.Cells[i + 1, 2].Value = "SECRET " + i; sheet.Cells[i + 1, 3].Value = i % 2;
                }
                sheet.Workbook.Worksheets.Add().Name = "SECRET SHEET";
                sheet.Workbook.Worksheets["SECRET SHEET"].Cells["A1"].Value = 5;
                sheet.Select();
                return true;
            });
            QuestionContext Question() => new([grid], true, CancellationToken.None, trackWorksheetReads: true);
            async Task<JsonObject> Read(QuestionContext context, int? first, int? last, params int[] columns)
            {
                var arguments = new JsonObject { ["documentId"] = grid.Id() };
                if (first is int top) arguments["firstRow"] = top;
                if (last is int bottom) arguments["lastRow"] = bottom;
                if (columns.Length > 0) arguments["columns"] = new JsonArray(columns.Select(c => (JsonNode)c).ToArray());
                return (JsonObject)await context.CallAsync("statsdirect_read_data", arguments);
            }
            static string Values(JsonNode read, int column) => string.Join(" ", read.A("columns")[column].A("values").Select(v => v?.ToJsonString() ?? "-"));

            var plain = await Read(Question(), 2, 12, 0, 1);
            Check(plain["hiddenLeftOut"] == null && plain["worksheetRows"] == null && plain["rowIndices"] == null && grid.LearningInfo()["hidden"] == null && plain.I("rowCount") == 11
                && grid.LearningInfo().A("sheets").Count == WithWorksheet(view, sheet => sheet.Workbook.Worksheets.Count), "with nothing hidden a read and the workbook's summary say nothing of it");
            WithWorksheet(view, sheet =>
            {
                sheet.Cells["A5"].EntireRow.Hidden = true; sheet.Cells["A12"].EntireRow.Hidden = true; sheet.Cells["C1"].EntireColumn.Hidden = true;
                sheet.Workbook.Worksheets["SECRET SHEET"].Visible = SheetVisibility.Hidden;
                return true;
            });

            string info = grid.LearningInfo().ToJsonString();
            Check(grid.LearningInfo().S("hidden") == "Rows 5 and 12 and column C are hidden. Reads leave out hidden rows and columns, as StatsDirect's analyses do."
                && !info.Contains("SECRET"), "the workbook's summary names the hidden rows and columns, and no hidden worksheet: " + grid.LearningInfo().S("hidden"));

            var context = Question();
            var read = await Read(context, 2, 12, 0, 1, 2);
            string sent = read.ToJsonString();
            Check(Values(read, 0) == "10 12 9 14 11 13 8 15 12" && Values(read, 1) == "12 13 12 15 14 15 9 18 15" && read.A("columns").Count == 2 && read.I("rowCount") == 9
                && !sent.Contains("SECRET") && !sent.Contains("777.5") && !sent.Contains("888.5"), "hidden rows and a hidden column are not read, not even when they are asked for");
            Check(read.S("hiddenLeftOut") == "Rows 5 and 12 and column C are hidden in the worksheet and left out, as in StatsDirect's analyses."
                && read.S("worksheetRows") == "2-4, 6-11" && read.I("firstRow") == 2 && read.I("lastRow") == 11 && read["rowIndices"] == null
                && read.S("blankRowsOmitted") == "Rows 12 to 12 are blank or hidden in every requested column and were left out.",
                $"what was left out is named, and the rows of the values are given: {read.S("hiddenLeftOut")} | {read.S("worksheetRows")} | {read.S("blankRowsOmitted")}");
            Check(read["rowCoverage"].I("firstDataRow") == 2 && read["rowCoverage"].I("lastDataRow") == 11 && !read["rowCoverage"].B("hasLaterRows"),
                "hidden rows are not data that is still to be read");
            Check(read.S("rCode").StartsWith("# Rows 5 and 12 and column C are hidden in the worksheet and left out, as in StatsDirect's analyses.\n") && read.S("rCode").Contains("c(10, 12, 9, 14, 11, 13, 8, 15, 12)")
                && !read.S("rCode").Contains("Check the rows"), "the R data hold the same rows and say what is not among them");
            context.WorksheetReadSent(read);
            Check(context.WorksheetReads[0].A("ranges").Select(range => range.GetValue<string>()).SequenceEqual(["A1:B1 (headings)", "A2:B11 (without hidden row 5)"])
                && context.WorksheetReads[0].B("partial"), "the user's list of the data used says so too: " + context.WorksheetReads[0]["ranges"].ToJsonString());

            // Without rows or columns named, the selection is read, and a hidden column in it is no gap in the user's choice of rows
            Select(grid, "A2:D11");
            JsonObject evidence = null;
            var chosen = grid.LearningRead(new JsonObject(), given => evidence = given);
            Check(string.Join(",", chosen.A("columns").Select(column => column.I("index"))) == "0,1,3" && evidence.B("selectedRows")
                && chosen.S("hiddenLeftOut").StartsWith("Row 5 and column C are hidden "), "a selection is read without its hidden cells and is still the user's own choice of rows: " + chosen.S("hiddenLeftOut"));

            await Reject(() => Read(Question(), 2, 12, 2), "a read of a hidden column alone is refused");
            await Reject(() => Read(Question(), 5, 5, 0), "a read of a hidden row alone is refused");
            string Told(JsonObject options) { try { grid.LearningRead(options); return "read"; } catch (ArgumentException error) { return error.Message; } }
            string column = Told(new JsonObject { ["columns"] = new JsonArray(2) }), row = Told(new JsonObject { ["firstRow"] = 5, ["lastRow"] = 5, ["columns"] = new JsonArray(0) }),
                sheetTold = Told(new JsonObject { ["sheetIndex"] = WithWorksheet(view, sheet => sheet.Workbook.Worksheets["SECRET SHEET"].Index) });
            Check(column == "Column C is hidden, and hidden columns are not read. Ask the user to show the data if they are needed." && row == "Row 5 is hidden, and hidden rows are not read. Ask the user to show the data if they are needed."
                && sheetTold == "That worksheet is hidden. Ask the user to show it if its data are needed.", $"the refusals name what is hidden and the next step: {column} | {row} | {sheetTold}");

            WithWorksheet(view, sheet => { sheet.Cells["A1"].EntireRow.Hidden = true; return true; });
            Check((await Read(Question(), 2, 11, 0)).A("columns")[0].S("title") == "Column A", "a heading in a hidden row is not read either");
            WithWorksheet(view, sheet => { sheet.Cells["A1"].EntireRow.Hidden = false; return true; });

            // The engine, started by the assistant, uses the rows that it uses when the user starts the analysis
            Select(grid, "A1:B12");
            var own = JsonNode.Parse(RunOnGrid(grid, "TPaired", new() { ["data"] = "A1:B12", ["gamma"] = .95, ["doAgreement"] = false }).run.Record);
            var service = new QuestionContext([grid], false, CancellationToken.None);
            var data = await Read(service, 2, 12, 0, 1);
            var result = await service.CallAsync("statsdirect_run_analysis", new JsonObject { ["operation"] = "TPaired", ["datasetId"] = data.S("datasetId") });
            Check(result.S("state") == "completed" && own["values"] != null && JsonNode.DeepEquals(result["values"], own["values"]),
                "an analysis that the assistant starts gives the result of the same analysis started by the user: " + result["values"]?.ToJsonString().Limit(160));
            WithWorksheet(view, sheet => { sheet.Cells["A7"].EntireRow.Hidden = true; return true; });
            await Reject(() => service.CallAsync("statsdirect_run_analysis", new JsonObject { ["operation"] = "TUnpaired", ["datasetId"] = data.S("datasetId") }),
                "an analysis of rows that have been hidden since the read is refused");

            // Many scattered rows, as after a filter: the cells that show count towards the limit, not those between them
            WithWorksheet(view, sheet =>
            {
                sheet.Cells["A1:D12"].EntireRow.Hidden = false; sheet.Cells["F1"].Value = "Many";
                for (int r = 1; r <= 9000; r++) sheet.Cells[r, 5].Value = r % 30;
                sheet.Cells["F1:F9001"].AutoFilter(0, "=7", AutoFilterOperator.And, null, true);
                return true;
            });
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var filtered = await Read(Question(), 2, 9001, 5);
            Check(filtered.I("rowCount") == 300 && filtered.A("columns")[0].A("values").All(v => v.GetValue<double>() == 7) && filtered["rowCoverage"].I("firstDataRow") == 8
                && filtered["rowCoverage"].I("lastDataRow") == 8978 && filtered.S("worksheetRows").StartsWith("8, 38, 68, ") && filtered.S("worksheetRows").EndsWith(", and more: read fewer rows to have their numbers")
                && filtered.S("hiddenLeftOut").StartsWith("Rows 2 to 7, 9 to 37, 39 to 67, 69 to 97, 99 to 127 and 8,"), $"the 300 rows that a filter shows of 9,000 are read at once ({clock.ElapsedMilliseconds} ms): {filtered.S("hiddenLeftOut")}");
            Check(clock.ElapsedMilliseconds < 5000, "and without a long wait");
            WithWorksheet(view, sheet => { sheet.AutoFilterMode = false; sheet.Cells["F1:F9001"].Clear(); sheet.Cells["A5"].EntireRow.Hidden = true; return true; });

            // Data copied into an R window are the cells that an analysis reads, and the choice says what was left out
            Select(grid, "A1:B4");
            var choices = grid.DescribeWorksheetRData();
            Check(WorksheetRPrompt.EntireLabel(choices) == "Entire worksheet — A1:D12 (11 rows × 3 columns, 1 hidden row and 1 hidden column left out)"
                && WorksheetRPrompt.SelectedLabel(choices) == "Selected cells — A1:B4 (4 rows × 2 columns)", $"the choices of data for R say what is hidden and left out: {WorksheetRPrompt.EntireLabel(choices)} | {WorksheetRPrompt.SelectedLabel(choices)}");
        }
        finally { CloseTestDocument(grid); }
    }
}

using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private static void CheckCopilotLocalSummary()
    {
        const string ask = "Summarise my selection";
        static JsonObject Selection() => JsonNode.Parse("""
            {
              "complete":true,"hasErrors":false,"hasStaleFormulas":false,"firstRow":1,"lastRow":5,"rowCount":5,
              "workbook":"PRIVATE_WORKBOOK","sheet":"PRIVATE_SHEET","columns":[
                {"index":25,"title":"PRIVATE_HEADING","values":["PRIVATE_HEADING",7,null,-4,0],"text":["PRIVATE_DISPLAY_TEXT"]},
                {"index":26,"title":"Column AA","values":[10,2,8,4,null]}
              ]
            }
            """).AsObject();
        var data = Selection();
        string answer = CopilotLocalSummary.Explain(ask, data);
        Check(answer.Contains("Column Z — count = 3, mean = 1, median = 0, minimum = -4, maximum = 7, sum = 3")
            && answer.Contains("Column AA — count = 4, mean = 6, median = 6, minimum = 2, maximum = 10, sum = 24")
            && answer.Contains("Text headings") && answer.Contains("Blank cells") && !answer.Contains("PRIVATE")
            && JsonNode.DeepEquals(data, Selection()),
            "local summaries keep columns separate, retain a numeric first row and zero, omit only headings and blanks and preserve the selection");

        foreach (var (question, expected) in new[]
        {
            ("Count the selected cells", "count = 3"), ("What is the mean of the selected values?", "mean = 1"),
            ("Sum of the selected data", "sum = 3"), ("Median of the selection", "median = 0"),
            ("Smallest value in the selected column", "minimum = -4"), ("Largest value in my selection", "maximum = 7")
        })
            Check(CopilotLocalSummary.Matches(question)
                && CopilotLocalSummary.Explain(question, data).StartsWith("Column Z — " + expected + "."),
                "local numerical request covers " + question);
        Check(CopilotLocalSummary.Matches("Please  SUMMARIZE the selected columns.") && CopilotLocalSummary.Matches("Summary of this selection")
            && !new[] { "Describe the selected values.", "What is a median?", "What is the median of 1, 2 and 3?",
                "What is the largest value in the selected Before column? Give the number.", "Give me R for the selected values.",
                ask + " and run a paired test", "Mean of the selected cells excluding zeros", "" }.Any(CopilotLocalSummary.Matches),
            "local summaries require an explicit, unqualified selection request");

        var cancelled = Selection();
        cancelled["columns"][0]["values"] = new JsonArray(null, 1e16, 1, -1e16, null);
        Check(CopilotLocalSummary.Explain("Sum of my selection", cancelled).StartsWith("Column Z — sum = 1."),
            "compensated local sum preserves the small observation between cancelling large ones");
        cancelled["columns"][0]["values"] = new JsonArray(null, 1e308, 1e308, null, null);
        Check(CopilotLocalSummary.Explain("Median of the selected values", cancelled).StartsWith("Column Z — median = 1E+308.")
            && CopilotLocalSummary.Explain(ask, cancelled).Contains("exceed"),
            "local median avoids midpoint overflow and an unrepresentable total is reported");

        bool Guidance(JsonNode source)
        {
            string reply = CopilotLocalSummary.Explain(ask, source);
            return reply.Length > 0 && !reply.Contains("mean =") && !reply.Contains("PRIVATE");
        }
        Check(Guidance(null), "no selection gives local guidance without reading another range");
        foreach (Action<JsonObject> change in new Action<JsonObject>[]
        {
            s => s["hasErrors"] = true, s => s["hasStaleFormulas"] = true, s => s["complete"] = false,
            s => s["columns"][1]["index"] = 28, s => s["rowCount"] = 4001, s => s["lastRow"] = 6,
            s => s["columns"][1]["values"] = new JsonArray(1, 2),
            s => s["columns"][1]["values"][1] = "PRIVATE_FREE_TEXT", s => s["columns"][1]["values"][1] = "123",
            s => s["columns"][1]["values"][1] = true, s => s["columns"][1]["values"][1] = double.NaN,
            s => s["columns"][1]["values"] = new JsonArray(null, null, null, null, null)
        })
        {
            var invalid = Selection();
            change(invalid);
            Check(Guidance(invalid), "invalid data or incomplete range returns guidance without partial calculations or cell text");
        }
        CheckCopilotNumberFormats();
    }

    private static void CheckCopilotNumberFormats()
    {
        const string ask = "Summarise my selection";
        static JsonObject Selection(string unit, double first, double second)
        {
            var column = new JsonObject
            {
                ["index"] = 0, ["title"] = new string('x', 200), ["unit"] = unit,
                ["values"] = new JsonArray(new string('x', 201), first, null, second),
                ["text"] = new JsonArray("PRIVATE_DISPLAY"), ["isoDates"] = new JsonArray("PRIVATE_DATE")
            };
            return new JsonObject
            {
                ["complete"] = true, ["firstRow"] = 1, ["lastRow"] = 4, ["rowCount"] = 4,
                ["columns"] = new JsonArray(column)
            };
        }
        var plain = Selection("PRIVATE_UNKNOWN", 2, 4);
        var result = CopilotLocalSummary.Explain(ask, plain);
        Check(result.Contains("mean = 3, median = 3") && !result.Contains("PRIVATE")
            && !WorksheetValueFormat.Project(plain["columns"][0]).ToJsonString().Contains("PRIVATE"),
            "a heading longer than its 200-character title is excluded, unknown unit and cached text stay local");
        plain["columns"][0]["title"] = new string('y', 200);
        Check(!CopilotLocalSummary.Explain(ask, plain).Contains("mean ="), "unrelated row-one text is not discarded");
        plain["firstRow"] = 2;
        plain["lastRow"] = 5;
        plain["columns"][0]["title"] = new string('x', 200);
        Check(!CopilotLocalSummary.Explain(ask, plain).Contains("mean ="), "a matching title in a data row is not discarded");

        var percent = Selection("percent", .25, .50);
        result = CopilotLocalSummary.Explain(ask, percent);
        var projected = WorksheetValueFormat.Project(percent["columns"][0]);
        Check(result.Contains($"mean = {37.5:G15}%") && result.Contains("minimum = 25%") && result.Contains("sum = 75%")
            && result.Contains("count = 2,") && projected.S("unit") == "percent" && projected.B("valuesAreFractions")
            && JsonNode.DeepEquals(projected["values"], percent["columns"][0]["values"]) && !projected.ToJsonString().Contains("PRIVATE"),
            "local percent display retains fractional values and explicit units for the remote request");
        Check(!CopilotLocalSummary.Explain(ask, Selection("percent", 1e307, 1e307)).Contains("Infinity"),
            "scaling an extreme percentage never renders infinity");

        foreach (var (unit, start) in new[] { ("date1900", 45293d), ("date1904", 43831d) })
        {
            var dates = Selection(unit, start, start + 2);
            result = CopilotLocalSummary.Explain(ask, dates);
            projected = WorksheetValueFormat.Project(dates["columns"][0]);
            Check(result.Contains("mean = 2024-01-03, median = 2024-01-03, minimum = 2024-01-02, maximum = 2024-01-04.")
                && !result.Contains("sum") && !result.Contains("PRIVATE")
                && projected.S("unit") == "dateSerial" && projected.S("dateSystem") == unit[4..] && !projected.B("hasInvalidDates")
                && JsonNode.DeepEquals(projected["isoDates"], new JsonArray(null, "2024-01-02", null, "2024-01-04"))
                && JsonNode.DeepEquals(projected["values"], dates["columns"][0]["values"]) && !projected.ToJsonString().Contains("PRIVATE"),
                "derived dates align with the original rows and omit cached display text for " + unit);
            Check(CopilotLocalSummary.Explain("Mean of my selection", Selection(unit, start, start + 1)).Contains("2024-01-02 12:00:00")
                && CopilotLocalSummary.Explain("Sum of my selection", dates).Contains("Column A — a sum of calendar dates is not meaningful. Ask for a mean or median instead."),
                "midday is preserved, and a sum of dates is answered with what to ask for, for " + unit);
        }
        Check(CopilotLocalSummary.Explain(ask, Selection("date1900", 59, 61)).Contains("mean = 1900-02-28 12:00:00")
            && CopilotLocalSummary.Explain(ask, Selection("date1904", 0, 2)).Contains("mean = 1904-01-02"),
            "the 1900 gap is skipped and the 1904 epoch starts on day zero");
        foreach (var (unit, invalid) in new[] { ("date1900", 60), ("date1900", 0), ("date1904", -1), ("date1904", 2957004) })
        {
            var dates = Selection(unit, 61, invalid);
            var column = dates["columns"][0];
            column["values"][3] = invalid;
            projected = WorksheetValueFormat.Project(column);
            result = CopilotLocalSummary.Explain(ask, dates);
            Check(result.Contains("invalid date") && result.Contains(unit[4..]) && !result.Contains("mean =") && !result.Contains("PRIVATE")
                && !CopilotLocalSummary.Explain("Mean of my selection", dates).Contains("mean =")
                && projected.S("unit") == "dateSerial" && projected.S("dateSystem") == unit[4..]
                && projected.B("hasInvalidDates") && projected["isoDates"] == null && !projected.ToJsonString().Contains("PRIVATE")
                && JsonNode.DeepEquals(projected["values"], column["values"]),
                $"invalid serial {invalid} in {unit} gives local guidance, explicit remote units and no partial ISO list");
        }
    }
}

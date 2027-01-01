using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using StatsDirect.R;

internal static partial class Program
{
    static void CheckLifeTableNames()
    {
        RRecipes.Folder = Metadata("Recipes");
        // Operation records use the name from the XML, which can differ from the file stem.
        string RecordedName(string file)
        {
            var root = XDocument.Load(Path.Combine(Metadata("Operations"), file + ".xml")).Root;
            return root.Element(root.Name.Namespace + "name").Value;
        }
        var mismatches = RRecipes.Operations.Where(file =>
            !ReferenceEquals(RRecipes.Find(file), RRecipes.Find(RecordedName(file)))).ToArray();
        Check(mismatches.Length == 0, "each recorded operation resolves to the recipe of its definition " + string.Join(", ", mismatches));
        Check(!RRecipes.Has("followuplifetable") && !RRecipes.Has("poissonregression"),
            "other operation names remain case-sensitive");

        const string file = "FollowUpLifeTable";
        var example = JsonNode.Parse(File.ReadAllText(Path.Combine(Metadata("Examples"), file + ".json")));
        string current = RecordedName(file);
        Check(current == "FollowUpLifetable" && example["operation"].GetValue<string>() == file,
            "cover both the live and example life table names");
        string baseline = null;
        foreach (string operation in new[] { file, current })
        {
            example["operation"] = operation;
            example["settings"]["gamma"] = 0.99;
            using var record = JsonDocument.Parse(RecordOf(JsonSerializer.SerializeToElement(example)));
            var script = RScriptWriter.Write(record.RootElement, null, null);
            Check(RRecipes.Has(operation) && RRecipes.Find(record.RootElement)?.File == "follow-up-life-table.R" &&
                script.HasRecipe && !script.DataUnavailable, operation + " includes the actuarial recipe and input data");
            string output = RunR(script.Text + """

                stopifnot(length(year) == 11, all(year == 0:10), died[1] == 90, withdrawn[4] == 12,
                          alive_at_start == 374, confidence == 0.99,
                          abs(lx[1] - 284 / 374) < 1e-14)
                """, Path.Combine(TemporaryRoot, baseline == null ? "life-example" : "life-record"));
            Check(output.Contains("Follow-up life table") && output.Contains("99% CI for lx%") &&
                (baseline == null || baseline == output), operation + " reproduces the same life table and chosen confidence");
            baseline = output;
        }

        // Exercise the data and settings written for the actual menu operation, including missing values.
        string Table(string name, double?[] year, double?[] died, double?[] withdrawn, double start, string checks)
        {
            var data = JsonSerializer.SerializeToElement(new
            {
                operation = current,
                inputs = new[] {
                    new { name = "times", columns = new[] { new { title = "Year", values = year } } },
                    new { name = "deaths", columns = new[] { new { title = "Died", values = died } } },
                    new { name = "withdrawals", columns = new[] { new { title = "Withdrawn", values = withdrawn } } }
                },
                settings = new { natst = start, gamma = 0.95 }
            });
            using var record = JsonDocument.Parse(RecordOf(data));
            var script = RScriptWriter.Write(record.RootElement, null, null);
            Check(script.HasRecipe && !script.DataUnavailable, "follow-up life table with " + name);
            return RunR("options(warn=2)\n" + script.Text + "\n" + checks, Path.Combine(TemporaryRoot, "life-" + name));
        }
        string pooled = Table("pooled",
            [2.4,0.9,1.2,-0.2,1.7,2.7,null,3.1,3.8],
            [1,0,1,0,2,1,99,null,99], [1,0,1,0,1,2,99,99,null], 10, """
            stopifnot(all(interval == c("-1 to 0", "0 to 1", "1 to 2", "2 up")),
                      all(deaths == c(0,0,3,2)), all(withdrawals == c(0,0,2,3)),
                      all(at_risk == c(10,10,10,5)), all(adj_at_risk == c(10,10,9)),
                      all(q == c(0,0,1/3)), abs(lx[3]-2/3) < 1e-14, abs(var_lx[3]-2/81) < 1e-14,
                      all(ci[1:3] == "* to *"), lower[3] < 200/3, upper[3] > 200/3)
            """);
        Check(pooled.Contains("3 rows with a blank cell were left out"), "report counts the omitted rows");
        Table("single", [4.9,4.2], [1,2], [3,4], 10, """
            stopifnot(identical(interval, "4 up"), deaths == 3, withdrawals == 7, nrow(survivors) == 1,
                      survivors[[2]] == "*", as.numeric(survivors[[3]]) == 100, survivors[[4]] == "*", ci == "* to *")
            """);
        Table("empty-risk", [0,1,2], [30,0,0], [0,0,0], 30, """
            stopifnot(all(at_risk == c(30,0,0)), all(q == c(1,0)), all(lx == 0),
                      all(survivors[[4]] == "*"), all(ci == "* to *"))
            """);
    }
}

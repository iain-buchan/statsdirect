using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using StatsDirect.R;

internal static partial class Program
{
    static void CheckDoseTablePrecision()
    {
        RRecipes.Folder = Metadata("Recipes");
        string fixture = File.ReadAllText(Path.Combine(Metadata("Examples"), "ProbitInterpolateX.json"));
        foreach (string parent in new[] { "Logit", "Probit" })
        foreach (double dose in new[] { 0.0, 0.001 })
        {
            JsonObject example = JsonNode.Parse(fixture).AsObject();
            string model = parent.ToLowerInvariant();
            example["rootOperation"] = parent;
            example["file"] = model + ".R";
            example["settings"]["doseResponseModel"] = model;
            example["settings"]["newx"] = dose;
            using var record = JsonDocument.Parse(RecordOf(JsonSerializer.SerializeToElement(example)));
            var script = RScriptWriter.Write(record.RootElement, null, null);
            string output = RunR(script.Text + "\n" + """
                cat("Stored response =", sprintf("%.17g", predicted_response), "\n")
                report_interval(list(status = "bounded", limits = c(1.1e-12, 1.2e-12)))
                limits <- c(1.00000001, 1.00000002)
                printed <- capture.output(report_interval(list(status = "bounded", limits = limits)))
                stopifnot(all(as.numeric(strsplit(sub("^.*= ", "", trimws(printed)), " to ")[[1]]) == limits))
                """, Path.Combine(TemporaryRoot, "dose-precision", model, dose.ToString(inv)));
            double Read(string label) => double.Parse(Regex.Match(output, "(?m)^" + label + @" = +(\S+)").Groups[1].Value, inv);
            double displayed = Read("Predicted proportional response above natural response");
            double stored = Read("Stored response");
            double reference = parent == "Logit"
                ? (dose == 0 ? 6.0463574973156074e-10 : 6.0562330174434135e-10)
                : (dose == 0 ? 1.5579234175387071e-32 : 1.5748478101892271e-32);
            Check(Math.Abs(stored / reference - 1) < 1e-8 && Math.Abs(displayed / stored - 1) < 1e-10,
                $"{parent} prediction at dose {dose} retains the fitted nonzero response");
            Check(output.Contains("Confidence interval (No Heterogeneity) = 1.1e-12 to 1.2e-12"),
                $"{parent} displays both small confidence limits");
        }
    }
}

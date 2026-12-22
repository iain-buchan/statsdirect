using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private static void CheckCopilotLocalResult()
    {
        // Published Example from paired_t.htm. Use the same visible lines that analysisResults returns.
        const string printed = """
            Paired t test

            For differences between PEFR Before and PEFR After:
            Mean of differences = 56.111111  (n = 9)
            Standard deviation = 34.173983
            Standard error = 11.391328

            95% CI = 29.842662 to 82.37956
            df =  8
            t = 4.925774
            One sided P = 0.0006
            Two sided P = 0.0012
            Power (for 5% significance) = 98.98%
            """;
        const string agreement = "\nTwo sample analysis of agreement\n95% Limits of agreement = -10.868665 to 123.090887\nPRIVATE_CHART";

        static JsonObject Result(string text, string operation = "TPaired", bool truncated = false) => new()
        {
            ["operation"] = operation, ["title"] = "PRIVATE_TITLE", ["text"] = text, ["truncated"] = truncated
        };
        static JsonObject Page(JsonObject latest, int offset = 0) => new()
        {
            ["offset"] = offset, ["total"] = 2, ["results"] = new JsonArray(latest, Result(printed)),
            ["chartImagesIncluded"] = false
        };
        bool Explain(string text, out string answer) => CopilotLocalResult.TryExplain(Page(Result(text)), out answer);
        bool Refused(JsonNode page) => !CopilotLocalResult.TryExplain(page, out string answer) && answer.Length == 0;

        Check(Explain(printed, out var positive) && positive.Contains("9 complete pairs") && positive.Contains("56.111111")
            && positive.Contains("first measurement was higher") && positive.Contains("95% confidence interval")
            && positive.Contains("29.842662 to 82.37956") && positive.Contains("two-sided P = 0.0012")
            && !positive.Contains("0.0006") && !positive.Contains("agreement") && !positive.Contains("PRIVATE"),
            "local paired t explanation preserves the displayed direction, mean interval and two-sided P");

        string negative = printed.Replace("56.111111", "−56.111111").Replace("4.925774", "−4.925774")
            .Replace("29.842662 to 82.37956", "−82.37956 to −29.842662").Replace('.', ',');
        Check(Explain(negative, out var reverse) && reverse.Contains("first measurement was lower")
            && reverse.Contains("-82,37956 to -29,842662") && reverse.Contains("two-sided P = 0,0012"),
            "local paired t explanation handles a minus sign and decimal commas without reversing the comparison");

        string zero = printed.Replace("between PEFR Before and PEFR After", "listed in PRIVATE_DIFFERENCES")
            .Replace("56.111111", "0").Replace("95% CI = 29.842662 to 82.37956", "99% CI = -38.2 to 38.2")
            .Replace("4.925774", "0").Replace("0.0006", "0.5").Replace("P = 0.0012", "P > 0.9999")
            .Replace("Power (for 5% significance) = 98.98%", "Power (for 1% significance) = 1%");
        Check(Explain(zero, out var compatible) && compatible.Contains("99% confidence interval")
            && compatible.Contains("includes zero") && compatible.Contains("two-sided P > 0.9999")
            && !compatible.Contains("first measurement") && !compatible.Contains("PRIVATE"),
            "a column of differences implies no measurement order and a crossing interval does not establish equivalence");
        Check(Explain(printed.Replace("PEFR Before", "PRIVATE_NAME") + agreement, out var withPlot)
            && withPlot.Contains("limits of agreement") && !withPlot.Contains("PRIVATE"),
            "agreement is kept separate from the mean interval and chart and column labels are never echoed");

        Check(Refused(null) && Refused(new JsonObject()) && Refused(Page(Result(printed), 1))
            && Refused(Page(Result(printed, "TUnpaired"))) && Refused(Page(Result(printed, "")))
            && Refused(Page(Result(printed, truncated: true))) && Refused(Page(Result("Notes only")))
            && Refused(Page(Result(printed + agreement + printed))) && Refused(Page(Result(printed.Replace("df =  8", "df =  7"))))
            && Refused(Page(Result(printed.Replace("4.925774", "*")))) && Refused(Page(Result(printed.Replace("0.0012", "1.2"))))
            && Refused(Page(Result(printed.Replace("29.842662", "98")))),
            "unsupported, incomplete or ambiguous latest results never fall back to an earlier paired test");
    }
}

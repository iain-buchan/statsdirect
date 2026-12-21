using System;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace StatsDirect.UI.Learning;

internal static class CopilotLocalResult
{
    // m_paired.creole, as displayed in the editor. Never interpolate a heading, a label,
    // a chart or any other free text from an editable report into the answer.
    private const string Number = @"[+-]?[0-9]+(?:[.,][0-9]+)?(?:[Ee][+-]?[0-9]+)?";
    private static readonly Regex Paired = new(
        @"\A(?:Paired t test )?For differences (?:(?<pair>between) [^:=]+ and [^:=]+|listed in [^:=]+): " +
        @"Mean of differences = (?<mean>" + Number + @") \(n = (?<n>[0-9]+)\) " +
        @"Standard deviation = (?<sd>" + Number + @") Standard error = (?<se>" + Number + @") " +
        @"(?<level>[0-9]+(?:[.,][0-9]+)?)% CI = (?<low>" + Number + @") to (?<high>" + Number + @") " +
        @"df = (?<df>[0-9]+) t = (?<t>" + Number + @") " +
        @"One sided P [=<>] (?<one>" + Number + @") Two sided P (?<op>[=<>]) (?<p>" + Number + @")" +
        @"(?: Power \(for [0-9.,]+% significance\) (?:[=<>] [0-9.,]+%|\*))?" +
        @"(?: (?<agreement>Two sample analysis of agreement) [0-9.,]+% Limits of agreement = " +
        Number + " to " + Number + @"(?: .*)?)?\z", RegexOptions.NonBacktracking);

    // The caller supplies the already approved results page, newest first. Never look
    // further back if the result in front is incomplete, ambiguous or another analysis.
    internal static bool TryExplain(JsonNode reportResults, out string answer)
    {
        answer = "";
        if (reportResults.I("offset", -1) != 0 || reportResults.A("results") is not [JsonObject row, ..]
            || row.S("operation") != "TPaired" || row["truncated"] is not JsonValue flag
            || !flag.TryGetValue<bool>(out var truncated) || truncated) return false;
        string displayed = row.S("text");
        if (displayed.Length is 0 or > 6000) return false;
        string text = Regex.Replace(displayed.Trim(), @"\s+", " ").Replace('−', '-').Replace('–', '-');
        var match = Paired.Match(text);
        if (!match.Success || text.IndexOf("Mean of differences =", StringComparison.Ordinal)
            != text.LastIndexOf("Mean of differences =", StringComparison.Ordinal)) return false;

        string Field(string key) => match.Groups[key].Value;
        bool Read(string key, out double value) => double.TryParse(Field(key).Replace(',', '.'),
            NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
        if (!int.TryParse(Field("n"), out int n) || n < 2 || !int.TryParse(Field("df"), out int df) || df != n - 1
            || !Read("mean", out double mean) || !Read("t", out double t) || Math.Sign(mean) != Math.Sign(t)
            || !Read("sd", out double sd) || sd <= 0 || !Read("se", out double se) || se <= 0
            || !Read("level", out double level) || level is <= 0 or >= 100
            || !Read("low", out double low) || !Read("high", out double high) || low >= high || mean < low || mean > high
            || !Read("one", out double one) || one is <= 0 or > 0.5 || !Read("p", out double p) || p is <= 0 or > 1)
            return false;

        string estimate = match.Groups["pair"].Success
            ? $"For the {n} complete pairs, the mean difference (first measurement minus second) was {Field("mean")}. " +
              (mean > 0 ? "The first measurement was higher on average." :
               mean < 0 ? "The first measurement was lower on average." : "The two sample means were equal.")
            : $"For the {n} differences listed in the report, the mean was {Field("mean")}.";
        string interval = low > 0 || high < 0
            ? "The interval excludes zero, supporting a difference in the population means."
            : "The interval includes zero. These data are compatible with no mean difference, but do not establish equivalence.";
        answer = estimate + $"\n\nThe {Field("level")}% confidence interval for the mean difference was " +
            $"{Field("low")} to {Field("high")} (two-sided P {Field("op")} {Field("p")}). {interval}" +
            "\n\nThe paired t test assumes independent pairs and approximately normally distributed differences.";
        if (match.Groups["agreement"].Success)
            answer += " The limits of agreement describe variation in individual differences. The confidence interval above concerns their mean.";
        return true;
    }
}

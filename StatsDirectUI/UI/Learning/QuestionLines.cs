using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace StatsDirect.UI.Learning;

/// <summary>
/// The lines StatsDirect adds to a question's own text: what it can see for itself about the work in hand, so that the
/// assistant does not have to work it out. The words and the rules are the same in StatsDirect for Mac.
/// <para>Agreement. An R alternative to a paired analysis draws the Bland–Altman plot and prints the limits of agreement only
/// when the analysis in hand included agreement (Iain, 4 December 2026: "only show the agreement analysis if that option is
/// selected"). The assistants' instructions say so, but there the assistant has to work out from the results which case
/// holds, and with live ChatGPT it did not do so dependably.</para>
/// <para>Direction. With a paired t result the question also says which way the paired difference runs: the live assistant
/// had read the first measurement minus the second as an increase.</para>
/// <para>Data. With a workbook shared the question says that the data can be read in this turn: the live assistant had asked
/// for columns that were selected and shared.</para>
/// <para>Nothing is said when StatsDirect cannot tell. A line is made only from content that goes to the assistant with the
/// user's consent: the results of a report the user has allowed, a shared report, a shared script and its output, a shared
/// workbook.</para>
/// </summary>
internal static class QuestionLines
{
    private const string Draw = "If you give R code for an alternative to it, the same script must also draw the Bland–Altman plot of each within-pair difference against the mean of its pair, with lines for the mean difference and the ordinary 95% limits of agreement (the mean difference plus and minus 1.96 standard deviations of the differences), and print those limits. Do not replace the plot or the limits with a sentence.";
    private const string LeaveOut = "Leave the Bland–Altman plot and the limits of agreement out of any R code unless the user asks for them.";
    internal const string ReportIncluded = "For this question: the analysis in the report included agreement (its results give limits of agreement). " + Draw;
    internal const string ReportNotIncluded = "For this question: the analysis in the report did not include agreement. " + LeaveOut;
    internal const string ScriptIncluded = "For this question: the analysis in the script included agreement (the script or its output gives limits of agreement or a Bland–Altman plot). " + Draw;
    internal const string ScriptNotIncluded = "For this question: the analysis in the script did not include agreement. " + LeaveOut;
    internal const string Direction = "For this question: StatsDirect's paired difference is the first-named measurement minus the second-named (“differences between A and B” means A minus B). State any increase or decrease from that.";
    internal const string Data = "For this question: the workbook is shared, and its current selection can be read with statsdirect_workspace and statsdirect_read_data. Before writing R code that uses the data, read it in this turn. Do not ask the user to select or share data unless what you have read lacks what the question needs.";

    private const string PairedT = "TPaired";
    private const RegexOptions AnyCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    // The report prints "95% Limits of agreement = ..." at the level of the analysis; a page can break the words apart.
    private static readonly Regex Limits = new(@"limits\s+of\s+agreement", AnyCase);
    // Bland–Altman, Bland-Altman, Bland Altman, bland.altman, BlandAltman.
    private static readonly Regex BlandAltman = new("bland[^a-z]{0,3}altman", AnyCase);
    // The whole word, as in paired = TRUE or Paired t-test; not unpaired.
    private static readonly Regex Paired = new(@"\bpaired\b", AnyCase);
    // The setting line that StatsDirect writes at the head of its own paired t script: agreement <- TRUE or FALSE.
    private static readonly Regex Setting = new(@"^[ \t]*agreement[ \t]*(?:<-|=)[ \t]*(TRUE|FALSE)\b", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    /// <summary>The lines of one question in their order (agreement, direction, data), a space between them; null when there is none.</summary>
    internal static string Join(params string[] lines)
    {
        var said = lines.Where(line => !string.IsNullOrWhiteSpace(line)).ToArray();
        return said.Length == 0 ? null : string.Join(" ", said);
    }

    /// <summary>
    /// For a result of a report, from its displayed text and its method. A result that gives limits of agreement included
    /// agreement. The paired t test offers agreement as an option, so its result without them did not include it. A paired t
    /// result has the direction of its difference said as well. For any other result StatsDirect says nothing.
    /// </summary>
    internal static string ForResult(string operation, string text)
    {
        string agreement = Limits.IsMatch(text ?? "") ? ReportIncluded : operation == PairedT ? ReportNotIncluded : null;
        return agreement == null ? null : Join(agreement, operation == PairedT ? Direction : null);
    }

    /// <summary>
    /// For the analysis results of a report, newest first, as the worksheet assistant reads them. The newest result decides,
    /// except that R output which gives no line does not hide the analysis it followed.
    /// </summary>
    internal static string ForResults(JsonArray results)
    {
        foreach (var result in results)
        {
            string lines = ForResult(result.S("operation"), result.S("text"));
            if (lines != null || result.S("operation").Length > 0) return lines;
        }
        return null;
    }

    /// <summary>
    /// For a script and its output. StatsDirect's own paired t script holds the agreement code and its comments whether or
    /// not the run asked for agreement, so its setting line decides when the script has one. Otherwise: limits of agreement
    /// or a Bland–Altman plot named in the script or its output, agreement was included (a script of StatsDirect saved before
    /// it wrote the setting ran the agreement code for a pair); a paired analysis without them, it was not; any other script,
    /// StatsDirect says nothing.
    /// </summary>
    internal static string ForScript(string script, string output)
    {
        var setting = Setting.Match(script ?? "");
        if (setting.Success) return setting.Groups[1].Value == "TRUE" ? ScriptIncluded : ScriptNotIncluded;
        string all = script + "\n" + output;
        return Limits.IsMatch(all) || BlandAltman.IsMatch(all) ? ScriptIncluded : Paired.IsMatch(all) ? ScriptNotIncluded : null;
    }

    /// <summary>For the snapshot of a shared document that goes with a question: a report's result in focus, or a script and its output.</summary>
    internal static string ForSnapshot(JsonNode snapshot) => snapshot == null ? null
        : snapshot.S("kind") == "report" ? ForResult(snapshot["focusedResult"].S("operation"), snapshot["focusedResult"].S("text"))
        : ForScript(snapshot.S("script"), snapshot.S("output"));
}

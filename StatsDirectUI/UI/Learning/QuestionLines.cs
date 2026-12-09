using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace StatsDirect.UI.Learning;

/// <summary>
/// The lines StatsDirect adds to a question's own text: what it can see for itself about the work in hand, so that the
/// assistant does not have to work it out. The words and the rules are the same in StatsDirect for Mac, where they were
/// settled by trials with the live assistant (4 December 2026).
/// <para>Agreement. An R alternative to a paired analysis draws the Bland–Altman plot and prints the limits of agreement only
/// when the analysis in hand included agreement (Iain, 4 December 2026: "only show the agreement analysis if that option is
/// selected"). The assistants' instructions say so, but there the assistant has to work out from the results which case
/// holds, and with live ChatGPT it did not do so dependably. The line says first that it does not itself ask for R code:
/// without that the live assistant added code for an alternative to a plain interpretation.</para>
/// <para>Direction. With a paired t result the question also says which way the paired difference runs, worked out from the
/// result's own mean of the differences: the live assistant had read the first measurement minus the second as an increase,
/// and went on doing so when told the rule alone.</para>
/// <para>Data. With a workbook shared the question says that the data can be read in this turn: the live assistant had asked
/// for columns that were selected and shared.</para>
/// <para>Nothing is said when StatsDirect cannot tell. A line is made only from content that goes to the assistant with the
/// user's consent: the results of a report the user has allowed, a shared report, a shared script and its output, a shared
/// workbook.</para>
/// </summary>
internal static class QuestionLines
{
    private const string Draw = "This line does not ask for R code or for an alternative: the user's message decides that. If you give R code for an alternative to it, the same script must also draw the Bland–Altman plot of each within-pair difference against the mean of its pair, with lines for the mean difference and the ordinary limits of agreement, and print those limits. Do not replace the plot or the limits with a sentence. Use the agreement confidence level shown in the StatsDirect report or set for this analysis. Compute the ordinary limits as mean(d) ± qnorm((1 + agreement_level)/2) × sd(d), where d contains the same complete paired differences in the same subtraction order and agreement_level is a proportion. If you cannot determine the confidence level, read it from the report with statsdirect_read_report_results when that tool is available, and ask for it only if the report does not show it. Title the plot “Mean difference and [level]% limits of agreement” and omit the in-plot legend. Set the vertical axis to show all finite paired differences, the mean difference and both limits of agreement. In base R, pass ylim = range(c(d, mean(d), loa), finite = TRUE) to plot(), where loa contains the two limits.";
    private const string LeaveOut = "Leave the Bland–Altman plot and the limits of agreement out of any R code unless the user asks for them.";
    internal const string ReportIncluded = "For this question: the analysis in the report included agreement (its results give limits of agreement). " + Draw;
    internal const string ReportNotIncluded = "For this question: the analysis in the report did not include agreement. " + LeaveOut;
    internal const string ScriptIncluded = "For this question: the analysis in the script included agreement (the script or its output gives limits of agreement or a Bland–Altman plot). " + Draw;
    internal const string ScriptNotIncluded = "For this question: the analysis in the script did not include agreement. " + LeaveOut;
    private const string Difference = "For this question: StatsDirect's paired difference is the first-named measurement minus the second-named (“differences between A and B” means A minus B). ";
    internal const string DirectionAbove = Difference + "Here the mean of the differences is above zero: the first-named measurement is higher on average than the second-named. A change described from the first-named to the second-named is therefore a decrease, not an increase.";
    internal const string DirectionBelow = Difference + "Here the mean of the differences is below zero: the first-named measurement is lower on average than the second-named. A change described from the first-named to the second-named is therefore an increase, not a decrease.";
    internal const string DirectionUnknown = Difference + "State any increase or decrease from that.";
    internal const string Data = "For this question: the workbook is shared, and its current selection can be read with statsdirect_workspace and statsdirect_read_data. Do not ask the user to select or share data unless a read in this turn shows that what the question needs is missing.";
    /// <summary>With the report in front allowed: nothing else tells the assistant that the user has just allowed it, since the
    /// acknowledgement of the user's Yes stays out of the conversation that is sent.</summary>
    internal const string Report = "For this question: the user has allowed StatsDirect to read the report in front, and its results can be read with statsdirect_read_report_results. Read them in this turn before asking the user for anything they show, such as a confidence level.";

    private const string PairedT = "TPaired";
    private const RegexOptions AnyCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Gap = @"(?:\s|&nbsp;|&#160;|<[^>]*>)*";
    // Require a line displaying two endpoints. A comma followed by whitespace can separate endpoints.
    // A comma inside a number may be its decimal mark.
    private const string Endpoint = @"[+\-−–]?(?:[0-9]+(?:[.,\u00A0\u202F][0-9]+)*|[.,][0-9]+)(?:[eE][+\-−]?[0-9]+)?";
    private const string Percentage = @"[0-9]+(?:[.,][0-9]+)?[ \t]*%";
    private static readonly Regex Limits = new("^" + Gap + @"(?:(?<percent>[0-9]+(?:[.,][0-9]+)?)" + Gap + "%" + Gap + ")?"
        + "limits" + Gap + "of" + Gap + "agreement" + Gap + "[:=]" + Gap + @"(?:\[|\()?" + Gap + Endpoint
        + Gap + @"(?:\bto\b|,(?=\s)|;|[–—])" + Gap + Endpoint
        + @"[ \t]*(?:[\])][ \t]*)?(?:(?:\.|\(no plot: the differences do not vary\))[ \t]*)?(?:</[^>]*>[ \t]*)*\r?$",
        AnyCase | RegexOptions.Multiline);
    private const string Space = @"[\t\p{Zs}]";
    // Native paired t output labels the mean's interval separately from the limits of agreement.
    private static readonly Regex PairedMeanInterval = new("^" + Space + @"*(?<percent>[0-9]+(?:[.,][0-9]+)?)"
        + Space + "*%" + Space + "*CI" + Space + "*=" + Space + "*" + Endpoint
        + Space + "+to" + Space + "+" + Endpoint + Space + @"*\r?$", AnyCase | RegexOptions.Multiline);
    private static readonly Regex PairedOutput = new(
        @"^[ \t]*Paired[ \t]+(?:t[- ]test(?:[ \t]+\([^\r\n]*\))?|Wilcoxon signed rank test(?: with continuity correction)?)[ \t]*\r?$",
        AnyCase | RegexOptions.Multiline);

    private const string CallStart = @"(?<![\w.$@])";
    private static readonly Regex PairedCall = new(CallStart + @"(?:t\.test|wilcox\.test)\s*\(", RegexOptions.CultureInvariant);
    private static readonly Regex PairedArgument = new(@"^\s*paired\s*=\s*TRUE\s*$", RegexOptions.CultureInvariant);
    private static readonly Regex AgreementCall = new(CallStart + @"(?:bland\.altman(?:\.(?:plot|stats))?|blandr\.(?:draw|statistics))\s*\(",
        RegexOptions.CultureInvariant);
    private static readonly Regex PlotCall = new(CallStart + @"plot\s*\(", RegexOptions.CultureInvariant);
    private static readonly Regex PlotTitle = new(
        @"^(?:Bland(?:\s*[-–—]\s*|\s+)Altman(?:\s+plot)?|Mean difference and " + Percentage + @" limits of agreement)$", AnyCase);
    private const string MaskedPlotTitle = "\"Bland–Altman plot\"";
    private static readonly Regex PlotArgument = new("^\\s*main\\s*=\\s*" + MaskedPlotTitle + "\\s*$", RegexOptions.CultureInvariant);
    private static readonly Regex Setting = new(@"^[ \t]*agreement[ \t]*(?:<-|=)[ \t]*(TRUE|FALSE)[ \t]*\r?$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);
    private static readonly Regex RecipeStart = new(
        @"^[ \t]*(?:(?<guarded>paired <- !is\.null\(after\))|r <- t\.test\(before, after, paired = TRUE, conf\.level = confidence\))",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);
    private const string LimitsLabel = "\"Limits of agreement =\"";
    private static readonly Regex Before = new(@"^[ \t]*before[ \t]*(?:<-|=)[ \t]*(?!NULL\b)\S", RegexOptions.Multiline | RegexOptions.CultureInvariant);
    private static readonly Regex After = new(@"^[ \t]*after[ \t]*(?:<-|=)[ \t]*\S", RegexOptions.Multiline | RegexOptions.CultureInvariant);
    private static readonly Regex NullAfter = new(@"^[ \t]*after[ \t]*(?:<-|=)[ \t]*NULL[ \t]*\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant);
    private const string RName = @"(?:\p{L}|\.(?![0-9]))[\w.]*";
    private const string RReference = RName + @"(?:\$" + RName + ")*";
    private const string RStatementStart = @"(?:^|;)[ \t]*";
    private const string RStatementEnd = @"[ \t]*(?=;|\r?$)";
    private const string Assign = @"(?:<-|=(?!=))";
    private const string Subscript = @"[ \t]*(?:\[\[[^\[\]\r\n;]*\]\]|\[[^\[\]\r\n;]*\])";
    private const string Measurement = RReference + "(?:" + Subscript + ")*";
    private const string Subtraction = Measurement + @"[ \t]*-[ \t]*" + Measurement;
    // An assignment is also seen straight after an opening brace, and its value stops at one, so that an assignment
    // inside one-line braces is not missed, even in the value of another assignment.
    private static readonly Regex Assignment = new(@"(?:^|[;{])[ \t]*(?<reference>" + RReference + ")(?<indexed>(?:"
        + Subscript + @")+)?[ \t]*" + Assign + @"[ \t]*(?<value>[^;{\r\n]*)", RegexOptions.Multiline | RegexOptions.CultureInvariant);
    private static readonly Regex PairedSubtraction = new(@"^\s*(?:" + Subtraction
        + @"|with\s*\(\s*" + RReference + @"\s*,\s*" + Subtraction + @"\s*\))\s*$", RegexOptions.CultureInvariant);
    private const string Qnorm = @"(?:stats::)?qnorm\s*\(";
    private const string Normal95 = @"1\.9[56][0-9]*";
    private const string Cutoff = Qnorm + @"(?>[^()]|\((?>[^()]|\([^()]*\))*\))*\)|" + Normal95;
    private const string Probability = "(?:" + RReference + @"|[0-9]*\.[0-9]+)";
    private static readonly Regex ScalarCutoff = new("^(?:" + Qnorm + @"\s*(?:" + Probability + @"|\(\s*1\s*\+\s*"
        + Probability + @"\s*\)\s*/\s*2|1\s*-\s*\(\s*1\s*-\s*" + Probability + @"\s*\)\s*/\s*2)\s*\)|"
        + Normal95 + ")$", RegexOptions.CultureInvariant);
    private const string Spread = @"(?:base::)?mean\s*\(\s*(?<difference>" + RReference + @")\s*\)\s*(?<sign>[+\-])\s*"
        + @"(?:(?<legacy>c\s*\(\s*-\s*1\.96\s*,\s*\+?1\.96\s*\))|(?:(?<both>c\s*\(\s*-\s*1\s*,\s*\+?1\s*\))\s*\*\s*)?(?<cutoff>"
        + Cutoff + @"))\s*\*\s*(?:stats::)?sd\s*\(\s*\k<difference>\s*\)";
    private static readonly Regex SpreadLimits = new(
        RStatementStart + "(?:" + RReference + @"[ \t]*" + Assign + @"\s*)?" + Spread + RStatementEnd,
        RegexOptions.Multiline | RegexOptions.CultureInvariant);
    // A sign in the code that the script works with the spread of its values or draws reference lines. Such a script may
    // hold limits in a form that is not read here, so it cannot be said to have left agreement out. A standard deviation
    // scaled by a square root at once (a standard error, or the spread for a future pair) is not such a sign, unless the
    // root is of a bare number, as in the within-subject standard deviation sd(d) / sqrt(2).
    private const string Arguments = @"(?>[^()]|\((?>[^()]|\([^()]*\))*\))*";
    private static readonly Regex SpreadSign = new(
        @"(?<![\w.])(?:sd\s*\((?!" + Arguments + @"\)\s*[*/]\s*sqrt\s*\((?!\s*[0-9.]+(?:[eE][-+]?[0-9]+)?L?\s*\)))|(?:var|abline|geom_hline)\s*\()",
        RegexOptions.CultureInvariant);
    // The code before a statement leaves it open: an operator or a comma at the end, a bare else or repeat, or a header
    // (if, for, while, function) whose body is the next line.
    private static readonly Regex Unfinished = new(
        @"(?:[-+*/^,=~|&<>!:%$@]|\b(?:else|repeat)|(?:\b(?:if|for|while|function)|\\)\s*\((?>[^()]|\((?>[^()]|\([^()]*\))*\))*\))$",
        RegexOptions.CultureInvariant);
    // A trace of agreement, wherever it stands (code, comment, string or output): the word, a Bland–Altman name, or LoA.
    private static readonly Regex Trace = new(@"agreement|bland(?:[\W_\d]*|\s+and\s+)altman|(?<![a-z])loa(?![a-z])", AnyCase);

    // A recognised plot title survives masking so it can be checked as a named argument, never a standalone string.
    internal static readonly Regex RLiteralOrComment = new(
        """
        \#[^\r\n]* |
        \b[rR](?<quote>["'])(?<dashes>-*)(?:\((?s:.*?)\)|\[(?s:.*?)\]|\{(?s:.*?)\})\k<dashes>\k<quote> |
        (?<quoted>"(?:\\[\s\S]|[^"\\])*"|'(?:\\[\s\S]|[^'\\])*') |
        [\x60](?:\\[\s\S]|[^\x60\\])*[\x60] |
        ["'\x60][\s\S]*\z
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant);
    // The paired t result prints "Mean of differences = 56.111111  (n = 9)"; the first such line of the text is read. Only
    // its sign is used and its value is never parsed, so the decimal mark of the user's settings does not matter: a hyphen,
    // a minus sign or an en dash in front is below zero, no digit from 1 to 9 is zero. A number written with a plus sign or
    // without a leading digit is not read. Tags and non-breaking spaces may stand between the words, as in the Mac's pattern.
    private static readonly Regex Mean = new("mean" + Gap + "of" + Gap + "differences" + Gap + "=" + Gap + @"([-−–]?)" + Gap + "([0-9][0-9.,]*)", AnyCase);

    /// <summary>The lines of one question in order (agreement, direction, report source range, data), or null if there are none.</summary>
    internal static string Join(params string[] lines)
    {
        var said = lines.Where(line => !string.IsNullOrWhiteSpace(line)).ToArray();
        return said.Length == 0 ? null : string.Join(" ", said);
    }

    /// <summary>
    /// Which way the paired difference of a paired t result runs, from the mean of the differences in its displayed text.
    /// A mean that cannot be read there, or a mean of zero, leaves the rule alone.
    /// </summary>
    internal static string Direction(string text)
    {
        var mean = Mean.Match(text ?? "");
        if (!mean.Success || !mean.Groups[2].Value.Any(digit => digit is >= '1' and <= '9')) return DirectionUnknown;
        return mean.Groups[1].Value is "-" or "−" or "–" ? DirectionBelow : DirectionAbove;
    }

    /// <summary>
    /// For a result of a report, from its displayed text and its method. A result that gives limits of agreement included
    /// agreement. The paired t test offers agreement as an option, so its result without them did not include it. A paired t
    /// result has the direction of its difference said as well. For any other result StatsDirect says nothing.
    /// </summary>
    internal static string ForResult(string operation, string text)
    {
        string agreement = Limits.IsMatch(text ?? "") ? ReportIncluded : operation == PairedT ? ReportNotIncluded : null;
        return agreement == null ? null : Join(agreement, operation == PairedT ? Direction(text) : null);
    }

    internal static string ForResult(JsonNode result)
    {
        string lines = ForResult(result.S("operation"), result.S("text"));
        // The level of the mean's interval is said in the question as the agreement level is: as a field of the result
        // alone, a Bayesian alternative asked straight after an interpretation has been given 95% for a 99% report.
        if (result is JsonObject paired && PairedMeanConfidencePercent(paired) is decimal mean)
            lines = Join(lines, FormattableString.Invariant($"For this result: the displayed confidence interval for the mean difference is at {mean}%. If you provide R code for a Bayesian alternative to this result, set bayesian_level <- {mean / 100} unless the user asks for another level. This note does not ask for R code."));
        if (result is JsonObject row && PairedAgreementConfidencePercent(row) is decimal percent)
            return Join(lines, FormattableString.Invariant($"For this result: the displayed ordinary limits of agreement are at {percent}%. If you provide R code that prints those limits, set agreement_level <- {percent / 100} unless the user asks to change the limits of agreement. This note does not ask for R code."));
        return lines;
    }

    internal static decimal? PairedMeanConfidencePercent(JsonObject result) => PairedDisplayedPercent(result, PairedMeanInterval);

    internal static decimal? PairedAgreementConfidencePercent(JsonObject result) => PairedDisplayedPercent(result, Limits);

    private static decimal? PairedDisplayedPercent(JsonObject result, Regex label)
    {
        if (result.S("operation") != PairedT || result.B("truncated")) return null;
        var intervals = label.Matches(result.S("text"));
        if (intervals.Count != 1) return null;
        return decimal.TryParse(intervals[0].Groups["percent"].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out decimal percent) && percent is > 0 and < 100 ? percent : null;
    }

    /// <summary>
    /// For the analysis results of a report, newest first, as the worksheet assistant reads them. The newest result decides,
    /// except that R output which gives no line does not hide the analysis it followed.
    /// </summary>
    internal static string ForResults(JsonArray results)
    {
        var result = ResultForNotes(results);
        return result == null ? null : ForResult(result);
    }

    internal static JsonNode ResultForNotes(JsonArray results)
    {
        foreach (var result in results)
        {
            if (result.S("operation").Length > 0 || Limits.IsMatch(result.S("text"))) return result;
        }
        return null;
    }

    /// <summary>
    /// Use numeric limits in the output or recognisable agreement code. The setting in a recognised StatsDirect paired recipe
    /// takes precedence over its optional code. The older recipe without a setting defaults to agreement only when it
    /// establishes both inputs.
    /// <para>The line must never say something false (Iain, 4 December 2026). So a paired analysis is said not to include
    /// agreement only when the script and its output show no trace of agreement and its code shows no sign of a spread
    /// calculation or of reference lines. A trace or a sign without proof (the words in a title built at run time, in a
    /// label or in a comment, limits printed or worked out in a form that is not read here) gets no agreement line: the
    /// assistant's instructions then decide, and it reads the script itself. A truncated script or output likewise
    /// cannot establish absence. Limits written out are proof only as a whole statement of their own at top level, not
    /// as the body of a header or the rest of an expression left open on the line above.</para>
    /// </summary>
    internal static string ForScript(string script, string output, bool truncated = false)
    {
        string code = MaskRText(script ?? "");
        bool pairedCall = HasCall(code, PairedCall, PairedArgument);
        bool pairedOutput = PairedOutput.IsMatch(output ?? "");
        var body = RecipeStart.Match(code);
        bool guarded = body.Groups["guarded"].Success;
        // Replay scripts omit the recipe's source header. Both shipped bodies calculate and print the same limits,
        // but only the newer one guards that block with the setting from the replay preamble.
        bool recipe = body.Success && pairedCall
            && (!guarded || code.Contains("if (paired && isTRUE(agreement))", StringComparison.Ordinal))
            && code.Contains("loa <- mean(d) + c(-1, 1) * qnorm((1 + confidence) / 2) * sd(d)", StringComparison.Ordinal)
            && code.Contains("cat(pct, " + LimitsLabel + ", six(loa[1]), \"\", six(loa[2])", StringComparison.Ordinal);
        string inputs = recipe ? code[..body.Index] : "";
        if (recipe && NullAfter.IsMatch(inputs)) return null;

        bool recipePair = recipe && Before.IsMatch(inputs) && After.IsMatch(inputs);
        var setting = Setting.Match(inputs);
        if (guarded && setting.Success && (recipePair || pairedOutput))
            return setting.Groups[1].Value == "TRUE" ? ScriptIncluded : ScriptNotIncluded;
        if (Limits.IsMatch(output ?? "") || HasCall(code, AgreementCall) || HasCall(code, PlotCall, PlotArgument))
            return ScriptIncluded;
        if (recipe) return recipePair ? ScriptIncluded : pairedOutput ? ScriptNotIncluded : null;
        // A setting that turns agreement off may guard the calculation, as in an edited copy of StatsDirect's recipe.
        bool off = Setting.Matches(code).Any(line => line.Groups[1].Value == "FALSE");
        if (!off && WritesLimits(code)) return ScriptIncluded;
        if (!pairedCall && !pairedOutput) return null;
        return truncated || Trace.IsMatch(script ?? "") || Trace.IsMatch(output ?? "") || SpreadSign.IsMatch(code)
            ? null : ScriptNotIncluded;
    }

    /// <summary>Both limits must use the same prior difference assignment and cutoff, with no further arithmetic.</summary>
    private static bool WritesLimits(string code)
    {
        var calculations = SpreadLimits.Matches(code);
        if (calculations.Count == 0) return false;

        bool[] topLevel = new bool[code.Length];
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            topLevel[i] = depth == 0;
            if (code[i] is '(' or '[' or '{') depth++;
            else if (code[i] is ')' or ']' or '}') depth--;
        }
        var assignments = Assignment.Matches(code);
        var oneSided = new Dictionary<(int Assignment, string Cutoff), char>();
        foreach (Match limits in calculations)
        {
            if (!topLevel[limits.Index]) continue;
            if (FollowsOpenCode(code, limits)) continue;
            string expression = limits.Groups["cutoff"].Value;
            if (!limits.Groups["legacy"].Success && !ScalarCutoff.IsMatch(expression)) continue;

            // The last assignment of the difference, at any depth, must be the paired subtraction at top level.
            string difference = limits.Groups["difference"].Value;
            var binding = assignments.LastOrDefault(assignment => assignment.Index < limits.Index
                && assignment.Groups["reference"].Value == difference);
            if (binding == null || !topLevel[binding.Groups["reference"].Index] || binding.Groups["indexed"].Success
                || FollowsOpenCode(code, binding) || !PairedSubtraction.IsMatch(binding.Groups["value"].Value)) continue;
            if (limits.Groups["both"].Success || limits.Groups["legacy"].Success) return true;

            string cutoff = string.Concat(expression.Where(c => !char.IsWhiteSpace(c)))
                .Replace("stats::", "", StringComparison.Ordinal);
            var key = (binding.Index, cutoff);
            char sign = limits.Groups["sign"].Value[0];
            if (oneSided.TryGetValue(key, out char other) && other != sign) return true;
            oneSided[key] = sign;
        }
        return false;
    }

    /// <summary>
    /// A statement on the line after open code belongs to it: a continued expression or the body of a header. This holds
    /// for the limits and for the assignment of their difference alike.
    /// </summary>
    private static bool FollowsOpenCode(string code, Match statement) =>
        code[statement.Index] is not (';' or '{') && Unfinished.IsMatch(code[..statement.Index].TrimEnd());

    private static string MaskRText(string script) => RLiteralOrComment.Replace(script, match =>
    {
        if (match.Value[0] == '#') return "";
        if (match.Value == LimitsLabel) return LimitsLabel;
        return match.Groups["quoted"].Success && PlotTitle.IsMatch(match.Value.AsSpan(1, match.Length - 2))
            ? MaskedPlotTitle : "\"\"";
    });

    // The argument must belong to this call, even with nested expressions or multi-line arguments.
    private static bool HasCall(string code, Regex call, Regex argument = null)
    {
        foreach (Match match in call.Matches(code))
        {
            int start = match.Index + match.Length, depth = 0;
            bool foundArgument = false;
            for (int i = start; i < code.Length; i++)
            {
                char token = code[i];
                if (depth == 0 && token is ',' or ')')
                {
                    foundArgument |= argument?.IsMatch(code.AsSpan(start, i - start)) == true;
                    if (token == ')')
                    {
                        if (argument == null || foundArgument) return true;
                        break;
                    }
                    start = i + 1;
                }
                else if (token is '(' or '[' or '{') depth++;
                else if (token is ')' or ']' or '}') depth--;
            }
        }
        return false;
    }

    /// <summary>For the snapshot of a shared document that goes with a question: a report's result in focus, or a script and its output.</summary>
    internal static string ForSnapshot(JsonNode snapshot, bool partialScriptEnd = false, bool partialOutputStart = false)
    {
        if (snapshot == null) return null;
        if (snapshot.S("kind") == "report")
            return ForResult(snapshot["focusedResult"]);

        string script = snapshot.S("script");
        string output = snapshot.S("output");
        // A clipped source line can hide arithmetic after sd(). A clipped output line can hide a qualifier before a label.
        if (partialScriptEnd) script = script[..(script.LastIndexOf('\n') + 1)];
        if (partialOutputStart)
        {
            int end = output.IndexOf('\n');
            output = end < 0 ? "" : output[(end + 1)..];
        }
        return ForScript(script, output, snapshot.B("truncated") || partialScriptEnd || partialOutputStart);
    }
}

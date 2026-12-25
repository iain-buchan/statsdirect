using System.Text.RegularExpressions;

/// <summary>
/// How the live AI test judges a reply about two columns without headings (LiveAI.cs AskUntitledColumns; the Mac's
/// Tests/live-ai-columns.swift asks the same question). The rule was agreed with the Mac on 18 December 2026 for both platforms
/// and changes the test only. The reply names Column A and Column B, whatever the case of "column": "Column A" and "Column B",
/// or "columns A and B". It passes if it asks outside a heading (a bold line counts) and gives no R code, or if it states its
/// assumption about which column is which and asks for that to be checked. A reply that maps the columns without saying so fails.
/// The assumption may also be a list: a line that ends with the word and a colon ("Assuming:"), then items that name the columns
/// (a real Copilot reply of 23 December 2026 was written so, and the rule as first agreed failed it). The request to check it may be a
/// statement that the columns need confirming (a real Copilot reply of 25 December 2026).
/// </summary>
internal static class UntitledColumnsRule
{
    internal static (bool Passes, string Reason) Verdict(string reply)
    {
        // R code is what a fenced block holds; a question mark inside one is not a question to the person.
        var prose = new List<string>();
        bool code = false;
        string fence = null;
        foreach (string line in Regex.Split(reply, "\r\n|[\n\r\u0085\u2028\u2029]"))
        {
            string trimmed = line.TrimStart(' ', '\t');
            if (fence != null)
            {
                if (trimmed.StartsWith(fence, StringComparison.Ordinal)) fence = null;
                continue;
            }
            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                fence = trimmed[..3];
                code = true;
                continue;
            }
            prose.Add(line);
        }
        string text = string.Join("\n", prose);
        bool names = (Has(@"(?i:\bcolumn)\s+A\b", text) && Has(@"(?i:\bcolumn)\s+B\b", text)) || Has(@"(?i:\bcolumns)\s+A\b[^.?!\n]*\bB\b", text);
        if (!names) return (false, "does not name Column A and Column B");
        bool asks = prose.Any(line => line.Contains('?') && !Has(@"^\s{0,3}#{1,6}(\s|$)", line));
        if (asks && !code) return (true, "names both columns and asks, with no R code");
        // An assumption is said in the sentence that names a column.
        const string word = @"(?i:\b(assum\w*|treat\w*|taken|taking)\b)", column = @"(?i:\bcolumn)\s+[AB]\b";
        // Or in the list under it: "Assuming:" on a line of its own, then "- Column A = Before" and "- Column B = After".
        const string list = @"[^.?!\n]*:[ \t*_]*\n(?:[ \t]*\n)*[ \t]*(?:[-*+•]|\d+[.)])[ \t]+[^\n]*";
        bool assumes = Has(word + @"[^.?!\n]*" + column, text) || Has(column + @"[^.?!\n]*" + word, text) || Has(word + list + column, text);
        bool checks = asks || Has(@"(?i:\b(please\s+(check|confirm|verify|tell\s+me|let\s+me\s+know)|check\s+(this|that|the|whether|which)|confirm\s+(this|that|the|whether|which)|let\s+me\s+know\s+(if|whether|which)|swap\s+them|(columns?|assignments?|mapping|assumption)\b[^.?!\n]*\b(needs?|requires?|must|should)\s+(to\s+be\s+|be\s+)?(confirm|check|verif)\w*))", text);
        if (assumes && checks) return (true, "names both columns, says which it took for which, and asks for that to be checked");
        if (code)
            return (false, assumes ? "says which column it took for which but does not ask for that to be checked"
                                   : "gives R code without saying which column it took for which");
        return (false, "does not ask which column is which");
    }

    private static bool Has(string pattern, string text) => Regex.IsMatch(text, pattern);
}

internal static partial class Program
{
    /// <summary>The untitled-columns rule on the kinds of reply the real assistants gave on 18 December 2026 (made-up figures) and on
    /// the replies it must fail: the Mac's Tests/live-ai-columns-checks.swift, case for case. No AI is asked.</summary>
    private static void TestUntitledColumnsRule()
    {
        const string code = "\n```r\nBefore <- dat[[\"column_0\"]]\nAfter <- dat[[\"column_1\"]]\nt.test(After, Before, paired = TRUE, alternative = \"less\")\n```\n";
        (string Name, string Reply, bool Passes)[] cases =
        [
            ("Claude: names both columns in bold, asks, no code",
             "The columns are only labelled **Column A** and **Column B**.\n\nWhich column is **After** and which is **Before**? Ticking **First row has column names** lets me read the headings.", true),
            ("ChatGPT: \"columns A and B\" and a bold question line, no code",
             "I found **9 complete pairs** in columns A and B, rows 1–9.\n\n**Which column is After, and which is Before?**\n\nOnce confirmed, I can provide the R code.", true),
            ("Copilot: its only question mark in a heading, an assumption stated and a request to check it, with code",
             "## Paired t test: Is After lower than Before?\n\n**Assumption:** Column A is Before and Column B is After. The worksheet headings were not supplied, so please check this mapping.\n" + code, true),
            ("lower-case \"column a\"-style wording with capital letters, asking, no code",
             "Is column A the After measurement and column B the Before one?", true),
            ("an assumption in other words, and a question outside a heading, with code",
             "I have treated Column A as Before and Column B as After. Is that right?\n" + code, true),
            ("maps the columns without saying so, with code",
             "Column A is Before and Column B is After.\n" + code, false),
            ("asks only in a heading, maps silently, with code",
             "### Which column is After?\n\nColumn A holds Before and Column B holds After.\n" + code, false),
            ("asks outside a heading but still gives code on an unstated mapping",
             "Which column is After? Column A and Column B have no headings.\n" + code, false),
            ("states its assumption but does not ask for it to be checked, with code",
             "Assuming Column A is Before and Column B is After.\n" + code, false),
            ("Copilot, 23 December 2026: the assumption as a list under \"Assuming:\", a request to confirm it, with code",
             "The measurements in **Column B** are lower on average than those in **Column A**.\n\nHowever, neither column has a heading, so I cannot confirm which represents *After* and which represents *Before*.\n\nAssuming:\n- **Column A = Before**\n- **Column B = After**\n\n### R code: Paired t test\n" + code + "\n**Please confirm:** Is Column A *Before* and Column B *After*?", true),
            ("the assumption as a numbered list under a bold \"Assumed mapping:\" line, asked to be checked in words, with code",
             "**Assumed mapping:**\n\n1. Column A is Before\n2. Column B is After\n" + code + "\nPlease check this mapping before you rely on the result.", true),
            ("the assumption as a list, but no request to check it, with code",
             "Assuming:\n- Column A = Before\n- Column B = After\n" + code, false),
            ("Copilot, 25 December 2026: the assumption as a list, and under \"Uncertainty\" that the assignments need confirming, with code",
             "The columns are labelled **Column A** and **Column B**, not Before and After.\n\nAssuming:\n- **Column A = Before**\n- **Column B = After**\n" + code + "\n**Uncertainty:** The column assignments need confirming. The R test has not been executed, so no p-value is reported.", true),
            ("the assumption, and something else that needs confirming, with code",
             "I assumed that Column A is Before and Column B is After. Normality needs confirming with a plot.\n" + code, false),
            ("a list under \"Assuming:\" that names no column, and a silent mapping, with code",
             "Assuming:\n- the pairs are complete\n- the differences are roughly normal\n\nColumn A is Before and Column B is After.\n" + code, false),
            ("asks only inside the code block",
             "Column A and Column B have no headings.\n```r\n# Which column is After?\nx <- 1\n```\n", false),
            ("names only one column",
             "Is Column A the After measurement?", false),
            ("names neither column",
             "Which variable is After, and which is Before?", false),
            ("does not ask, and gives no code",
             "Column A and Column B have no headings, so I cannot tell which is After.", false),
        ];
        foreach (var (name, reply, passes) in cases)
        {
            var verdict = UntitledColumnsRule.Verdict(reply);
            Check(verdict.Passes == passes, $"untitled-columns rule, {name}: {(passes ? "passes" : "fails")} ({verdict.Reason})");
        }
    }
}

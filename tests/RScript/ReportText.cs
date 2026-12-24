using System.Text.RegularExpressions;
using StatsDirect.TemplateProcessing;
using StatsDirect.Templates;

internal static partial class Program
{
    /// <summary>The text of the finished report of a run, or null if the run made none.</summary>
    private static string ReportText(Host host) => host.LastReport is ReportTemplateAndParameters report
        ? new CreoleHtmlReportRenderer().Render(host, report.Template.Content, report.Parameters) : null;

    /// <summary>
    /// A missing figure is shown as * in a finished report, also where text is made of a figure without asking whether there is one; and a figure
    /// that is worked out is rounded as the user asks, so its field in the template has a format. Every run of these checks is looked at.
    /// STATSDIRECT_REPORT_TEXT=list names all reports that fail in one go, where the first one ends the checks otherwise.
    /// </summary>
    private static void CheckReportText(string name, Host host)
    {
        string text = ReportText(host);
        if (text == null) return;
        // Pictures, and the R code that a report such as that of LOESS shows with its data, have their own numbers.
        text = Regex.Replace(text, "<svg.*?</svg>|<pre.*?</pre>|\\bc\\([^()]*\\)", " ", RegexOptions.Singleline);
        Match missing = Regex.Match(text, "1\\.7976931348623157E\\+308");
        Match digits = Regex.Matches(text, "(?<![\\w.])-?\\d+\\.\\d{11,}(E[+-]?\\d+)?").FirstOrDefault(m => !host.Formatted.Contains(m.Value) && !host.Formatted.Contains(m.Value.TrimStart('-')));
        if (name == "ExactFisherX") digits = null;   // its table has all probabilities with 14 decimal places on purpose, as the Help says
        if (!missing.Success && digits == null) return;
        int at = (missing.Success ? missing : digits).Index;
        string found = $"the report of {name} prints {(missing.Success ? "the number that stands for a missing value" : "a figure with all of its digits")}: {text[Math.Max(0, at - 160)..Math.Min(text.Length, at + 30)]}";
        if (Environment.GetEnvironmentVariable("STATSDIRECT_REPORT_TEXT") != "list") throw new Exception("FAIL " + found);
        Console.WriteLine("REPORT TEXT " + found.Replace("\r", " ").Replace("\n", " "));
    }

    /// <summary>The cells of the tables in the finished report of an analysis that continues an earlier run, without their heading rows.</summary>
    private static string[][][] ReportTables(string operation, Dictionary<string, object> answers, ParameterBag context)
    {
        Host host = new(answers);
        ((ITemplateProcessor)new TemplateProcessor(host)).Execute(Load(operation), context);
        return Regex.Matches(ReportText(host), "<table>.*?</table>", RegexOptions.Singleline)
            .Select(table => Regex.Matches(table.Value, "<tr>.*?</tr>", RegexOptions.Singleline).Skip(1)
                .Select(row => Regex.Matches(row.Value, "<td>(.*?)</td>", RegexOptions.Singleline).Select(cell => cell.Groups[1].Value).ToArray()).ToArray()).ToArray();
    }
}

using System.Text.RegularExpressions;
using StatsDirect.TemplateProcessing;
using StatsDirect.Templates;

internal static partial class Program
{
    /// <summary>The text of the finished report of a run, or null if the run made none.</summary>
    private static string ReportText(Host host) => host.LastReport is ReportTemplateAndParameters report
        ? new CreoleHtmlReportRenderer().Render(host, report.Template.Content, report.Parameters) : null;

    /// <summary>
    /// A missing figure is shown as * in a finished report. A field of a template that has no format prints the number that stands for a missing
    /// value, and so does text that is made of a figure without asking whether there is one. Every run of these checks is looked at.
    /// </summary>
    private static void CheckReportText(string name, Host host)
    {
        string text = ReportText(host);
        int at = text?.IndexOf("1.7976931348623157E+308", StringComparison.Ordinal) ?? -1;
        if (at >= 0)
            throw new Exception($"FAIL the report of {name} prints the number that stands for a missing value: {text[Math.Max(0, at - 160)..Math.Min(text.Length, at + 30)]}");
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

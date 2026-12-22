using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace StatsDirect.UI.Learning;

internal sealed partial class ScriptAIPane
{
    private const string LocalTurn = "statsDirectOnly";
    private const string QuickNotice = "Press Send for a local answer. This question will stay on this computer.";
    private const string ChangedNotice = "This draft has changed. Press Send again only if you want to use the selected provider.";
    // Claude and Gemini answer on this computer what Copilot does, with two things that stay Copilot's: the explanation
    // of a paired t test, because Claude and Gemini explain a result of any kind themselves and a fixed text in its
    // place would be a loss, and the line about the organisation's Copilot credits.
    private string LocalProvider => service.Tutor.IsCopilot ? "Copilot" : service.Tutor.IsClaude ? "Claude" : "Gemini";
    private string LocalNotice => $"Answered on this computer. Nothing was sent to {LocalProvider}.";
    private string ProviderPrefix => $"Ask {LocalProvider}: ";
    private string DraftCost => service.Tutor.IsCopilot ? "A Copilot request can use credits."
        : service.Tutor.IsClaude ? "A Claude request is charged to your API key." : "A Gemini request counts towards Google's usage limits.";
    private string RequestCost => service.Tutor.IsCopilot ? "This request can use Copilot credits."
        : service.Tutor.IsClaude ? "This request is charged to your Claude API key." : "This request counts towards Google's usage limits.";
    private const string CopilotPrefix = "Ask Copilot: ";
    private const string LocalHeading = "**StatsDirect · on this computer**\n\n";
    private static readonly Regex ExplainResult = new(
        @"\A(?:(?:please|help me|can you|could you) )?(?:explain|interpret|summari[sz]e)(?: (?:(?:the|this|my|these) )?(?:it|this|that|these|results?|report|output|analysis|latest (?:analysis )?result|paired (?:student )?t[ -]test(?: results?)?))?(?: please)?[.?!]*\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private const string PairedOfferAnswer = "Yes, read the report and interpret the results of the Paired Student t test analysis.";

    private async Task OfferCopilotResultAsync(OpenedAnalysis opened, frmReportWebView report)
    {
        int sharing = service.Sharing.Revision, recipient = service.RecipientRevision;
        try
        {
            // The chart may still be arriving. A Yes can only refer to the settled version shown.
            await report.LearningReport.SettledAsync().WaitAsync(ReportSettleLimit);
            if (disposed || !IsOpen || opened.Main.IsDisposed || report.IsDisposed || opened.Main.ActiveMdiChild != report
                || chat != opened.Chat || script != opened.Grid || pending != null || worksheetAction != null
                || !ReferenceEquals(chat.Messages.LastOrDefault(), opened.Notice) || !service.Tutor.IsCopilot
                || !service.Tutor.Connected || service.Tutor.DataSharingDisabled || service.Sharing.Revision != sharing
                || service.RecipientRevision != recipient || !SharedDocuments.Contains(opened.Grid)
                || !HasSharingApproval(SharedDocuments)) return;
            worksheetAction = InterpretationOfferCard(report, opened.Proposal.MethodName, report.LearningReport.Revision);
            Render();
        }
        catch (Exception)
        {
            if (!disposed && IsOpen && chat == opened.Chat && pending == null && worksheetAction == null)
                status.Text = "When the report is ready, ask for an explanation of the result.";
        }
    }

    private void AddCopilotMenu(ToolStripDropDownButton more)
    {
        var quick = new ToolStripMenuItem("Quick answers on this computer") { Name = "copilotQuick" };
        var online = new ToolStripMenuItem("Prepare draft for Copilot") { Name = "copilotDraft" };
        var usage = new ToolStripMenuItem { Enabled = false, Name = "copilotUsage" };
        var summary = Draft("Summarise the selection", "Summarise my selection.");
        var result = Draft("Explain the latest paired t test", "Explain the latest result.");
        Composer.TextChanged += (_, _) =>
        {
            if (chat?.QuickDraft == null || refreshing || chat.QuickDraft == Composer.Text) return;
            if (Composer.TextLength == 0) chat.QuickDraft = null;
            if (status.Text == QuickNotice)
                status.Text = Composer.TextLength == 0 ? "" : "Edited draft. Review before sending to the selected provider.";
        };
        quick.DropDownItems.AddRange([summary, result, new ToolStripSeparator(),
            Draft("Mean and median", "What is the difference between the mean and median?"),
            Draft("Standard deviation", "What is a standard deviation?"),
            Draft("Standard error", "What is a standard error?"),
            Draft("Confidence interval", "What is a confidence interval?"),
            Draft("P value", "What is a P value?"),
            Draft("Paired t test", "What is a paired t test?")]);
        more.DropDownItems.AddRange([quick, online, usage]);
        more.DropDownOpening += (_, _) =>
        {
            var tutor = service.Tutor;
            bool show = tutor.UsesSnapshots && !tutor.Disabled;
            quick.Available = online.Available = show;
            usage.Available = show && tutor.IsCopilot;
            if (!show) return;
            if (tutor.IsCopilot) usage.Text = tutor.CopilotUsageText;
            online.Text = "Prepare draft for " + LocalProvider;
            summary.Available = WorksheetMode && tutor.Connected && !tutor.DataSharingDisabled;
            result.Available = tutor.IsCopilot && (WorksheetMode || ReportMode) && tutor.Connected && !tutor.DataSharingDisabled;
            quick.Enabled = pending == null && Composer.TextLength == 0;
            online.Enabled = pending == null && Composer.Text.Trim().Length > 0
                && !Composer.Text.TrimStart().StartsWith(ProviderPrefix, StringComparison.OrdinalIgnoreCase);
            online.ToolTipText = "Review the draft and sharing choices before sending. " + DraftCost;
        };
        online.Click += (_, _) =>
        {
            if (!service.Tutor.UsesSnapshots || service.Tutor.Disabled || pending != null || Composer.Text.Trim().Length == 0) return;
            if (chat != null) chat.QuickDraft = null;
            Composer.Text = ProviderPrefix + Composer.Text;
            Composer.Focus();
            status.Text = "Review sharing before pressing Send. " + RequestCost;
        };
        ToolStripMenuItem Draft(string label, string question) => new(label, null, (_, _) =>
        {
            if (!service.Tutor.UsesSnapshots || service.Tutor.Disabled || pending != null || Composer.TextLength != 0) return;
            Composer.Text = question;
            Composer.Focus();
            if (chat != null) chat.QuickDraft = question;
            status.Text = QuickNotice;
        });
    }

    private bool ConfirmEditedQuickDraft()
    {
        if (chat.QuickDraft == null || (service.Tutor.UsesSnapshots && Composer.Text == chat.QuickDraft)) return false;
        chat.QuickDraft = null;
        status.Text = ChangedNotice;
        return true;
    }

    // Only complete, unambiguous requests qualify. Additional words can change the statistical question.
    private static string Definition(string question)
    {
        if (question.Length > 160) return null;
        string q = Regex.Replace(question.Trim().TrimEnd('?', '!', '.').ToLowerInvariant(), @"\s+", " ");
        // Only "what does … mean" has a trailing verb. "Arithmetic mean" and
        // "standard error of the mean" need the final noun intact.
        var match = Regex.Match(q, @"\A(?:please )?(?:(?:what is|what's|define|explain) (?:(?:a|an|the) )?(?<term>.+)|what does (?:(?:a|an|the) )?(?<term>.+) mean)\z");
        if (!match.Success) return null;
        return match.Groups["term"].Value switch
        {
            "mean" or "arithmetic mean" => "Add the observations and divide by their number. An extreme value can shift the mean substantially.",
            "median" => "Order the observations and take the middle value. With an even number, average the two middle values.",
            "difference between the mean and median" or "difference between mean and median" =>
                "The mean uses every value. The median is the middle of the ordered values. For 1, 2 and 12 the mean is 5 and the median is 2. An extreme value usually affects the mean more.",
            "standard deviation" or "sd" => "The standard deviation describes the spread of individual observations around their mean, in the same units as the observations. A larger value indicates greater spread.",
            "standard error" or "standard error of the mean" or "sem" =>
                "A standard error estimates how much an estimate would vary across repeated samples. For a mean of independent, identically distributed observations, divide the sample standard deviation by the square root of the sample size.",
            "confidence interval" or "95% confidence interval" or "ci" =>
                "A confidence interval shows a range of values compatible with the data and the model. Under its assumptions, a 95% interval procedure would cover the true parameter in about 95% of repeated samples.",
            "p" or "p value" or "p-value" or "pvalue" =>
                "The P value is the probability, under the null hypothesis and the test assumptions, of a test statistic at least as extreme as the one observed. It does not give the probability that the null hypothesis is true.",
            "paired t test" or "paired t-test" or "paired student t test" =>
                "A paired t test uses the difference within each pair to test a specified mean difference, usually zero. Different pairs should be independent. For small samples, look for strong skew or outliers in the differences.",
            "interquartile range" or "iqr" => "Subtract the lower quartile from the upper quartile. This describes the spread of the middle half of the ordered observations.",
            "null hypothesis" => "The null hypothesis specifies a claim to test, such as a mean paired difference of zero. A large P value alone cannot establish that claim.",
            "statistical power" => "Power is the probability of rejecting the null hypothesis for a specified alternative and significance level. It depends on the study design, sample size and variability.",
            "correlation" => "Correlation measures association. Pearson’s correlation describes linear association and Spearman’s describes association between ranks. A strong correlation does not establish causation or agreement.",
            _ => null
        };
    }

    private bool TryCopilotShortcut(string question)
    {
        if (!service.Tutor.UsesSnapshots || question.Length == 0) return false;
        // Outside the worksheet pane Claude and Gemini are asked as before: only Copilot is spared the request.
        if (service.Tutor.IsCopilot && !WorksheetMode && CopilotLocalSummary.Matches(question))
        {
            status.Text = "Select the numeric cells and ask in the worksheet pane.";
            return true;
        }
        // Gemini's typed start of the method guide is its own (TryStartGeminiGuide).
        if (WorksheetMode && !service.Tutor.IsGemini && !service.Tutor.DataSharingDisabled && question.Length <= 100
            && Regex.IsMatch(question, @"\A(?:please )?help me choose (?:a )?(?:statistical )?(?:method|test)[.?!]*\z",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase))
        {
            if (RefreshWorksheetContents()) Render();
            if (!workbookHasData)
            {
                Render();
                status.Text = "Open the example workbook or enter some data to use the method guide.";
                return true;
            }
            if (script?.MdiParent?.ActiveMdiChild != script)
            {
                status.Text = "Bring the worksheet to the front to use the method guide.";
                return true;
            }
            Composer.Clear();
            chat.Draft = "";
            ClearWorksheetAnalysis();
            worksheetAction = chooseMethod;
            ApplyWorksheetAction(chooseMethod.Token, "guide");
            return true;
        }
        if (Definition(question) is not string answer) return false;
        ClearWorksheetAnalysis();
        Composer.Clear();
        chat.Draft = "";
        chat.Messages.Add(new JsonObject { ["role"] = "user", ["text"] = question, [LocalTurn] = true });
        FinishLocal(answer);
        return true;
    }

    // Local exchanges stay in this pane. No account, incoming message or subsequent grant may promote
    // a local result (or a question that could quote it) to outbound history.
    private void FinishLocal(string answer)
    {
        chat.Messages.Add(new JsonObject { ["role"] = "assistant", ["text"] = LocalHeading + answer, [LocalTurn] = true });
        chat.AwaitsStudyDescription = chat.AwaitsMethodDetail = false;
        status.Text = LocalNotice;
        Render();
    }
}

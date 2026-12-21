using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace StatsDirect.UI.Learning;

internal sealed partial class ScriptAIPane
{
    private sealed record ClarificationOption(string Id, string Label, string Answer, string Hint = null);

    private sealed record AnalysisClarification(string Dimension, string Question, ClarificationOption[] Options)
    {
        internal string Investigation { get; init; }
        internal bool IntervalScaleConfirmed { get; init; }

        internal ClarificationOption MatchTypedAnswer(string text)
        {
            var answer = Options.FirstOrDefault(option => text.Equals(option.Label, StringComparison.OrdinalIgnoreCase)
                || text.Equals(option.Answer, StringComparison.OrdinalIgnoreCase));
            if (answer != null || Dimension != "scale") return answer;
            // Continuous measurements are on an interval or ratio scale, and many users know that word and not the Help's.
            return text.TrimEnd('.').ToLowerInvariant() is "interval" or "ratio" or "interval/ratio" or "interval / ratio"
                or "interval or ratio" or "continuous" or "continuous data" or "continuous measurement" or "continuous measurements"
                ? Options.First(option => option.Id == "interval") : null;
        }

        internal static AnalysisClarification Create(string dimension) => dimension switch
        {
            // The questions, headings and definitions of the Help's Statistical Method Selection (methods/method_selection.htm
            // and its branch pages), in the Help's own words. Assess agreement is StatsDirect's own. Proportions are reached through a comparison and a dichotomous scale.
            "goal" => new(dimension, "What sort of investigation are you tackling?",
            [
                new("independent", "Comparison of two independent groups", "My investigation is a comparison of two independent groups.",
                    "e.g. Birth weights of babies from a group of Asian mothers compared with those from a group of European mothers."),
                new("within", "Comparison of response of a group under different conditions", "My investigation is a comparison of response of a group under different conditions.",
                    "e.g. Lying diastolic blood pressure in a group of subjects when they took drug X compared with when they took drug Y."),
                new("association", "Relationship between two variables measured on the same group", "My investigation is the relationship between two variables measured on the same group.",
                    "e.g. Age vs. serum creatinine in a group of patients with rheumatoid disease."),
                new("agreement", "Assess agreement", "I want to assess agreement between measurements.",
                    "e.g. Two methods or two observers measuring the same subjects."),
                new("unsure", "I’m not sure", "I am not sure what sort of investigation this is. Help me work it out.")
            ]),
            "scale" => new(dimension, "Select a measurement scale",
            [
                new("interval", "Interval or ratio", "My outcome is measured on an interval or ratio scale.",
                    // The first sentence is the Help's guidance for users who look for Continuous (Iain's approved note of 3 December 2026); StatsDirect for Mac shows the same words.
                    "Choose this for continuous measurements such as blood pressure. An interval scale is a scale with a fixed and defined interval e.g. temperature in degrees Celsius. Ratio scales possess all properties of interval scales plus an absolute zero point e.g. temperature in kelvin."),
                new("ordinal", "Ordinal", "My outcome is measured on an ordinal scale.",
                    "Scale for ordering subjects from low to high with any ties attributed to lack of measurement sensitivity e.g. pain score from a questionnaire."),
                new("nominal-ordered", "Nominal with order", "My outcome is measured on a nominal scale with order.",
                    "Scale for grouping into categories with order e.g. mild, moderate or severe. This can be difficult to separate from ordinal."),
                new("nominal", "Nominal without order", "My outcome is measured on a nominal scale without order.",
                    "Scale for grouping into unique categories e.g. blood group."),
                new("dichotomous", "Dichotomous", "My outcome is dichotomous.",
                    "As for nominal but two categories only e.g. surgery / no surgery."),
                new("unsure", "I’m not sure", "I am not sure of the measurement scale. Help me identify it.")
            ]),
            "design" => new(dimension, "How were the observations collected?",
            [
                new("paired", "Matched observations", "The measurements are matched on the same people or units."),
                new("independent", "Separate groups", "The observations come from separate, independent groups."),
                new("repeated", "Repeated or grouped observations", "The observations are repeated over more than two occasions or grouped within clusters. Ask which applies if needed."),
                new("unsure", "I’m not sure", "I am not sure how the observations are related. Help me identify the study design.")
            ]),
            _ => throw new ArgumentException("Choose goal, scale or design.")
        };
    }

    /// <summary>
    /// The answers given on the worksheet buttons for the method selection in hand, kept with the conversation as in
    /// StatsDirect for Mac (WorksheetAIClarification.Answers). They go with a question as confirmed study details, and a
    /// card for a detail that is already answered is not shown again.
    /// </summary>
    internal sealed class MethodAnswers
    {
        private readonly Dictionary<string, string> choices = new();
        // The details answered with I'm not sure. That card is not shown again in this method selection: the assistant works
        // the detail out from what the user says, or asks about a concrete feature of the study in everyday words. For the
        // sort of investigation StatsDirect first asks for the study in the user's own words itself.
        private readonly HashSet<string> unsure = new();

        internal MethodAnswers Copy()
        {
            var copy = new MethodAnswers();
            foreach (var (dimension, choice) in choices) copy.choices[dimension] = choice;
            copy.unsure.UnionWith(unsure);
            return copy;
        }

        /// <summary>Whether the user answered I'm not sure on this detail's card and has not answered it since.</summary>
        internal bool IsUnsure(string dimension) => unsure.Contains(dimension);

        /// <summary>The details answered with I'm not sure, as the clarification tool names them.</summary>
        internal string[] UnsureDetails() => new[] { "goal", "scale", "design" }.Where(unsure.Contains).ToArray();

        /// <summary>The chosen answer's ID. The two comparisons also establish the study design.</summary>
        internal string Value(string dimension) => choices.TryGetValue(dimension, out string choice) ? choice
            : dimension != "design" ? null
            : choices.GetValueOrDefault("goal") switch { "within" => "paired", "independent" => "independent", _ => null };

        /// <summary>The chosen answer in the words that joined the conversation.</summary>
        internal string Answer(string dimension) => dimension is "goal" or "scale" or "design" && Value(dimension) is { } id
            ? AnalysisClarification.Create(dimension).Options.FirstOrDefault(option => option.Id == id)?.Answer
            : null;

        internal void Record(string choice, string dimension)
        {
            if (dimension == "goal" && choices.GetValueOrDefault("goal") != choice)
            {
                // An interval answer can precede the first goal question. A change of an established goal starts a new
                // investigation.
                bool keepInterval = !choices.ContainsKey("goal") && choices.GetValueOrDefault("scale") == "interval";
                choices.Clear();
                unsure.Clear();
                if (keepInterval) choices["scale"] = "interval";
            }
            if (choice == "unsure") { choices.Remove(dimension); unsure.Add(dimension); }
            else { choices[dimension] = choice; unsure.Remove(dimension); }
        }

        /// <summary>A comparison the user described in prose, which the assistant conveyed with its scale card.</summary>
        internal void UseComparisonHint(string goal)
        {
            if (choices.ContainsKey("goal")) return;
            if ((goal, choices.GetValueOrDefault("design")) is ("within", null or "paired") or ("independent", null or "independent"))
            {
                choices["goal"] = goal;
                unsure.Remove("goal");
            }
        }

        internal string[] Details() =>
            new[] { "goal", "scale", "design" }.Select(Answer).Where(answer => answer != null).ToArray();

        internal string NextNominalQuestion => Value("scale") != "nominal" ? null : Value("goal") switch
        {
            "within" => "You’ve selected paired measurements with unordered categories. Do both conditions use the same categories? If so, how many categories are possible?",
            "association" => "You’ve selected a relationship between two variables, with one measured in unordered categories. How is the other variable measured?",
            _ => null
        };
    }

    private sealed record IntervalDecision(bool Paired, PairedDifferenceDiagnostics Pairs = null,
        IndependentSampleDiagnostics Columns = null, bool SeparateSamples = false)
    {
        /// <summary>
        /// What the card says when one of the two columns it has read may hold group labels, group codes or row numbers
        /// and not measurements. It stays on the card while nothing else is said there, and stops no choice.
        /// </summary>
        internal string LayoutCaution { get; init; }

        internal string Kind => Paired ? "paired-interval" : "independent-interval";

        internal bool ChecksAllowed { get; init; } = true;
        internal bool CanCheck => ChecksAllowed && (Paired ? Pairs == null : !SeparateSamples);

        internal bool? LargeSample => Pairs is { } pairs
            ? pairs.Count > MeasurementDistributionDiagnostics.LargeSampleThreshold
            : SeparateSamples ? ColumnsLarge : null;

        private bool? ColumnsLarge => Columns is { } columns
            ? Math.Min(columns.First.Count, columns.Second.Count) > MeasurementDistributionDiagnostics.LargeSampleThreshold
            : null;

        /// <summary>
        /// The size the counts on the card imply: the checked size, or, before the user confirms that the selected columns
        /// are the two samples, the size of those columns. A branch that contradicts counts the card shows is refused.
        /// </summary>
        internal bool? ShownLargeSample => LargeSample ?? ColumnsLarge;

        /// <summary>
        /// Two columns of the same size may be paired measurements on the same people or units. Before the user has confirmed
        /// them as separate samples, the independent card asks which they are, ahead of the distribution question.
        /// </summary>
        internal string PairingQuestion => !Paired && !SeparateSamples && Columns is { } columns
            && columns.First.Count == columns.Second.Count && columns.First.Count > 0
            ? $"Both columns hold {columns.First.Count} observation{(columns.First.Count == 1 ? "" : "s")}. Are you sure these are independent groups and not paired measurements on the same people or units?"
            : null;

        internal IntervalDecision ReadSelection(frmSpreadsheetGear grid, bool confirmSeparateSamples = false)
        {
            if (Paired) return this with { Pairs = grid.CheckSelectedPairedDifferences(), LayoutCaution = grid.SelectedMeasurementLayoutCaution() };
            var read = grid.CheckSelectedIndependentSamples();
            // The user chose independent groups, so two selected columns are the two samples. Columns of the same size could be
            // paired measurements: those wait for the answer to the pairing question, once.
            return this with
            {
                Columns = read, LayoutCaution = grid.SelectedMeasurementLayoutCaution(),
                SeparateSamples = confirmSeparateSamples || SeparateSamples || read.First.Count != read.Second.Count
            };
        }

        internal string Method(string branch) => (Paired, branch) switch
        {
            (true, "non-normal") => "Wilcoxon",
            (true, _) => "TPaired",
            (false, "large") => "ZUnpaired",
            (false, "non-normal") => "MannWhitney",
            _ => "TUnpaired"
        };

        internal string Advice(string branch) => (Paired, branch) switch
        {
            (true, "large") => "The large-sample branch recommends the paired t test for the mean difference.",
            (true, "normal") => "The paired t test addresses the mean difference. This branch assumes approximately normal differences.",
            (true, "non-normal") => "The signed-rank test concerns a shift in location and assumes roughly symmetric differences. If the aim is specifically to estimate or test the mean difference, consider whether this answers your question.",
            (false, "large") => "The Help routes large, well-behaved samples to the two-sample Z test for the difference in means.",
            (false, "normal") => "The unpaired t test compares means. Consider the spread in each group before using an equal-variance result.",
            _ => "Mann–Whitney compares relative ordering between groups. Use that question to decide whether it fits your goal."
        };

        internal string Conflict(bool large) => Paired
            ? large
                ? "The local check found more than 100 complete pairs. Choose the large-sample route for the mean difference or the non-normal route for Wilcoxon signed ranks."
                : "The local check found at most 100 complete pairs. Choose the branch for the distribution of the differences."
            : large
                ? "The local check found more than 100 observations in each sample. Review their distributions before choosing a method."
                : "The local check found at most 100 observations in at least one sample. Choose the branch for the distributions within groups.";

        internal void AddDetails(JsonObject card)
        {
            card["sizeKnown"] = LargeSample.HasValue;
            card["canCheck"] = CanCheck;
            // The page offers only the branches that fit the counts shown, and asks about pairing first when that applies.
            card["largeSample"] = ShownLargeSample is bool shown ? JsonValue.Create(shown) : null;
            card["pairingQuestion"] = PairingQuestion;
            if (Pairs is { } pairs)
            {
                string summary = pairs.Count == 1 ? "Local check found 1 complete pair" : $"Local check found {pairs.Count} complete pairs";
                summary += NormalityText(pairs.ShapiroWilkW, pairs.ShapiroWilkP);
                if (pairs.ShapiroWilkW == null && LargeSample == false)
                    summary += ". " + pairs.ShapiroWilkUnavailable;
                var lines = new JsonArray(summary);
                if (LargeSample == true && pairs.Shape is { } shape)
                {
                    lines.Add($"Shape check · {shape.FarOutCount} beyond the 3× IQR fences");
                    if (shape.Skewness is double skewness && shape.ExcessKurtosis is double kurtosis)
                        lines.Add($"Skewness {skewness:G3} · Excess kurtosis {kurtosis:G3}");
                }
                card["diagnostics"] = lines;
                card["plotAdvice"] = "Also look at a plot of the differences.";
            }
            else if (Columns is { } columns)
            {
                var lines = new JsonArray();
                lines.Add($"Column 1: n = {columns.First.Count}" + NormalityText(columns.First.ShapiroWilkW, columns.First.ShapiroWilkP));
                lines.Add($"Column 2: n = {columns.Second.Count}" + NormalityText(columns.Second.ShapiroWilkW, columns.Second.ShapiroWilkP));
                card["diagnostics"] = lines;
                card["normality"] = NormalityInference(columns.First.ShapiroWilkP, columns.Second.ShapiroWilkP);
                card["plotAdvice"] = "Also look at plots of the data.";
            }
        }

        /// <summary>The verdict of the two Shapiro–Wilk results on normality within each group, in one short sentence; null without a result.</summary>
        internal static string NormalityInference(double? firstP, double? secondP)
        {
            const double level = 0.05;
            bool? first = firstP is double p1 ? p1 < level : null, second = secondP is double p2 ? p2 < level : null;
            return (first, second) switch
            {
                (null, null) => null,
                (true, true) => "Evidence against a normal distribution in both columns.",
                (true, false) => "Evidence against a normal distribution in column 1 only.",
                (false, true) => "Evidence against a normal distribution in column 2 only.",
                (false, false) => "No evidence against a normal distribution in either column.",
                (true, null) => "Evidence against a normal distribution in column 1. No result for column 2.",
                (false, null) => "No evidence against a normal distribution in column 1. No result for column 2.",
                (null, true) => "Evidence against a normal distribution in column 2. No result for column 1.",
                (null, false) => "No evidence against a normal distribution in column 2. No result for column 1."
            };
        }

        internal static (string Branch, string Reason) SuggestPairedBranch(PairedDifferenceDiagnostics pairs)
        {
            if (pairs.Count < 3)
                return (null, "Too few complete pairs to assess the distribution.");
            if (!pairs.HasVariation)
                return (null, "All the differences are the same, so there is no variation to test.");
            if (pairs.Count > MeasurementDistributionDiagnostics.LargeSampleThreshold)
            {
                var signals = new List<string>();
                if (pairs.HasPotentialOutlier) signals.Add("far-out differences");
                if (pairs.HasSkewSignal) signals.Add("pronounced skew");
                if (pairs.Shape?.HasHeavyTails == true) signals.Add("heavy tails");
                if (signals.Count == 0)
                    return ("large", "The shape checks found no substantial departure from a normal distribution.");

                // The verdict only. The Help page carries the guidance on choosing between the paired t test and signed ranks.
                return (null, "The shape checks flagged " + string.Join(", ", signals) + "." + (pairs.HasSkewSignal ? " " + SymmetryCondition : ""));
            }
            if (pairs.HasPotentialOutlier)
                return (null, "The box-plot check flagged an unusually distant difference.");
            if (pairs.HasSkewSignal)
                return (null, "The skewness check flagged an uneven shape. " + SymmetryCondition);
            if (pairs.ShapiroWilkP is not double p)
                return (null, "The normality check could not assess these differences.");
            if (p < 0.05)
                return ("non-normal", "Evidence against a normal distribution of the differences.");
            return ("normal", "No evidence against a normal distribution of the differences.");
        }

        /// <summary>The one condition kept beside a skew verdict: the non-normal choice leads to Wilcoxon signed ranks.</summary>
        private const string SymmetryCondition = "Wilcoxon signed ranks assumes roughly symmetric differences.";

        private static string NormalityText(double? w, double? p) => w.HasValue && p.HasValue
            ? $". Shapiro–Wilk W = {w.Value:G4}, P = {p.Value:G4}."
            : "";
    }

    // A result-only card is for one question and the report version and account shown at the time.
    private sealed record ReportPermission(string Id, long? Revision = null, JsonObject Question = null,
        string GeminiRecipient = null, int SharingRevision = 0)
    {
        internal bool LatestOnly => GeminiRecipient != null;
    }

    private sealed record WorksheetAction(string Kind, WorksheetAnalysisTarget Source = null,
        WorksheetAnalysisProposal Proposal = null, string Design = null,
        AnalysisClarification Clarification = null, IntervalDecision Interval = null, string IntervalBranch = null,
        string Feedback = null)
    {
        internal string Token { get; init; } = Guid.NewGuid().ToString("N");
        internal ReportPermission Permission { get; init; }
        internal JsonObject Plot { get; init; }

        // Local transcript details are separate from the role/text history sent with a later question.
        internal JsonObject DecisionRecord()
        {
            string selection = Source.WorksheetName + " · " + Source.Selection.Replace("$", "", StringComparison.Ordinal);
            string reason = Interval?.Advice(IntervalBranch);
            if (Interval?.Pairs is { } pairs)
            {
                selection += pairs.Count == 1 ? " · 1 complete pair" : $" · {pairs.Count} complete pairs";
                var suggestion = IntervalDecision.SuggestPairedBranch(pairs);
                if (suggestion.Branch == IntervalBranch || suggestion.Branch == null)
                    reason = suggestion.Reason + " " + reason;
            }
            else if (Interval?.Columns is { } groups)
                selection += $" · Group sizes {groups.First.Count} and {groups.Second.Count}";
            return new JsonObject { ["method"] = Proposal.MethodName, ["selection"] = selection, ["reason"] = reason };
        }

        internal JsonObject Display()
        {
            var card = new JsonObject { ["token"] = Token, ["kind"] = Kind };
            if (Clarification != null)
            {
                card["dimension"] = Clarification.Dimension;
                card["question"] = Clarification.Question;
                card["options"] = new JsonArray(Clarification.Options.Select(option => (JsonNode)new JsonObject
                {
                    ["id"] = option.Id, ["label"] = option.Label, ["hint"] = option.Hint
                }).ToArray());
            }
            Interval?.AddDetails(card);
            if (Kind == "paired-interval" && Interval?.Pairs is { } pairs)
            {
                var (branch, reason) = IntervalDecision.SuggestPairedBranch(pairs);
                card["suggestedBranch"] = branch;
                card["recommendation"] = reason;
                card["canPlot"] = pairs.Count > 0;
                if (Plot != null) card["plot"] = Plot.DeepClone();
            }
            if ((Feedback ?? (Kind is "paired-interval" or "independent-interval" ? Interval?.LayoutCaution : null)) is { } said)
                card["feedback"] = said;
            if (Kind == "confirm")
            {
                card["choice"] = Design;
                card["method"] = Proposal.MethodName;
                card["workbook"] = Source.WorkbookName;
                card["sheet"] = Source.WorksheetName;
                card["selection"] = Source.Selection.Replace("$", "", StringComparison.Ordinal);
                card["inputs"] = Proposal.Inputs;
                card["menuPath"] = Proposal.MenuPath;
                card["destination"] = Proposal.DestinationTitle;
                card["effect"] = Proposal.Effect;
                if (Interval is { } interval) card["intervalAdvice"] = interval.Advice(IntervalBranch);
            }
            return card;
        }
    }

    private readonly WorksheetAction emptyWorkbook = new("empty");
    private readonly WorksheetAction chooseMethod = new("compare");
    private WorksheetAction worksheetAction;
    private bool workbookHasData, worksheetRefreshQueued, workbookContentsDirty;

    private WorksheetAction VisibleWorksheetAction =>
        WorksheetMode && pending == null && !service.Tutor.Disabled
            ? worksheetAction is { Permission: not null } ? worksheetAction
                : workbookHasData ? worksheetAction ?? (chat?.Messages.Count == 0 ? chooseMethod : null)
                : emptyWorkbook
            : null;

    private const string GuidanceQuestion = "Help me choose a statistical method.";
    private const string ReportNotReadReply = "I have not read the report.";
    private const string WorksheetReadBeforeReportNote = "I have read the worksheet cells listed under Data used.";

    /// <summary>
    /// StatsDirect's own question before AI Assist first reads a report's results: one line that names the report, with Yes
    /// and No. It is a card, shown on this computer and never sent, so the report's title does not join the conversation.
    /// </summary>
    private static WorksheetAction ReportPermissionCard(frmReportWebView report, long revision, JsonObject question) =>
        new("clarify", Clarification: new AnalysisClarification("report",
            $"May I read the report “{report.Text}”?",
            [new("yes", "Yes", "Yes, read the report."), new("no", "No", "No, do not read the report.")]))
        { Permission = new(report.Id(), revision, question) };

    private WorksheetAction LatestResultCard(frmReportWebView report, long revision, JsonObject question)
    {
        string recipient = service.Tutor.Account?.Recipient ?? throw new AIRecipientChangedException();
        return new("clarify", Clarification: new AnalysisClarification("report",
            $"Share the latest analysis result in “{report.Text}” with Google Gemini for this question only? " +
            "Check the result for personal details first. The workbook stays private.",
            [new("yes", "Yes", "Please interpret the latest analysis result."),
                new("no", "No", "No, do not read the report.")]))
        { Permission = new(report.Id(), revision, question, recipient, service.Sharing.Revision) };
    }

    private const string ReportPermissionChanged = "The report or its sharing changed. Bring the report to the front and send your question again.";

    private frmReportWebView ReportForPermission(ReportPermission permission)
    {
        if (!WorksheetMode || service.Tutor.DataSharingDisabled
            || script.MdiParent?.ActiveMdiChild is not frmReportWebView { IsDisposed: false, Disposing: false } report
            || report.Id() != permission.Id || permission.Revision is long revision && report.LearningReport.Revision != revision)
            return null;
        var documents = SharedDocuments;
        if (permission.LatestOnly)
            return service.Tutor.IsGemini && service.Tutor.Connected && service.Tutor.Account?.Recipient == permission.GeminiRecipient
                && service.Sharing.Revision == permission.SharingRevision && !ShareWorkbook.Checked && documents.Length == 0
                ? report : null;
        return documents.Contains(script) && HasSharingApproval(documents) ? report : null;
    }

    /// <summary>Yes gives permission to resume the pending question or accept a new interpretation offer. No is local.</summary>
    private void AnswerReportPermission(WorksheetAction action, string choice, bool typed = false)
    {
        var answer = action.Clarification.Options.FirstOrDefault(option => option.Id == choice);
        if (answer == null || chat == null) return;
        // A typed Yes or No is the card's answer, not a question: it leaves the question box as a click on the card would.
        if (typed) { Composer.Clear(); chat.Draft = ""; }
        if (choice == "yes")
        {
            _ = SendQuestionAsync(answer.Answer, isClarificationReply: true, reportPermission: action.Permission);
            return;
        }
        ClearWorksheetAnalysis();
        AddLocalExchange(answer.Answer, ReportNotReadReply);
        chat.Messages[^2][ChatGPTTutor.LocalReportPermissionAcknowledgement] = true;
        chat.Messages[^1][ChatGPTTutor.LocalReportPermissionAcknowledgement] = true;
        status.Text = "";
        Render();
    }

    /// <summary>
    /// The analysis that Continue to analysis opened, until an analysis has run. When it is the one that ran, the
    /// conversation says so in place of the notice that its setup is open and, where AI Assist could read the report on a
    /// Yes, StatsDirect offers an interpretation with its question about the report. An offer, never an automatic read
    /// (Iain, 3 December 2026).
    /// </summary>
    private sealed record OpenedAnalysis(frmMain Main, Conversation Chat, frmSpreadsheetGear Grid,
        WorksheetAnalysisProposal Proposal, JsonObject Notice);
    private OpenedAnalysis openedAnalysis;

    private void FollowOpenedAnalysis(OpenedAnalysis opened)
    {
        ForgetOpenedAnalysis();
        openedAnalysis = opened;
        opened.Main.AnalysisCompleted += OpenedAnalysisCompleted;
    }

    private void ForgetOpenedAnalysis()
    {
        if (openedAnalysis == null) return;
        openedAnalysis.Main.AnalysisCompleted -= OpenedAnalysisCompleted;
        openedAnalysis = null;
    }

    /// <summary>Runs inside the code that ran the analysis: it only queues the conversation's part and never throws.</summary>
    private void OpenedAnalysisCompleted(StatsDirect.Templates.Operation completed)
    {
        var opened = openedAnalysis;
        ForgetOpenedAnalysis();
        if (opened == null || !opened.Proposal.Opened(completed) || disposed || !view.IsHandleCreated) return;
        try { view.BeginInvoke(new Action(() => ShowCompletedAnalysis(opened))); }
        catch (InvalidOperationException) { /* The pane is closing. */ }
    }

    private void ShowCompletedAnalysis(OpenedAnalysis opened)
    {
        if (disposed || opened.Main.IsDisposed || opened.Main.Disposing || !opened.Chat.Messages.Contains(opened.Notice)) return;
        // The line is brought up to date in its conversation even when the pane has moved to another workbook meanwhile.
        bool shown = IsOpen && chat == opened.Chat && script == opened.Grid;
        bool noticeIsLast = ReferenceEquals(opened.Chat.Messages[^1], opened.Notice);
        // A Gemini user can explicitly share just the latest result, without approving any worksheet.
        var report = opened.Main.ExistingReportDestination as frmReportWebView;
        bool latestOnly = shown && service.Tutor.IsGemini && !ShareWorkbook.Checked && opened.Main.ActiveMdiChild == report;
        bool offer = shown && pending == null && worksheetAction == null && opened.Proposal.HasReportResults
            && report != null && service.Tutor.State == AIConnectionState.Connected && !service.Tutor.DataSharingDisabled
            && (latestOnly || SharedDocuments is var shared && shared.Contains(opened.Grid) && HasSharingApproval(shared));
        if (!noticeIsLast && !offer) return;
        if (noticeIsLast) opened.Notice["text"] = opened.Proposal.CompletedNotice(offer);
        if (offer && service.Tutor.IsGemini)
            _ = OfferLatestResultAsync(opened, report, latestOnly);
        else if (offer && service.Tutor.IsCopilot)
            _ = OfferCopilotResultAsync(opened, report);
        else if (offer)
            worksheetAction = InterpretationOfferCard(report, opened.Proposal.MethodName);
        if (shown) Render();
    }

    private async System.Threading.Tasks.Task OfferLatestResultAsync(OpenedAnalysis opened, frmReportWebView report, bool latestOnly)
    {
        int sharing = service.Sharing.Revision, recipient = service.RecipientRevision;
        try
        {
            // A new report can be writing its chart when AnalysisCompleted fires. Bind only once settled.
            await report.LearningReport.SettledAsync().WaitAsync(ReportSettleLimit);
            if (disposed || !IsOpen || opened.Main.IsDisposed || report.IsDisposed || opened.Main.ActiveMdiChild != report
                || chat != opened.Chat || script != opened.Grid || pending != null || worksheetAction != null
                || !ReferenceEquals(chat.Messages.LastOrDefault(), opened.Notice) || ShareWorkbook.Checked == latestOnly
                || !service.Tutor.IsGemini || !service.Tutor.Connected || service.Tutor.DataSharingDisabled
                || service.Sharing.Revision != sharing || service.RecipientRevision != recipient) return;
            if (!latestOnly && !HasSharingApproval([opened.Grid])) return;
            worksheetAction = latestOnly
                ? LatestResultCard(report, report.LearningReport.Revision, null)
                : InterpretationOfferCard(report, opened.Proposal.MethodName, report.LearningReport.Revision, gemini: true);
            Render();
        }
        catch (Exception) { /* The offer is optional. A typed request can start a fresh review. */ }
    }

    /// <summary>
    /// StatsDirect's offer to interpret an analysis that has just run: its question about the report with the purpose
    /// added. Yes and No work as for that question, and Yes also asks the assistant for the interpretation.
    /// </summary>
    private static WorksheetAction InterpretationOfferCard(frmReportWebView report, string methodName, long? revision = null, bool gemini = false) =>
        new("clarify", Clarification: new AnalysisClarification("report",
            $"May I read the report “{report.Text}” and interpret the results?",
            [new("yes", "Yes", gemini ? "Please interpret the latest analysis result."
                : $"Yes, read the report and interpret the results of the {methodName} analysis."),
                new("no", "No", "No, do not read the report.")]))
        { Permission = new(report.Id(), revision) };

    private bool RefreshWorksheetContents()
    {
        // This local check only chooses the opening card. It grants no access to the workbook.
        bool hasData = script is frmSpreadsheetGear grid && grid.HasWorkbookData();
        browseMethods.Available = WorksheetMode && hasData;
        if (WorksheetMode)
        {
            Composer.AccessibleName = hasData ? "Your reply about this workbook" : "Your reply";
        }
        if (workbookHasData == hasData) return false;
        workbookHasData = hasData;
        if (!hasData) ClearWorksheetAnalysis();
        return true;
    }

    private void WorkbookContentsChanged(object sender, EventArgs e) => QueueWorksheetRefresh(contentsChanged: true);
    private void WorkbookSelectionChanged(object sender, EventArgs e) => QueueWorksheetRefresh(contentsChanged: false);

    private void QueueWorksheetRefresh(bool contentsChanged)
    {
        if (disposed || !IsOpen || !view.IsHandleCreated) return;
        workbookContentsDirty |= contentsChanged;
        if (worksheetRefreshQueued) return;
        worksheetRefreshQueued = true;
        view.BeginInvoke(new Action(() =>
        {
            worksheetRefreshQueued = false;
            bool refreshContents = workbookContentsDirty;
            workbookContentsDirty = false;
            if (disposed || !IsOpen || !WorksheetMode) return;

            if (refreshContents) WorksheetContentsArrived();
            UpdateWorksheetSelection();
            if (pending != null) return;
            bool changed = refreshContents && RefreshWorksheetContents();
            if (RefreshWorksheetGuidance() || changed) Render();
        }));
    }

    private void UpdateWorksheetSelection()
    {
        if (script is not frmSpreadsheetGear grid)
        {
            worksheetSelection.Visible = false;
            return;
        }
        var (sheet, range, singleCell) = grid.WorksheetSelectionInfo();
        worksheetSelection.Text = range.Length == 0 ? "" : (singleCell ? "Current cell: " : "Selection: ") + sheet + "!" + range;
        worksheetSelection.Visible = range.Length > 0;
    }

    private bool RefreshWorksheetGuidance()
    {
        var updated = WithCurrentWorksheetSelection(worksheetAction);
        if (ReferenceEquals(updated, worksheetAction)) return false;
        worksheetAction = updated;
        return true;
    }

    private static WorksheetAction ConfirmWorksheetAnalysis(WorksheetAnalysisTarget source, WorksheetCommand command,
        IntervalDecision interval = null, string intervalBranch = null)
    {
        var proposal = source.Propose(command);
        string design = command.Operation switch
        {
            "TPaired" => "paired",
            "TUnpaired" => "independent",
            _ => null
        };
        return new WorksheetAction("confirm", proposal.Source, proposal, design, Interval: interval, IntervalBranch: intervalBranch);
    }

    private static WorksheetAnalysisTarget CaptureCurrentGuidanceTarget(WorksheetAnalysisTarget target)
    {
        var current = target.Grid.CaptureWorksheetAnalysisTarget(target.WorkbookShared);
        if (!ReferenceEquals(current.Workbook, target.Workbook))
            throw new InvalidOperationException("The workbook changed. Ask for a new analysis suggestion.");
        return current;
    }

    private bool CanCheckWorksheetSelection(frmSpreadsheetGear grid)
    {
        if (!service.Tutor.IsGemini) return true;
        if (service.Tutor.DataSharingDisabled || grid != script || !ShareWorkbook.Checked
            || !HasSharingApproval([grid]) || grid.WorksheetSelectionInfo().SingleCell) return false;
        // Only cells that Send would give Google are checked here: the selected block, or the whole worksheet in view.
        try { return grid.SnapshotRead(service.Tutor.ProviderName).Read != null; }
        catch (ArgumentException) { return false; }
    }

    private WorksheetAction WithCurrentWorksheetSelection(WorksheetAction action, bool newCard = false)
    {
        // Guidance is still a question. A specific proposal keeps the cells and version the user saw. The question about a
        // report does not depend on the worksheet selection.
        if (action?.Kind is not ("choose" or "clarify" or "paired-interval" or "independent-interval") || action.Permission != null)
            return action;
        WorksheetAnalysisTarget current;
        try { current = CaptureCurrentGuidanceTarget(action.Source); }
        catch (InvalidOperationException) { return action; }

        bool checksAllowed = action.Interval == null || CanCheckWorksheetSelection(current.Grid);
        if (!newCard && current == action.Source && (action.Interval == null || action.Interval.ChecksAllowed == checksAllowed)) return action;
        // A delayed click belongs to the selection and evidence the user saw.
        var updated = action with { Source = current, Feedback = null, Plot = null, Token = Guid.NewGuid().ToString("N") };
        if (action.Interval == null) return updated;

        var interval = new IntervalDecision(action.Interval.Paired);
        if (!checksAllowed) return updated with { Interval = interval with { ChecksAllowed = false } };
        try { interval = interval.ReadSelection(current.Grid); }
        catch (WorksheetNumberFormatException ex) { updated = updated with { Feedback = ex.Message }; }
        catch (InvalidOperationException)
        {
            // The user can describe the layout if it cannot be read as two columns. Three or more columns of measurements
            // are named as that: the card compares two.
            if (SeveralColumnsFeedback(current.Grid, interval.Paired) is { } several) updated = updated with { Feedback = several };
        }
        return updated with { Interval = interval };
    }

    /// <summary>
    /// The Help's two comparisons, and the size and distribution card, are for two sets of measurements. With this many
    /// columns of measurements selected, or more, the card does not apply (Iain, 20 December 2026: four selected columns of
    /// matched measurements were given the paired t test).
    /// </summary>
    internal const int SeveralMeasurementColumns = 3;

    /// <summary>
    /// What a tool tells the assistant of such a selection. It says only that the selection is not two columns: with the
    /// workbook unshared the assistant is told nothing else of the selection.
    /// </summary>
    private static string TwoColumnsOnly(string notDone) => notDone + ", and the current selection is not two columns. "
        + "If the user is comparing more than two groups or more than two sets of matched measurements, recommend a method for them all and stage it. "
        + "If they want to compare two, ask them to select those two columns first.";

    /// <summary>What goes with a comparison's answers that StatsDirect handed to the assistant in place of the card.</summary>
    private const string SelectionNotTwoColumns = "StatsDirect's card for two sets of measurements was not shown, because the current selection is not two columns. "
        + "If the user is comparing more than two groups or more than two sets of matched measurements, recommend a method for them all. "
        + "If they want to compare two, ask them to select those two columns first.";

    /// <summary>What the card says of a selection of three or more columns of measurements; null for any other selection.</summary>
    // Without a data grant, the address can rule out a two-column card but cannot tell us
    // which columns hold measurements. Keep even the selection width out of any draft.
    private bool SeveralSetsSelected(frmSpreadsheetGear grid) => CanCheckWorksheetSelection(grid)
        ? grid.CountSelectedMeasurementColumns() >= SeveralMeasurementColumns
        : grid.SelectedColumnSpan() is null or >= SeveralMeasurementColumns;

    private string SeveralColumnsFeedback(frmSpreadsheetGear grid, bool paired)
    {
        if (!CanCheckWorksheetSelection(grid))
            return grid.SelectedColumnSpan() is null or >= SeveralMeasurementColumns
                ? "This card compares two sets of measurements. Select the two columns to compare, or type your question below."
                : null;
        int columns = grid.CountSelectedMeasurementColumns();
        if (columns < SeveralMeasurementColumns) return null;
        return $"{columns} columns of measurements are selected. This card compares two "
            + (paired ? "sets of matched measurements" : "groups") + ": select the two columns to compare. "
            + $"To compare all {columns}, type your question below.";
    }

    /// <summary>
    /// Yes or No typed on its own, in any letter case, with any spaces around it and any full stops after it, answers
    /// StatsDirect's question about reading a report, or its offer to interpret one, through the card's own button path and
    /// its checks (Iain, 6 December 2026). Any other text, and Yes or No with no such card showing, is an ordinary message.
    /// With <paramref name="noOnly"/> (while ChatGPT is connecting) only No is taken. StatsDirect for Mac does the same.
    /// </summary>
    private bool TryAnswerTypedReportPermission(string text, bool noOnly = false)
    {
        if (VisibleWorksheetAction is not { Permission: not null } action) return false;
        string answer = text.Trim().TrimEnd('.');
        string choice = answer.Equals("no", StringComparison.OrdinalIgnoreCase) ? "no"
            : !noOnly && answer.Equals("yes", StringComparison.OrdinalIgnoreCase) ? "yes" : null;
        if (choice == null) return false;
        ApplyWorksheetAction(action.Token, choice, typed: true);
        return true;
    }

    private bool TryAnswerTypedWorksheetClarification(string text)
    {
        if ((!service.Tutor.IsGemini && service.Tutor.DataSharingDisabled) || VisibleWorksheetAction is not { Kind: "clarify", Permission: null })
            return false;

        if (RefreshWorksheetGuidance()) Render();
        var action = VisibleWorksheetAction;
        if (action?.Clarification is not { } clarification || clarification.MatchTypedAnswer(text) is not { } answer)
            return false;
        // Only interpret a typed answer that moves the local guide forward. Other messages go through the ordinary
        // send path, including its sharing checks and preserving the draft when the question cannot be sent.
        bool local = clarification.Dimension switch
        {
            "goal" => answer.Id is "independent" or "within",
            "scale" => answer.Id == "interval" && clarification.Investigation is null or "independent" or "within",
            _ => false
        };
        if (!local && !service.Tutor.IsGemini) return false;
        ApplyWorksheetAction(action.Token, answer.Id, typed: true);
        return true;
    }

    private void ChooseWorksheetAction(string token, string choice) => ApplyWorksheetAction(token, choice);

    private void StartMethodGuide(frmSpreadsheetGear grid)
    {
        var source = grid.CaptureWorksheetAnalysisTarget();
        chat.MethodAnswers = new();
        chat.AwaitsMethodDetail = chat.AwaitsStudyDescription = false;
        AddLocalExchange(GuidanceQuestion, "What sort of investigation are you tackling? Choose one of the answers below.");
        worksheetAction = WithCurrentWorksheetSelection(new WorksheetAction("clarify", source,
            Clarification: AnalysisClarification.Create("goal")), newCard: true);
    }

    private bool TryStartGeminiGuide()
    {
        // The button label and the built-in question both start the same local guide.
        // A longer, reviewed question containing choices must go through the ordinary Send path.
        string text = Composer.Text.Trim().TrimEnd('.', '?', '!').TrimEnd();
        if (!text.Equals(GuidanceQuestion.TrimEnd('.'), StringComparison.OrdinalIgnoreCase)
            && !text.Equals("Help me choose a method", StringComparison.OrdinalIgnoreCase)) return false;
        if (RefreshWorksheetContents()) Render();
        if (!workbookHasData)
        {
            status.Text = "Enter data or choose Open example workbook to start the method guide.";
            return true;
        }
        try
        {
            StartMethodGuide((frmSpreadsheetGear)script);
            Composer.Clear();
            chat.Draft = "";
            status.Text = "";
            Render();
        }
        catch (InvalidOperationException error) { status.Text = error.Message; }
        return true;
    }

    private void DraftGeminiMethodQuestion(string answer, MethodAnswers choices)
    {
        // Only the selected answers are proposed. No transcript, diagnostic or document text is inserted.
        string question = string.Join(" ", new[] { GuidanceQuestion }.Concat(choices.Details())
            .Concat(choices.UnsureDetails().Select(d => AnalysisClarification.Create(d).Options.First(o => o.Id == "unsure").Answer)));
        chat.MethodAnswers = choices;
        chat.AwaitsMethodDetail = chat.AwaitsStudyDescription = false;
        ClearWorksheetAnalysis();
        string guidance = choices.IsUnsure("goal") ? DescribeStudyQuestion + " " : "";
        if (Composer.Text.Length == 0)
        {
            Composer.Text = chat.Draft = question;
            guidance += "Review the question below. Add any study details you want to include before choosing Send.";
        }
        else
        {
            // Never replace an unrelated draft or silently join it to a new question.
            guidance += "Your draft is unchanged. You can use this question instead.\n\n" + question;
        }
        AddLocalExchange(answer, guidance);
        Render();
        Composer.Focus();
        Composer.Select(Composer.TextLength, 0);
    }

    private void ApplyWorksheetAction(string token, string choice, bool typed = false)
    {
        if (disposed || !IsOpen || script is not frmSpreadsheetGear grid || grid.IsDisposed || grid.Disposing
            || grid.MdiParent is not frmMain main) return;
        UpdateWorksheetSelection();
        bool changed = RefreshWorksheetContents();
        if (RefreshWorksheetGuidance() || changed) Render();
        var action = VisibleWorksheetAction;
        if (action == null || action.Token != token) return;
        if (action.Permission != null) { AnswerReportPermission(action, choice, typed); return; }

        if (action.Kind == "empty")
        {
            if (choice == "example") main.OpenExampleWorkbook();
            else if (choice == "help") SdApplication.SoleInstance.ShowHelp(main, "basics/worksheet.htm");
            return;
        }
        // The pane stays with its workbook when an analysis brings a report forward.
        // Asking for help or browsing can bring it back. Confirmation still requires it to be active.
        if (main.ActiveMdiChild != grid && action.Kind == "compare" && choice is "browse" or "guide"
            && !main.InOperation && !main.LearningCalculationRunning)
        {
            grid.Activate();
            if (script != grid || !ReferenceEquals(action, VisibleWorksheetAction)) return;
        }
        if (!ReferenceEquals(main.ActiveMdiChild, grid))
        {
            status.Text = "Activate “" + WorksheetName + "” to continue this analysis.";
            return;
        }

        try
        {
            switch (action.Kind, choice)
            {
                case ("compare", "browse"):
                    BrowseWorksheetMethods();
                    return;
                case ("compare", "guide"):
                    // The Help's first question comes from StatsDirect itself. Under a policy that restricts data sharing the
                    // other providers receive one question at a time. Gemini keeps the guide on this computer.
                    if (!service.Tutor.IsGemini && (chat == null || service.Tutor.DataSharingDisabled))
                    {
                        _ = SendAsync(GuidanceQuestion);
                        return;
                    }
                    StartMethodGuide(grid);
                    break;
                case ("choose", "paired" or "independent"):
                    grid.ResolveWorksheetAnalysisTarget(action.Source, allowSelectionChanges: false);
                    RecordDesignChoice(choice, pairingAnswer: false);
                    var interval = new IntervalDecision(choice == "paired");
                    worksheetAction = WithCurrentWorksheetSelection(
                        new WorksheetAction(interval.Kind, action.Source, Interval: interval), newCard: true);
                    break;
                case ("paired-interval", "plot") when action.Interval?.Pairs?.Count > 0 && CanCheckWorksheetSelection(grid):
                    grid.ResolveWorksheetAnalysisTarget(action.Source, allowSelectionChanges: false);
                    worksheetAction = action with { Plot = action.Plot == null ? grid.SelectedPairedDifferencePlot() : null,
                        Token = Guid.NewGuid().ToString("N") };
                    break;
                case ("paired-interval" or "independent-interval", "check") when action.Interval.CanCheck && CanCheckWorksheetSelection(grid):
                    try
                    {
                        var selected = grid.ResolveWorksheetAnalysisTarget(action.Source, allowSelectionChanges: true).Source;
                        worksheetAction = new WorksheetAction(action.Kind, selected, Interval: action.Interval.ReadSelection(grid, confirmSeparateSamples: true));
                    }
                    catch (InvalidOperationException ex)
                    {
                        ShowIntervalFeedback(action, ex is WorksheetNumberFormatException ? ex.Message
                            : SeveralColumnsFeedback(grid, action.Interval.Paired) ?? ex.Message);
                        return;
                    }
                    break;
                case ("paired-interval" or "independent-interval", "large" or "normal" or "non-normal"):
                    grid.ResolveWorksheetAnalysisTarget(action.Source, allowSelectionChanges: false);
                    var decision = action.Interval;
                    // A method for two sets of measurements is not offered for three or more.
                    if (SeveralColumnsFeedback(grid, decision.Paired) is { } severalColumns)
                    {
                        ShowIntervalFeedback(action, severalColumns);
                        return;
                    }
                    if (decision.PairingQuestion != null)
                    {
                        ShowIntervalFeedback(action, "First say whether the two columns are independent groups or paired measurements.");
                        return;
                    }
                    if (decision.ShownLargeSample is bool large && large != (choice == "large") && choice != "non-normal")
                    {
                        ShowIntervalFeedback(action, decision.Conflict(large));
                        return;
                    }
                    worksheetAction = ConfirmWorksheetAnalysis(action.Source,
                        FindWorksheetCommand(main, decision.Method(choice)), decision, choice);
                    break;
                case ("independent-interval", "paired") when action.Interval.PairingQuestion != null:
                    grid.ResolveWorksheetAnalysisTarget(action.Source, allowSelectionChanges: false);
                    RecordDesignChoice("paired", pairingAnswer: true);
                    var pairedInstead = new IntervalDecision(true);
                    worksheetAction = WithCurrentWorksheetSelection(
                        new WorksheetAction(pairedInstead.Kind, action.Source, Interval: pairedInstead), newCard: true);
                    break;
                case ("paired-interval" or "independent-interval", "back"):
                    worksheetAction = new WorksheetAction("choose", action.Source);
                    break;
                case ("confirm", "sample") when action.Interval is { } previous:
                    worksheetAction = WithCurrentWorksheetSelection(new WorksheetAction(previous.Kind, action.Source, Interval: previous));
                    break;
                case ("clarify", _):
                    var answer = action.Clarification.Options.FirstOrDefault(option => option.Id == choice);
                    if (answer == null || (!service.Tutor.IsGemini && service.Tutor.DataSharingDisabled)) return;
                    grid.ResolveWorksheetAnalysisTarget(action.Source, allowSelectionChanges: false);
                    if (typed) { Composer.Clear(); chat.Draft = ""; }
                    var clarification = action.Clarification;
                    string dimension = clarification.Dimension;
                    // The answer joins those already given for this method selection, as in StatsDirect for Mac. A comparison
                    // the user described in prose, carried by the assistant's scale card, counts once an interval or ratio
                    // scale is chosen.
                    var answers = chat.MethodAnswers.Copy();
                    answers.Record(answer.Id, dimension);
                    if (dimension == "scale" && answer.Id == "interval" && clarification.Investigation is "independent" or "within")
                        answers.UseComparisonHint(clarification.Investigation);
                    // StatsDirect follows the Help's tree itself for the two comparisons: the investigation, the measurement
                    // scale, then the size and distribution card, which uses the selection as it is now (the user may select
                    // cells between questions). The assistant takes over where the tree needs judgement.
                    // The size and distribution card compares two sets of measurements. With three or more columns of
                    // measurements selected it is not shown: the answer goes to the assistant with the others, and the
                    // assistant works out the method for them all (Iain, 20 December 2026).
                    bool severalSets = SeveralSetsSelected(grid);
                    if (dimension == "goal" && answer.Id is "independent" or "within")
                    {
                        bool intervalScale = clarification.IntervalScaleConfirmed || answers.Value("scale") == "interval";
                        if (intervalScale) answers.Record("interval", "scale");
                        if (intervalScale && !severalSets)
                        {
                            chat.MethodAnswers = answers;
                            ShowIntervalDecision(action.Source, answer.Answer, answer.Id);
                            break;
                        }
                        if (!intervalScale)
                        {
                            chat.MethodAnswers = answers;
                            AddLocalExchange(answer.Answer, "Select a measurement scale for the outcome. Choose one of the answers below.");
                            worksheetAction = WithCurrentWorksheetSelection(new WorksheetAction("clarify", action.Source,
                                Clarification: AnalysisClarification.Create("scale") with { Investigation = answer.Id }), newCard: true);
                            break;
                        }
                    }
                    if (dimension == "scale" && answer.Id == "interval")
                    {
                        if (answers.Value("goal") is "independent" or "within" && !severalSets)
                        {
                            chat.MethodAnswers = answers;
                            ShowIntervalDecision(action.Source, answer.Answer, answers.Value("goal"));
                            break;
                        }
                        if (clarification.Investigation == null && answers.Value("goal") == null)
                        {
                            chat.MethodAnswers = answers;
                            AddLocalExchange(answer.Answer, "The measurement scale is set. What sort of investigation are you tackling?");
                            worksheetAction = WithCurrentWorksheetSelection(new WorksheetAction("clarify", action.Source,
                                Clarification: AnalysisClarification.Create("goal") with { IntervalScaleConfirmed = true }), newCard: true);
                            break;
                        }
                    }
                    if (service.Tutor.IsGemini)
                    {
                        // The comparison branches above already establish the design. For other investigations,
                        // complete the remaining questions locally before offering one editable draft.
                        string next = dimension switch
                        {
                            "goal" when answer.Id is "association" or "agreement" => "scale",
                            "scale" when answers.Value("design") == null && answer.Id != "unsure" => "design",
                            _ => null
                        };
                        if (next == null)
                        {
                            DraftGeminiMethodQuestion(answer.Answer, answers);
                            return;
                        }
                        chat.MethodAnswers = answers;
                        var card = AnalysisClarification.Create(next);
                        AddLocalExchange(answer.Answer, card.Question);
                        worksheetAction = WithCurrentWorksheetSelection(new WorksheetAction("clarify", action.Source,
                            Clarification: card with { Investigation = answers.Value("goal") }), newCard: true);
                        break;
                    }
                    if (dimension == "goal" && answer.Id == "unsure")
                    {
                        // StatsDirect asks for the study in the user's own words itself, as StatsDirect for Mac does. The list
                        // is retired and is not shown again in this method selection. The question box keeps its draft and
                        // takes the focus. Nothing is sent until the user sends their description, which then goes with the
                        // Help's Statistical Method Selection page. With no account connected the question says that a
                        // connection is needed to send the reply, and AI Options opens as well.
                        chat.MethodAnswers = answers;
                        chat.AwaitsMethodDetail = false;
                        chat.AwaitsStudyDescription = true;
                        AddLocalExchange(answer.Answer, service.Tutor.Connected ? DescribeStudyQuestion : DescribeStudyQuestion + ConnectToSendReply);
                        ClearWorksheetAnalysis();
                        Render();
                        Composer.Focus();
                        _ = service.ConnectAsync(view);
                        return;
                    }
                    // "I'm not sure" on the scale card takes the relevant page of the Help's Statistical Method Selection with
                    // it. So do paired unordered categories, whose page lists what still has to be established. The scale and
                    // design cards answered with I'm not sure are not shown again while this method selection goes on.
                    string investigationSoFar = answers.Value("goal") ?? clarification.Investigation;
                    string[] helpTopics = (dimension, answer.Id) switch
                    {
                        ("scale", "unsure") => [investigationSoFar switch
                        {
                            "within" => "methods/comparison_response_different_conditions.htm",
                            "association" => "methods/relationship_two_variables_measured_on_same_group.htm",
                            "agreement" => "agreement/agreement_analyses.htm",
                            _ => "methods/comparison_of_two_independent_groups.htm"
                        }],
                        ("scale", "nominal") when answers.Value("goal") == "within" => ["methods/methods_paired_nominal_without_order.htm"],
                        _ => null
                    };
                    // The card stays until the question starts: with no account connected, or sharing still to confirm, the
                    // answer can then be chosen again.
                    _ = SendAsync(answer.Answer, isClarificationReply: true, helpTopics: helpTopics,
                        methodInvestigation: dimension == "goal" ? answer.Id : clarification.Investigation, methodAnswers: answers,
                        notTwoColumns: severalSets && investigationSoFar is "independent" or "within");
                    return;
                case ("confirm", "change") when action.Design != null:
                    worksheetAction = WithCurrentWorksheetSelection(new WorksheetAction("choose", action.Source));
                    break;
                case ("confirm", "continue"):
                    // Retire the token before native controls can open a modal message loop. The conversation says where the
                    // analysis has gone and what to do there, so that it does not end on a card that is no longer shown.
                    ClearWorksheetAnalysis();
                    var opening = chat;
                    JsonObject[] opened = opening == null ? [] :
                    [
                        new() { ["role"] = "user", ["text"] = "Continue to analysis." },
                        new() { ["role"] = "assistant", ["text"] = action.Proposal.OpenedNotice, ["worksheetReads"] = new JsonArray(),
                            ["worksheetDecision"] = action.DecisionRecord() }
                    ];
                    foreach (var message in opened) opening.Messages.Add(message);
                    Render();
                    // An analysis that reports its results is followed until it has run. It can run inside Open.
                    if (opened.Length == 2 && action.Proposal.WritesToReport)
                        FollowOpenedAnalysis(new OpenedAnalysis(main, opening, grid, action.Proposal, opened[1]));
                    try { action.Proposal.Open(); }
                    catch (InvalidOperationException)
                    {
                        // Nothing opened, so the two lines come back out. The reason is shown as usual.
                        ForgetOpenedAnalysis();
                        foreach (var message in opened) opening.Messages.Remove(message);
                        throw;
                    }
                    return;
                default:
                    return;
            }
            status.Text = "";
            Render();
        }
        catch (InvalidOperationException ex)
        {
            ClearWorksheetAnalysis();
            status.Text = ex.Message;
            Render();
        }
    }

    private void ShowIntervalDecision(WorksheetAnalysisTarget source, string answer, string investigation)
    {
        var decision = new IntervalDecision(investigation == "within");
        worksheetAction = WithCurrentWorksheetSelection(new WorksheetAction(decision.Kind, source, Interval: decision), newCard: true);
        bool read = worksheetAction.Interval is { Pairs: not null } or { Columns: not null };
        AddLocalExchange(answer, (decision.Paired
                ? "The card below follows the Help's method selection for a comparison of response of a group under different conditions, measured on an interval or ratio scale."
                : "The card below follows the Help's method selection for a comparison of two independent groups, measured on an interval or ratio scale.")
            + (!worksheetAction.Interval.ChecksAllowed ? " Choose the sample size and distribution below. No cell values were read."
                : read ? " It has checked your two selected columns on your computer." : " Select the two columns of measurements and it will check them on your computer."));
    }

    /// <summary>
    /// The study design chosen on a card. After a confirmed interval or ratio scale it settles the investigation too, and an
    /// explicit change of design replaces a goal carried by the scale card, as in StatsDirect for Mac.
    /// </summary>
    private void RecordDesignChoice(string design, bool pairingAnswer)
    {
        if (chat == null) return;
        var answers = chat.MethodAnswers;
        if (answers.Value("scale") == "interval")
        {
            answers.Record(design == "paired" ? "within" : "independent", "goal");
            answers.Record("interval", "scale");
            answers.Record(design, "design");
        }
        else if (pairingAnswer) answers.Record("within", "goal");
    }

    /// <summary>
    /// A step of the Help's tree that StatsDirect takes itself: the user's choice and StatsDirect's next question join the
    /// conversation, so that a later question to the assistant carries them. Nothing is sent now.
    /// </summary>
    private void AddLocalExchange(string user, string reply)
    {
        chat.Messages.Add(new JsonObject { ["role"] = "user", ["text"] = user });
        chat.Messages.Add(new JsonObject { ["role"] = "assistant", ["text"] = reply, ["worksheetReads"] = new JsonArray() });
    }

    private void ShowIntervalFeedback(WorksheetAction action, string message)
    {
        worksheetAction = action with { Feedback = message };
        status.Text = "";
        Render();
    }

    private static WorksheetCommand FindWorksheetCommand(frmMain main, string operation) =>
        main.WorksheetCommands().FirstOrDefault(method => method.Operation == operation && method.CanRun);

    private void BrowseWorksheetMethods()
    {
        if (disposed || !IsOpen || pending != null || service.Tutor.Disabled || !workbookHasData
            || script is not frmSpreadsheetGear grid || grid.IsDisposed || grid.Disposing
            || grid.MdiParent is not frmMain main || main.InOperation || main.LearningCalculationRunning) return;
        var action = VisibleWorksheetAction;
        var conversation = chat;
        if (main.ActiveMdiChild != grid) grid.Activate();
        if (main.ActiveMdiChild != grid || script != grid || conversation != chat) return;
        try
        {
            var source = grid.CaptureWorksheetAnalysisTarget();
            main.ChooseWorksheetCommand(command =>
            {
                if (disposed || !IsOpen || pending != null || conversation != chat || grid != script
                    || !ReferenceEquals(action, VisibleWorksheetAction)) return;
                try
                {
                    worksheetAction = ConfirmWorksheetAnalysis(source, command);
                    status.Text = "";
                }
                catch (InvalidOperationException ex) { status.Text = ex.Message; }
                Render();
            });
        }
        catch (InvalidOperationException ex) { status.Text = ex.Message; }
    }

    private bool ClearWorksheetAnalysis()
    {
        if (worksheetAction == null) return false;
        worksheetAction = null;
        status.Text = "";
        return true;
    }

    // When the user changes what is shared, or an edit ends the automatic sharing of the example workbook, a card that
    // waits for an answer stays: the guide's questions and a proposed method hold nothing that sharing governs, and an
    // answer that needs the assistant is sent only once sharing is confirmed (SendAsync). Without the card the conversation
    // would still ask for an answer that can no longer be given. A question about reading a report goes: it is asked only
    // of a workbook whose sharing is confirmed (ReportForPermission), and its question is on the card, not in the conversation.
    private bool ClearWorksheetAnalysisForSharing() => worksheetAction?.Permission != null && ClearWorksheetAnalysis();
}

using SpreadsheetGear;
using StatsDirect.Templates;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StatsDirect.UI.Learning;

internal sealed record WorksheetAnalysisTarget(
    frmSpreadsheetGear Grid, IWorkbook Workbook, IWorksheet Worksheet,
    string WorkbookName, string WorksheetName, string Selection, int Version, bool WorkbookShared)
{
    internal WorksheetAnalysisProposal Propose(WorksheetCommand command) => new(this, command);
}

internal sealed class WorksheetAnalysisProposal
{
    private static readonly Dictionary<string, string> expectedInputs = new(StringComparer.Ordinal)
    {
        ["TPaired"] = "Two matched numeric columns or one column of differences.",
        ["TUnpaired"] = "Two independent numeric samples in separate columns or with a grouping column.",
        ["MannWhitney"] = "Two independent numeric samples in separate columns or with a grouping column.",
        ["Wilcoxon"] = "Two matched numeric columns or one column of differences.",
        ["Spearman"] = "Two numeric columns containing matched observations.",
        ["Agreement"] = "Two or more matched sets of numeric measurements.",
        ["UnivariateSummary"] = "One or more numeric columns to summarise.",
        ["Normality"] = "One or more numeric columns to check for departure from normality."
    };

    private readonly WorksheetCommand command;
    private readonly StatsDirectForm destination;
    private readonly Operation analysis;
    internal WorksheetAnalysisTarget Source { get; }
    internal string MethodName { get; }
    internal string MenuPath => command.MenuPath;
    internal string Inputs { get; }
    internal string DestinationTitle { get; }
    internal string Effect { get; }
    /// <summary>What AI Assist says once Continue to analysis has opened the method, in place of the confirmation card.</summary>
    internal string OpenedNotice => command.IsGuide
        ? $"The {MethodName} guide is open in a tab of its own. Choose its variables there. Come back to this worksheet to ask for help with it."
        : command.Operation.Length == 0
        ? $"The {MethodName} calculator is open in StatsDirect. Ask here if you would like help with it."
        : $"The {MethodName} setup is open at the top of the StatsDirect window. Check its options and choose Run. "
            + "StatsDirect asks for any other data or settings it needs. Ask here if you would like help with the result.";
    /// <summary>True when the analysis puts its results or a chart in a report, so that the conversation can say when it has run.</summary>
    internal bool WritesToReport => analysis != null;
    /// <summary>True when the analysis writes results as text to a report, which AI Assist can offer to interpret. A chart alone is not read.</summary>
    internal bool HasReportResults { get; }
    /// <summary>True when the analysis that has just run to completion is the one this proposal opened.</summary>
    internal bool Opened(Operation completed) => analysis != null && completed != null
        && (ReferenceEquals(completed, analysis) || completed.Name == analysis.Name);
    /// <summary>
    /// What AI Assist says in place of the opened notice once the analysis has run. The report is not named: the
    /// conversation is sent with later questions, and a report's title stays on this computer.
    /// </summary>
    internal string CompletedNotice(bool offerFollows) => $"The {MethodName} analysis has run. Its results are in the report."
        + (offerFollows ? "" : " Ask here if you would like help with them.");

    internal WorksheetAnalysisProposal(WorksheetAnalysisTarget target, WorksheetCommand command)
    {
        var (main, source) = target.Grid.ResolveWorksheetAnalysisTarget(target, allowSelectionChanges: false);
        if (command == null || !command.CanRun)
            throw new InvalidOperationException("That method is unavailable. Choose another method in Analyse.");

        this.command = command;
        Source = source;
        if (command.Operation.Length == 0)
        {
            MethodName = command.Name;
            Effect = command.IsGuide
                ? "Opens a guide in a tab of its own. You choose the variables there, whatever is selected now."
                : "Opens the StatsDirect calculator.";
            return;
        }

        if (!TemplateFactory.Operations.TryGetValue(command.Operation, out var operation))
            throw new InvalidOperationException("That method is unavailable. Choose another method in Analyse.");
        MethodName = operation.FriendlyName ?? command.Name;
        Inputs = expectedInputs.GetValueOrDefault(command.Operation);
        if (HasStep(operation.Steps, step => step is ReportStep or ChartStep))
        {
            destination = main.ExistingReportDestination;
            DestinationTitle = destination?.Text ?? "A new report";
            analysis = operation;
            HasReportResults = HasStep(operation.Steps, step => step is ReportStep);
        }
        bool changesWorksheet = command.Groups[0] == "Data" || HasStep(operation.Steps, step => step is OutputFrameStep);
        Effect = changesWorksheet
            ? "This command can change worksheet data. StatsDirect uses its usual controls."
            : "StatsDirect uses these cells where they fit and prompts for any other data or settings.";
    }

    internal void Open()
    {
        var (main, _) = Source.Grid.ResolveWorksheetAnalysisTarget(Source, allowSelectionChanges: false);
        if (DestinationTitle != null)
        {
            var currentDestination = main.ExistingReportDestination;
            if (!ReferenceEquals(currentDestination, destination) || (destination != null && destination.Text != DestinationTitle))
                throw new InvalidOperationException("The report destination changed. Choose the method again.");
        }
        main.OpenReviewedWorksheetCommand(command);
    }

    private static bool HasStep(IEnumerable<Step> steps, Func<Step, bool> match) => steps.Any(step => match(step) || (step switch
    {
        TestStep condition => HasStep(condition.TrueSteps, match) || HasStep(condition.FalseSteps, match),
        IterationStep iteration => HasStep(iteration.Steps, match),
        _ => false
    }));
}

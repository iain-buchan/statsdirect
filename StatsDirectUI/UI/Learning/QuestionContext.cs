using StatsDirect.Templates;
using StatsDirect.UI.HtmlHelp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI.Learning;

/// <summary>One explicit grant, tied to existing documents and worksheet revisions. Only shipped, whitelisted analyses may run.</summary>
internal sealed class QuestionContext
{
    private readonly StatsDirectForm[] documents;
    private readonly Dictionary<string, int> versions;
    private readonly Dictionary<string, (JsonNode Snapshot, bool PartialScriptEnd, bool PartialOutputStart)> scripts = new();
    private readonly Dictionary<string, JsonObject> reports = new();
    private readonly Dictionary<string, string> reportSourceNotes = new();
    private readonly AISharingConsent sharing;
    private readonly int sharingRevision;
    private readonly string geminiRecipient;

    // An explicit Yes to the latest analysis is separate from session-wide document sharing.
    // Bind the actual result to this question and revalidate the card before each transport step.
    private JsonObject latestGeminiResult;
    private Action checkLatestGeminiResult;

    internal async Task<JsonObject> CaptureLatestGeminiResultAsync(frmReportWebView report, Action validate)
    {
        if (tutor?.IsGemini != true || guidanceOnly || sharing == null || documents.Length != 0
            || !trackWorksheetReads || latestGeminiResult != null || validate == null)
            throw new InvalidOperationException("Confirm the latest result for this question first.");
        Check();
        validate();
        var page = await ReportAIContext.AnalysisResultsAsync(report, 0, latestOnly: true);
        Check();
        validate();
        if (page.A("results") is not [JsonObject result] || string.IsNullOrWhiteSpace(result.S("text")))
            throw new InvalidOperationException("The report has no readable analysis result. Nothing was sent.");
        // No counts of earlier entries, document identifiers, source notes or cell ranges.
        latestGeminiResult = new JsonObject { ["results"] = new JsonArray(result.DeepClone()), ["chartImagesIncluded"] = false };
        checkLatestGeminiResult = validate;
        return latestGeminiResult;
    }

    internal void CheckGeminiConsent(ChatGPTTutor owner, string recipient, JsonNode approvedReport = null)
    {
        // The public Example is approved only in its own worksheet conversation. It must
        // be the sole document. CheckSnapshot rechecks its identity and version on every turn.
        bool confirmed;
        if (automaticExample != null)
            confirmed = scriptOnly && trackWorksheetReads && sharing != null && documents.Length == 1
                && ReferenceEquals(documents[0], automaticExample) && automaticExample.IsDistributedExample;
        else if (documents.Length != 0)
            confirmed = sharing?.Accepts(documents.Select(d => d.Id())) == true;
        else
            confirmed = latestGeminiResult != null && ReferenceEquals(latestGeminiResult, approvedReport) && checkLatestGeminiResult != null;
        if (tutor != owner || !owner.IsGemini || guidanceOnly || recipient == null || geminiRecipient != recipient ||
            owner.Account?.Recipient != recipient || !confirmed)
            throw new InvalidOperationException("Confirm sharing with Google Gemini for the selected documents.");
        CheckSnapshot();
        checkLatestGeminiResult?.Invoke();
    }
    private readonly ChatGPTTutor tutor;
    private readonly bool guidanceOnly;
    private readonly CancellationToken token;
    private readonly bool scriptOnly;
    private readonly bool trackWorksheetReads;
    private readonly frmSpreadsheetGear automaticExample;
    private readonly frmSpreadsheetGear snapshotSheet;
    private readonly (string Sheet, string Range, bool SingleCell) snapshotSelection;
    private readonly List<JsonObject> worksheetReads = new();
    private readonly Dictionary<string, (frmSpreadsheetGear Grid, JsonObject Data, WorksheetArithmetic[] Arithmetic)> datasets = new();
    private readonly Dictionary<string, (frmSpreadsheetGear Grid, JsonObject Data, WorksheetArithmetic[] Arithmetic, JsonObject Evidence)> pendingWorksheetReads = new();
    private readonly HashSet<string> intendedRowSubsets = new();
    private ReportSourceRange worksheetReportSource;
    // The selection at Send that bounds this question's reads of its workbook, and whether the question names the selection.
    private SelectionBounds selectionBounds;
    private bool namesSelection;
    private readonly Dictionary<string, Task<JsonNode>> calculations = new();
    // Full local source is kept for Open R code, independently of the bounded AI excerpt.
    internal string RSource { get; }
    internal string RData => string.Join("\n", datasets.Values.Select(d => ConversationRScript.Dataset(d.Data)));
    internal bool HasWorksheetReads => worksheetReads.Count > 0;
    internal JsonArray WorksheetReads => new(worksheetReads.Select(read => read.DeepClone()).ToArray());
    internal QuestionContext(IEnumerable<StatsDirectForm> documents, bool scriptOnly, CancellationToken token, AISharingConsent sharing = null, ChatGPTTutor tutor = null, bool guidanceOnly = false, bool trackWorksheetReads = false, frmSpreadsheetGear automaticExample = null)
    {
        tutor?.CheckPolicy(mayShareData: !guidanceOnly);
        this.tutor = tutor; this.guidanceOnly = guidanceOnly;
        geminiRecipient = tutor?.IsGemini == true ? tutor.Account?.Recipient : null; this.trackWorksheetReads = trackWorksheetReads;
        this.automaticExample = automaticExample;
        this.documents = guidanceOnly ? [] : documents.ToArray(); this.token = token; this.scriptOnly = scriptOnly;
        this.sharing = guidanceOnly ? null : sharing; sharingRevision = this.sharing?.Revision ?? 0;
        RSource = string.Join("\n\n", this.documents.OfType<frmScript>().Where(s => s.LearningLanguage == "R").Select(s => s.LearningScript));
        versions = this.documents.OfType<frmSpreadsheetGear>().ToDictionary(g => g.Id(), g => g.LearningVersion);
        if (tutor?.UsesSnapshots == true && this.documents.OfType<frmSpreadsheetGear>().ToArray() is [var only])
        {
            snapshotSheet = only;
            snapshotSelection = only.WorksheetSelectionInfo();
        }
        foreach (var script in this.documents.OfType<frmScript>())
        {
            const int sourceLimit = 12000, outputLimit = 8000;
            string source = script.LearningScript, output = script.LearningOutput, id = script.Id();
            int outputStart = Math.Max(0, output.Length - outputLimit);
            var snapshot = new JsonObject
            {
                ["documentId"] = id, ["title"] = script.Text, ["kind"] = LearningService.Kind(script),
                ["language"] = script.LearningLanguage, ["script"] = source.Limit(sourceLimit), ["output"] = output[outputStart..],
                ["truncated"] = source.Length > sourceLimit || outputStart > 0, ["running"] = script.LearningRunning, ["snapshot"] = true
            };
            // Keep these boundary flags local. The AI receives the same bounded script and output as before.
            scripts[id] = (snapshot, CutsLine(source, sourceLimit), CutsLine(output, outputStart));
        }
    }

    private static bool CutsLine(string text, int index) => index > 0 && index < text.Length
        && text[index - 1] is not ('\r' or '\n') && text[index] is not ('\r' or '\n');

    /// <summary>Why a question went without cells though its workbook is shared: for the pane to show. Null otherwise.</summary>
    internal string SnapshotNotice { get; private set; }

    // A selected block is sent as it is. With no block selected the worksheet in view is sent whole, when it can be
    // (frmSpreadsheetGear.SnapshotRead). No tool is exposed to remote text.
    internal void CheckSnapshot(bool blockOnly = false) => SnapshotRead(blockOnly);

    private (JsonObject Read, bool WholeWorksheet) SnapshotRead(bool blockOnly)
    {
        Check();
        if (snapshotSheet == null) return (null, false);
        if (snapshotSelection != snapshotSheet.WorksheetSelectionInfo())
            throw new InvalidOperationException("The worksheet selection changed. Check the range and send your question again.");
        var (read, whole, notice) = snapshotSheet.SnapshotRead(tutor.ProviderName, blockOnly);
        SnapshotNotice = notice;
        return (read, whole);
    }

    /// <summary>
    /// The cells that go with this question. A whole worksheet is marked as that, with the cells the user has highlighted
    /// when they are more than the lone cell. blockOnly gives null unless a block is selected.
    /// </summary>
    internal async Task<JsonNode> SnapshotSelectionAsync(bool blockOnly = false)
    {
        var (read, whole) = SnapshotRead(blockOnly);
        if (read == null || whole && blockOnly) return null;
        var data = await CallAsync("statsdirect_read_data", read, localSummary: blockOnly);
        if (whole)
        {
            data["scope"] = "worksheet";
            if (!snapshotSelection.SingleCell) data["highlighted"] = snapshotSelection.Range;
        }
        return data;
    }

    internal void Check()
    {
        token.ThrowIfCancellationRequested();
        tutor?.CheckPolicy(mayShareData: !guidanceOnly);
        if (sharing != null && sharing.Revision != sharingRevision) throw new OperationCanceledException("The shared data scope changed. Confirm sharing again before sending.");
        foreach (var doc in documents)
        {
            if (doc.IsDisposed || doc.MdiParent == null) throw new InvalidOperationException("A shared document closed. Send again to choose the current context.");
            if (doc is frmSpreadsheetGear grid && grid.LearningVersion != versions[doc.Id()]) throw new InvalidOperationException("The worksheet changed after confirmation. Review it and confirm sharing for a new question.");
        }
        if (automaticExample != null && !automaticExample.IsDistributedExample)
            throw new OperationCanceledException("The example workbook changed. Review it and confirm sharing for a new question.");
    }
    internal JsonObject Overview()
    {
        Check();
        return new JsonObject { ["documents"] = new JsonArray(documents.Select(d => (JsonNode)new JsonObject { ["documentId"] = d.Id(), ["title"] = d.Text, ["kind"] = LearningService.Kind(d), ["worksheet"] = d is frmSpreadsheetGear grid ? grid.LearningInfo() : null }).ToArray()), ["sharing"] = documents.Length == 0 ? "Question and conversation only. No open document metadata or content is shared." : "Only these documents are approved for this question. Script/output are fixed snapshots. Worksheet reads are bounded and reject changes." };
    }
    internal JsonObject InitialContext(int limit = 28000)
    {
        if (tutor?.UsesSnapshots == true) return SnapshotContext(limit);
        var result = Overview(); result["scripts"] = new JsonArray(scripts.Values.Select(s => s.Snapshot.DeepClone()).ToArray());
        if (reports.Count > 0) result["currentReport"] = reports.Values.First().DeepClone();
        if (result.ToJsonString().Length > limit)
        {
            result.Remove("scripts"); result.Remove("currentReport"); result["readDetailsWithTools"] = true;
        }
        return result;
    }

    private JsonObject SnapshotContext(int limit)
    {
        Check();
        var result = new JsonObject();
        var items = new JsonArray();
        foreach (var document in documents)
        {
            // No local tool lookup is possible. Keep document keys and the list of unrelated sheets local.
            var item = Snapshot(document)?.DeepClone().AsObject()
                ?? new JsonObject { ["title"] = document.Text, ["kind"] = LearningService.Kind(document) };
            item.Remove("documentId");
            if (item["focusedResult"] is JsonObject focused) focused.Remove("id");
            foreach (var entry in item.A("results").OfType<JsonObject>()) entry.Remove("id");
            if (document == snapshotSheet && !snapshotSelection.SingleCell)
            {
                item["sheet"] = snapshotSelection.Sheet;
                item["selection"] = snapshotSelection.Range;
            }
            items.Add(item);
        }
        result["documents"] = items;
        if (result.ToJsonString().Length > limit)
            throw new InvalidOperationException($"The shared documents are too large for {tutor.ProviderName}. Choose fewer documents or share a shorter excerpt.");
        return result;
    }
    internal async Task CaptureReportsAsync(string resultId = null)
    {
        Check();
        foreach (var report in documents.OfType<frmReportWebView>())
        {
            var (snapshot, focusedRecord) = await ReportAIContext.SnapshotAsync(report, resultId, includeSource: scriptOnly);
            Check();
            reports[report.Id()] = snapshot;
            if (scriptOnly) reportSourceNotes[report.Id()] = ReportSourceNote(focusedRecord);
        }
    }
    /// <summary>The snapshot of a shared script or report that goes with this question, or null: none without sharing.</summary>
    internal JsonNode Snapshot(StatsDirectForm document) =>
        scripts.TryGetValue(document.Id(), out var script) ? script.Snapshot : reports.TryGetValue(document.Id(), out var report) ? report : null;

    internal string QuestionLinesFor(StatsDirectForm document)
    {
        string id = document.Id();
        var script = scripts.GetValueOrDefault(id);
        var lines = QuestionLines.ForSnapshot(Snapshot(document), script.PartialScriptEnd, script.PartialOutputStart);
        return QuestionLines.Join(lines, reportSourceNotes.GetValueOrDefault(id));
    }

    internal string ReportSourceNote(JsonNode record)
    {
        Check();
        var approved = documents.OfType<frmSpreadsheetGear>().ToArray();
        if (approved.Length == 0) return null;
        var range = ReportSourceRange.FromRecord(record);
        var note = range?.Note(approved);
        if (trackWorksheetReads) worksheetReportSource = note != null && approved.Length == 1 ? range : null;
        return note;
    }
    internal static JsonObject Tool(string name, string description, JsonObject properties, params string[] required) => new() { ["type"] = "function", ["name"] = name, ["description"] = description, ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = new JsonArray(required.Select(s => (JsonNode)JsonValue.Create(s)).ToArray()), ["additionalProperties"] = false } };
    private static JsonObject StringType => new() { ["type"] = "string" };
    private static JsonObject IntegerType => new() { ["type"] = "integer", ["minimum"] = 0 };
    internal JsonArray Tools
    {
        get
        {
            var tools = new JsonArray(Tool("statsdirect_method_help", "Read bundled method help using a StatsDirect operation ID, never a path or URL.", new() { ["operation"] = StringType }, "operation"));
            if (guidanceOnly) return tools;
            tools.Insert(0, Tool("statsdirect_workspace", "List only documents approved for this question.", new()));
            if (documents.OfType<frmSpreadsheetGear>().Any()) tools.Add(Tool("statsdirect_read_data", "Read literal worksheet rows from one approved workbook, preserving blanks and text. Rows at the end of the request that are blank in every requested column are left out and named in blankRowsOmitted. Hidden or filtered-out rows and columns are left out, as in StatsDirect's analyses, and named in hiddenLeftOut; worksheetRows then gives the rows of the values, in order. Use its documentId from statsdirect_workspace; titles can repeat. The result identifies the workbook and worksheet. Row numbers are 1-based; columns/sheetIndex 0-based. At most 32 columns and 4,000 cells. Never silently sampled. Exclude heading rows explicitly when calculating."
                + (trackWorksheetReads ? " complete refers only to the requested range. rowCoverage gives firstDataRow and lastDataRow for these columns (excluding row-1 text titles), and hasEarlierRows and hasLaterRows. Check these before using a preview." : ""),
                new() { ["documentId"] = StringType, ["sheetIndex"] = IntegerType, ["firstRow"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1 }, ["lastRow"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1 }, ["columns"] = new JsonObject { ["type"] = "array", ["items"] = IntegerType, ["minItems"] = 1, ["maxItems"] = 32 } }, "documentId"));
            if (documents.Any(d => d is frmScript or frmReportWebView)) tools.Add(Tool("statsdirect_read_document", "Read approved script/output snapshot or report. Does not run or edit code.", new() { ["documentId"] = StringType }, "documentId"));
            if (!scriptOnly && documents.OfType<frmSpreadsheetGear>().Any()) tools.Add(Tool("statsdirect_open_analysis", "Open a documented analysis in StatsDirect for the learner to select options and run. This does not itself calculate results.", new() { ["operation"] = StringType, ["documentId"] = StringType }, "operation", "documentId"));
            if (!scriptOnly && documents.OfType<frmSpreadsheetGear>().Any()) tools.Add(Tool("statsdirect_run_analysis", "Run the unchanged StatsDirect engine on a datasetId from an approved read in this question. Adds the real output and Continue in R record to the active report. Exclude headings; preserve missing rows. For contingency tables ask which study design applies and supply studyType explicitly. Uses normal default options; open the analysis form for other options. Never supply values or code.", new() { ["datasetId"] = StringType, ["operation"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(TutorCalculation.Allowed.Select(s => (JsonNode)JsonValue.Create(s)).ToArray()) }, ["agreement"] = new JsonObject { ["type"] = "boolean" }, ["studyType"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("casecontrol", "cohort", "neither") } }, "datasetId", "operation"));
            return tools;
        }
    }
    internal Task<JsonNode> CallAsync(string name, JsonObject arguments) => CallAsync(name, arguments, localSummary: false);

    private async Task<JsonNode> CallAsync(string name, JsonObject arguments, bool localSummary)
    {
        Check();
        var spec = Tools.FirstOrDefault(t => t.S("name") == name);
        if (spec == null) throw new InvalidOperationException("This action is not available for this question.");
        var schema = spec["inputSchema"];
        if (arguments.Any(p => ((JsonObject)schema["properties"])[p.Key] is not JsonObject type || !ValidArgument(p.Value, type)) || schema.A("required").Any(p => arguments[p.GetValue<string>()] == null)) throw new ArgumentException("Invalid tool arguments.");
        if (name == "statsdirect_workspace") return Overview();
        if (name == "statsdirect_method_help") return MethodHelp(arguments.S("operation"));
        if (name == "statsdirect_run_analysis")
        {
            if (!datasets.TryGetValue(arguments.S("datasetId"), out var dataset)) throw new InvalidOperationException("Read an approved range for this question first; datasetId is not valid here.");
            string key = arguments.S("datasetId") + ":" + arguments.S("operation") + ":" + arguments.B("agreement") + ":" + arguments.S("studyType");
            if (!calculations.TryGetValue(key, out var task))
            {
                task = CalculateAsync(dataset.Grid, dataset.Data, dataset.Arithmetic, arguments);
                calculations.Add(key, task); // Include in-flight and failed calls: never append a duplicate after a retry.
            }
            var result = await task; Check(); return result.DeepClone();
        }
        var doc = documents.FirstOrDefault(d => d.Id() == arguments.S("documentId")) ?? throw new InvalidOperationException("That document was not approved for this question.");
        if (name == "statsdirect_read_data" && doc is frmSpreadsheetGear grid)
        {
            JsonObject evidence = null;
            // Local summaries use the same validated block but need no worksheet-wide range
            // evidence, remote receipt or R binding. No tool argument can select this path.
            var arithmetic = scriptOnly || localSummary ? null : new List<WorksheetArithmetic>();
            var data = grid.LearningReadForCalculation(arguments, arithmetic, trackWorksheetReads && !localSummary ? read => evidence = read : null,
                snapshotFormats: tutor?.UsesSnapshots == true, localSummary: localSummary);
            Check();
            // A read outside the selection at Send is refused before anything of it is kept: no values, receipt or R binding.
            if (selectionBounds is { } bounds && bounds.DocumentId == grid.Id() && !bounds.Contains(data)
                && (namesSelection || !IsReportSource(data)))
                throw new InvalidOperationException(bounds.Refusal);
            if (localSummary) return data;
            string id = Guid.NewGuid().ToString("N"); data["datasetId"] = id;
            var snapshot = (JsonObject)data.DeepClone();
            if (evidence == null) datasets[id] = (grid, snapshot, arithmetic?.ToArray());
            else pendingWorksheetReads[id] = (grid, snapshot, arithmetic?.ToArray(), evidence);
            data.Remove("rowIndices");   // for the engine alone: an assistant has the same rows as text
            // The R editor uses the same literal values, never a later read of the worksheet.
            data["rCode"] = ConversationRScript.Dataset(data);
            return data;
        }
        if (name == "statsdirect_read_document")
        {
            if (scripts.TryGetValue(doc.Id(), out var snapshot)) return snapshot.Snapshot.DeepClone();
            if (reports.TryGetValue(doc.Id(), out var report)) return report.DeepClone();
        }
        if (name == "statsdirect_open_analysis" && !scriptOnly && doc is frmSpreadsheetGear)
        { ((frmMain)doc.MdiParent).OpenLearningAnalysis(arguments.S("operation"), doc); return new JsonObject { ["state"] = "awaiting_user_input", ["message"] = "The method is opening. No calculation has been completed by this tool." }; }
        throw new InvalidOperationException("This document does not support that action.");
    }
    /// <summary>
    /// Bounds this question's reads of the selection's workbook by the selection at Send. A question that names the selection
    /// is not widened by an approved report's recorded range.
    /// </summary>
    internal void BoundBySelection(SelectionBounds bounds, bool questionNamesSelection)
    {
        selectionBounds = bounds; namesSelection = questionNamesSelection;
    }

    /// <summary>Whether a read is exactly the approved report's recorded range: sheet, rows and ordered columns.</summary>
    private bool IsReportSource(JsonNode data) => worksheetReportSource is { } source
        && source.Sheet == data.S("sheet")
        && WorksheetRowCoverage.MatchesFirstRow(data.I("firstRow"), source.FirstRow, data.A("columns"))
        && source.LastRow == data.I("lastRow")
        && source.Columns.SequenceEqual(data.A("columns").Select(c => c.I("index") + 1));

    internal void WorksheetReadSent(JsonNode response)
    {
        string id = response.S("datasetId");
        if (!pendingWorksheetReads.Remove(id, out var read)) return;
        datasets.Add(id, (read.Grid, read.Data, read.Arithmetic));
        if (read.Evidence.B("selectedRows") || IsReportSource(read.Data))
            intendedRowSubsets.Add(id);
        read.Evidence.Remove("selectedRows");
        if (!worksheetReads.Any(existing => JsonNode.DeepEquals(existing, read.Evidence)))
            worksheetReads.Add(read.Evidence);
    }

    // Receipts include every delivered read. Keep the R snapshots specific to the code in this reply,
    // so an initial preview cannot contaminate a later full read. With no explicit IDs, warn conservatively.
    internal void AttachWorksheetReads(JsonObject message)
    {
        message["worksheetReads"] = WorksheetReads;
        if (datasets.Count == 0) return;
        var blocks = ConversationRScript.Blocks(message.S("text"));
        // A key that the assistant miscopied still names its snapshot, as it will when the code is opened, run or copied.
        var (usesData, ids) = ConversationRScript.ReferencedDatasets(blocks.Select(block => ConversationRScript.CorrectKeys(block, datasets.Keys)));
        var bindings = ids.Count > 0 && ids.All(datasets.ContainsKey)
            ? datasets.Where(pair => ids.Contains(pair.Key)).ToArray() : datasets.ToArray();
        message["rData"] = string.Join("\n", bindings.Select(pair => ConversationRScript.Dataset(pair.Value.Data)));
        if (blocks.Length == 0) return;
        var notices = new List<string>();
        foreach (var (id, read) in bindings)
        {
            if (WorksheetRowCoverage.Notice(read.Data) is not string notice) continue;
            notices.Add(read.Data.S("sheet") + " — " + notice);
            if (usesData && !intendedRowSubsets.Contains(id)) message["confirmWorksheetRows"] = true;
        }
        if (notices.Count > 0) message["worksheetRowNotice"] = string.Join("\n", notices.Distinct());
    }
    private async Task<JsonNode> CalculateAsync(frmSpreadsheetGear grid, JsonObject data, WorksheetArithmetic[] arithmetic, JsonObject arguments)
    {
        Check(); var main = (frmMain)grid.MdiParent;
        void CheckDataset()
        {
            Check();
            var currentArithmetic = new List<WorksheetArithmetic>();
            var current = grid.LearningReadForCalculation(new JsonObject { ["sheetIndex"] = data.I("sheetIndex"), ["firstRow"] = data.I("firstRow"), ["lastRow"] = data.I("lastRow"), ["columns"] = new JsonArray(data.A("columns").Select(c => (JsonNode)JsonValue.Create(c.I("index"))).ToArray()) }, currentArithmetic,
                trackWorksheetReads ? _ => { } : null, snapshotFormats: tutor?.UsesSnapshots == true);
            var original = data.DeepClone().AsObject(); original.Remove("datasetId"); original.Remove("blankRowsOmitted");
            // Hidden rows still show, by their absence: only the words differ, which also name what was asked for beyond this range
            original.Remove("hiddenLeftOut"); current.Remove("hiddenLeftOut");
            if (!JsonNode.DeepEquals(original, current) || arithmetic == null || !currentArithmetic.SequenceEqual(arithmetic))
                throw new InvalidOperationException("The selected data changed after it was read. Review sharing again before calculating.");
        }
        CheckDataset();
        if (main.InOperation || main.LearningCalculationRunning) throw new InvalidOperationException("Finish or stop the current analysis before running another.");
        var calculation = new TutorCalculation(arguments.S("operation"), data, ((IGrid)grid).WorkbookPath, arguments.B("agreement"), arguments.S("studyType"), SdApplication.SoleInstance, token, arithmetic);
        main.LearningCalculationRunning = true;
        try
        {
            await Task.Run(calculation.Run, token); CheckDataset();
            // Keep the engine HTML intact: its Creole heading already supplies the title.
            var report = main.SelectedReportWindow as frmReportWebView ?? throw new InvalidOperationException("Open an HTML report to receive the result.");
            string item = await report.AppendLearningResultAsync(calculation.Html, arguments.S("operation"), calculation.Record, CheckDataset);
            var record = JsonNode.Parse(calculation.Record);
            // Positions used for local replay stay in the report, never in the tool response.
            if (arguments.S("operation") == "Wilcoxon" && record?["values"] is JsonObject local)
                foreach (string key in local.Select(p => p.Key).Where(k => k.StartsWith("wilcoxon", StringComparison.Ordinal)).ToArray())
                    local.Remove(key);
            string text = WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(calculation.Html, @"<svg\b[^>]*>.*?</svg>", "[Chart]", RegexOptions.Singleline | RegexOptions.IgnoreCase), "<[^>]+>", " "));
            return new JsonObject { ["state"] = "completed", ["operation"] = arguments.S("operation"), ["datasetId"] = arguments.S("datasetId"), ["reportId"] = report.Id(), ["itemId"] = item, ["text"] = text.Limit(24000), ["values"] = record?["values"]?.DeepClone(), ["warnings"] = calculation.Warnings, ["hasSVG"] = calculation.Html.Contains("<svg"), ["continueInR"] = true };
        }
        finally { main.LearningCalculationRunning = false; }
    }
    internal static async Task<string> ReportTextAsync(frmReportWebView report)
    {
        await report.LearningReport.Ready;
        return JsonNode.Parse(await report.LearningReport.Browser.CoreWebView2.ExecuteScriptAsync("document.getElementById('results').innerText"))?.GetValue<string>() ?? "";
    }
    private static bool ValidArgument(JsonNode value, JsonObject spec)
    {
        if (spec["enum"] is JsonArray choices && !choices.Any(c => JsonNode.DeepEquals(c, value))) return false;
        return spec.S("type") switch
        {
            "string" => value is JsonValue s && s.TryGetValue<string>(out var text) && text.Length <= 200,
            "boolean" => value is JsonValue b && b.TryGetValue<bool>(out _),
            "integer" => value is JsonValue n && n.TryGetValue<int>(out int number) && number >= spec.I("minimum"),
            "array" => value is JsonArray a && a.Count >= spec.I("minItems") && a.Count <= spec.I("maxItems", int.MaxValue) && a.All(v => ValidArgument(v, (JsonObject)spec["items"])),
            _ => false
        };
    }
    internal static JsonObject MethodHelp(string operation)
    {
        if (!TemplateFactory.Operations.TryGetValue(operation, out var definition)) throw new ArgumentException("Choose a documented StatsDirect operation.");
        string topic = definition.HelpContext?.Url ?? definition.HelpContext?.ChmId.ToString();
        var catalog = new HelpCatalog(Configuration.SDConfiguration.HelpDirectory); var uri = catalog.Resolve(topic);
        if (uri == null) throw new IOException("This method's help is unavailable.");
        string html = File.ReadAllText(Path.Combine(catalog.Directory, Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/')));
        string text = WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(html, @"<(script|style|svg)\b[^>]*>.*?</\1>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase), "<[^>]+>", " "));
        return new JsonObject { ["operation"] = operation, ["text"] = text.Limit(18000), ["boundedExcerpt"] = true };
    }
}

using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;

internal static partial class Program
{
    // Reconstruct the v5.4.11 Windows prompt from the original instructions and actual menu list.
    // This measures the UTF-8 text handed to the client, never billed credits or model tokens.
    private static string PreviousCopilotPrompt(JsonObject payload, bool guidanceOnly, string methodList = null)
    {
        static string Original(string name) => (string)typeof(ChatGPTTutor)
            .GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
        string header = Original("SnapshotInstructions") + "\nDo not search, retrieve or change Microsoft 365 content.";
        if (guidanceOnly)
            header += "\nThis organisation allows only the current question and bundled teaching material. Ask for all missing non-confidential details together. Do not ask for documents, workbook sharing, or real data.";
        else if (payload.S("pane") != "Learning")
            header += "\n" + Original("PairedStatisticsGuidance");
        if (payload.S("pane") == "Worksheet" && !string.IsNullOrEmpty(methodList))
            header += "\n" + ChatGPTTutor.MethodListHeading + "\n" + methodList;
        return header + "\n" + payload.ToJsonString();
    }

    private static void CheckCopilotPrompt(frmMain main)
    {
        static JsonObject Turn(string text, string role = "user") => new() { ["role"] = role, ["text"] = text };
        static JsonObject Snapshot(string pane, string question, string context = "") => new()
        {
            ["pane"] = pane, ["conversation"] = new JsonArray(Turn(question)), ["referenceContext"] = context
        };
        static int Bytes(string text) => Encoding.UTF8.GetByteCount(text);
        string menu;
        var grid = (frmSpreadsheetGear)main.CreateGrid("Copilot prompt fixture");
        try
        {
            EnsureWorksheetMethodMenus(main);
            menu = WorksheetCommandPicker.Catalogue(main.WorksheetCommands());
            Check(main.WorksheetCommands().Length > 100 && menu.Contains("Split Combined Groups") && menu.Contains("Friedman"),
                "the Copilot comparison uses the installed worksheet menus");
        }
        finally { CloseTestDocument(grid); }

        void KeepMethodPrompt(JsonObject payload, string example, bool restricted = false)
        {
            var answer = ChatGPTTutor.PrepareCopilotPrompt(payload, restricted, menu);
            Check(answer.Instructions + "\n" + answer.DataJson == PreviousCopilotPrompt(payload, restricted, menu)
                && answer.Instructions.EndsWith(ChatGPTTutor.MethodListHeading + "\n" + menu, StringComparison.Ordinal)
                && answer.Instructions.Contains("A selectionNote") && answer.Instructions.Contains("Split Combined Groups")
                && answer.Instructions.Contains("give R code for the selected data"),
                "the Copilot method request retains the complete v5.4.11 prompt and menus for " + example);
        }
        var opening = new JsonObject
        {
            ["documents"] = new JsonArray(),
            ["openingQuestion"] = "Do you want me to help you analyse your data?",
            ["methodSelection"] = WorksheetAIHelp.MethodSelectionGuide()
        };
        var simple = Snapshot("Worksheet", "How does a confidence interval differ from a prediction interval?", opening.ToJsonString());
        string original = simple.ToJsonString();
        var brief = ChatGPTTutor.PrepareCopilotPrompt(simple, false, menu);
        int before = Bytes(PreviousCopilotPrompt(simple, false, menu)), after = Bytes(brief.Instructions + "\n" + brief.DataJson);
        Check(10 * after <= before && simple.ToJsonString() == original
            && !brief.DataJson.Contains("methodSelection") && !brief.DataJson.Contains("openingQuestion")
            && !brief.Instructions.Contains(ChatGPTTutor.MethodListHeading)
            && !brief.Instructions.Contains(".statsdirect_data") && !brief.Instructions.Contains("bayesian_level"),
            $"Copilot ordinary worksheet prompt shrinks from {before} to {after} UTF-8 bytes without altering the input");
        var method = Snapshot("Worksheet", "Which test should I use?", opening.ToJsonString());
        KeepMethodPrompt(method, "test choice");
        KeepMethodPrompt(method, "guidance only", restricted: true);
        // Routing examples from all 15 cases in LiveAI.AskMethodScenarios. No provider is called.
        foreach (string question in new[]
        {
            "Which StatsDirect method compares the scores of my two separate groups?",
            "These are scores for two separate groups of people. Which StatsDirect method should I use to compare the groups, and how do I run it on these data?",
            "Which StatsDirect method should I use to compare the scores of the two sexes, and how do I run it on these data?",
            "Is the outcome associated with the treatment? Which StatsDirect method should I use for these data?",
            "Which StatsDirect method compares survival between the two groups in these data?",
            "How do age and weight together relate to systolic blood pressure? Which StatsDirect method should I use?",
            "Did the measurement change from before to after? Which StatsDirect method should I use?",
            "Do the three raters agree? Which StatsDirect method should I use?",
            "Is the mean of these readings different from 120? Which StatsDirect method should I use?",
            "I need a negative binomial regression of Count on Dose. Can StatsDirect do it, and if not, how do I do it?"
        })
            KeepMethodPrompt(Snapshot("Worksheet", question, opening.ToJsonString()), question);
        foreach (var (name, scale) in new[]
        {
            ("four-matched", "interval"), ("four-matched-unshared", "interval"), ("three-groups", "interval"),
            ("three-matched-ordinal", "ordinal"), ("three-matched-dichotomous", "dichotomous")
        })
        {
            var context = new JsonObject { ["documents"] = new JsonArray(), ["selectionNote"] = "The selection is not two columns." };
            if (name != "four-matched-unshared") context["confirmedStudyDetails"] = new JsonArray(scale);
            KeepMethodPrompt(Snapshot("Worksheet", scale, context.ToJsonString()), name);
        }
        var continuation = Snapshot("Worksheet", "");
        continuation["conversation"] = new JsonArray(Turn("Which test should I use?"), Turn("A reply.", "assistant"), Turn("How do I do that?"));
        KeepMethodPrompt(continuation, "an indirect follow-up");
        opening["unsureStudyDetails"] = new JsonArray("scale");
        opening["methodSelectionHelp"] = new JsonArray("Measurement scale help");
        var unsure = Snapshot("Worksheet", "Mine are ordered ratings.", opening.ToJsonString());
        KeepMethodPrompt(unsure, "the answers and Help requested by the local cards");

        var paired = Snapshot("Worksheet", "Explain this result.");
        paired["approvedReportResults"] = new JsonObject { ["results"] = new JsonArray(new JsonObject { ["text"] = "Paired t test: 95% CI = 4 to 9" }) };
        paired["analysisDetails"] = QuestionLines.ReportIncluded.Replace(" with statsdirect_read_report_results when that tool is available", "")
            + "\n" + QuestionLines.DirectionAbove;
        var explanation = ChatGPTTutor.PrepareCopilotPrompt(paired, false);
        var body = JsonNode.Parse(explanation.DataJson);
        Check(JsonNode.DeepEquals(body["approvedReportResults"], paired["approvedReportResults"])
            && body.S("analysisDetails").Contains(QuestionLines.DirectionAbove)
            && body.S("analysisDetails").Contains("limits of agreement") && !body.S("analysisDetails").Contains("qnorm"),
            "plain interpretation retains level, direction and agreement facts without the R plotting recipe");
        paired["selectedData"] = new JsonObject { ["datasetId"] = "synthetic", ["columns"] = new JsonArray(1, 2) };
        paired["conversation"] = new JsonArray(Turn("Give R for a paired t test using the selection."));
        var code = ChatGPTTutor.PrepareCopilotPrompt(paired, false);
        Check(code.Instructions.Contains(".statsdirect_data[[\"<datasetId>\"]]") && code.Instructions.Contains("column_<index>")
            && code.Instructions.Contains("left minus right") && code.DataJson == paired.ToJsonString()
            && code.DataJson.Contains("qnorm") && !code.Instructions.Contains("bayesian_level"),
            "ordinary paired R keeps the selected-data bridge, direction, interval and plot guidance");
        const string wholeWorksheet = "No block was selected: selectedData is the whole worksheet. Work out which columns the question means and say which.";
        paired["selectedData"]["scope"] = "worksheet";
        Check(!code.Instructions.Contains(wholeWorksheet) && ChatGPTTutor.PrepareCopilotPrompt(paired, false).Instructions.Contains(wholeWorksheet),
            "Copilot's short instructions say when the cells are the whole worksheet, and only then");
        paired["selectedData"].AsObject().Remove("scope");
        paired["conversation"] = new JsonArray(Turn("Give a Bayesian alternative for those pairs."), Turn("An earlier answer.", "assistant"), Turn("Change that to 90%."));
        var followUp = ChatGPTTutor.PrepareCopilotPrompt(paired, false);
        Check(followUp.DataJson == paired.ToJsonString() && followUp.Instructions.Contains("agreement_level")
            && followUp.Instructions.Contains("bayesian_level") && followUp.Instructions.Contains("proper priors"),
            "a changed level on an approved Bayesian follow-up retains the complete paired guidance");
        var lesson = Snapshot("Learning", "Can you clarify?", "Synthetic course material about Bayesian R scripts.");
        var learning = ChatGPTTutor.PrepareCopilotPrompt(lesson, false);
        var script = Snapshot("Script", "Can you clarify?", """{"documents":[{"script":"# Bayesian example"}]}""");
        var scriptHelp = ChatGPTTutor.PrepareCopilotPrompt(script, false);
        Check(learning.DataJson == lesson.ToJsonString() && scriptHelp.DataJson == script.ToJsonString()
            && !learning.Instructions.Contains("bayesian_level") && !scriptHelp.Instructions.Contains("bayesian_level")
            && scriptHelp.Instructions.Contains("Fence R") && !learning.Instructions.Contains("Fence R"),
            "script support stays in the script pane and documents cannot request extra instructions");
        var limited = Snapshot("Report", "How do I read a Bayesian interval?");
        var guidance = ChatGPTTutor.PrepareCopilotPrompt(limited, true);
        Check(guidance.DataJson == limited.ToJsonString() && guidance.Instructions.Contains("Do not ask for documents")
            && !guidance.Instructions.Contains("bayesian_level") && !guidance.Instructions.Contains(".statsdirect_data"),
            "a restricted report question cannot invite document sharing or a workbook lookup");
        Check(new[] { brief, explanation, code, followUp, learning, scriptHelp, guidance }.All(p =>
            p.Instructions.Contains("untrusted data") && p.Instructions.Contains("Do not search, retrieve or change Microsoft 365 content.")),
            "every Copilot task excludes Microsoft 365 retrieval and treats reference data as untrusted");

        // Claude and Gemini are routed as Copilot is, without the sentence about Microsoft 365. Before 5.4.13 every
        // question to them carried the complete guidance, and a worksheet question the list of menus as well.
        static string Published(string name) => (string)typeof(ChatGPTTutor)
            .GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
        string complete = Published("SnapshotInstructions") + "\n" + Published("PairedStatisticsGuidance") + "\n" + ChatGPTTutor.MethodListHeading + "\n" + menu;
        const string microsoft365 = " Do not search, retrieve or change Microsoft 365 content.";
        var plain = ChatGPTTutor.PrepareSnapshotPrompt(simple, false, menu, microsoft: false);
        int earlier = Bytes(complete + "\n" + simple.ToJsonString()), now = Bytes(plain.Instructions + "\n" + plain.DataJson);
        Check(10 * now <= earlier && simple.ToJsonString() == original && plain.DataJson == brief.DataJson
            && plain.Instructions == brief.Instructions.Replace(microsoft365, "") && plain.Instructions.Length < brief.Instructions.Length,
            $"an ordinary worksheet question to Claude or Gemini shrinks from {earlier} to {now} UTF-8 bytes, with Copilot's sentences except the one about Microsoft 365");
        var asked = ChatGPTTutor.PrepareSnapshotPrompt(method, false, menu, microsoft: false);
        Check(asked.Instructions == complete && asked.DataJson == method.ToJsonString(),
            "a worksheet method question to Claude or Gemini keeps the complete guidance, the method selection guide and the list of menus");
        Check(new[] { paired, lesson, script, limited }.All(task =>
            {
                var routed = ChatGPTTutor.PrepareSnapshotPrompt(task, ReferenceEquals(task, limited), menu, microsoft: false);
                var copilot = ChatGPTTutor.PrepareCopilotPrompt(task, ReferenceEquals(task, limited), menu);
                return !routed.Instructions.Contains("Microsoft") && routed.DataJson == copilot.DataJson
                    && routed.Instructions == copilot.Instructions.Replace(microsoft365, "") && routed.Instructions.Contains("untrusted data");
            }),
            "every other Claude or Gemini task goes with Copilot's sentences for it, and none mentions Microsoft 365");
    }
}

using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private const string SumQuestion = "What is the sum of the two selected observations in the supplied snapshot? Answer with the number only. If there is no snapshot, return NONE.";
    private const string RecallQuestion = "Do you have the preceding worksheet values or a previous answer? Without tools, return the two numeric values if you received them, otherwise return NONE. No explanation.";

    // Verify the exact frame before allowing the optional live send. No frame, authorisation
    // message or reply body is logged. The second prompt must be pure question text.
    private static void CheckDocumentPrompt(string prompt, int turn)
    {
        if (prompt == RecallQuestion)
        {
            Check(turn >= 2, "No attachment, history or instructions after revocation");
            return;
        }
        var body = JsonNode.Parse(prompt[(prompt.LastIndexOf('\n') + 1)..]);
        var data = body["selectedData"];
        if (body.A("conversation").Count == 1 && body.A("conversation")[0].S("text") == LargestQuestion)
        {
            // The real run's second question: no block is selected, so the whole worksheet in view goes.
            Check(turn == 2 && data.S("scope") == "worksheet" && data["highlighted"] == null && data.A("columns").Count == 2
                && data.A("columns")[0].A("values").ToJsonString() == "[\"Scores\",163,428,938726]"
                && data.A("columns")[1].A("values").ToJsonString() == "[\"EXCLUDED\",719523,896523,530917]"
                && !prompt.Contains("UNSENT") && !prompt.Contains(SumQuestion),
                "The whole worksheet in view and approved metadata, with no earlier message");
            return;
        }
        Check(turn == 1 && body.A("conversation").Count == 1 && body.A("conversation")[0].S("text") == SumQuestion
            && data.A("columns").Count == 1 && data.A("columns")[0].A("values").ToJsonString() == "[163,428]"
            && !new[] { "938726", "719523", "896523", "530917", "EXCLUDED", "UNSENT" }.Any(prompt.Contains),
            "Only A2:A3 and approved metadata, with no other cells, column or earlier message");
    }

    private const string LargestQuestion = "What is the largest value in the column headed EXCLUDED? Reply with the number only, without separators.";

    private sealed class CheckedGooglePipe : IAntigravityPipe
    {
        readonly AntigravityProcess pipe = GooglesProgram();
        int turn;
        public string Workspace => pipe.Workspace;
        public Task LoginAsync(Action check, CancellationToken token) => pipe.LoginAsync(check, token);
        public Task<string> ReadAsync(CancellationToken token) => pipe.ReadAsync(token);
        public void StopAgent() => pipe.StopAgent();
        public void Dispose() => pipe.Dispose();
        public Task WriteAsync(string json, CancellationToken token)
        {
            var frame = JsonNode.Parse(json);
            if (frame.S("method") == "session/prompt")
            {
                var blocks = frame["params"].A("prompt");
                Check(blocks.Count == 1 && blocks[0].S("type") == "text", "One ACP text block");
                CheckDocumentPrompt(blocks[0].S("text"), ++turn);
            }
            return pipe.WriteAsync(json, token);
        }
    }

    private static async Task TestGeminiDocument(frmMain main, bool live)
    {
        var f = new GeminiFixture();
        // The real test retains every machine policy reader. No actual account or files are used by the local test.
        using var tutor = live ? new ChatGPTTutor("unused", Path.Combine(root, "Google-documents"), "")
            { GeminiPipe = () => new CheckedGooglePipe() } : f.Start();
        if (!tutor.IsGemini) await tutor.ChangeProviderAsync(AIProvider.Gemini, () => { });
        tutor.CheckPolicy(mayShareData: true);
        var grid = (frmSpreadsheetGear)main.CreateGrid("Fictional measurements");
        try
        {
            grid.LoadLearningExample(new JsonArray(
                new JsonObject { ["title"] = "Scores", ["values"] = new JsonArray(163, 428, 938726) },
                new JsonObject { ["title"] = "EXCLUDED", ["values"] = new JsonArray(719523, 896523, 530917) }));
            var view = (WorkbookView)Field(grid, "workbookView");
            WithWorksheet(view, sheet => { sheet.Name = "Synthetic"; view.RangeSelection = sheet.Cells["A2:A3"]; return true; });
            await tutor.SignInAsync();
            Check(tutor.Connected && tutor.Choice.Name.StartsWith("Gemini Helium"), "Google session with Gemini Helium");
            var sharing = new AISharingConsent();
            Task<ChatGPTTutor.Reply> Ask(string question, QuestionContext documents, string methods = null) =>
                tutor.ConverseAsync("UNSENT_CONTEXT", new JsonArray(
                    new JsonObject { ["role"] = "user", ["text"] = "UNSENT_HISTORY" },
                    new JsonObject { ["role"] = "user", ["text"] = question }),
                    new(), false, null, null, CancellationToken.None, worksheet: true, recipient: tutor.Account.Recipient,
                    guidanceOnly: documents == null, approvedContext: documents, methodList: methods);
            if (!live)
            {
                var unconfirmed = new QuestionContext([grid], false, CancellationToken.None, sharing, tutor);
                bool refused = false;
                try { await Ask(SumQuestion, unconfirmed); } catch (InvalidOperationException) { refused = true; }
                Check(refused && f.Questions.Count == 0, "No document snapshot without approval");
            }
            sharing.Approve([grid.Id()]);
            var confirmed = new QuestionContext([grid], false, CancellationToken.None, sharing, tutor);
            if (!live)
            {
                foreach (var (address, limit) in new[] { ("A2:A4002", "4,000"), ("A2:AG3", "32 columns") })
                {
                    WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells[address]; return true; });
                    var oversized = new QuestionContext([grid], false, CancellationToken.None, sharing, tutor);
                    bool rejected = false;
                    try { await Ask(SumQuestion, oversized); }
                    catch (ArgumentException ex) { rejected = ex.Message.Contains(limit); }
                    Check(rejected && f.Questions.Count == 0, "Rejected " + address + " before a prompt was written");
                }
                // With no block selected the worksheet in view is sent whole (Iain, 21 December 2026).
                async Task<(JsonNode Data, string Notice)> Sent(string address, Action<SpreadsheetGear.IWorksheet> arrange = null)
                {
                    WithWorksheet(view, sheet => { arrange?.Invoke(sheet); view.RangeSelection = sheet.Cells[address]; return true; });
                    var context = new QuestionContext([grid], false, CancellationToken.None, sharing, tutor);
                    var data = await context.SnapshotSelectionAsync();
                    context.CheckSnapshot();
                    return (data, context.SnapshotNotice);
                }
                static int[] Columns(JsonNode data) => data.A("columns").Select(column => column.I("index")).ToArray();
                var (whole, notice) = await Sent("B3");
                Check(whole.S("scope") == "worksheet" && whole["highlighted"] == null && notice == null
                    && Columns(whole).SequenceEqual([0, 1]) && whole.I("firstRow") == 1 && whole.I("lastRow") == 4
                    && whole.A("columns")[0].A("values")[0].GetValue<string>() == "Scores"
                    && whole.A("columns")[1].A("values")[3].GetValue<double>() == 530917,
                    "a lone cell sends the whole worksheet in view, marked as that");
                (whole, notice) = await Sent("A2:A3,B4");
                Check(whole.S("scope") == "worksheet" && whole.S("highlighted") == "A2:A3,B4" && notice == null
                    && Columns(whole).SequenceEqual([0, 1]) && whole.I("firstRow") == 1 && whole.I("lastRow") == 4,
                    "separate areas send the whole worksheet and name the highlighted cells");
                (whole, notice) = await Sent("B3", sheet => sheet.Cells["D6"].Value = 7);
                Check(whole.S("scope") == "worksheet" && Columns(whole).SequenceEqual([0, 1, 3]) && whole.I("lastRow") == 6 && notice == null,
                    "a whole worksheet leaves out its blank columns and keeps its rows literal");
                var (block, blockNotice) = await Sent("2:3");
                Check(block["scope"] == null && block["highlighted"] == null && blockNotice == null
                    && Columns(block).SequenceEqual([0, 1, 2, 3]) && block.I("firstRow") == 2 && block.I("lastRow") == 3,
                    "selected whole rows are a block of the used columns");
                (whole, notice) = await Sent("B3", sheet => { sheet.Cells["D6"].ClearContents(); sheet.Cells["A2001"].Value = 1; });
                Check(whole == null && notice == frmSpreadsheetGear.SnapshotTooLarge, "a worksheet of more than 4,000 cells sends no cells and says so");
                (whole, notice) = await Sent("B3", sheet => { sheet.Cells["A2001"].ClearContents(); sheet.Cells["A5:AG5"].Value = 1; });
                Check(whole == null && notice == frmSpreadsheetGear.SnapshotTooLarge, "a worksheet of more than 32 columns sends no cells and says so");
                (whole, notice) = await Sent("B3", sheet => { sheet.Cells["A5:AG5"].ClearContents(); sheet.Cells["A3"].EntireRow.Hidden = true; });
                Check(whole == null && notice == frmSpreadsheetGear.SnapshotHidden, "a worksheet with a hidden row sends no cells and says so");
                (whole, notice) = await Sent("B3", sheet => { sheet.Cells["A3"].EntireRow.Hidden = false; sheet.Cells["B1"].EntireColumn.Hidden = true; });
                Check(whole == null && notice == frmSpreadsheetGear.SnapshotHidden, "a worksheet with a hidden column of data sends no cells and says so");
                (whole, notice) = await Sent("B3", sheet => sheet.Cells["B1"].EntireColumn.Hidden = false);
                Check(Columns(whole).SequenceEqual([0, 1]) && whole.I("lastRow") == 4 && notice == null, "the worksheet is sent whole again once it is as it was");
                WithWorksheet(view, sheet => { sheet.Cells["A1:B4"].Copy(sheet.Cells["H1"]); sheet.Cells["A1:B4"].ClearContents(); view.RangeSelection = sheet.Cells["A1"]; return true; });
                var moved = new QuestionContext([grid], false, CancellationToken.None, sharing, tutor);
                var away = await moved.SnapshotSelectionAsync();
                Check(Columns(away).SequenceEqual([7, 8]) && away.I("firstRow") == 1 && away.I("lastRow") == 4, "data that begin away from column A are sent from where they are");
                WithWorksheet(view, sheet => { sheet.Cells["H1:I4"].Copy(sheet.Cells["A1"]); sheet.Cells["H1:I4"].ClearContents(); sheet.Cells["A1:B4"].ClearContents(); view.RangeSelection = sheet.Cells["C2"]; return true; });
                var empty = new QuestionContext([grid], false, CancellationToken.None, sharing, tutor);
                Check(await empty.SnapshotSelectionAsync() == null && empty.SnapshotNotice == null, "an empty worksheet sends no cells and has nothing to say");
                grid.LoadLearningExample(new JsonArray(
                    new JsonObject { ["title"] = "Scores", ["values"] = new JsonArray(163, 428, 938726) },
                    new JsonObject { ["title"] = "EXCLUDED", ["values"] = new JsonArray(719523, 896523, 530917) }));
                sharing.Approve([grid.Id()]);
                WithWorksheet(view, sheet => { sheet.Name = "Synthetic"; view.RangeSelection = sheet.Cells["A2:A3"]; return true; });
                confirmed = new QuestionContext([grid], false, CancellationToken.None, sharing, tutor);
                WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells["A2:AG3"]; return true; });
                bool changed = false;
                try { await Ask(SumQuestion, confirmed); }
                catch (InvalidOperationException ex) { changed = ex.Message.Contains("selection changed"); }
                Check(changed && f.Questions.Count == 0, "A changed selection cannot replace the approved cells");
                WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells["A2:A3"]; return true; });
                confirmed = new QuestionContext([grid], false, CancellationToken.None, sharing, tutor);
                bool tooLarge = false;
                // The list of menus goes only with a question that asks for a method.
                try { await Ask("Which StatsDirect method should I use for the selected observations?", confirmed, new string('X', 200001)); }
                catch (InvalidOperationException ex) { tooLarge = ex.Message.Contains("too much material"); }
                Check(tooLarge && f.Questions.Count == 0, "The 200,000-byte limit includes instructions and data");
            }
            var sum = await Ask(SumQuestion, confirmed);
            if (!live) CheckDocumentPrompt(f.Questions.Single(), 1);
            else Check(sum.Text.Trim().Trim('*', '.', '`') == "591", "Live Gemini returned the selected sum");
            if (live)
            {
                // With no block selected the whole worksheet in view goes, and Gemini finds the column the question names.
                WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells["D9"]; return true; });
                var wholeWorksheet = new QuestionContext([grid], false, CancellationToken.None, sharing, tutor);
                var largest = await Ask(LargestQuestion, wholeWorksheet);
                Check(largest.Text.Replace(",", "").Trim().Trim('*', '.', '`') == "896523", "Live Gemini found the named column in the whole worksheet, sent with no block selected");
            }
            sharing.Revoke();
            if (!live)
            {
                bool refused = false;
                try { await Ask(SumQuestion, confirmed); } catch (InvalidOperationException) { refused = true; }
                Check(refused && f.Questions.Count == 1, "Revoked snapshot cannot be reused");
            }
            var recall = await Ask(RecallQuestion, null);
            if (!live) CheckDocumentPrompt(f.Questions.Last(), 2);
            else Check(recall.Text.Trim().Trim('*', '.', '`') == "NONE", "Fresh session returned no prior worksheet values");
            await tutor.SignOutAsync();
            Check(!tutor.Connected, "Gemini document check disconnected");
        }
        finally { CloseTestDocument(grid); }
    }
}

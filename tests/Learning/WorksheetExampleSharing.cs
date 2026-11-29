using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Security.Cryptography;

internal static partial class Program
{
    // The example workbook as distributed starts shared and confirmed in AI Assist; a change to it withdraws that.
    private static async Task TestWorksheetExampleSharing(frmMain main, LearningService service, string trace)
    {
        string shipped = Path.Combine(AppContext.BaseDirectory, "Data", "test.xlsx");
        Check(new FileInfo(shipped).Length == DistributedExample.Length
            && Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(shipped))) == DistributedExample.Sha256
            && DistributedExample.Matches(shipped),
            "the recorded length and SHA-256 are those of the example workbook this build distributes");
        string altered = Path.Combine(root, "example-altered.xlsx");
        byte[] bytes = File.ReadAllBytes(shipped);
        bytes[^1] ^= 1;
        File.WriteAllBytes(altered, bytes);
        Check(!DistributedExample.Matches(altered) && !DistributedExample.Matches(Path.Combine(root, "no-such-example.xlsx")),
            "a file of the same length with one byte changed, or a missing file, is not the distributed example");

        // AI Assist already open on another workbook: the pane follows the example's window before its file has loaded.
        var blank = (frmSpreadsheetGear)main.CreateGrid("Blank before the example");
        var following = await OpenWorksheetAssistant(main, service, blank);
        Check(!following.ShareWorkbook.Checked && !following.Acknowledge.Checked, "an ordinary new workbook starts unshared");
        main.OpenExampleWorkbook();
        await Wait(() => main.ActiveMdiChild is frmSpreadsheetGear { Text: "Example workbook" }, "the example opens while AI Assist is open");
        var followed = (frmSpreadsheetGear)main.ActiveMdiChild;
        try
        {
            await Wait(() => ReferenceEquals(Field(following, "script"), followed) && followed.IsDistributedExample
                && following.ShareWorkbook.Checked && following.Acknowledge.Checked && !service.Sharing.Accepts([followed.Id()])
                && ((Label)Field(following, "status")).Text == "The example workbook is shared, because it holds example data only.",
                "an open AI Assist pane that follows the example workbook ticks both boxes once the example has loaded, and says why");
            following.ShareWorkbook.Checked = false;
            var followedView = (WorkbookView)Field(followed, "workbookView");
            WithWorksheet(followedView, sheet => { followedView.RangeSelection = sheet.Cells["B2"]; return true; });
            await Task.Delay(300);
            Check(!following.ShareWorkbook.Checked, "after the user unticks sharing for the example, the pane does not tick it again");
            Check(((Label)Field(following, "status")).Text.Length == 0, "unticking example sharing clears the automatic sharing notice");
            blank.Activate();
            await Wait(() => ReferenceEquals(Field(following, "script"), blank), "the pane follows the blank workbook again");
            Check(!following.ShareWorkbook.Checked && !following.Acknowledge.Checked && !service.Sharing.Accepts([blank.Id()]),
                "the example's confirmation does not carry over to another workbook");
        }
        finally { CloseTestDocument(followed); CloseTestDocument(blank); }

        // AI Assist opened after the example has loaded.
        main.OpenExampleWorkbook();
        await Wait(() => main.ActiveMdiChild is frmSpreadsheetGear { Text: "Example workbook" }, "Help > Example workbook opens the example");
        var example = (frmSpreadsheetGear)main.ActiveMdiChild;
        try
        {
            Check(example.IsDistributedExample, "the example workbook as distributed is recognised when it opens");
            var pane = await OpenWorksheetAssistant(main, service, example);
            var status = (Label)Field(pane, "status");
            Check(pane.ShareWorkbook.Checked && pane.Acknowledge.Checked && !service.Sharing.Accepts([example.Id()])
                && status.Text == "The example workbook is shared, because it holds example data only.",
                "AI Assist starts with the unchanged example workbook confirmed only in its own conversation, and says why");

            var pristineReply = await WorksheetReply(pane, "WORKSHEET_AI_EXAMPLE_ORIGINAL");
            Check(pristineReply.B("read") && !service.Sharing.Accepts([example.Id()]),
                "the mock can read the unchanged example without granting session-wide sharing");

            var view = (WorkbookView)Field(example, "workbookView");
            WithWorksheet(view, sheet => { sheet.Cells["A2"].Value = "Entered by the user"; return true; });
            await Wait(() => !example.IsDistributedExample && !pane.ShareWorkbook.Checked && !pane.Acknowledge.Checked
                && !service.Sharing.Accepts([example.Id()]),
                "changing the example workbook turns its sharing off and withdraws the confirmation");
            Check(status.Text == "The example workbook has changed, so its sharing is off. Check its data and confirm sharing again.",
                "the pane says that the example workbook has changed and must be confirmed again");
            pane.ShareWorkbook.Checked = true;
            Check(!pane.Acknowledge.Checked && !service.Sharing.Accepts([example.Id()]),
                "sharing the changed example again takes the user's own confirmation");
            pane.ShareWorkbook.Checked = false;
        }
        finally { CloseTestDocument(example); }

        async Task<frmSpreadsheetGear> OpenExample()
        {
            main.OpenExampleWorkbook();
            await Wait(() => main.ActiveMdiChild is frmSpreadsheetGear { Text: "Example workbook" },
                "the Help command opens a fresh example workbook");
            return (frmSpreadsheetGear)main.ActiveMdiChild;
        }

        // Starting a new conversation must not leave the previous automatic approval in the session.
        var changed = await OpenExample();
        try
        {
            var pane = await OpenWorksheetAssistant(main, service, changed);
            Check(pane.ShareWorkbook.Checked && pane.Acknowledge.Checked, "the new-conversation test starts with the pristine example shared");
            pane.NewConversation();
            Check(!pane.ShareWorkbook.Checked && !pane.Acknowledge.Checked && !service.Sharing.Accepts([changed.Id()]),
                "New conversation clears the example approval");
            Check(((Label)Field(pane, "status")).Text.Length == 0, "New conversation clears the automatic sharing notice");
            const string cell = "FICTIONAL_CELL_AFTER_NEW_CONVERSATION";
            var view = (WorkbookView)Field(changed, "workbookView");
            WithWorksheet(view, sheet => { sheet.Cells["A2"].Value = cell; return true; });
            await Wait(() => !changed.IsDistributedExample, "editing the example ends its pristine status");
            pane.ShareWorkbook.Checked = true;
            string[] before = WorksheetAnalysisDataTraffic(trace);
            pane.Composer.Text = "WORKSHEET_AI_EXAMPLE_EDITED";
            await pane.SendAsync();
            Check(!pane.Acknowledge.Checked && before.SequenceEqual(WorksheetAnalysisDataTraffic(trace)),
                "after New conversation and a cell edit, ticking Share alone cannot send the question or cell");

            pane.Acknowledge.Checked = true;
            var reply = await WorksheetReply(pane, "WORKSHEET_AI_EXAMPLE_EDITED_CONFIRMED");
            Check(reply.B("read") && WorksheetAnalysisDataTraffic(trace).Skip(before.Length)
                .Any(line => line.Contains(cell, StringComparison.Ordinal)),
                "explicit confirmation of the edited example permits the mock to read the changed cell");
        }
        finally { CloseTestDocument(changed); }

        var renamedSheet = await OpenExample();
        try
        {
            var pane = await OpenWorksheetAssistant(main, service, renamedSheet);
            Check(pane.ShareWorkbook.Checked && pane.Acknowledge.Checked, "the sheet-rename test starts with the pristine example shared");
            const string sheetName = "FICTIONAL_RENAMED_EXAMPLE_TAB";
            var view = (WorkbookView)Field(renamedSheet, "workbookView");
            var activeQuestion = new QuestionContext([renamedSheet], true, CancellationToken.None, automaticExample: renamedSheet);
            // Use the sheet rename setter directly to exercise the validity check even before a UI refresh.
            WithWorksheet(view, sheet => { view.ActiveSheet.Name = sheetName; return true; });
            bool blocked = false;
            try { await activeQuestion.CallAsync("statsdirect_workspace", new()); }
            catch (OperationCanceledException) { blocked = true; }
            Check(blocked, "a question already holding the automatic approval cannot read the renamed sheet metadata");
            int before = WorksheetAnalysisDataTraffic(trace).Length;
            pane.Composer.Text = "WORKSHEET_AI_EXAMPLE_RENAMED_SHEET";
            await pane.SendAsync();
            Check(!renamedSheet.IsDistributedExample && !pane.ShareWorkbook.Checked && !pane.Acknowledge.Checked
                && !service.Sharing.Accepts([renamedSheet.Id()]),
                "renaming an example worksheet ends automatic sharing before the next question goes out");
            pane.ShareWorkbook.Checked = false;
            var reply = await WorksheetReply(pane, "WORKSHEET_AI_EXAMPLE_RENAMED_SHEET_QUESTION_ONLY");
            Check(!reply.B("read") && reply.A("ids").Count == 0 && WorksheetAnalysisDataTraffic(trace).Skip(before)
                .All(line => !line.Contains(sheetName, StringComparison.Ordinal)),
                "asking about the renamed worksheet without consent does not send its name to the mock");
        }
        finally { CloseTestDocument(renamedSheet); }

        const string filename = "FICTIONAL_RENAMED_EXAMPLE_FILE";
        string renamed = Path.Combine(root, filename + ".xlsx");
        File.Copy(shipped, renamed);
        Check(DistributedExample.Matches(renamed), "the copy's bytes still match the distributed example");
        var copied = (frmSpreadsheetGear)main.CreateGrid(renamed, false, null);
        try
        {
            var pane = await OpenWorksheetAssistant(main, service, copied);
            Check(copied.Text == filename && !copied.IsDistributedExample && !pane.ShareWorkbook.Checked
                && !pane.Acknowledge.Checked && !service.Sharing.Accepts([copied.Id()]),
                "opening a renamed copy through the ordinary file command does not confirm sharing");
            int before = WorksheetAnalysisDataTraffic(trace).Length;
            var reply = await WorksheetReply(pane, "WORKSHEET_AI_EXAMPLE_RENAMED_FILE");
            Check(!reply.B("read") && reply.A("ids").Count == 0 && WorksheetAnalysisDataTraffic(trace).Skip(before)
                .All(line => !line.Contains(filename, StringComparison.Ordinal)),
                "a question without consent sends neither the renamed copy's data nor its filename");
        }
        finally { CloseTestDocument(copied); }

        var saved = await OpenExample();
        try
        {
            var pane = await OpenWorksheetAssistant(main, service, saved);
            Check(pane.ShareWorkbook.Checked && pane.Acknowledge.Checked, "the Save As test starts with the pristine example shared");
            const string savedName = "FICTIONAL_EXAMPLE_SAVE_AS";
            string savedPath = Path.Combine(root, savedName + ".xlsx");
            var save = typeof(frmSpreadsheetGear).GetMethod("SaveWorkbookAs", Members)!;
            Check((bool)save.Invoke(saved, [savedPath]) && File.Exists(savedPath) && saved.Text == savedName,
                "Save As takes the workbook's new title from the selected filename");
            await Wait(() => !saved.IsDistributedExample && !pane.ShareWorkbook.Checked && !pane.Acknowledge.Checked,
                "Save As ends automatic sharing of the example");
            int before = WorksheetAnalysisDataTraffic(trace).Length;
            var reply = await WorksheetReply(pane, "WORKSHEET_AI_EXAMPLE_SAVE_AS");
            Check(!reply.B("read") && reply.A("ids").Count == 0 && WorksheetAnalysisDataTraffic(trace).Skip(before)
                .All(line => !line.Contains(savedName, StringComparison.Ordinal)),
                "a question sent without consent after Save As keeps the new filename out of the mock request");
        }
        finally { CloseTestDocument(saved); }
    }
}

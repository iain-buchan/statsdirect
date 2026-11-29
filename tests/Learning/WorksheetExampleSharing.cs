using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Security.Cryptography;

internal static partial class Program
{
    // The example workbook as distributed starts shared and confirmed in AI Assist; a change to it withdraws that.
    private static async Task TestWorksheetExampleSharing(frmMain main, LearningService service)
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
                && following.ShareWorkbook.Checked && following.Acknowledge.Checked && service.Sharing.Accepts([followed.Id()])
                && ((Label)Field(following, "status")).Text == "The example workbook is shared, because it holds example data only.",
                "an open AI Assist pane that follows the example workbook ticks both boxes once the example has loaded, and says why");
            following.ShareWorkbook.Checked = false;
            var followedView = (WorkbookView)Field(followed, "workbookView");
            WithWorksheet(followedView, sheet => { followedView.RangeSelection = sheet.Cells["B2"]; return true; });
            await Task.Delay(300);
            Check(!following.ShareWorkbook.Checked, "after the user unticks sharing for the example, the pane does not tick it again");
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
            Check(pane.ShareWorkbook.Checked && pane.Acknowledge.Checked && service.Sharing.Accepts([example.Id()])
                && status.Text == "The example workbook is shared, because it holds example data only.",
                "AI Assist starts with the unchanged example workbook shared and confirmed, and says why");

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
    }
}

using Microsoft.Web.WebView2.WinForms;
using StatsDirect.UI;

internal static partial class Program
{
    // The fault as it was seen in StatsDirect 5.3.26: a main menu opened over a report stayed on screen through Escape and through a
    // click in the report (see PageMenuChecks).
    static async Task CheckMenusOverReport(frmMain main, bool requireAlt = true)
    {
        int before = unhandled;
        var report = (Form)Call(main, "CreateReport");
        try
        {
            var view = Field(report, "view");
            await ((Task)Get(view, "Ready")).WaitAsync(TimeSpan.FromSeconds(45));
            await (Task)Call(view, "OpenHtmlAsync", "<p>Paired t test</p><p>Mean of differences = 56.111111</p>", "Menus over a report");
            report.Activate();
            var pages = new PageMenuChecks(main, (MenuStrip)Field(main, "mnuMain"), (ToolStripMenuItem)Field(main, "fileToolStripMenuItem"), (WebView2)Field(view, "Browser"), "a report",
                "(()=>{const r=document.querySelector('.report-body p').getBoundingClientRect();return [r.left+r.width/2,r.top+r.height/2];})()", Check, () => unhandled - before);
            await pages.MainMenu(requireAlt);
            Check(unhandled == before && !main.IsDisposed && !report.IsDisposed, "the main menu over a report closes without an error");
        }
        finally { await CloseReportForTest(report); }
    }
}

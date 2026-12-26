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
            await (Task)Call(view, "OpenHtmlAsync", "<p>Paired t test</p><p>Mean of differences = 56.111111</p><p><svg xmlns=\"http://www.w3.org/2000/svg\" width=\"400\" height=\"240\" viewBox=\"0 0 400 240\"><rect width=\"400\" height=\"240\" fill=\"#eef\"/></svg></p>", "Menus over a report");
            report.Activate();
            var pages = new PageMenuChecks(main, (MenuStrip)Field(main, "mnuMain"), (ToolStripMenuItem)Field(main, "fileToolStripMenuItem"), (WebView2)Field(view, "Browser"), "a report",
                "(()=>{const r=document.querySelector('.report-body p').getBoundingClientRect();return [r.left+r.width/2,r.top+r.height/2];})()", Check, () => unhandled - before);
            await pages.MainMenu(requireAlt);
            Check(unhandled == before && !main.IsDisposed && !report.IsDisposed, "the main menu over a report closes without an error");
            await ChartMenuCloses(pages, view, "the menu of a chart");
            Check(unhandled == before && !report.IsDisposed, "the menu of a chart closes without an error");
        }
        finally { await CloseReportForTest(report); }
    }

    /// <summary>The menu that a right-click on a chart in a report opens: Escape closes it, and so does a click elsewhere in the report.</summary>
    static Task ChartMenuCloses(PageMenuChecks pages, object view, string name)
    {
        var browser = (WebView2)Field(view, "Browser");
        ToolStripDropDown Shown() => (ToolStripDropDown)Field(view, "contextMenu");
        return pages.Popup(name, async () =>
        {
            var earlier = Shown();
            var at = System.Text.Json.JsonSerializer.Deserialize<double[]>(await browser.CoreWebView2.ExecuteScriptAsync(
                "(()=>{const c=[...document.querySelectorAll('.report-body svg')].at(-1);c.scrollIntoView({block:'center'});const r=c.getBoundingClientRect();return [r.left+r.width/2,r.top+r.height/2];})()"));
            await Task.Delay(75);
            foreach (string type in new[] { "mousePressed", "mouseReleased" })
                await browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", System.Text.Json.JsonSerializer.Serialize(
                    new { type, x = at[0], y = at[1], button = "right", buttons = type == "mousePressed" ? 2 : 0, clickCount = 1 }));
            for (var until = DateTime.UtcNow.AddSeconds(10); DateTime.UtcNow < until; await Task.Delay(20))
                if (Shown() is { IsDisposed: false, Visible: true } now && now != earlier) return now;
            throw new TimeoutException("A right-click on a chart did not open its menu.");
        });
    }
}

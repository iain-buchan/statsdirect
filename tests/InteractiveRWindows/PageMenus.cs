using StatsDirect.UI;

internal static partial class Program
{
    // The main menu and the More menu over the R page (StatsDirect 5.3.26: see PageMenuChecks).
    static async Task CheckMenusOverPage(frmMain main, ConsoleHost host, bool requireAlt = false)
    {
        int before = unhandled;
        var pages = new PageMenuChecks(main, (MenuStrip)Get(main, "mnuMain")!, (ToolStripMenuItem)Get(main, "fileToolStripMenuItem")!, host.Browser, "the R page",
            "(()=>{const r=document.getElementById('transcript').getBoundingClientRect();return [r.left+r.width/2,r.top+r.height/2];})()", Check, () => unhandled - before);
        host.Document.Activate();
        await pages.MainMenu(requireAlt);
        ContextMenuStrip? More() => Get(host.Document, "rMoreMenu") as ContextMenuStrip;
        await pages.Popup("the More menu", async () =>
        {
            var earlier = More();
            await host.JS("document.getElementById('windows-more').click()");
            await Wait(() => More() is { Visible: true } shown && shown != earlier, "More did not open its menu.");
            return More()!;
        });
        Check(unhandled == before && !main.IsDisposed, "the menus over the R page close without an error");
    }
}

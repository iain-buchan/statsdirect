using StatsDirect.UI;
using System.Runtime.InteropServices;

internal static partial class Program
{
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    // StatsDirect 5.3.24 stopped with "Cannot access a disposed object" when the More menu was open and
    // the user clicked outside the R page (the title bar, the main menu, a tab): the menu was disposed in
    // its Closed event, and WinForms' menu filter still used it after raising that event.
    static async Task CheckMoreMenu(frmMain main, ConsoleHost host)
    {
        int before = unhandled;
        ContextMenuStrip? Menu() => Get(host.Document, "rMoreMenu") as ContextMenuStrip;
        async Task Open()
        {
            var earlier = Menu();
            await host.JS("document.getElementById('windows-more').click()");
            await Wait(() => Menu() is { Visible: true } shown && shown != earlier, "More did not open its menu.");
        }
        async Task ClickOutside(ContextMenuStrip menu)
        {
            // A mouse message in the UI thread's queue for a window that is not the menu: what WinForms'
            // menu filter sees when the user clicks the title bar, the main menu or a tab.
            PostMessage(main.Handle, 0x0201, IntPtr.Zero, IntPtr.Zero);
            PostMessage(main.Handle, 0x0202, IntPtr.Zero, IntPtr.Zero);
            await Wait(() => !menu.Visible, "A click outside the R page did not close the More menu.");
            await host.TwoFrames();
        }
        await Open();
        var first = Menu()!;
        Check(first.Items.Cast<ToolStripItem>().Any(item => item.Text == "Clear output"), "More opens the R session commands menu");
        await ClickOutside(first);
        Check(unhandled == before && !main.IsDisposed, "a click outside the R page closes the More menu without an error");
        // More clicked while its menu is open reaches the page, not WinForms: the open menu is replaced.
        await Open();
        var second = Menu()!;
        await Open();
        var third = Menu()!;
        Check(!second.Visible && third.Visible, "More clicked again replaces the open menu");
        await ClickOutside(third);
        Check(unhandled == before && !main.IsDisposed, "the replaced More menu also closes without an error");
    }
}

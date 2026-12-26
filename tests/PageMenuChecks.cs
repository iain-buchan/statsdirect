#nullable enable
using Microsoft.Web.WebView2.WinForms;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

/// <summary>
/// Menus over a page, for the suites that run the actual main window (linked into each by its project file).
/// StatsDirect 5.3.26: a main menu opened over a report stayed on screen through Escape and through a click in the report, and
/// the arrow keys did not move through it. A page is drawn by WebView2 in a window of another process, so WinForms' menu filter
/// saw neither the keys nor the click; that held for every menu over every page. Here a key goes to the window that has the
/// keyboard and a click to the page's own window, as the user's do.
/// </summary>
/// <param name="page">How the checks name the page: "the R page", "a report".</param>
/// <param name="clickPoint">A script giving [x, y], in the page's own units, of a point where a click does nothing but take the keyboard.</param>
/// <param name="faults">The number of errors that reached the UI thread since the checks began.</param>
internal sealed class PageMenuChecks(Form main, MenuStrip menu, ToolStripMenuItem file, WebView2 browser, string page, string clickPoint, Action<bool, string> check, Func<int> faults)
{
    private delegate bool WindowVisitor(IntPtr window, IntPtr state);
    [DllImport("user32.dll")] private static extern IntPtr GetFocus();
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, WindowVisitor visitor, IntPtr state);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int length);

    internal static bool IsForeground(Form window) => GetForegroundWindow() == window.Handle;

    private static bool InPage(IntPtr window) => window != IntPtr.Zero && GetWindowThreadProcessId(window, out uint process) != 0 && process != (uint)Environment.ProcessId;
    private bool MainMenuInUse() => menu.Items.Cast<ToolStripItem>().Any(item => item.Selected || item.Pressed);
    private static async Task Wait(Func<bool> condition, string why, int milliseconds = 5000)
    {
        for (var watch = Stopwatch.StartNew(); !condition(); await Task.Delay(30))
            if (watch.ElapsedMilliseconds > milliseconds) throw new TimeoutException(why);
    }

    private async Task PageHasKeyboard(string why)
    {
        await Wait(() => InPage(GetFocus()) && browser.ContainsFocus, why);
        for (var watch = Stopwatch.StartNew(); await browser.CoreWebView2.ExecuteScriptAsync("document.hasFocus()").WaitAsync(TimeSpan.FromSeconds(5)) != "true"; await Task.Delay(30))
            if (watch.ElapsedMilliseconds > 5000) throw new TimeoutException(why);
    }

    // The program is given the time a user takes before the next key or click. No check fails here.
    private static async Task Settle()
    {
        for (var watch = Stopwatch.StartNew(); InPage(GetFocus()) && watch.ElapsedMilliseconds < 1500;) await Task.Delay(30);
        await Task.Delay(60);
    }

    private static void Key(Keys key, bool system = false)
    {
        IntPtr to = GetFocus();
        PostMessage(to, system ? 0x0104u : 0x0100u, (IntPtr)(int)key, (IntPtr)(system ? 0x20380001 : 0x00010001));
        PostMessage(to, system ? 0x0105u : 0x0101u, (IntPtr)(int)key, unchecked((IntPtr)(long)(system ? 0xC0380001 : 0xC0010001)));
    }

    private async Task ClickInPage()
    {
        // Chromium gives a page a window of its own a little after the page has come into view, and not always: without one the
        // click goes to the browser's window, as the user's does.
        IntPtr window = IntPtr.Zero, around = IntPtr.Zero;
        for (var watch = Stopwatch.StartNew(); window == IntPtr.Zero && watch.ElapsedMilliseconds < 1500; await Task.Delay(30))
            EnumChildWindows(browser.Handle, (child, _) =>
            {
                var name = new StringBuilder(64);
                GetClassName(child, name, name.Capacity);
                if (name.ToString() == "Chrome_WidgetWin_1") around = child;
                if (name.ToString() == "Chrome_RenderWidgetHostHWND") window = child;
                return window == IntPtr.Zero;
            }, IntPtr.Zero);
        if (window == IntPtr.Zero) window = around;
        if (window == IntPtr.Zero) throw new InvalidOperationException(page + " has no window to click.");
        string pointJson = await browser.CoreWebView2.ExecuteScriptAsync($"(()=>{{const p={clickPoint};return [p[0]*devicePixelRatio,p[1]*devicePixelRatio];}})()")
            .WaitAsync(TimeSpan.FromSeconds(5));
        var at = JsonSerializer.Deserialize<double[]>(pointJson)!;
        IntPtr point = (IntPtr)(((int)Math.Round(at[1]) << 16) | (int)Math.Round(at[0]));
        PostMessage(window, 0x0200, IntPtr.Zero, point);
        PostMessage(window, 0x0201, (IntPtr)1, point);
        PostMessage(window, 0x0202, IntPtr.Zero, point);
    }

    private async Task OpenFileByMouse()
    {
        var item = file.Bounds;
        IntPtr point = (IntPtr)(((item.Top + item.Height / 2) << 16) | (item.Left + item.Width / 2));
        PostMessage(menu.Handle, 0x0200, IntPtr.Zero, point);
        PostMessage(menu.Handle, 0x0201, (IntPtr)1, point);
        PostMessage(menu.Handle, 0x0202, IntPtr.Zero, point);
        await Wait(() => file.DropDown.Visible, "A click on File did not open its menu.");
        await Settle();
    }

    /// <summary>The main menu over the page: Escape, the arrow keys, a click in the page, and Alt.</summary>
    internal async Task MainMenu(bool requireAlt = false)
    {
        browser.Focus();
        await PageHasKeyboard($"{page} did not take the keyboard.");

        await OpenFileByMouse();
        Key(Keys.Escape);
        await Wait(() => !file.DropDown.Visible, $"Escape did not close a main menu opened by mouse over {page}.");
        // Escape closes the list; a second one puts the menu down if its name is still taken up
        await Settle();
        if (MainMenuInUse()) Key(Keys.Escape);
        await Wait(() => !MainMenuInUse(), $"Escape did not put down the main menu over {page}.");
        check(!file.DropDown.Visible, $"Escape closes a main menu opened by mouse over {page}");
        await PageHasKeyboard($"{page} did not get the keyboard back after its menu closed.");
        check(faults() == 0, $"{page} has the keyboard again when the menu has closed");

        await OpenFileByMouse();
        Key(Keys.Down);
        await Wait(() => file.DropDownItems.Cast<ToolStripItem>().Any(item => item.Selected), $"The Down key did not move into a main menu opened over {page}.");
        check(file.DropDown.Visible, $"the arrow keys move through a main menu opened over {page}");
        await ClickInPage();
        await Wait(() => !file.DropDown.Visible && !MainMenuInUse(), $"A click in {page} did not close the main menu.");
        await PageHasKeyboard($"{page} did not keep the keyboard after a click in it closed the menu.");
        check(faults() == 0, $"a click in {page} closes the main menu and leaves the keyboard in the page");

        // A command chosen from the menu runs, as it did before the keyboard was held for the menu, with the keyboard in the page.
        var command = new ToolStripMenuItem("Keyboard check");
        bool? inPage = null;
        command.Click += (_, _) => inPage = InPage(GetFocus());
        file.DropDownItems.Insert(0, command);
        try
        {
            await OpenFileByMouse();
            var item = command.Bounds;
            IntPtr point = (IntPtr)(((item.Top + item.Height / 2) << 16) | (item.Left + item.Width / 2));
            PostMessage(file.DropDown.Handle, 0x0200, IntPtr.Zero, point);
            PostMessage(file.DropDown.Handle, 0x0201, (IntPtr)1, point);
            PostMessage(file.DropDown.Handle, 0x0202, IntPtr.Zero, point);
            await Wait(() => inPage != null, $"A click on a command in a main menu over {page} did not run it.");
            await Wait(() => !file.DropDown.Visible, $"A main menu over {page} stayed open after its command was chosen.");
        }
        finally { file.DropDownItems.Remove(command); command.Dispose(); }
        check(inPage == true, $"a command chosen from a main menu over {page} runs with the keyboard in the page");
        await PageHasKeyboard($"{page} did not keep the keyboard after a command was chosen from the menu.");

        // Alt reaches the main menu only in the foreground window, so a strict run must obtain it.
        if (requireAlt && !IsForeground(main))
        {
            main.Activate();
            await Wait(() => IsForeground(main),
                $"Alt over {page} was not exercised. Run the suite on an unlocked desktop with its main window in front.", 15000);
            await PageHasKeyboard($"{page} did not take the keyboard after its window came to the foreground.");
        }
        if (!IsForeground(main))
        {
            if (requireAlt)
                throw new InvalidOperationException($"Alt over {page} was not exercised. Run the suite on an unlocked desktop with its main window in front.");

            Console.WriteLine($"SKIP Alt on the main menu over {page}: the suite's window is not in front");
            return;
        }
        Key(Keys.Menu, system: true);
        await Wait(MainMenuInUse, $"Alt did not take up the main menu over {page}.");
        await Settle();
        var first = menu.Items.Cast<ToolStripItem>().First(item => item.Selected);
        Key(Keys.Right);
        await Wait(() => !first.Selected && MainMenuInUse(), $"The Right key did not move along the main menu taken up with Alt over {page}.");
        Key(Keys.Escape);
        await Wait(() => !MainMenuInUse(), $"Escape did not put down the main menu taken up with Alt over {page}.");
        await PageHasKeyboard($"{page} did not get the keyboard back after Alt and Escape.");
        check(faults() == 0, $"Alt, the arrow keys and Escape work on the main menu over {page}");
    }

    /// <summary>A menu that the page's own window shows over it: Escape closes it, and so does a click elsewhere in the page.</summary>
    internal async Task Popup(string name, Func<Task<ToolStripDropDown>> open)
    {
        browser.Focus();
        await PageHasKeyboard($"{page} did not take the keyboard.");
        var shown = await open();
        await Settle();
        Key(Keys.Escape);
        await Wait(() => !shown.Visible, $"Escape did not close {name} over {page}.");
        await PageHasKeyboard($"{page} did not get the keyboard back after {name} closed.");
        check(faults() == 0, $"Escape closes {name} of {page}");
        shown = await open();
        await Settle();
        await ClickInPage();
        await Wait(() => !shown.Visible, $"A click elsewhere in {page} did not close {name}.");
        await PageHasKeyboard($"{page} did not keep the keyboard after a click in it closed {name}.");
        check(faults() == 0, $"a click elsewhere in {page} closes {name}");
    }
}

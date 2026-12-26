using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.WinForms;
using StatsDirect.UI;

internal static partial class Program
{
    [StructLayout(LayoutKind.Sequential)]
    struct ThreadInput { public int Size, Flags; public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret; public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", EntryPoint = "GetGUIThreadInfo")] static extern bool ThreadInputState(uint thread, ref ThreadInput state);
    [DllImport("user32.dll")] static extern IntPtr SetActiveWindow(IntPtr window);

    /// <summary>
    /// A document that comes back to the front has the keyboard at once, without a click in it: letters go into a report where its caret was.
    /// They used to be lost, because the row of tabs or the report's Save button had the keyboard. Each key goes to the window that Windows
    /// says has the keyboard.
    /// </summary>
    static async Task CheckTabKeyboard(frmMain main, object app)
    {
        var tabs = (TabControl)Field(main, "tabWindows");
        TabPage Tab(Form child) => (TabPage)Get(child.Tag, "TabPage");
        async Task Until(Func<bool> yes) { for (int i = 0; i < 160 && !yes(); i++) await Task.Delay(25); }
        IntPtr Keyboard() { var state = new ThreadInput { Size = Marshal.SizeOf<ThreadInput>() }; return ThreadInputState(ThisThread(), ref state) ? state.Focus : IntPtr.Zero; }
        async Task Press(string letters)
        {
            SetKeyboardState(new byte[256]);   // no Ctrl or Shift from somebody who types on the computer meanwhile
            foreach (char letter in letters)
            {
                var window = Keyboard();
                PostMessage(window, 0x100, char.ToUpper(letter), 1); PostMessage(window, 0x101, char.ToUpper(letter), unchecked((nint)0xC0000001));
                await Task.Delay(40);
            }
            await Task.Delay(120);
        }
        // A key by its number, as Windows sends it. The keys held down are what GetKeyState answers meanwhile.
        async Task Key(int key, params int[] held)
        {
            var state = new byte[256]; foreach (int one in held) state[one] = 0x80;
            SetKeyboardState(state);
            int extended = key is >= 0x21 and <= 0x2E ? 0x01000000 : 0; var window = Keyboard();
            PostMessage(window, 0x100, key, extended | 1); PostMessage(window, 0x101, key, unchecked((nint)0xC0000001) | extended);
            await Task.Delay(250);
            SetKeyboardState(new byte[256]);
        }
        void ClickTab(Form child)
        {
            var box = tabs.GetTabRect(tabs.TabPages.IndexOf(Tab(child))); int at = (box.Top + box.Height / 2) << 16 | (box.Left + box.Width / 2);
            SendToWindow(tabs.Handle, 0x201, 1, at); SendToWindow(tabs.Handle, 0x202, 0, at);
        }
        void ChooseInWindowMenu(Form child)
        {
            var list = main.MainMenuStrip.MdiWindowListItem;
            list.ShowDropDown();
            list.DropDownItems.OfType<ToolStripMenuItem>().First(i => i.Text.Replace("&", "").EndsWith(child.Text, StringComparison.Ordinal)).PerformClick();
        }
        var ways = new (string Name, Action<Form> Go)[] { ("its tab", ClickTab), ("the Window menu", ChooseInWindowMenu), ("the program", child => child.Activate()) };
        async Task Go(Action<Form> way, Form child) { way(child); await Until(() => main.ActiveMdiChild == child); await Task.Delay(350); }

        var grid = (Form)Call(main, "CreateGrid");
        var cells = (Control)Field(grid, "workbookView");
        var report = (Form)Call(main, "CreateReport");
        var view = Field(report, "view");
        var browser = (WebView2)Field(view, "Browser");
        await ((Task)Get(view, "Ready")).WaitAsync(TimeSpan.FromSeconds(45));
        async Task<JsonElement> Page(string script) => JsonDocument.Parse(await browser.CoreWebView2.ExecuteScriptAsync(script)).RootElement;
        async Task<string> Text() => (await Page("document.getElementById('results').innerText.replace(/\\s+/g,' ').trim()")).GetString();
        async Task Open(string html) { await (Task)Call(view, "OpenHtmlAsync", html, "Keyboard"); await Task.Delay(100); }
        async Task Click(string place)
        {
            browser.Focus(); await Task.Delay(60);
            var at = await Page(place);
            foreach (string type in new[] { "mousePressed", "mouseReleased" })
                await browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", JsonSerializer.Serialize(new { type, x = at[0].GetDouble(), y = at[1].GetDouble(), button = "left", clickCount = 1 }));
            await Task.Delay(120);
        }
        // Between "abc" and what follows it
        const string caret = "(()=>{const w=document.createTreeWalker(document.getElementById('results'),NodeFilter.SHOW_TEXT);let n;while((n=w.nextNode()))if(n.data.includes('differences abc')){const g=document.createRange();g.setStart(n,n.data.indexOf('differences abc')+15);g.collapse(true);const b=g.getBoundingClientRect();return [b.left+0.4,b.top+b.height/2];}})()";
        async Task Letter(string name)
        {
            string before = await Text();
            await Press("x");
            string after = await Text();
            Check(main.ActiveMdiChild == report && after == before.Replace("differences abc", "differences abcx"), $"{name}: a letter goes into the report where its caret was" + (after == before ? " (lost)" : ""));
        }

        await Open("<p>Paired t test</p><p>Mean of differences abcdef end</p>");
        await Click(caret); await Letter("no change of window");
        foreach (var (name, go) in ways)
        {
            await Click(caret);
            await Go(go, grid);
            Check(cells.ContainsFocus, $"to the worksheet by {name}: its cells have the keyboard");
            await Go(go, report);
            await Letter($"back from the worksheet by {name}");
        }
        await Click(caret);
        ((Form)Call(main, "CreateGrid")).Close(); await Until(() => main.ActiveMdiChild == report); await Task.Delay(350);
        await Letter("another workbook closed");
        await Click(caret); ClickTab(report); await Task.Delay(350); await Letter("a click on its own tab");
        await Click(caret);
        using (var box = new Form { StartPosition = FormStartPosition.Manual, Location = main.Location }) { box.Shown += async (_, _) => { await Task.Delay(120); box.Close(); }; box.ShowDialog(main); }
        await Task.Delay(300); await Letter("a dialog closed");
        await Click(caret);
        using (var other = new Form { StartPosition = FormStartPosition.Manual, Location = main.Location }) 
        {
            other.Show(); SetActiveWindow(other.Handle); await Task.Delay(200);
            Check(Keyboard() == other.Handle, "another window of Windows has the keyboard");
            SetActiveWindow(main.Handle); await Task.Delay(300); await Letter("back from another window of Windows");
        }

        // Someone who goes to the row of tabs with the keyboard or a screen reader stays there: arrow keys choose a window, Enter goes into it.
        await Click(caret); await Go(ClickTab, grid);
        tabs.Focus(); await Task.Delay(300);
        Check(tabs.Focused && main.ActiveMdiChild == grid, "the row of tabs keeps the keyboard when someone goes to it");
        int step = tabs.TabPages.IndexOf(Tab(report)) > tabs.TabPages.IndexOf(Tab(grid)) ? 0x27 : 0x25;
        for (int round = 0; round < 3; round++)
        {
            await Key(step); await Until(() => main.ActiveMdiChild == report); await Task.Delay(350);
            Check(tabs.Focused && main.ActiveMdiChild == report, "an arrow key in the row brings the next window to the front, and the row keeps the keyboard");
            await Key(step == 0x27 ? 0x25 : 0x27); await Until(() => main.ActiveMdiChild == grid); await Task.Delay(350);
            Check(tabs.Focused && main.ActiveMdiChild == grid, "and the other arrow key brings the earlier one back");
        }
        using (var other = new Form { StartPosition = FormStartPosition.Manual, Location = main.Location })
        {
            other.Show(); SetActiveWindow(other.Handle); await Task.Delay(200); SetActiveWindow(main.Handle); await Task.Delay(300);
            Check(tabs.Focused, "back from another window of Windows, the row still has the keyboard");
        }
        await Key(0x0D);
        Check(cells.ContainsFocus, "Enter in the row goes into the worksheet");
        tabs.Focus(); await Task.Delay(200);
        SetKeyboardState(new byte[256]); PostMessage(tabs.Handle, 0x100, step, 0x01000001); PostMessage(tabs.Handle, 0x100, 0x0D, 1); await Until(() => main.ActiveMdiChild == report); await Task.Delay(350);
        await Letter("an arrow key and Enter at once in the row of tabs");

        // The Tab key itself goes on to the first button of the page; a window chosen with Ctrl+Tab has its caret.
        const string firstButton = "(()=>{const all=[...document.querySelectorAll('button,select,input,a[href],[tabindex]')].filter(n=>!n.disabled&&n.tabIndex>=0&&n.getClientRects().length);return document.activeElement===all[0]?'first':document.activeElement.id||document.activeElement.className||document.activeElement.nodeName})()";
        await Click(caret); Call(report, "EditFind"); await Task.Delay(150);
        var finder = (Control)Field(report, "findBar");
        for (int press = 0; press < 12 && finder.ContainsFocus; press++) await Key(9);
        string reached = (await Page(firstButton)).GetString();
        Check(browser.ContainsFocus && reached == "first", "Tab from the Find bar goes to the first button of the report" + (reached == "first" ? "" : $" (it went to {reached})"));
        Call(finder, "Close"); await Task.Delay(150);
        // After its last button the page goes on with its first, and before its first with its last, at one press each.
        const string buttons = "const all=[...document.querySelectorAll('button,select,input,a[href],[tabindex]')].filter(n=>!n.disabled&&n.tabIndex>=0&&n.getClientRects().length);";
        async Task<string> TabInPage(int modifiers)
        {
            foreach (string type in new[] { "rawKeyDown", "keyUp" })
                await browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", JsonSerializer.Serialize(new { type, key = "Tab", code = "Tab", windowsVirtualKeyCode = 9, modifiers }));
            await Task.Delay(200);
            return (await Page("(()=>{" + buttons + "const at=all.indexOf(document.activeElement);return document.hasFocus()?at===0?'first':at===all.length-1?'last':'number '+at:'nowhere'})()")).GetString();
        }
        await Page("(()=>{" + buttons + "all.at(-1).focus()})()");
        string onward = await TabInPage(0), back = await TabInPage(8);
        Check(onward == "first" && back == "last", $"Tab at the last button of the report goes to its first, and Shift+Tab there to its last (went to {onward}, {back})");
        await Click(caret); await Go(ClickTab, grid);
        await Go(child => { var state = new byte[256]; state[9] = state[0x11] = 0x80; SetKeyboardState(state); child.Activate(); }, report);
        SetKeyboardState(new byte[256]); await Letter("back from the worksheet with Ctrl and Tab held");

        // A window chosen just after a tab was clicked is the newer choice.
        var third = (Form)Call(main, "CreateGrid"); await Task.Delay(300);
        await Go(ClickTab, grid); ClickTab(report); third.Activate(); await Task.Delay(400);
        Check(main.ActiveMdiChild == third && tabs.SelectedTab == Tab(third) && ((Control)Field(third, "workbookView")).ContainsFocus, "a window chosen just after a tab was clicked stays in front with the keyboard");
        await Go(ClickTab, report); third.Close(); await Task.Delay(350);
        Check(main.ActiveMdiChild == report, "and a workbook behind it can be closed");
        third = (Form)Call(main, "CreateGrid"); await Task.Delay(300);
        third.Close(); grid.Activate(); await Task.Delay(400);
        Check(main.ActiveMdiChild == grid && tabs.SelectedTab == Tab(grid) && cells.ContainsFocus, "a window chosen just after another was closed stays in front with the keyboard");
        await Go(ClickTab, report);

        // What is opened just after a tab was clicked has the keyboard, over that tab's window: the window has come forward before the next key or click.
        async Task NextInput()
        {
            var ran = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            main.BeginInvoke(() => ran.TrySetResult());
            await ran.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        ClickTab(grid); await NextInput(); Call(app, "ShowCalculator"); await Task.Delay(300);
        Check(main.ActiveMdiChild == grid && ((Control)Get(app, "CalculatorView")).ContainsFocus, "the calculator opened just after a tab was clicked has the keyboard, over that tab's window");
        Call(Get(Field(app, "calculator"), "Session"), "Hide"); await Task.Delay(150);
        ClickTab(report); await NextInput(); Call(report, "EditFind"); await Task.Delay(300);
        Check(main.ActiveMdiChild == report && ((Control)Field(report, "findBar")).ContainsFocus, "Find opened just after a tab was clicked has the keyboard, in that tab's window");
        Call(Field(report, "findBar"), "Close"); await Task.Delay(150);
        using (var next = new Form { StartPosition = FormStartPosition.Manual, Location = main.Location, ShowInTaskbar = false })
        {
            var box = new TextBox(); next.Controls.Add(box);
            ClickTab(grid); await NextInput(); next.Show(); SetActiveWindow(next.Handle); box.Focus(); await Task.Delay(300);
            Check(box.Focused && main.ActiveMdiChild == grid, "another window opened just after a tab was clicked has the keyboard, and that tab's window is in front behind it");
            SetActiveWindow(main.Handle);
        }
        await Task.Delay(150); ClickTab(grid); await NextInput(); tabs.Focus(); await Task.Delay(300);
        Check(tabs.Focused && main.ActiveMdiChild == grid, "someone who goes to the row of tabs just after a tab was clicked stays there");
        await Go(ClickTab, report);

        // A pane that is closed gives the keyboard to the document in front, which need not be the one that it was opened over.
        var help = Field(app, "htmlHelp"); var calculator = Field(app, "calculator"); var learning = Get(main, "Learning");
        var panes = new (string Name, Func<Form, Task<Control>> Open, Action Close)[]
        {
            ("the calculator", _ => { Call(app, "ShowCalculator"); return Task.FromResult((Control)Get(app, "CalculatorView")); }, () => Call(Get(calculator, "Session"), "Hide")),
            ("Help", async _ => { Call(app, "ShowHelp", main, "1020"); var shown = Get(help, "View"); await ((Task)Get(shown, "Ready")).WaitAsync(TimeSpan.FromSeconds(30)); return (Control)shown; }, () => Call(help, "Hide")),
            ("AI Assist", async over => { if (over == grid) Call(learning, "ShowWorksheetAI", grid); else Call(learning, "ShowReportAI", report, null); await Task.Delay(300); return (Control)Field(Field(learning, "ai"), "Composer"); }, () => Call(Field(learning, "ai"), "Hide")),
        };
        async Task HeldAndClosed(string name, Func<Form, Task<Control>> open, Form over, Action close)
        {
            var pane = await open(main.ActiveMdiChild); await Task.Delay(250);
            if (over != null) await Go(ClickTab, over);
            pane.Focus(); await Task.Delay(120);
            Check(pane.ContainsFocus, $"{name} has the keyboard while it is used");
            close(); await Task.Delay(350);
        }
        foreach (var (name, open, close) in panes)
        {
            await Click(caret);
            await HeldAndClosed(name, open, null, close);
            await Letter($"{name} closed");
            await Click(caret);
            await Go(ClickTab, grid); await HeldAndClosed(name, open, report, close);
            await Letter($"{name} opened over the worksheet and closed over the report");
            await Go(ClickTab, grid); await HeldAndClosed(name, open, null, close);
            Check(cells.ContainsFocus, $"{name} closed over the worksheet: its cells have the keyboard");
            await Go(ClickTab, report);
        }
        // One that is closed while the document has the keyboard leaves it there.
        await Click(caret); Call(app, "ShowCalculator"); await Task.Delay(200); await Click(caret); Call(Get(calculator, "Session"), "Hide"); await Task.Delay(300);
        await Letter("the calculator closed while the report has the keyboard");

        // One that is closed by the program leaves the keyboard where someone is typing: in the Find bar or in another pane.
        Call(report, "EditFind"); await Task.Delay(150); Call(app, "ShowCalculator"); await Task.Delay(200);
        ((Control)Field(finder, "txtFind")).Focus(); await Task.Delay(100); Call(Get(calculator, "Session"), "Hide"); await Task.Delay(300);
        Check(finder.ContainsFocus, "the calculator closed while Find has the keyboard: Find keeps it");
        Call(finder, "Close"); await Task.Delay(150);

        // The same for a pane in a window of its own.
        await Click(caret); Call(app, "ShowCalculator"); await Task.Delay(200);
        await (Task)Call(Get(calculator, "Session"), "ToggleModeAsync"); await Task.Delay(250);
        var apart = (Control)Get(app, "CalculatorView");
        Check(apart.FindForm() != main && apart.ContainsFocus, "the calculator popped out into its own window has the keyboard");
        Call(Get(calculator, "Session"), "Hide"); await Task.Delay(400);
        await Letter("the calculator's own window closed");
        // Closed beside a dialog that waits for an answer, it leaves the keyboard with the dialog.
        bool kept = false;
        using (var box = new Form { StartPosition = FormStartPosition.Manual, Location = main.Location }) 
        {
            var field = new TextBox(); box.Controls.Add(field);
            box.Shown += async (_, _) =>
            {
                try
                {
                    Call(app, "ShowCalculator"); await Task.Delay(300); ((Control)Get(app, "CalculatorView")).Focus(); await Task.Delay(100);
                    Call(Get(calculator, "Session"), "Hide"); await Task.Delay(300);
                    if (Keyboard() == IntPtr.Zero) SetActiveWindow(box.Handle);
                    await Task.Delay(100); kept = field.Focused && box.ContainsFocus;
                }
                finally { box.Close(); }
            };
            box.ShowDialog(main);
        }
        Check(kept, "the calculator closed beside a dialog: the dialog has the keyboard");
        await Task.Delay(300);
        Call(app, "ShowCalculator"); await Task.Delay(250); await (Task)Call(Get(calculator, "Session"), "ToggleModeAsync"); await Task.Delay(200); Call(Get(calculator, "Session"), "Hide"); await Task.Delay(250);

        // The Find bar keeps the keyboard that it had, and a chart stays the selected one.
        await Click(caret); Call(report, "EditFind"); await Task.Delay(150);
        var find = (Control)Field(report, "findBar");
        Check(find.ContainsFocus, "Find has the keyboard when it is opened");
        const string chart = "<svg xmlns='http://www.w3.org/2000/svg' width='136' height='66' viewBox='0 0 136 66'><rect width='136' height='66' fill='#4753a4'/></svg>";
        await Open(chart + chart.Replace("#4753a4", "#ef8e15"));
        await Click("(()=>{const c=document.querySelectorAll('#results svg')[1];c.scrollIntoView({block:'center'});const b=c.getBoundingClientRect();return [b.left+20,b.top+20]})()");
        await Go(ClickTab, grid); await Go(ClickTab, report);
        SetKeyboardState(new byte[256]); PostMessage(Keyboard(), 0x100, 0x2E, 0x01000001); PostMessage(Keyboard(), 0x101, 0x2E, unchecked((nint)0xC1000001)); await Task.Delay(250);
        Check((await Page("[...document.querySelectorAll('#results svg rect')].map(r=>r.getAttribute('fill')).join()")).GetString() == "#4753a4", "back from the worksheet, Delete removes the chart that was selected and leaves the other");
        await CloseReportForTest(report);

        // The row of tabs, and the document below it, stay where they are whatever comes to the front. At 250% a report had a larger picture at the
        // left of the menus than a worksheet, and that row grew by 7 pixels for it.
        await Go(ClickTab, grid); int Row() => main.PointToClient(tabs.PointToScreen(Point.Empty)).Y; int row = Row();
        void RowStays(string what)
        {
            var picture = main.MainMenuStrip!.Items[0].Image?.Size ?? Size.Empty;
            Check(Row() == row && picture == SystemInformation.SmallIconSize, $"{what} in front: the row of tabs is where it is for a worksheet, {Row()} and {row} pixels down, with a picture of {picture.Width} by {picture.Height} beside the menus");
        }
        RowStays("a worksheet");

        // A new report takes its first letters, also after a visit to a worksheet.
        report = (Form)Call(main, "CreateReport"); view = Field(report, "view"); browser = (WebView2)Field(view, "Browser");
        await ((Task)Get(view, "Ready")).WaitAsync(TimeSpan.FromSeconds(45)); await Task.Delay(200);
        RowStays("a new report");
        await Go(ClickTab, grid); await Go(ClickTab, report); RowStays("a report after a worksheet"); await Press("new");
        Check(await Text() == "new", "a new report takes the first letters after a visit to a worksheet");
        await CloseReportForTest(report);

        var script = (Form)Call(main, "CreateScriptWindow");
        var code = (Control)Field(script, "rtbDoc");
        foreach (var (name, go) in ways)
        {
            code.Focus(); await Go(go, grid); await Go(go, script); RowStays("a script by " + name);
            Check(code.Focused, $"back to a script by {name}: its text has the keyboard");
        }
        script.Close();

        // The diagram editor that is still loading leaves the keyboard with a tool that was opened meanwhile.
        await Go(ClickTab, grid);
        var editor = Call(main, "ShowGraphicalModels", true, false);
        Call(app, "ShowCalculator"); var tool = (Control)Get(app, "CalculatorView"); tool.Focus();
        bool early = ((Control)Field(editor, "loading")).Visible && tool.ContainsFocus;
        await Until(() => !((Control)Field(editor, "loading")).Visible); await Task.Delay(400);
        Check(early && tool.ContainsFocus, "the calculator keeps the keyboard when the diagram editor has loaded" + (early ? "" : " (the editor had loaded before)"));
        Call(Get(calculator, "Session"), "Hide"); await Task.Delay(300);
        Check(((Control)Field(editor, "browser")).ContainsFocus, "and the diagram editor has it when the calculator is closed");
        RowStays("the diagram editor");
        ((Form)Get(editor, "Window")).Close(); await Task.Delay(300);

        // The other pages among the documents: what had the keyboard in the page has it again.
        async Task KeepsPlace(string what, Form child, WebView2 page)
        {
            async Task<string> Js(string script) => JsonSerializer.Deserialize<string>(await page.CoreWebView2.ExecuteScriptAsync(script));
            async Task Still(string way)
            {
                string now = await Js("document.hasFocus()&&document.activeElement===window.placeKept?'there':document.activeElement.outerHTML.slice(0,90)");
                Check(now == "there" && page.ContainsFocus, $"{what}, {way}: its page has the keyboard where it was (now {now})");
            }
            await Go(ClickTab, child); RowStays(what); page.Focus();
            string place = await Js("(()=>{const all=[...document.querySelectorAll('textarea,input,select,button,a[href]')].filter(n=>!n.disabled&&n.getClientRects().length);" +
                "window.placeKept=all.find(n=>n.matches('textarea,input'))||all.at(-1);placeKept.focus();return placeKept.outerHTML.slice(0,90)+' of '+all.length})()");
            await Still("at first (" + place + ")");
            foreach (var (name, go) in ways) { await Go(go, grid); await Go(go, child); await Still("back by " + name); }
            ClickTab(child); await Task.Delay(350); await Still("after a click on its own tab");
            Call(app, "ShowCalculator"); await Task.Delay(200); tool.Focus(); Call(Get(calculator, "Session"), "Hide"); await Task.Delay(350); await Still("when the calculator closes");
            child.Close(); await Task.Delay(300);
        }
        Call(learning, "Show", false); var lessons = (Form)Get(learning, "View");
        await ((TaskCompletionSource)Get(lessons, "Ready")).Task.WaitAsync(TimeSpan.FromSeconds(45)); await Task.Delay(400);
        await KeepsPlace("the lessons", lessons, (WebView2)Get(lessons, "Browser"));
        await Go(ClickTab, grid); Call(main, "OpenPropensityTab", grid);
        await Until(() => main.ActiveMdiChild?.GetType().Name == "frmPropensity" && !((Control)Field(main.ActiveMdiChild, "loading")).Visible); await Task.Delay(500);
        await KeepsPlace("the propensity guide", main.ActiveMdiChild, (WebView2)Field(main.ActiveMdiChild, "browser"));
    }
}

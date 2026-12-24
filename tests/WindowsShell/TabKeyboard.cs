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
            foreach (char letter in letters)
            {
                var window = Keyboard();
                PostMessage(window, 0x100, char.ToUpper(letter), 1); PostMessage(window, 0x101, char.ToUpper(letter), unchecked((nint)0xC0000001));
                await Task.Delay(40);
            }
            await Task.Delay(120);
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

        // A pane that is closed gives the keyboard to the document in front, which need not be the one that it was opened over.
        var help = Field(app, "htmlHelp"); var calculator = Field(app, "calculator"); var learning = Get(main, "Learning");
        var panes = new (string Name, Func<Task<Control>> Open, Action Close)[]
        {
            ("the calculator", () => { Call(app, "ShowCalculator"); return Task.FromResult((Control)Get(app, "CalculatorView")); }, () => Call(Get(calculator, "Session"), "Hide")),
            ("Help", async () => { Call(app, "ShowHelp", main, "1020"); var shown = Get(help, "View"); await ((Task)Get(shown, "Ready")).WaitAsync(TimeSpan.FromSeconds(30)); return (Control)shown; }, () => Call(help, "Hide")),
            ("AI Assist", async () => { Call(learning, "ShowReportAI", report, null); await Task.Delay(300); return (Control)Field(Field(learning, "ai"), "Composer"); }, () => Call(Field(learning, "ai"), "Hide")),
        };
        async Task HeldAndClosed(string name, Func<Task<Control>> open, Form over, Action close)
        {
            var pane = await open(); await Task.Delay(250);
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
            if (name == "AI Assist") continue;   // it goes to another document with the tab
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

        // The same for a pane in a window of its own.
        await Click(caret); Call(app, "ShowCalculator"); await Task.Delay(200);
        await (Task)Call(Get(calculator, "Session"), "ToggleModeAsync"); await Task.Delay(250);
        var apart = (Control)Get(app, "CalculatorView");
        Check(apart.FindForm() != main && apart.ContainsFocus, "the calculator popped out into its own window has the keyboard");
        Call(Get(calculator, "Session"), "Hide"); await Task.Delay(400);
        await Letter("the calculator's own window closed");
        Call(app, "ShowCalculator"); await Task.Delay(250); await (Task)Call(Get(calculator, "Session"), "ToggleModeAsync"); await Task.Delay(200); Call(Get(calculator, "Session"), "Hide"); await Task.Delay(250);

        // The Find bar keeps the keyboard that it had, and a chart stays the selected one.
        await Click(caret); Call(report, "EditFind"); await Task.Delay(150);
        var find = (Control)Field(report, "findBar");
        Check(find.ContainsFocus, "Find has the keyboard when it is opened");
        const string chart = "<svg xmlns='http://www.w3.org/2000/svg' width='136' height='66' viewBox='0 0 136 66'><rect width='136' height='66' fill='#4753a4'/></svg>";
        await Open(chart + chart);
        await Click("(()=>{const c=document.querySelectorAll('#results svg')[1];c.scrollIntoView({block:'center'});const b=c.getBoundingClientRect();return [b.left+20,b.top+20]})()");
        await Go(ClickTab, grid); await Go(ClickTab, report);
        PostMessage(Keyboard(), 0x100, 0x2E, 0x01000001); PostMessage(Keyboard(), 0x101, 0x2E, unchecked((nint)0xC1000001)); await Task.Delay(250);
        Check((await Page("document.querySelectorAll('#results svg').length")).GetInt32() == 1, "back from the worksheet, Delete removes the chart that was selected");
        await CloseReportForTest(report);

        // A new report takes its first letters, also after a visit to a worksheet.
        report = (Form)Call(main, "CreateReport"); view = Field(report, "view"); browser = (WebView2)Field(view, "Browser");
        await ((Task)Get(view, "Ready")).WaitAsync(TimeSpan.FromSeconds(45)); await Task.Delay(200);
        await Go(ClickTab, grid); await Go(ClickTab, report); await Press("new");
        Check(await Text() == "new", "a new report takes the first letters after a visit to a worksheet");
        await CloseReportForTest(report);

        var script = (Form)Call(main, "CreateScriptWindow");
        var code = (Control)Field(script, "rtbDoc");
        foreach (var (name, go) in ways)
        {
            code.Focus(); await Go(go, grid); await Go(go, script);
            Check(code.Focused, $"back to a script by {name}: its text has the keyboard");
        }
        script.Close();
    }
}

using StatsDirect.R;
using StatsDirect.UI.WebReports;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

internal static partial class Program
{
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    // The report's menu when the report closes, found in Codex's review of 2 December 2026. An open menu outlived its report, and
    // a right-click still being prepared (the editor is asked for the target and then for its record) showed a menu after the report
    // had closed: a menu left on screen whose commands are for a report that is gone. These checks close the report, so they run last.
    private static async Task CheckMenuLifetime(Form form)
    {
        RRecipes.Folder = Path.Combine(AppContext.BaseDirectory, "R");
        FieldInfo shown = typeof(ReportView).GetField("contextMenu", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new Exception("ReportView no longer keeps the menu it shows in its contextMenu field");
        List<string> notices = new();
        // the first result has a record, so its menu waits for the editor's reply about it; the second has none
        var entries = new[]
        {
            new { id = "with-record", title = "Paired t test", operation = "TPaired", helpContextId = 0, html = "<p>Paired t test</p>", record = (JsonElement?)JsonSerializer.SerializeToElement(NotebookRecord("TPaired")) },
            new { id = "no-record", title = "A note", operation = "", helpContextId = 0, html = "<p>A note</p>", record = (JsonElement?)null },
        };
        async Task Load()
        {
            view.Notice += notices.Add;
            await view.Ready.WaitAsync(TimeSpan.FromSeconds(45));
            await view.CallAsync("load", new { entries });
        }
        async Task RightClick(int i)
        {
            JsonElement at = await Js($"(()=>{{const e=document.querySelectorAll('.report-entry')[{i}],p=e.querySelector('p');p.scrollIntoView({{block:'center'}});const r=p.getBoundingClientRect(),x=r.left+10,y=r.top+r.height/2;return {{x,y,inside:e.contains(document.elementFromPoint(x,y))}};}})()");
            if (!at.GetProperty("inside").GetBoolean()) throw new Exception("the point to right-click is not in the result: " + at);
            await Task.Delay(75);
            foreach (string type in new[] { "mousePressed", "mouseReleased" })
                await view.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", JsonSerializer.Serialize(new { type, x = at.GetProperty("x").GetDouble(),
                    y = at.GetProperty("y").GetDouble(), button = "right", buttons = type == "mousePressed" ? 2 : 0, clickCount = 1 }));
        }
        async Task<ContextMenuStrip> Open(int i)
        {
            var before = shown.GetValue(view);
            await RightClick(i);
            for (DateTime until = DateTime.UtcNow.AddSeconds(10); DateTime.UtcNow < until; await Task.Delay(20))
            {
                if (shown.GetValue(view) is ContextMenuStrip now && now != before && now.Visible) return now;
                if (notices.Count > 0) break;
            }
            throw new Exception("a right-click showed no menu" + (notices.Count > 0 ? ", with the notice \"" + string.Join(" | ", notices) + "\"" : ""));
        }
        // the editor's reply about a record is held back, so the right-click that asked for it stays in preparation
        Task Hold() => Js("(()=>{const run=WindowsReport.run.bind(WindowsReport);window.heldRecord=null;window.releaseRecord=()=>{WindowsReport.run=run;const q=window.heldRecord;window.heldRecord=null;if(q)run(q);return !!q;};WindowsReport.run=q=>{if(q.method==='record'){window.heldRecord=q;return;}return run(q);};return true;})()");
        async Task RightClickAndWait()
        {
            await RightClick(0);
            for (DateTime until = DateTime.UtcNow.AddSeconds(10); !await True("!!window.heldRecord"); await Task.Delay(20))
                if (DateTime.UtcNow > until) throw new Exception("the right-click on a result with a record did not ask the editor for that record");
        }

        await Load();
        var first = await Open(0);
        var second = await Open(1);
        Check(first.IsDisposed && second.Visible && notices.Count == 0, "a second right-click in the report replaces the menu that is still open");
        // a mouse message for a window that is not the menu: what WinForms' menu filter sees when the user clicks the title bar
        PostMessage(form.Handle, 0x0201, IntPtr.Zero, IntPtr.Zero);
        PostMessage(form.Handle, 0x0202, IntPtr.Zero, IntPtr.Zero);
        for (DateTime until = DateTime.UtcNow.AddSeconds(5); second.Visible && DateTime.UtcNow < until; ) await Task.Delay(20);
        await Task.Delay(100);
        Check(!second.Visible && notices.Count == 0 && !form.IsDisposed, "a click outside the report then closes the replacement without an error");

        await Hold();
        await RightClickAndWait();
        var later = await Open(1);
        Check((await Js("window.releaseRecord()")).GetBoolean(), "the held reply about the first right-click's record is released");
        await view.CallAsync("contextTarget");
        await Task.Delay(250);
        Check(ReferenceEquals(shown.GetValue(view), later) && later.Visible && notices.Count == 0, "a right-click overtaken by a later one does not replace the later one's menu");

        var owner = view;
        owner.Dispose();
        await Task.Delay(150);
        Check(later.IsDisposed && !later.Visible && shown.GetValue(owner) == null && notices.Count == 0, "closing the report closes its open menu");

        // a second report, closed while its menu is being prepared
        view = new ReportView(Path.Combine(AppContext.BaseDirectory, "ReportEditor"), Path.Combine(output, "browser-profile-menu")) { Dock = DockStyle.Fill };
        form.Controls.Add(view);
        await Load();
        await Hold();
        await RightClickAndWait();
        owner = view;
        owner.Dispose();
        await Task.Delay(400);
        Check(shown.GetValue(owner) == null && notices.Count == 0, "a report closed while its menu is being prepared shows no menu and reports nothing"
            + (notices.Count > 0 ? ": " + string.Join(" | ", notices) : ""));
    }
}

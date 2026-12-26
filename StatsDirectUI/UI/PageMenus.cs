using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace StatsDirect.UI;

/// <summary>
/// Menus over pages. A page (a report, the R window, Help, Learning, an AI conversation) is drawn by WebView2 in a window that
/// belongs to another process. WinForms runs its menus from the messages of its own thread, so with the keyboard in a page it saw
/// neither a key nor a click in the page: a main menu opened over a report stayed on screen through Escape and through a click in
/// the report (StatsDirect 5.3.26), and the arrow keys did not move through it.
/// <para>While a menu is open over a page that has the keyboard, a window of the program's own inside the page's control holds the
/// keyboard, so WinForms sees the keys. A click in the page takes the keyboard back: WinForms is then told of the click it could
/// not see, which closes the menu as a click anywhere else does. When the menu has closed, the page has the keyboard again.</para>
/// </summary>
internal static class PageMenus
{
    private const int WM_KILLFOCUS = 0x0008, WM_LBUTTONDOWN = 0x0201, WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000;
    private delegate bool WindowVisitor(IntPtr window, IntPtr state);
    [DllImport("user32.dll")] private static extern IntPtr GetFocus();
    [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint thread, WindowVisitor visitor, IntPtr state);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

    // The main menus in use, with or without a list open. Lists and context menus are found as windows of this thread.
    private static readonly HashSet<MenuStrip> active = new();
    private static readonly List<ToolStripDropDown> lists = new();
    private static readonly WindowVisitor findList = (window, _) => { if (Control.FromHandle(window) is ToolStripDropDown { Visible: true } list) lists.Add(list); return true; };
    private static bool watching, reviewing, left;
    private static SynchronizationContext thread;
    private static Keeper keeper;

    /// <summary>Watches a main menu. The first call also starts the watch for lists and context menus.</summary>
    internal static void Watch(MenuStrip menu)
    {
        if (!watching)
        {
            watching = true;
            thread = SynchronizationContext.Current;
            Application.Idle += (_, _) => Review();
        }
        // A main menu can be taken up and put down inside a message sent from the page's process, which wakes no idle time.
        menu.MenuActivate += (_, _) => { active.Add(menu); ReviewSoon(); };
        menu.MenuDeactivate += (_, _) => { active.Remove(menu); Closed(); };
        menu.Disposed += (_, _) => active.Remove(menu);
    }

    /// <summary>
    /// For the loops in which an operation waits for the user (see frmMain). They handle messages but never become idle, so a menu
    /// opened over a report meanwhile (that of a chart, say, while the plot's choices were offered again) stayed open through Escape
    /// and through a click in the report (StatsDirect 5.4.29).
    /// </summary>
    internal static void ReviewWhileWaiting() => Review();

    private static void ReviewSoon() => (thread ??= SynchronizationContext.Current)?.Post(_ => Review(), null);

    // A menu has closed. The page gets the keyboard back at once, so that a command chosen from the menu runs, as it did
    // before, with the keyboard in the page; if another menu is still closing, a little later.
    private static void Closed() { Review(closing: true); ReviewSoon(); }
    private static void ListClosed(object sender, ToolStripDropDownClosedEventArgs e)
    {
        ((ToolStripDropDown)sender).Closed -= ListClosed;
        Closed();
    }
    private static bool InPage(IntPtr window) => window != IntPtr.Zero && GetWindowThreadProcessId(window, out uint process) != 0 && process != (uint)Environment.ProcessId;

    private static List<ToolStripDropDown> OpenLists()
    {
        lists.Clear();
        EnumThreadWindows(GetCurrentThreadId(), findList, IntPtr.Zero);
        return lists;
    }

    private static bool MenuOpen() => active.Count > 0 || OpenLists().Count > 0;

    private static void Review(bool closing = false)
    {
        if (reviewing) return;
        reviewing = true;
        try
        {
            IntPtr focus = GetFocus();
            if (keeper == null)
            {
                // Most of the time: the keyboard is in a window of the program's own, or no menu is open.
                if (closing || !InPage(focus)) return;
                if (!MenuOpen()) { left = false; return; }
                if (!left) Take(focus);
                return;
            }
            bool open = keeper.Handle != IntPtr.Zero && MenuOpen();
            if (open)
            {
                // Held here, or by another window of the program's own (a search box in the menu).
                if (closing || !InPage(focus)) return;
                // The page has taken the keyboard back while the menu is open: a click in the page. The menu filter is shown a
                // click outside every menu, at (-20000, -20000), as it would have seen had the page been a window of this thread.
                var click = Message.Create(keeper.Handle, WM_LBUTTONDOWN, IntPtr.Zero, (IntPtr)unchecked((int)0xB1E0B1E0));
                Application.FilterMessage(ref click);
                // A menu that does not close on a click is left to its owner: the keyboard stays in the page.
                left = MenuOpen();
            }
            else if (focus == keeper.Handle && focus != IntPtr.Zero) keeper.GiveBack();
            keeper.DestroyHandle();
            keeper = null;
        }
        finally { reviewing = false; }
    }

    private static void Take(IntPtr page)
    {
        if (Control.FromChildHandle(page) is not { IsDisposed: false, IsHandleCreated: true } host) return;
        var taker = new Keeper(host, page);
        try { taker.CreateHandle(new CreateParams { Parent = host.Handle, Style = WS_CHILD | WS_VISIBLE, Width = 0, Height = 0 }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or ObjectDisposedException) { return; }
        SetFocus(taker.Handle);
        if (GetFocus() != taker.Handle) { taker.DestroyHandle(); return; }
        keeper = taker;
        foreach (var list in OpenLists()) { list.Closed -= ListClosed; list.Closed += ListClosed; }
    }

    /// <summary>The window that holds the keyboard for a page while a menu is open. It is not a control: the page's control stays the active one.</summary>
    private sealed class Keeper(Control host, IntPtr page) : NativeWindow
    {
        internal void GiveBack()
        {
            if (IsWindow(page) && host is { IsDisposed: false, IsHandleCreated: true } && IsChild(host.Handle, page)) SetFocus(page);
            else if (host is { IsDisposed: false, Visible: true }) host.Focus();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_KILLFOCUS) ReviewSoon();
            base.WndProc(ref m);
        }
    }
}

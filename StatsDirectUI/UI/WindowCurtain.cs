using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StatsDirect.UI;

/// <summary>
/// Keeps a window off the screen while its parts are made, put in place and painted, and then shows it finished. In every other way the
/// window is open meanwhile: the program and Windows count it as visible, and it has the keyboard.
/// </summary>
internal sealed class WindowCurtain : IDisposable
{
    private const int DWMWA_CLOAK = 13;
    private const uint RDW_ALLCHILDREN = 0x80, RDW_UPDATENOW = 0x100;

    private readonly Form window;
    private readonly Timer limit;
    private bool raised;

    private WindowCurtain(Form window, int milliseconds)
    {
        this.window = window;
        limit = new Timer { Interval = milliseconds };
        limit.Tick += LimitReached;
        window.HandleCreated += HandleMade;
        window.Load += Opening;
        Application.EnterThreadModal += DialogOpens;
        Application.LeaveThreadModal += DialogCloses;
        Cloak(true);
    }

    /// <summary>
    /// Holds the window back until the result is disposed, but no longer than the time given, counted from its opening: a start that
    /// fails on the way must not leave a program that nobody can see.
    /// </summary>
    internal static WindowCurtain Hold(Form window, int atMostMilliseconds = 5000) => new(window, atMostMilliseconds);

    private void HandleMade(object sender, EventArgs e) => Cloak(true);

    private void Opening(object sender, EventArgs e) => limit.Start();

    private void LimitReached(object sender, EventArgs e) => Dispose();

    // Windows hides the dialogs of a hidden window with it, and a question that nobody sees is never answered. A message about the file that
    // the program is started with comes before the window opens: the window is held back again after it.
    private void DialogOpens(object sender, EventArgs e)
    {
        if (window.Visible) Dispose();
        else Cloak(false);
    }

    private void DialogCloses(object sender, EventArgs e) => Cloak(true);

    /// <summary>Paints what is still to be painted, in the window and in everything inside it, and shows the window.</summary>
    public void Dispose()
    {
        if (raised) return;
        raised = true;
        window.HandleCreated -= HandleMade;
        window.Load -= Opening;
        Application.EnterThreadModal -= DialogOpens;
        Application.LeaveThreadModal -= DialogCloses;
        limit.Dispose();
        if (!window.IsHandleCreated) return;
        RedrawWindow(window.Handle, IntPtr.Zero, IntPtr.Zero, RDW_UPDATENOW | RDW_ALLCHILDREN);
        Cloak(false);
    }

    // Should Windows refuse, the window is drawn while it is put together, which is untidy and nothing worse.
    private void Cloak(bool hidden)
    {
        if (!window.IsHandleCreated) return;
        int value = hidden ? 1 : 0;
        _ = DwmSetWindowAttribute(window.Handle, DWMWA_CLOAK, ref value, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RedrawWindow(IntPtr hwnd, IntPtr rectangle, IntPtr region, uint flags);
}

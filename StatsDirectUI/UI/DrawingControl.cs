using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StatsDirect.UI
{
    /// <summary>
    /// Holds back the painting of a control with all that is in it while it changes, and paints it once at the end.  Each SuspendDrawing needs its
    /// own ResumeDrawing.  Within a control that is held back already, another only counts.
    /// </summary>
    static class DrawingControl
    {
        private const int WM_SETREDRAW = 11;

        private static int suspendCounter;

        public static void SuspendDrawing(Control parent)
        {
            if (0 == suspendCounter)
            {
                Message msgSuspendUpdate = Message.Create(parent.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
                NativeWindow window = NativeWindow.FromHandle(parent.Handle);
                window.DefWndProc(ref msgSuspendUpdate);
            }
            suspendCounter++;
        }

        public static void ResumeDrawing(Control parent)
        {
            if (suspendCounter > 0)
                suspendCounter--;
            if (0 == suspendCounter)
            {
                IntPtr wparam = new(1);
                Message msgResumeUpdate = Message.Create(parent.Handle, WM_SETREDRAW, wparam, IntPtr.Zero);
                NativeWindow window = NativeWindow.FromHandle(parent.Handle);
                window.DefWndProc(ref msgResumeUpdate);

                const int RDW_INVALIDATE = 0x1, RDW_ERASE = 0x4, RDW_ALLCHILDREN = 0x80, RDW_UPDATENOW = 0x100, RDW_FRAME = 0x400;
                RedrawWindow(parent.Handle, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW | RDW_FRAME);
            }
        }

        [DllImport("user32.dll")]
        private static extern bool RedrawWindow(IntPtr window, IntPtr area, IntPtr region, int flags);
    }
}

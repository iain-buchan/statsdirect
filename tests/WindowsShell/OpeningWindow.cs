using System.Reflection;
using System.Runtime.InteropServices;
using StatsDirect.UI;

// The start of the program as it is seen: the logo, and then the main window, finished. Until 5.4.25 the main window was on the screen while its first
// worksheet was made, and the worksheet's boxes and scroll bars flashed in its top left corner.
internal static partial class Program
{
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("user32.dll")] static extern bool GetUpdateRect(IntPtr window, IntPtr rectangle, bool erase);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string kind, string title);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr to, int x, int y, int width, int height, IntPtr from, int fromX, int fromY, int operation);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);

    static bool HeldBack(IntPtr window) => DwmGetWindowAttribute(window, 14, out int state, sizeof(int)) == 0 && state != 0;

    static IDisposable Hold(Form window, int atMost) => (IDisposable)typeof(frmMain).Assembly.GetType("StatsDirect.UI.WindowCurtain", throwOnError: true)!
        .GetMethod("Hold", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { window, atMost })!;

    static void PumpFor(int milliseconds)
    {
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); clock.ElapsedMilliseconds < milliseconds; Thread.Sleep(5)) Application.DoEvents();
    }

    static IEnumerable<Control> Everything(Control parent) => parent.Controls.Cast<Control>().SelectMany(c => Everything(c).Prepend(c));

    static Bitmap OnScreen(Control window)
    {
        var picture = new Bitmap(window.ClientSize.Width, window.ClientSize.Height);
        using var graphics = Graphics.FromImage(picture);
        IntPtr to = graphics.GetHdc(), from = GetDC(window.Handle);
        BitBlt(to, 0, 0, picture.Width, picture.Height, from, 0, 0, 0x00CC0020);
        ReleaseDC(window.Handle, from); graphics.ReleaseHdc(to);
        return picture;
    }

    // The points that differ, and how wide the area is that holds them: a text cursor that blinks is a few points wide
    static (int Count, int Width) Differences(Bitmap a, Bitmap b)
    {
        if (a.Size != b.Size) return (int.MaxValue, int.MaxValue);
        int count = 0, left = int.MaxValue, right = 0;
        for (int y = 0; y < a.Height; y++)
            for (int x = 0; x < a.Width; x++)
                if (a.GetPixel(x, y) != b.GetPixel(x, y)) { count++; left = Math.Min(left, x); right = Math.Max(right, x); }
        return (count, count == 0 ? 0 : right - left + 1);
    }

    static void CheckOpening(object app, Type appType)
    {
        CheckHeldWindow();
        string folder = Directory.CreateTempSubdirectory("StatsDirectOpening-").FullName;
        try
        {
            string file = Path.Combine(folder, "Opened at the start.csv");
            File.WriteAllText(file, "Before,After\r\n1,2\r\n3,4\r\n");
            CheckStart(app, appType, "with a blank worksheet", Array.Empty<string>());
            CheckStart(app, appType, "with a file", new[] { "FileOpen", file });
            CheckStart(app, appType, "with the calculator", new[] { "-calculator" });
        }
        finally { Directory.Delete(folder, true); }
    }

    static void CheckStart(object app, Type appType, string kind, string[] arguments)
    {
        var loader = new frmLoading { StartPosition = FormStartPosition.CenterScreen };
        loader.Show(); Application.DoEvents();
        var main = new frmMain();
        appType.GetProperty("MainWindow", Internal)!.SetValue(app, main);
        DetachMainWindowLifecycle(main);
        // The part of the real event that belongs to the picture; the rest of it is exchanged with other copies of the program.
        main.Shown += (_, _) => Call(main, "EnsureStartupDocument");
        var area = Screen.PrimaryScreen!.WorkingArea;
        main.StartPosition = FormStartPosition.Manual; main.ShowInTaskbar = false;
        main.Bounds = new Rectangle(area.Left + 10, area.Top + 10, Math.Min(1800, area.Width - 20), Math.Min(1200, area.Height - 20));
        bool heldWhenShown = false, seen = false; int waiting = -1; string waitingName = ""; Bitmap? first = null;
        main.Shown += (_, _) => heldWhenShown = HeldBack(main.Handle) && main.Visible;
        loader.FormClosed += (_, _) =>
        {
            seen = !HeldBack(main.Handle) && main.Visible;
            var unpainted = Everything(main).Prepend(main).Where(c => c.IsHandleCreated && IsWindowVisible(c.Handle) && GetUpdateRect(c.Handle, IntPtr.Zero, false)).ToList();
            waiting = unpainted.Count; waitingName = string.Join(", ", unpainted.Take(4).Select(c => c.GetType().Name + " " + c.Name));
            first = OnScreen(main);
        };
        typeof(frmMain).Assembly.GetType("StatsDirect.UI.Program")!.GetMethod("ConfigureStartupCommand", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { arguments, main });
        Call(loader, "CloseWhenShown", main);
        if (arguments.Length == 2) Call(main, "OpenFile", arguments[1], true);
        main.Show();
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); first == null && clock.ElapsedMilliseconds < 15000; Thread.Sleep(1)) Application.DoEvents();
        Check(heldWhenShown, $"start {kind}: the main window is not on the screen while it is put together");
        Check(seen, $"start {kind}: the logo goes when the main window is on the screen");
        Check(waiting == 0, $"start {kind}: nothing in the window is still to be painted when it appears" + (waiting == 0 ? "" : $" ({waiting}: {waitingName})"));
        PumpFor(800);
        using (var later = OnScreen(main))
        {
            var (count, width) = Differences(first!, later);
            if (Environment.GetEnvironmentVariable("STATSDIRECT_OPENING_PICTURES") is { Length: > 0 } keep)
            {
                first!.Save(Path.Combine(keep, arguments.Length + "-first.png")); later.Save(Path.Combine(keep, arguments.Length + "-later.png"));
            }
            Check(count == 0 || width <= 6, $"start {kind}: the window's first picture is the finished one ({count} points differ, over a width of {width})");
        }
        first!.Dispose();
        Check(main.MdiChildren.Length == (arguments.Length == 1 ? 0 : 1), $"start {kind}: the documents are the ones asked for");
        foreach (var child in main.MdiChildren) child.Dispose();
        if (arguments.Length == 1) ((IDisposable)Field(app, "calculator")).Dispose();
        main.Dispose();
    }

    // The window that is held back, and what must show it before its time
    static void CheckHeldWindow()
    {
        Form Window() => new() { StartPosition = FormStartPosition.Manual, Location = new Point(40, 40), Size = new Size(300, 200), ShowInTaskbar = false };

        using (var window = Window())
        {
            bool? heldWhilePainted = null;
            var inside = new Panel { Dock = DockStyle.Fill }; window.Controls.Add(inside);
            inside.Paint += (_, _) => heldWhilePainted ??= HeldBack(window.Handle);
            using var hold = Hold(window, 60000);
            window.Show();
            Check(window.Visible && HeldBack(window.Handle), "a window that is held back is open, and not on the screen");
            hold.Dispose();
            Check(heldWhilePainted == true && !HeldBack(window.Handle), "it is painted, inside too, before it is shown");
            hold.Dispose();
            Check(!HeldBack(window.Handle), "it stays on the screen");
        }
        using (var window = Window())
        {
            using var hold = Hold(window, 60000);
            window.Show();
            using var question = new Form { StartPosition = FormStartPosition.CenterParent, Size = new Size(200, 120), ShowInTaskbar = false };
            bool bothSeen = false;
            question.Shown += (_, _) => { bothSeen = !HeldBack(question.Handle) && !HeldBack(window.Handle); question.Close(); };
            question.ShowDialog(window);
            Check(bothSeen && !HeldBack(window.Handle), "a dialog that opens meanwhile is seen, and its window with it");
        }
        using (var window = Window())
        {
            using var hold = Hold(window, 60000);
            const string title = "StatsDirect start check"; bool? messageSeen = null;
            using var answer = new System.Windows.Forms.Timer { Interval = 50 };
            answer.Tick += (_, _) =>
            {
                IntPtr message = FindWindow("#32770", title);
                if (message == IntPtr.Zero || !IsWindowVisible(message)) return;
                messageSeen ??= !HeldBack(message); SendMessage(message, 0x10, IntPtr.Zero, IntPtr.Zero);
            };
            answer.Start(); MessageBox.Show(window, "A file could not be opened.", title); answer.Stop();
            Check(messageSeen == true, "a message that comes before the window opens is seen");
            window.Show();
            Check(HeldBack(window.Handle), "the window is still held back after that message");
        }
        using (var window = Window())
        {
            using var hold = Hold(window, 300);
            _ = window.Handle; PumpFor(600);
            window.Show();
            Check(HeldBack(window.Handle), "the time limit counts from the opening of the window");
            PumpFor(900);
            Check(!HeldBack(window.Handle), "a window that nobody finishes appears when the time is up");
        }
    }
}

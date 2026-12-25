using Microsoft.Win32;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StatsDirect.UI.Learning;

/// <summary>One static, accessible label. Only the small arc in its leading padding moves.</summary>
internal sealed class AIReplyActivity : Label
{
    internal const string InProgress = "Reply in progress…", GeminiThinking = "Gemini is thinking…",
        GeminiQuiet = "Google may be busy. Still waiting…";
    private readonly Timer timer = new() { Interval = 50 };
    private readonly Func<bool> motionAllowed;
    private Form host;
    private int angle;

    internal AIReplyActivity(Func<bool> motionAllowed = null)
    {
        this.motionAllowed = motionAllowed ?? WindowsAnimationsEnabled;
        Name = "aiReplyActivity";
        Text = InProgress;
        AutoSize = true;
        Visible = false;
        Margin = new Padding(6, 7, 3, 3);
        DoubleBuffered = true;
        UpdatePadding();
        timer.Tick += (_, _) =>
        {
            angle = (angle + 15) % 360;
            Invalidate(Indicator);
        };
    }

    // SPI_GETCLIENTAREAANIMATION is the Windows accessibility setting for motion inside windows.
    // If the setting cannot be read, keep the text alone.
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SystemParametersInfoW(uint action, uint param, out int enabled, uint flags);
    internal static bool WindowsAnimationsEnabled() => SystemParametersInfoW(0x1042, 0, out int enabled, 0) && enabled != 0;

    private void UpdatePadding() => Padding = new Padding(Font.Height + Math.Max(4, Font.Height / 3), 0, 0, 0);
    private Rectangle Indicator => new(0, 0, Padding.Left, ClientSize.Height);

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        UpdatePadding();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UpdatePadding();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdatePadding();
        RefreshHost();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        RefreshHost();
    }

    // Popping out and docking move the whole pane without necessarily changing the label's own visibility.
    internal void RefreshHost()
    {
        if (Disposing || IsDisposed) return;
        var next = Visible && IsHandleCreated ? FindForm() : null;
        if (next != host)
        {
            Detach();
            host = next;
            if (host != null)
            {
                host.Resize += HostStateChanged;
                host.VisibleChanged += HostStateChanged;
                SystemEvents.UserPreferenceChanged += PreferenceChanged;
            }
        }
        RefreshMotion();
    }

    private void HostStateChanged(object sender, EventArgs e) => RefreshMotion();
    private void PreferenceChanged(object sender, UserPreferenceChangedEventArgs e) => RefreshMotion();

    private void RefreshMotion()
    {
        bool animate = Visible && host is { Visible: true, WindowState: not FormWindowState.Minimized } && motionAllowed();
        if (animate == timer.Enabled) return;
        timer.Enabled = animate;
        angle = 0;
        Invalidate(Indicator);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!timer.Enabled || !e.ClipRectangle.IntersectsWith(Indicator)) return;
        float size = Math.Min(Font.Height, ClientSize.Height);
        if (size < 6) return;
        float stroke = Math.Max(1.5f, size / 8);
        var bounds = new RectangleF(stroke, (ClientSize.Height - size) / 2 + stroke, size - 2 * stroke, size - 2 * stroke);
        var colour = SystemInformation.HighContrast ? ForeColor : SystemColors.Highlight;
        using var pen = new Pen(Color.FromArgb(48, colour), stroke);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.DrawEllipse(pen, bounds);
        pen.Color = colour;
        pen.StartCap = pen.EndCap = LineCap.Round;
        e.Graphics.DrawArc(pen, bounds, angle - 90, 102);
    }

    private void Detach()
    {
        timer.Stop();
        if (host == null) return;
        host.Resize -= HostStateChanged;
        host.VisibleChanged -= HostStateChanged;
        SystemEvents.UserPreferenceChanged -= PreferenceChanged;
        host = null;
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        Detach();
        base.OnHandleDestroyed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { Detach(); timer.Dispose(); }
        base.Dispose(disposing);
    }
}

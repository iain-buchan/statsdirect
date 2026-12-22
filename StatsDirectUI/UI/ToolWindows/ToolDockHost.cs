using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace StatsDirect.UI.ToolWindows;

/// <summary>Reserves workspace space without making a tool an MDI document.</summary>
internal sealed class ToolDockHost : IDisposable
{
    private readonly Form host;
    private readonly DockStyle edge;
    private readonly int minimumLength;
    internal Panel Panel { get; }
    internal Splitter Divider { get; }
    private int preferredLength;
    private bool sizing;
    // Where the panel and the divider of a hidden tool wait: nothing is ever laid out there.
    private static readonly Point Aside = new(-16000, -16000);

    internal ToolDockHost(Form host, string name, DockStyle edge, int length, int minimumLength = 240)
    {
        this.host = host;
        this.edge = edge;
        this.minimumLength = minimumLength;
        float scale = host.DeviceDpi / 96f;
        preferredLength = (int)(length * scale);
        // The panel is docked only while it shows (see SetVisible). A splitter must always be docked.
        Panel = new Panel { Visible = false, Location = Aside, AccessibleName = name + " pane", Tag = this };
        Divider = new Splitter { Dock = edge, Visible = false, AccessibleName = "Resize " + name.ToLowerInvariant() + " pane", TabStop = false };
        Divider.Width = Divider.Height = Math.Max(5, (int)(5 * scale));
        host.SuspendLayout();
        host.Controls.Add(Panel);
        host.Controls.Add(Divider);
        Divider.Location = Aside;
        Arrange();
        host.ResumeLayout(true);
        host.ClientSizeChanged += HostResized;
        Divider.SplitterMoved += SplitterMoved;
    }

    // Docking is in reverse z-order: ribbon, side tools, bottom tools, workspace.
    // Reassert the order after handles are created or floating views return.
    private void Arrange()
    {
        Control workspace = host.Controls.Cast<Control>().FirstOrDefault(c => c is MdiClient)
            ?? host.Controls.Cast<Control>().FirstOrDefault(c => c.Dock == DockStyle.Fill);
        var docks = host.Controls.Cast<Control>().Where(c => c.Tag is ToolDockHost)
            .Select(c => (ToolDockHost)c.Tag).OrderBy(d => d.edge == DockStyle.Bottom ? 0 : 1).ToArray();
        workspace?.BringToFront();
        int index = workspace == null ? 0 : 1;
        foreach (var dock in docks)
        {
            host.Controls.SetChildIndex(dock.Divider, index++);
            host.Controls.SetChildIndex(dock.Panel, index++);
        }
    }
    internal void SetVisible(bool visible)
    {
        host.SuspendLayout();
        if (visible)
        {
            Panel.Dock = edge;
            Fit(joining: true);
        }
        Panel.Visible = Divider.Visible = visible;
        if (visible) Arrange();
        else
        {
            // A splitter counts every control docked at its side of the window, shown or not, in the room that it leaves for a
            // drag, and it resizes the first control that touches it. A hidden tool therefore leaves the docking and waits aside
            // at its size: it limits no other tool's drag and is never taken for the tool that is dragged.
            Panel.Dock = DockStyle.None;
            Panel.Bounds = new Rectangle(Aside, Panel.Size);
            Divider.Location = Aside;
            // The side tools that made room for this one take it back.
            if (edge != DockStyle.Bottom) SideTools().FirstOrDefault()?.Fit(joining: false);
        }
        host.ResumeLayout(true);
    }

    // The dividers of hidden side tools stay docked and take no room, but a splitter counts them. The room that a divider is told
    // to leave for the workspace is made smaller by as much, so that a drag ends where the fitting ends.
    private int Unseen(ToolDockHost[] fitted) => host.Controls.Cast<Control>()
        .Where(c => !c.Visible && (c.Dock is DockStyle.Left or DockStyle.Right) && !fitted.Any(tool => c == tool.Panel || c == tool.Divider))
        .Sum(c => c.Width);

    private ToolDockHost[] SideTools() => host.Controls.Cast<Control>()
        .Where(c => c.Visible && c.Tag is ToolDockHost { edge: not DockStyle.Bottom }).Select(c => (ToolDockHost)c.Tag).ToArray();

    private void HostResized(object sender, EventArgs e) { if (Panel.Visible) Fit(joining: false); }
    private void SplitterMoved(object sender, SplitterEventArgs e)
    {
        if (sizing) return;
        if (edge == DockStyle.Bottom) preferredLength = Panel.Height;
        // After a drag, the widths on screen are the ones the user wants, for every side tool that is showing.
        else foreach (var tool in SideTools()) tool.preferredLength = tool.Panel.Width;
    }

    // A tool alone is fitted as it always was. Side tools that show together share the width of the window: they leave the
    // workspace its room, and when the window cannot hold them at their widths the widest give up width first, each down to its
    // own minimum. A drag of one divider is limited by the splitter itself, which counts the other tools.
    private void Fit(bool joining)
    {
        if (edge == DockStyle.Bottom)
        {
            FitLength(host.ClientSize.Height - host.Controls.Cast<Control>().Where(c => c.Visible && c.Dock == DockStyle.Top).Sum(c => c.Height) - Divider.Height);
            return;
        }
        var tools = SideTools();
        if (joining && !tools.Contains(this)) tools = [.. tools, this];
        if (tools.Length <= 1) { FitLength(host.ClientSize.Width - Divider.Width); return; }
        float scale = host.DeviceDpi / 96f;
        int room = Math.Max(0, host.ClientSize.Width - tools.Sum(tool => tool.Divider.Width));
        int workspace = Math.Min((int)(240 * scale), room / 2);
        int budget = room - workspace;
        int[] minimum = tools.Select(tool => (int)(tool.minimumLength * scale)).ToArray();
        int[] length = tools.Select((tool, i) => Math.Max(tool.preferredLength, minimum[i])).ToArray();
        int least = minimum.Sum(), unseen = Unseen(tools);
        if (least >= budget)
        {
            // Not even the minimums fit: each tool takes its share of what there is.
            for (int i = 0; i < length.Length; i++) length[i] = least == 0 ? 0 : (int)((long)budget * minimum[i] / least);
        }
        else
        {
            for (int excess = length.Sum() - budget; excess > 0;)
            {
                int widest = -1;
                for (int i = 0; i < length.Length; i++)
                    if (length[i] > minimum[i] && (widest < 0 || length[i] > length[widest])) widest = i;
                int give = Math.Min(excess, length[widest] - minimum[widest]);
                length[widest] -= give;
                excess -= give;
            }
        }
        for (int i = 0; i < tools.Length; i++)
        {
            var tool = tools[i];
            tool.sizing = true;
            try
            {
                tool.Divider.MinSize = Math.Min(minimum[i], length[i]);
                tool.Divider.MinExtra = Math.Max(0, workspace - unseen);
                tool.Panel.Width = length[i];
            }
            finally { tool.sizing = false; }
        }
    }

    private void FitLength(int available)
    {
        sizing = true;
        try
        {
            available = Math.Max(0, available);
            // The drag limits must agree with the fitted size, including in a
            // small window at high DPI. Keep room for both tool and workspace.
            int minimum = Math.Min((int)(minimumLength * host.DeviceDpi / 96f), available / 2);
            int workspace = Math.Min((int)(240 * host.DeviceDpi / 96f), available / 2);
            Divider.MinSize = minimum;
            Divider.MinExtra = edge == DockStyle.Bottom ? workspace : Math.Max(0, workspace - Unseen([this]));
            int maximum = available - workspace;
            int length = Math.Clamp(preferredLength, minimum, maximum);
            if (edge == DockStyle.Bottom) Panel.Height = length;
            else Panel.Width = length;
        }
        finally { sizing = false; }
    }
    public void Dispose()
    {
        host.ClientSizeChanged -= HostResized;
        Divider.SplitterMoved -= SplitterMoved;
        Divider.Dispose();
        Panel.Dispose();
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace StatsDirect.UI;

internal sealed record WorksheetCommand(ToolStripMenuItem Item, string Name, string[] Groups, string Operation)
{
    internal string MenuPath => string.Join(" › ", Groups);
    internal string Id => (Operation.Length == 0 ? Item.Name : Operation) + "|" + MenuPath + " › " + Name;
    internal bool CanRun => Item.Available && Item.Enabled;
    /// <summary>True for a guided analysis, which opens in a tab of its own and has its variables chosen there.</summary>
    internal bool IsGuide => Item.Name == frmMain.PropensityMenuItem;
}

/// <summary>Finds and browses the worksheet's existing menu commands from the Analyse button.</summary>
internal sealed class WorksheetCommandPicker : ToolStripDropDown
{
    private readonly Label searchCaption = new() { Text = "Search methods", AutoSize = true };
    private readonly TextBox search = new()
    {
        Name = "worksheetCommandSearch", AccessibleName = "Search methods",
        BorderStyle = BorderStyle.FixedSingle, Dock = DockStyle.Top
    };
    private readonly MethodTree commands = new()
    {
        Name = "worksheetCommandResults", AccessibleName = "Methods", HideSelection = false,
        ShowNodeToolTips = true, ShowLines = false, FullRowSelect = true, BorderStyle = BorderStyle.None,
        Dock = DockStyle.Fill
    };
    private readonly LinkLabel above = FooterLink("↑ More above", ContentAlignment.MiddleLeft);
    private readonly LinkLabel below = FooterLink("↓ More below", ContentAlignment.MiddleCenter);
    private readonly LinkLabel help = FooterLink("Search Help", ContentAlignment.MiddleRight);
    private readonly TableLayoutPanel footer = new()
    {
        ColumnCount = 3, RowCount = 1, Dock = DockStyle.Fill, TabStop = false, Margin = Padding.Empty
    };
    private static LinkLabel FooterLink(string text, ContentAlignment align) =>
        new() { Text = text, TextAlign = align, Dock = DockStyle.Fill, Margin = Padding.Empty, Visible = false };

    // Native TreeView scrolling has no managed event. Refresh the links after the
    // tree paints, including wheel, scrollbar, keyboard and programmatic scrolling.
    private sealed class MethodTree : TreeView
    {
        internal event Action ViewChanged;
        protected override void WndProc(ref Message m)
        {
            const int WM_PAINT = 0x000F;
            base.WndProc(ref m);
            if (m.Msg == WM_PAINT && IsHandleCreated && Visible) ViewChanged?.Invoke();
        }
    }

    private readonly TableLayoutPanel panel = new()
    {
        ColumnCount = 1, RowCount = 4, BackColor = SystemColors.Window, TabStop = false
    };
    private readonly ToolStripControlHost host;
    private readonly HashSet<string> expanded = new(StringComparer.Ordinal) { "Analysis" };
    private WorksheetCommand[] source = [];
    private bool rebuilding;
    private Action<WorksheetCommand> commandChosen;
    internal event Action<string> HelpSearchRequested;

    internal WorksheetCommandPicker()
    {
        AccessibleName = "Analyse worksheet";
        AutoSize = false;
        AutoClose = true;
        BackColor = SystemColors.Window;
        Renderer = new ToolStripSystemRenderer();

        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute));
        panel.Controls.Add(searchCaption, 0, 0);
        panel.Controls.Add(search, 0, 1);
        panel.Controls.Add(commands, 0, 2);
        panel.Controls.Add(footer, 0, 3);
        // Keep each target still as other links appear and disappear.
        for (int i = 0; i < footer.ColumnCount; i++)
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 1));
        footer.Controls.Add(above, 0, 0);
        footer.Controls.Add(below, 1, 0);
        footer.Controls.Add(help, 2, 0);
        commands.ViewChanged += UpdateLinks;
        above.LinkClicked += (_, _) => ScrollPage(false);
        below.LinkClicked += (_, _) => ScrollPage(true);
        host = new ToolStripControlHost(panel) { AutoSize = false, Margin = Padding.Empty, Padding = Padding.Empty };
        Items.Add(host);

        search.TextChanged += (_, _) => UpdateResults();
        search.KeyDown += (_, e) => { if (HandleKey(e.KeyData)) e.SuppressKeyPress = true; };
        commands.AfterExpand += (_, e) => { if (!rebuilding && string.IsNullOrWhiteSpace(search.Text)) expanded.Add(e.Node.FullPath); };
        commands.AfterCollapse += (_, e) => { if (!rebuilding && string.IsNullOrWhiteSpace(search.Text)) expanded.Remove(e.Node.FullPath); };
        commands.NodeMouseClick += (_, e) =>
        {
            var hit = commands.HitTest(e.Location);
            if (e.Button != MouseButtons.Left || (hit.Location & (TreeViewHitTestLocations.Label | TreeViewHitTestLocations.RightOfLabel)) == 0)
                return;

            commands.SelectedNode = e.Node;
            ChooseSelection();
        };
        help.LinkClicked += (_, _) =>
        {
            string query = search.Text.Trim();
            Close(ToolStripDropDownCloseReason.ItemClicked);
            HelpSearchRequested?.Invoke(query);
        };
    }

    internal void Prepare(WorksheetCommand[] available, Control owner, ToolStripDropDownItem button, Action<WorksheetCommand> chosen)
    {
        source = available;
        commandChosen = chosen;
        if (search.TextLength == 0) UpdateResults();
        else search.Clear();

        var anchor = (button.GetCurrentParent() ?? owner).RectangleToScreen(button.Bounds);
        Font = panel.Font = owner.Font;
        Padding = new Padding(1);
        panel.Padding = new Padding(owner.LogicalToDeviceUnits(9));
        searchCaption.Margin = new Padding(0, 0, 0, owner.LogicalToDeviceUnits(4));
        search.Margin = new Padding(0, 0, 0, owner.LogicalToDeviceUnits(6));
        commands.Margin = Padding.Empty;
        commands.Indent = owner.LogicalToDeviceUnits(18);
        // Native tree rows are an even number of pixels tall.
        int rowHeight = Math.Max(panel.Font.Height + owner.LogicalToDeviceUnits(5), owner.LogicalToDeviceUnits(23));
        commands.ItemHeight = rowHeight + rowHeight % 2;
        panel.RowStyles[3].Height = Math.Max(help.PreferredHeight, owner.LogicalToDeviceUnits(25));
        FitToScreen(owner, button, anchor, Screen.FromRectangle(anchor).WorkingArea);
    }

    private void FitToScreen(Control owner, ToolStripDropDownItem button, Rectangle anchor, Rectangle area)
    {
        // Allow one whole category to open without hiding the remaining roots.
        // Keep the same space for paging and Help as the search changes.
        int rows = commands.Nodes.Count + commands.Nodes.Cast<TreeNode>().Max(n => n.Nodes.Count);
        int chrome = Padding.Vertical + panel.Padding.Vertical + searchCaption.PreferredHeight
            + searchCaption.Margin.Vertical + search.PreferredHeight + search.Margin.Vertical + (int)panel.RowStyles[3].Height;
        int wanted = Math.Max(owner.LogicalToDeviceUnits(370), chrome + rows * commands.ItemHeight);
        int down = Math.Clamp(area.Bottom - anchor.Bottom, 0, area.Height);
        int up = Math.Clamp(anchor.Top - area.Top, 0, area.Height);
        bool openAbove = down < wanted && up > down;
        button.DropDownDirection = openAbove ? ToolStripDropDownDirection.AboveRight : ToolStripDropDownDirection.BelowRight;
        int room = openAbove ? up : down;
        int visibleRows = Math.Max(1, (Math.Min(wanted, room) - chrome) / commands.ItemHeight);
        Size = new Size(Math.Min(area.Width, owner.LogicalToDeviceUnits(420)), Math.Min(area.Height, chrome + visibleRows * commands.ItemHeight));
        host.Size = panel.Size = new Size(Width - Padding.Horizontal, Height - Padding.Vertical);
    }

    private void UpdateLinks()
    {
        if (rebuilding || commands.Nodes.Count == 0 || commands.TopNode is not { } top) return;
        above.Visible = top.PrevVisibleNode != null;
        var last = commands.Nodes[^1];
        while (last.IsExpanded && last.LastNode != null) last = last.LastNode;
        below.Visible = last.Bounds.Bottom > commands.ClientSize.Height;
    }

    private void ScrollPage(bool forward)
    {
        if (commands.TopNode is not { } top) return;
        // Retain one row of context. Paging should never run or change a method.
        for (int i = Math.Max(1, commands.VisibleCount - 1); i > 0; i--)
        {
            var next = forward ? top.NextVisibleNode : top.PrevVisibleNode;
            if (next == null) break;
            top = next;
        }
        commands.TopNode = top;
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        UpdateLinks();
        BeginInvoke(() => { if (Visible && !IsDisposed) search.Focus(); });
    }

    protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
    {
        commandChosen = null;
        base.OnClosed(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => HandleKey(keyData) || base.ProcessCmdKey(ref msg, keyData);
    protected override bool ProcessDialogKey(Keys keyData) => HandleKey(keyData) || base.ProcessDialogKey(keyData);

    private bool HandleKey(Keys key)
    {
        if (!Visible) return false;
        if (key == Keys.Escape)
        {
            Close(ToolStripDropDownCloseReason.Keyboard);
            return true;
        }

        if (key == Keys.Enter && !footer.ContainsFocus)
        {
            ChooseSelection();
            return true;
        }

        if (key is Keys.Tab or (Keys.Shift | Keys.Tab))
        {
            Control[] order = [search, commands, above, below, help];
            int index = Array.FindIndex(order, c => c.Focused);
            int step = key == Keys.Tab ? 1 : -1;
            for (int i = 0; i < order.Length; i++)
            {
                index = (index + step + order.Length) % order.Length;
                if (order[index].CanSelect && order[index].Focus()) break;
            }
            return true;
        }

        if (!search.Focused || key is not (Keys.Up or Keys.Down)) return false;
        if (string.IsNullOrWhiteSpace(search.Text))
        {
            if (commands.Nodes.Count > 0)
            {
                commands.SelectedNode = key == Keys.Down ? commands.Nodes[0] : commands.Nodes[^1];
                commands.Focus();
            }
        }
        else
        {
            var matches = Nodes(commands.Nodes).Where(IsAvailable).ToArray();
            if (matches.Length > 0)
            {
                int start = Array.IndexOf(matches, commands.SelectedNode);
                int next = start < 0 ? key == Keys.Down ? 0 : matches.Length - 1 : start + (key == Keys.Down ? 1 : -1);
                commands.SelectedNode = matches[Math.Clamp(next, 0, matches.Length - 1)];
                commands.SelectedNode.EnsureVisible();
            }
        }
        return true;
    }

    private void ChooseSelection()
    {
        if (commands.SelectedNode is not { } node) return;
        if (node.Tag is WorksheetCommand command)
        {
            if (!command.CanRun) return;
            var chosen = commandChosen;
            Close(ToolStripDropDownCloseReason.ItemClicked);
            chosen?.Invoke(command);
        }
        else if (node.Nodes.Count > 0 && (!search.Focused || string.IsNullOrWhiteSpace(search.Text))) node.Toggle();
    }

    private void UpdateResults()
    {
        string[] query = Words(search.Text);
        bool searching = query.Length > 0;
        rebuilding = true;
        commands.BeginUpdate();
        try
        {
            commands.Nodes.Clear();
            if (!searching)
            {
                AddMethods(source, showPath: false);
                RestoreExpanded(commands.Nodes);
            }
            else
            {
                string phrase = string.Join(" ", query);
                var matches = Find(source, query).ToArray();
                var exact = matches.TakeWhile(command => string.Join(" ", Words(command.Name)) == phrase).ToArray();
                if (exact.Length > 0)
                {
                    var group = commands.Nodes.Add("Exact matches");
                    foreach (var command in exact) group.Nodes.Add(CommandNode(command, true));
                }

                AddMethods(matches.Skip(exact.Length), showPath: true);
                commands.ExpandAll();
            }

            if (commands.Nodes.Count == 0)
                commands.Nodes.Add(new TreeNode(searching ? "No matching methods" : "No methods available") { ForeColor = SystemColors.GrayText });
            // On opening, start at the heading, never partway down at the first runnable method.
            commands.SelectedNode = searching ? Nodes(commands.Nodes).FirstOrDefault(IsAvailable) : commands.Nodes[0];
            // ExpandAll can scroll to the end of a long list.
            commands.TopNode = commands.Nodes[0];
            if (searching) commands.SelectedNode?.EnsureVisible();
        }
        finally
        {
            commands.EndUpdate();
            rebuilding = false;
        }
        help.Visible = search.Text.Trim().Length > 0;
        if (Visible) UpdateLinks();
    }

    private void AddMethods(IEnumerable<WorksheetCommand> methods, bool showPath)
    {
        foreach (var command in methods)
        {
            var level = commands.Nodes;
            foreach (string group in command.Groups)
            {
                if (!level.ContainsKey(group)) level.Add(group, group);
                level = level[group].Nodes;
            }
            level.Add(CommandNode(command, showPath));
        }
    }

    private void RestoreExpanded(TreeNodeCollection nodes)
    {
        foreach (TreeNode node in nodes)
        {
            if (!expanded.Contains(node.FullPath)) continue;
            node.Expand();
            RestoreExpanded(node.Nodes);
        }
    }

    private static IEnumerable<TreeNode> Nodes(TreeNodeCollection collection)
    {
        foreach (TreeNode node in collection)
        {
            yield return node;
            if (!node.IsExpanded) continue;
            foreach (var child in Nodes(node.Nodes)) yield return child;
        }
    }

    private static bool IsAvailable(TreeNode node) => node.Tag is WorksheetCommand command && command.CanRun;

    private static TreeNode CommandNode(WorksheetCommand command, bool showPath) =>
        new(showPath ? $"{command.Name}  ({command.MenuPath})" : command.Name)
        {
            Tag = command, ForeColor = command.CanRun ? SystemColors.WindowText : SystemColors.GrayText,
            ToolTipText = command.MenuPath
        };


    /// <summary>
    /// StatsDirect's methods by menu, a line for each menu, in the menus' own words and order. An assistant that has no tool
    /// to look a method up (Claude, Microsoft Copilot) is given this list to name methods from. It holds nothing of the user's.
    /// </summary>
    internal static string Catalogue(IEnumerable<WorksheetCommand> commands)
    {
        var menus = new List<(string Path, List<string> Names)>();
        foreach (var command in commands)
        {
            // A menu's dots, which say that a dialog follows, are not part of a method's name.
            string name = command.Name.TrimEnd('.', '…', ' ');
            string path = string.Join(" › ", command.Groups.Select(group => group.TrimEnd('.', '…', ' ')));
            int at = menus.FindIndex(menu => menu.Path == path);
            if (at < 0) menus.Add((path, [name]));
            else if (!menus[at].Names.Contains(name)) menus[at].Names.Add(name);
        }
        return string.Join("\n", menus.Select(menu => menu.Path + ": " + string.Join("; ", menu.Names)));
    }

    internal static IEnumerable<WorksheetCommand> Search(WorksheetCommand[] source, string query)
    {
        string[] terms = Words(query);
        return terms.Length == 0 ? source : Find(source, terms);
    }

    private static IEnumerable<WorksheetCommand> Find(WorksheetCommand[] source, string[] query)
    {
        string phrase = string.Join(" ", query);
        return source.Select(command =>
        {
            string[] name = Words(command.Name);
            string label = string.Join(" ", name);
            if (label == phrase) return (command, rank: 0);
            if (label.StartsWith(phrase, StringComparison.Ordinal)) return (command, rank: 1);
            if (Matches(name, query)) return (command, rank: 2);
            string[] context = Words(command.MenuPath + " " + command.Operation);
            return (command, rank: Matches(name.Concat(context), query) ? 3 : 4);
        })
        .Where(result => result.rank < 4)
        .OrderBy(result => result.rank)
        .Select(result => result.command);
    }

    private static bool Matches(IEnumerable<string> words, string[] query) =>
        query.All(term => words.Any(word => word.StartsWith(term, StringComparison.Ordinal)));

    private static string[] Words(string text)
    {
        var normalized = new StringBuilder(text.Length);
        foreach (char letter in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark)
                normalized.Append(char.IsLetterOrDigit(letter) ? char.ToLowerInvariant(letter) : ' ');
        }
        return normalized.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }
}

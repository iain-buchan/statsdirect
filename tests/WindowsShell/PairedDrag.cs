using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;

// Two columns of matched measurements selected in one drag of the mouse across a hidden column between them (5.4.22): the grid makes one range
// of three columns of it, and the card of two sets of measurements counted two columns and then refused them.
internal static partial class Program
{
    static async Task CheckPairedDrag(frmMain main)
    {
        var before = main.Size;
        main.Size = new Size(Math.Max(before.Width, 1800), Math.Max(before.Height, 1300));   // so that the rows show at any scaling
        var form = (Form)Call(main, "CreateGrid");
        form.WindowState = FormWindowState.Maximized;
        await Task.Delay(300);
        var workbook = (WorkbookView)Field(form, "workbookView");
        void Locked(Action action) { workbook.GetLock(); try { action(); } finally { workbook.ReleaseLock(); } }
        try
        {
            Locked(() =>
            {
                var cells = workbook.ActiveWorksheet.Cells;
                cells["A1"].Value = "Before"; cells["B1"].Value = "ID"; cells["C1"].Value = "After"; cells["D1"].Value = "Later";
                for (int row = 1; row <= 4; row++) { cells[row, 0].Value = 100 + row; cells[row, 1].Value = 500000 + row; cells[row, 2].Value = 100; cells[row, 3].Value = 90; }
                cells["B1"].EntireColumn.Hidden = true;
                cells["F1"].Select();
            });
            string Found()
            {
                object count = Call(form, "CountSelectedMeasurementColumns", 32), span = Call(form, "SelectedColumnSpan");
                try
                {
                    var plot = (System.Text.Json.Nodes.JsonObject)Call(form, "SelectedPairedDifferencePlot");
                    return $"{count} of {span}, {plot["first"]} and {plot["second"]}, {Get(Call(form, "CheckSelectedPairedDifferences"), "Count")} pairs, {string.Join(" ", plot["values"]!.AsArray())}";
                }
                catch (Exception error) { return $"{count} of {span}, " + error.GetBaseException().Message; }
            }
            string Selected() { string address = ""; Locked(() => address = workbook.RangeSelection.Address); return address; }
            // Row -1 stands for the whole columns
            foreach (var (from, to, address, expected, what) in new ((string Column, int Row), (string Column, int Row), string, string, string)[]
            {
                (("A", 0), ("C", 4), "$A$1:$C$5", "2 of 2, Before and After, 4 pairs, 1 2 3 4", "two columns dragged across a hidden one are the pair"),
                (("A", -1), ("C", -1), "$A:$C", "2 of 2, Before and After, 4 pairs, 1 2 3 4", "so are the whole columns"),
                (("A", 0), ("D", 4), "$A$1:$D$5", "3 of 3, Select two visible columns of matched measurements, over the same rows.", "a drag over three visible columns is still refused")
            })
            {
                string where = "selected";
                if (from.Row < 0) Locked(() => workbook.ActiveWorksheet.Cells[from.Column + ":" + to.Column].Select()); else where = DragCells(workbook, from, to);
                await Task.Delay(150);
                string selected = Selected(), found = Found();
                Check(selected == address && found == expected, $"{what} ({where} in {workbook.ClientSize}: {selected}, {found})");
            }
        }
        finally { form.GetType().GetProperty("Dirty", Internal)!.SetValue(form, false); form.Close(); main.Size = before; }
    }

    /// <summary>Drags the mouse from the middle of one cell to that of another.</summary>
    static string DragCells(WorkbookView workbook, (string Column, int Row) from, (string Column, int Row) to)
    {
        const int mouseMove = 0x200, leftButton = 1;
        using (var picture = new Bitmap(Math.Max(1, workbook.Width), Math.Max(1, workbook.Height)))
            workbook.DrawToBitmap(picture, new Rectangle(Point.Empty, picture.Size));   // a grid that has not been painted throws on a mouse message
        Point At((string Column, int Row) cell)
        {
            workbook.GetLock();
            try
            {
                double column = cell.Column[0] - 'A' + 0.5;
                workbook.RangeToLocation(cell.Row + 0.5, column, out double x, out double y);
                return new Point((int)Math.Round(x), (int)Math.Round(y));
            }
            finally { workbook.ReleaseLock(); }
        }
        Point start = At(from), end = At(to), inside = start;
        Control target = workbook;
        for (Control child = target.GetChildAtPoint(inside); child != null; child = target.GetChildAtPoint(inside)) { inside = child.PointToClient(target.PointToScreen(inside)); target = child; }
        void Send(int message, int flags, Point at) { at = target.PointToClient(workbook.PointToScreen(at)); SendToWindow(target.Handle, message, (IntPtr)flags, (IntPtr)((at.Y << 16) | (at.X & 0xFFFF))); }
        var keys = new byte[256];
        GetKeyboardState(keys);
        var held = (byte[])keys.Clone();
        held[1] |= 0x80;   // the left button, which the grid asks for while the mouse moves
        Send(mouseMove, 0, start);
        SetKeyboardState(held);
        try
        {
            Send(WM_LBUTTONDOWN, leftButton, start);
            for (int step = 1; step <= 10; step++) Send(mouseMove, leftButton, new Point(start.X + (end.X - start.X) * step / 10, start.Y + (end.Y - start.Y) * step / 10));
        }
        finally { SetKeyboardState(keys); }
        Send(WM_LBUTTONUP, 0, end);
        return $"from ({start.X},{start.Y}) to ({end.X},{end.Y})";
    }
}

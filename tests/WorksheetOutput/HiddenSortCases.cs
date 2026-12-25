using SpreadsheetGear;
using SpreadsheetGear.Windows.Forms;
using StatsDirect.Builtins;
using StatsDirect.Templates;
using StatsDirect.UI;

// Data > Sort and hidden cells (5.4.22). Without a filter the component's sort moves the values of a row hidden by hand and leaves the row
// hidden where it is: a value that had been left out of the analyses comes back, and another goes. Excel moves no hidden row.
internal static partial class UndoChecks
{
    static void HiddenSortCases(frmMain main, object app, List<(bool, string)> results)
    {
        var grid = (Form)typeof(frmMain).GetMethod("CreateGrid", Members, Type.EmptyTypes)!.Invoke(main, null)!;
        var sorter = typeof(frmMain).Assembly.GetType("StatsDirect.UI.ctlSort")!;
        try
        {
            var view = (WorkbookView)grid.GetType().GetField("workbookView", Members)!.GetValue(grid)!;
            T Locked<T>(Func<IWorksheet, T> read) { view.GetLock(); try { return read(view.ActiveWorksheet); } finally { view.ReleaseLock(); } }
            void Fill(IWorksheet sheet)
            {
                sheet.AutoFilterMode = false; sheet.Cells.Clear(); sheet.Cells["A1:A60"].EntireRow.Hidden = false; sheet.Cells["A1:H1"].EntireColumn.Hidden = false;
                double[] keys = { 5, 3, 9, 1, 7, 2 };
                sheet.Cells["B1"].Value = "Key"; sheet.Cells["C1"].Value = "Name";
                for (int i = 0; i < keys.Length; i++) { sheet.Cells[i + 1, 1].Value = keys[i]; sheet.Cells[i + 1, 2].Value = "r" + (i + 2); }
            }
            string Rows(IWorksheet sheet) => string.Join(" ", Enumerable.Range(1, 6).Select(r => sheet.Cells[r, 1].Text + sheet.Cells[r, 2].Text + (sheet.Cells[r, 0].EntireRow.Hidden ? "*" : "")));
            // What Sort says before it does anything, with the sheet made for the case and these cells selected
            string? Refusal(string selection, Action<IWorksheet> make) => Locked(sheet =>
            {
                Fill(sheet); make(sheet); view.RangeSelection = sheet.Cells[selection];
                return (string?)sorter.GetMethod("Refusal", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, new object[] { view.RangeSelection });
            });

            // By the command itself: refused in words that name the row and the next step, and nothing is moved
            Locked(sheet => { Fill(sheet); sheet.Cells["A4"].EntireRow.Hidden = true; view.RangeSelection = sheet.Cells["B2:C7"]; return 0; });
            ((IGrid)grid).EnsureActive(); Application.DoEvents();
            string before = Locked(Rows); Exception? refused = null;
            try { ((IUserInterface)app).Amend(new SortInPlaceOptions(), new ParameterBag()); } catch (Exception error) { refused = error; }
            results.Add((refused?.GetType().Name == "TemplateOperationCancelledException" && Locked(Rows) == before && refused.Message ==
                "Row 4 is hidden in the cells that you selected. Sort would bring its values into view and hide those of another row. Nothing was sorted. Choose Format, Row, Unhide, then choose Sort again. " +
                "Rows that a filter leaves out (Data, Filter Worksheet Rows) can stay hidden: Sort does not move them.", "Sort with a row hidden by hand is refused, naming the row and the next step: " + refused?.Message));
            // The next step that it names works as it stands: the cells are still selected
            grid.GetType().GetMethod("UnhideRow", Members)!.Invoke(grid, null);
            results.Add((!Locked(sheet => sheet.Cells["A4"].EntireRow.Hidden), "Format, Row, Unhide with the same cells selected shows the row"));

            string? several = Refusal("B1:C7", sheet => { foreach (int row in new[] { 3, 4, 5, 7 }) sheet.Cells["A" + row].EntireRow.Hidden = true; });
            results.Add((several?.StartsWith("Rows 3 to 5 and 7 are hidden in the cells that you selected. Sort would bring their values into view and hide those of other rows.") == true, "several rows are named as runs: " + several));
            string? whole = Refusal("B:C", sheet => sheet.Cells["A6"].EntireRow.Hidden = true);
            results.Add((whole?.StartsWith("Row 6 is hidden ") == true, "whole columns are judged too: " + whole));
            results.Add((Refusal("B2:C7", _ => { }) == null && Refusal("B:C", _ => { }) == null, "nothing hidden, nothing refused"));
            results.Add((Refusal("B2:C50", sheet => { sheet.Cells["F55"].Value = 1; sheet.Cells["A20"].EntireRow.Hidden = true; }) == null
                && Refusal("B2:C4", sheet => sheet.Cells["A6"].EntireRow.Hidden = true) == null, "a hidden row below the data, or outside the block, does not matter"));

            // A hidden first row that holds the names of the columns stays where it is: the sort goes on, and the panel keeps that choice on
            string? names = Refusal("B1:C7", sheet => sheet.Cells["A1"].EntireRow.Hidden = true), number = Refusal("B2:C7", sheet => sheet.Cells["A2"].EntireRow.Hidden = true);
            Locked(sheet => { Fill(sheet); sheet.Cells["A1"].EntireRow.Hidden = true; view.RangeSelection = sheet.Cells["B1:C7"]; return 0; });
            using (var panel = (Control)Activator.CreateInstance(sorter, Locked(_ => view.RangeSelection), view)!)
            {
                var top = (CheckBox)panel.Controls.Find("chkUseHeaders", true).Single();
                var keys = (DataGridView)panel.Controls.Find("gridKeys", true).Single();
                var choices = ((DataGridViewComboBoxColumn)keys.Columns[1]).Items;
                keys.Rows[0].Cells[1].Value = choices[1];
                typeof(frmMain).Assembly.GetType("StatsDirect.UI.IOkable")!.GetMethod("OkClicked")!.Invoke(panel, null);
                string shown = ((System.Data.DataRowView)choices[1]!).Row[1]!.ToString()!, sorted = Locked(Rows);
                results.Add((names == null && number?.StartsWith("Row 2 is hidden ") == true && top.Checked && !top.Enabled && shown == "Key" && sorted == "1r5 2r7 3r3 5r2 7r6 9r4"
                    && Locked(sheet => sheet.Cells["B1"].Text == "Key" && sheet.Cells["A1"].EntireRow.Hidden),
                    $"a hidden first row of column names stays, and the others are sorted by the name that it gives: {names} {shown} {sorted}; one of numbers is refused: {number}"));
            }
            results.Add((new Func<bool>(() => { Locked(sheet => { Fill(sheet); view.RangeSelection = sheet.Cells["B1:C7"]; return 0; }); using var panel = (Control)Activator.CreateInstance(sorter, Locked(_ => view.RangeSelection), view)!;
                return ((CheckBox)panel.Controls.Find("chkUseHeaders", true).Single()).Enabled; })(), "with nothing hidden the choice about the top row is the user's"));

            // With a filter at work the component leaves every hidden row where it is, one hidden by hand included: the sort may go on
            foreach (var (filter, name) in new (Action<IWorksheet>, string)[] {
                (sheet => sheet.Cells["B1:C7"].AutoFilter(0, "<>9", AutoFilterOperator.And, null, true), "in these columns"),
                (sheet => { for (int i = 0; i < 7; i++) sheet.Cells[i, 5].Value = i; sheet.Cells["F1:F7"].AutoFilter(0, "<>3", AutoFilterOperator.And, null, true); }, "in another column") })
            {
                string? said = Refusal("B2:C7", sheet => { filter(sheet); sheet.Cells["A5"].EntireRow.Hidden = true; });
                string sorted = Locked(sheet => { sheet.Cells["B2:C7"].Sort(SortOrientation.Rows, true, new SortKey(0, SpreadsheetGear.SortOrder.Ascending, SortDataOption.Normal)); return Rows(sheet); });
                results.Add((said == null && sorted == "2r7 3r3 9r4* 1r5* 5r2 7r6", $"with a filter {name} the hidden rows stay and the others are sorted: {said} {sorted}"));
            }
            string? idle = Refusal("B2:C7", sheet => { sheet.Cells["B1:C7"].AutoFilter(); sheet.Cells["A5"].EntireRow.Hidden = true; });
            results.Add((idle?.StartsWith("Row 5 is hidden ") == true, "a filter that leaves nothing out does not protect a row hidden by hand: " + idle));

            // A hidden column beside the block is named in the panel, above the keys, which keep their room
            (string? Note, int Keys, bool Whole) Panel(string selection, Action<IWorksheet> make, string? picture = null)
            {
                Locked(sheet => { Fill(sheet); make(sheet); view.RangeSelection = sheet.Cells[selection]; return 0; });
                using var panel = (Control)Activator.CreateInstance(sorter, Locked(_ => view.RangeSelection), view)!;
                panel.CreateControl(); panel.PerformLayout();
                if (picture != null) { using var image = new Bitmap(panel.Width, panel.Height); panel.DrawToBitmap(image, new Rectangle(Point.Empty, panel.Size)); image.Save(picture); }
                var note = panel.Controls.Find("lblHidden", true).SingleOrDefault() as Label;
                bool whole = note != null && note.Width <= panel.Width && note.Height >= TextRenderer.MeasureText(note.Text, note.Font, new Size(note.Width - note.Padding.Horizontal, 0), TextFormatFlags.WordBreak).Height;
                return (note?.Text, panel.Controls.Find("gridKeys", true).Single().Height, whole);
            }
            string? shots = Environment.GetEnvironmentVariable("STATSDIRECT_WORKSHEET_OUTPUT_ARTIFACTS");
            var plain = Panel("B1:C7", _ => { });
            var beside = Panel("B1:C7", sheet => { sheet.Cells["D3"].Value = 4; sheet.Cells["D1"].EntireColumn.Hidden = true; }, string.IsNullOrEmpty(shots) ? null : Path.Combine(shots, "sort-hidden-column.png"));
            results.Add((plain.Note == null && beside.Note == "Column D is hidden beside the cells that you selected, and its values will not move with the rows. To sort it too, choose Cancel, show it and select it with the block."
                && beside.Keys >= plain.Keys && beside.Whole, $"a hidden column beside the block is named, in lines that show whole: {beside.Note} (keys {plain.Keys} and {beside.Keys})"));
            var both = Panel("B1:C7", sheet => { sheet.Cells["A2"].Value = 1; sheet.Cells["D3"].Value = 4; sheet.Cells["E4"].Value = 5; foreach (string c in new[] { "A1", "D1", "E1", "G1" }) sheet.Cells[c].EntireColumn.Hidden = true; });
            results.Add((both.Note?.StartsWith("Columns A, D and E are hidden beside the cells that you selected, and their values will not move with the rows.") == true, "on both sides: " + both.Note));
            results.Add((Panel("B1:C7", sheet => sheet.Cells["D1"].EntireColumn.Hidden = true).Note == null
                && Panel("B1:C7", sheet => { sheet.Cells["D30"].Value = 4; sheet.Cells["D1"].EntireColumn.Hidden = true; }).Note == null
                && Panel("B1:C7", sheet => { sheet.Cells["D3"].Value = 4; sheet.Cells["E3"].Value = 4; sheet.Cells["E1"].EntireColumn.Hidden = true; }).Note == null
                && Panel("A1:D7", sheet => { sheet.Cells["D3"].Value = 4; sheet.Cells["C1"].EntireColumn.Hidden = true; }).Note == null
                && Panel("B1:C7", sheet => sheet.Cells["D1:XFD1"].EntireColumn.Hidden = true).Note == null,
                "an empty column, one with values on other rows only, one with a visible column between, one inside the block, and unused columns are not named"));
        }
        finally
        {
            grid.GetType().GetProperty("Dirty", Members)!.SetValue(grid, false);
            grid.Close();
        }
    }
}

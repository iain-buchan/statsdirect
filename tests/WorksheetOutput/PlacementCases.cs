using SpreadsheetGear;
using SpreadsheetGear.Windows.Forms;
using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Templates;
using StatsDirect.UI;
using System.Reflection;

// Where results go, and what Sort sorts, when several areas are selected: beside all of them, in the place of each column that was
// selected and never over one that was not. Until 5.4.19 the first area alone gave the place, so that results "after" columns A and D
// went between them, and results "replacing" A and D took A and B; and Sort sorted the first area and said nothing.
internal static partial class UndoChecks
{
    static void PlacementCases(frmMain main, object app, List<(bool, string)> results)
    {
        Placement(main, app, results, "after A1:A10 and D3:D12, two results", "A1:A10,D3:D12", RelativePosition.AfterSelection, new[] { 4, 5 }, c => c < 4 ? c : c + 2);
        Placement(main, app, results, "after D3:D12 and A1:A10, two results", "D3:D12,A1:A10", RelativePosition.AfterSelection, new[] { 4, 5 }, c => c < 4 ? c : c + 2);
        Placement(main, app, results, "before D3:D12 and B12:B21, one result", "D3:D12,B12:B21", RelativePosition.BeforeSelection, new[] { 1 }, c => c < 1 ? c : c + 1);
        Placement(main, app, results, "in place of A1:A10 and D3:D12, two results", "A1:A10,D3:D12", RelativePosition.ReplaceSelection, new[] { 0, 3 }, c => c is 0 or 3 ? null : c);
        Placement(main, app, results, "in place of D3:D12 and A1:A10, two results in that order", "D3:D12,A1:A10", RelativePosition.ReplaceSelection, new[] { 3, 0 }, c => c is 0 or 3 ? null : c);
        Placement(main, app, results, "in place of A1:A10 and D3:D12, one result", "A1:A10,D3:D12", RelativePosition.ReplaceSelection, new[] { 0 }, c => c == 0 ? null : c);
        Placement(main, app, results, "in place of A1:A10 and D3:D12, three results", "A1:A10,D3:D12", RelativePosition.ReplaceSelection, new[] { 0, 3, 4 },
            c => c is 0 or 3 ? null : c < 4 ? c : c + 1);
        Placement(main, app, results, "in place of A1:D12 with column B hidden, two results", "A1:D12", RelativePosition.ReplaceSelection, new[] { 0, 2 }, c => c is 0 or 2 ? null : c,
            sheet => sheet.Cells["B1"].EntireColumn.Hidden = true);
        // Neighbouring columns selected on different rows are separate areas. A result beyond them must leave C intact.
        Placement(main, app, results, "in place of A1:A10 and B12:B21, three results", "A1:A10,B12:B21", RelativePosition.ReplaceSelection, new[] { 0, 1, 2 },
            c => c is 0 or 1 ? null : c + 1, sheet => sheet.Cells["C4"].Value = "Keep me");
        Placement(main, app, results, "in place of A1:A10 and hidden D3:D12, two results", "A1:A10,D3:D12", RelativePosition.ReplaceSelection, new[] { 0, 4 },
            c => c == 0 ? null : c < 4 ? c : c + 1, sheet => sheet.Cells["D1"].EntireColumn.Hidden = true);
        Placement(main, app, results, "in place of A1:A10 and C3:D12 with trailing D hidden", "A1:A10,C3:D12", RelativePosition.ReplaceSelection, new[] { 0, 2, 4 },
            c => c is 0 or 2 ? null : c < 4 ? c : c + 1, sheet => sheet.Cells["D1"].EntireColumn.Hidden = true);
        RefusePartialWrite(main, results);
        RestoreAfterFailure(main, results);
        // One block, as it always was
        Placement(main, app, results, "in place of the one block A1:B10, three results", "A1:B10", RelativePosition.ReplaceSelection, new[] { 0, 1, 2 }, c => c < 3 ? null : c);
        Placement(main, app, results, "after the one block A1:B10, two results", "A1:B10", RelativePosition.AfterSelection, new[] { 2, 3 }, c => c < 2 ? c : c + 2);
        // The cursor stands in cells that were merged into one, and ranges are added with Ctrl
        Placement(main, app, results, "after A1:A10 and D3:D12 added to a cursor in the merged cell H1:J1, one result", "H1:J1,A1:A10,D3:D12", RelativePosition.AfterSelection, new[] { 4 },
            c => c < 4 ? c : c + 1, sheet => sheet.Cells["H1:J1"].Merge());

        MergedCursor(main, results);
        SortCases(main, app, results);
    }

    static void RefusePartialWrite(frmMain main, List<(bool, string)> results)
    {
        foreach (bool merged in new[] { true, false })
        foreach (int count in new[] { 2, 3 })
        {
            (Form child, WorkbookView view) = Grid(main);
            Snapshot before = Locked(view, sheet =>
            {
                Fill(sheet);
                if (merged)
                {
                    sheet.Cells["C1:D1"].Merge();
                    sheet.Cells["C1"].Value = "Merged heading";
                }
                else sheet.Cells["C1:D1"].FormulaArray = "=A4:B4";
                Select(view, sheet, "A1:A10,D3:D12");
                return Take(sheet);
            });
            IGrid grid = (IGrid)child;
            grid.EnsureActive(); Application.DoEvents();
            string label = $"{count} results at A and D, with C1:D1 {(merged ? "merged" : "an array formula")}";
            Exception? refusal = null;
            using var watch = new BoxWatcher(main);
            try { grid.WriteDataFrame(Results(count), false, "*", RelativePosition.ReplaceSelection); }
            catch (Exception ex) { refusal = ex; }
            results.Add((refusal?.GetType().Name == "TemplateOperationCancelledException"
                && refusal.Message.Contains(merged ? "merged" : "array formula"), label + " is refused before changing anything"));
            results.Add(Same(label + " preserves A, the conflicting cells and all neighbouring columns", before, Locked(view, Take)));
            results.Add((!Can(child, "CanUndo") && Locked(view, sheet => merged ? sheet.Cells["C1"].MergeArea.ColumnCount == 2 :
                sheet.Cells["C1"].CurrentArray.ColumnCount == 2), label + " leaves the original range intact without adding a command"));
        }
    }

    // A write that fails part way through for any other reason leaves the sheet as it was. Here the cells of A may be written and those of D are locked.
    static void RestoreAfterFailure(frmMain main, List<(bool, string)> results)
    {
        foreach (int count in new[] { 2, 3 })
        {
            (Form child, WorkbookView view) = Grid(main);
            Snapshot before = Locked(view, sheet =>
            {
                Fill(sheet);
                sheet.Cells.Locked = false;
                sheet.Cells["D1"].EntireColumn.Locked = true;
                Select(view, sheet, "A1:A10,D3:D12");
                sheet.ProtectContents = true;
                return Take(sheet);
            });
            IGrid grid = (IGrid)child;
            grid.EnsureActive(); Application.DoEvents();
            string label = $"{count} results at A and D, with D locked";
            Exception? refusal = null;
            using var watch = new BoxWatcher(main);
            try { grid.WriteDataFrame(Results(count), false, "*", RelativePosition.ReplaceSelection); }
            catch (Exception ex) { refusal = ex; }
            results.Add((refusal != null || watch.Said.Length > 0, $"{label} is refused: {refusal?.Message ?? watch.Said}"));
            AnsweredBoxes.RemoveAll(box => box == "SpreadsheetGear: " + watch.Said);   // the box that this case expects
            results.Add(Same(label + " leaves every column as it was", before, Locked(view, Take)));
            results.Add((!Can(child, "CanUndo") && Locked(view, sheet => sheet.ProtectContents), label + " adds no command, and the sheet stays locked"));
        }
    }

    static DataFrame Results(int count)
    {
        DataFrame frame = new();
        for (int v = 0; v < count; v++)
        {
            DoubleVariable variable = new(3, "Result " + (v + 1));
            for (int i = 0; i < 3; i++) variable.SetData(i, 100 * (v + 1) + i);
            frame.Variables.Add(variable);
        }
        return frame;
    }

    /// <param name="columns">Where each result belongs</param>
    /// <param name="moved">Where a column of the sheet is after the write: null where a result has taken its place</param>
    static void Placement(frmMain main, object app, List<(bool, string)> results, string label, string selection, RelativePosition position, int[] columns,
        Func<int, int?> moved, Action<IWorksheet>? prepare = null)
    {
        label = "results " + label;
        (Form child, WorkbookView view) = Grid(main);
        Snapshot before = Locked(view, sheet => { Fill(sheet); prepare?.Invoke(sheet); return Take(sheet); });
        Locked(view, sheet => Select(view, sheet, selection));
        ((IGrid)child).EnsureActive(); Application.DoEvents();
        // The place is picked with the sheet, as a user picks it
        ((IUserInterface)app).OutputFrame(Results(columns.Length), true, false, "*", Program.Pick(Program.Panes((IGrid)child)[0], position), RelativePosition.AfterSelection);
        Application.DoEvents();
        Snapshot written = Locked(view, Take);
        List<string> wrong = new();
        for (int v = 0; v < columns.Length; v++)
        {
            if (!Equals(written.Values[0, columns[v]], "Result " + (v + 1))) wrong.Add($"{Letter(columns[v])}1 {Show(written.Values[0, columns[v]])}");
            for (int i = 0; i < 3; i++)
                if (!Equals(written.Values[i + 1, columns[v]], 100.0 * (v + 1) + i)) wrong.Add($"{Letter(columns[v])}{i + 2} {Show(written.Values[i + 1, columns[v]])}");
        }
        int rows = before.Values.GetLength(0), width = before.Values.GetLength(1);
        for (int c = 0; c < width; c++)
            if (moved(c) is int now && now < width)
                for (int row = 0; row < rows; row++)
                    if (!before.Formulas[row, c].StartsWith('=') && !Equals(before.Values[row, c], written.Values[row, now]))
                        wrong.Add($"{Letter(c)}{row + 1} {Show(before.Values[row, c])} is {Show(written.Values[row, now])} in {Letter(now)}{row + 1}");
        results.Add((wrong.Count == 0, $"{label}: in column {string.Join(", ", columns.Select(Letter))}, and the other columns keep their values" +
            (wrong.Count == 0 ? "" : $": {wrong.Count} wrong: " + string.Join("; ", wrong.Take(6)))));
        // The next results follow these
        string chosen = Locked(view, _ => view.RangeSelection.Address.Replace("$", ""));
        string expected = string.Join(",", columns.Select(c => Letter(c) + "1:" + Letter(c) + "4"));
        results.Add((Cells(chosen) == Cells(expected), $"{label}: they are selected afterwards: {chosen}"));
        UndoRedoUndo(child, view, results, label, before, written);
    }

    // The columns of an address, one by one, so that A1:B4 and A1:A4,B1:B4 are the same
    static string Cells(string address) => string.Join(" ", address.Split(',').SelectMany(area =>
    {
        string[] ends = area.Split(':');
        return Enumerable.Range(ends[0][0], ends[^1][0] - ends[0][0] + 1).Select(c => (char)c + ends[0][1..] + ":" + ends[^1][1..]);
    }));

    static object? Areas(string method, IRange selection) => typeof(frmMain).Assembly.GetType("StatsDirect.UI.SelectedAreas")!
        .GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { selection });

    static void MergedCursor(frmMain main, List<(bool, string)> results)
    {
        (Form child, WorkbookView view) = Grid(main);
        IGrid grid = (IGrid)child;
        Locked(view, sheet => { Fill(sheet); sheet.Cells["D1:F1"].Merge(); return 0; });
        (bool Selection, bool Cell) At(string address) => Locked(view, sheet => { sheet.Cells[address].Select(); return (grid.HasSelection(), (bool)Areas("IsCell", view.RangeSelection)!); });
        results.Add((At("D1") == (false, true) && At("D1:F1") == (false, true), "a cursor in cells that were merged into one is not a selection of data"));
        results.Add((At("A1") == (false, true) && At("D1:G1") == (true, false) && At("D1:F2") == (true, false) && At("A1:B1") == (true, false) && At("D:F") == (true, false),
            "one cell is the cursor, and any block, one that holds the merged cells included, is a selection"));
    }

    static void SortCases(frmMain main, object app, List<(bool, string)> results)
    {
        (Form child, WorkbookView view) = Grid(main);
        Snapshot before = Locked(view, sheet => { Fill(sheet); return Take(sheet); });
        ((IGrid)child).EnsureActive(); Application.DoEvents();
        Locked(view, sheet => Select(view, sheet, "D3:D12,A1:A10"));
        Exception? refused = null;
        try { ((IUserInterface)app).Amend(new SortInPlaceOptions(), new ParameterBag()); } catch (Exception error) { refused = error; }
        results.Add((refused?.GetType().Name == "TemplateOperationCancelledException" && refused.Message == "Sort works on one block of cells, and you selected separate areas: D3:D12, A1:A10. " +
            "Nothing was sorted. Select one block, then choose Sort again.", "Sort of separate areas is refused, naming them and the next step: " + refused?.Message));
        results.Add(Same("Sort of separate areas changes nothing", before, Locked(view, Take)));

        string Block(string selection) => Locked(view, sheet => { sheet.Cells[selection].Select(); return ((IRange?)Areas("Block", view.RangeSelection))?.Address.Replace("$", "") ?? "none"; });
        results.Add((Block("E3:E12,D3:D12") == "D3:E12" && Block("D3:E12") == "D3:E12" && Block("G1,D3:D12,E3:E12") == "D3:E12" && Block("D:D,E:E") == "D:E",
            "neighbours on the same rows are one block, whichever was selected first, and the cursor's cell is not part of it"));
        results.Add((Block("A1:A10,D1:D10") == "none" && Block("D3:D12,E4:E13") == "none" && Block("D3:D12,E3:E11") == "none", "columns with another between them, or on other rows, are not"));

        // Two neighbours selected with Ctrl are sorted as one block: the rows stay together
        Locked(view, sheet => { sheet.Cells["E3:E12,D3:D12"].Select(); return 0; });
        var panel = (Control)Activator.CreateInstance(typeof(frmMain).Assembly.GetType("StatsDirect.UI.ctlSort")!, Areas("Block", view.RangeSelection), view)!;
        using (panel)
        {
            ((CheckBox)panel.Controls.Find("chkUseHeaders", true).Single()).Checked = false;
            var keys = (DataGridView)panel.Controls.Find("gridKeys", true).Single();
            keys.Rows[0].Cells[1].Value = ((DataGridViewComboBoxColumn)keys.Columns[1]).Items.Count > 1 ? ((DataGridViewComboBoxColumn)keys.Columns[1]).Items[1] : null;
            for (int row = 1; row < keys.Rows.Count; row++) if (!keys.Rows[row].IsNewRow) keys.Rows[row].Cells[1].Value = ((DataGridViewComboBoxColumn)keys.Columns[1]).Items[0];
            typeof(frmMain).Assembly.GetType("StatsDirect.UI.IOkable")!.GetMethod("OkClicked")!.Invoke(panel, null);
        }
        Snapshot sorted = Locked(view, Take);
        var pairs = Third.Zip(Fourth).OrderBy(pair => pair.First).ToArray();
        results.Add((Enumerable.Range(0, 10).All(i => Equals(sorted.Values[i + 2, 3], pairs[i].First) && Equals(sorted.Values[i + 2, 4], pairs[i].Second)),
            "two neighbouring columns selected apart are sorted by the first of them with their rows kept together"));
        UndoRedoUndo(child, view, results, "Sort of two neighbouring columns", before, sorted);
    }
}

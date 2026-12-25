using SpreadsheetGear;
using SpreadsheetGear.Windows.Forms;
using StatsDirect.Data;
using StatsDirect.TemplateProcessing;
using StatsDirect.Templates;
using StatsDirect.UI;
using System.Globalization;
using System.Reflection;

// Checks of Edit > Undo and Edit > Redo in a worksheet after a command that moves cells.
//
// The first is the write of an operation's results beside the selection. The operation is the real Apply Function, run by the template
// processor with its prompts answered in the main window as a user answers them: the selection made beforehand, the expression and the
// column name typed, and the destination left at what is offered, the current sheet after the selection. That write inserts the results
// and moves every cell of the used rows from the insertion column on one column to the right. One Edit > Undo has to put all of it
// back: the cells of the inserted column, every occupied column beyond it, the cells the move filled at the right edge, the formulas that
// referred to moved cells, the number formats and the column widths. Redo then writes again, and a second Undo puts it all back again.
//
// The others are the worksheet's own commands that insert or delete rows, columns or cells, run by the handlers of their menu items, the
// Insert Cells and Delete Cells dialogs answered as a user answers them; and the Insert... and Delete... of the right-click menu of the
// grid that a prompt shows for data that are typed, which has its own undo history (Ctrl+Z).
internal static partial class UndoChecks
{
    const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Region = "A1:L40";
    const string Title = "Undo check result";
    static readonly double[] First = { 12.1, 9.4, 15.8, 7.3, 11.6, 14.2, 8.9, 13.5, 10.7, 16.4 };   // A1:A10
    static readonly double[] Second = { 10.3, 9.9, 12.4, 8.1, 9.2, 13.6, 7.5, 11.8, 10.1, 13.0 };   // B12:B21
    static readonly double[] Third = { 21, 24, 22, 27, 23, 26, 25, 29, 28, 20 };                    // D3:D12
    static readonly double[] Fourth = { 31, 33, 30, 36, 32, 35, 34, 38, 37, 39 };                   // E3:E12

    sealed record Snapshot(object?[,] Values, string[,] Formulas, string[,] Formats, double[] Widths);

    internal static void Run(frmMain main, object app, Action<bool, string> check)
    {
        List<(bool Passed, string Description)> results = new();
        ApplyFunctionCase(main, app, results, "one range B12:B21, X1", "B12:B21", "X1", 2, Second);
        ApplyFunctionCase(main, app, results, "separate ranges A1:A10 then B12:B21, X1 - X2", "A1:A10,B12:B21", "X1 - X2", 2, First.Zip(Second, (a, b) => a - b).ToArray());
        ApplyFunctionCase(main, app, results, "separate ranges B12:B21 then A1:A10, X1 - X2", "B12:B21,A1:A10", "X1 - X2", 2, Second.Zip(First, (b, a) => b - a).ToArray());

        WholeColumnCase(main, app, results, "the whole column A", "A:A", "X1 * 2", 1, new[] { "2", "4", "*", "8", "10", "", "", "", "", "", "" });
        WholeColumnCase(main, app, results, "the whole columns A and B", "A:B", "X1 + X2", 2, new[] { "11", "22", "*", "44", "*", "", "", "", "", "", "" });

        // The worksheet's own commands: the menu item's handler, the selection, the dialog's choice if it has a dialog, and where the
        // cells of the sheet go (row and column from zero; null where a cell is left blank)
        CommandCase(main, results, "Insert > Row at row 5", "rowToolStripMenuItem_Click", "B5", null, (r, c) => r < 4 ? (r, c) : r == 4 ? null : (r - 1, c));
        CommandCase(main, results, "Insert > Column at column D", "columnToolStripMenuItem_Click", "D5", null, (r, c) => c < 3 ? (r, c) : c == 3 ? null : (r, c - 1));
        CommandCase(main, results, "Edit > Delete row, row 5", "deleteRowToolStripMenuItem_Click", "B5", null, (r, c) => r < 4 ? (r, c) : (r + 1, c));
        CommandCase(main, results, "Edit > Delete column, column D", "deleteColumnToolStripMenuItem_Click", "D5", null, (r, c) => c < 3 ? (r, c) : (r, c + 1));
        CommandCase(main, results, "Insert > Cells, shift cells right, D4:D6", "cellsToolStripMenuItem1_Click", "D4:D6", "rdoRight",
            (r, c) => r is < 3 or > 5 || c < 3 ? (r, c) : c == 3 ? null : (r, c - 1));
        CommandCase(main, results, "Insert > Cells, shift cells down, D4:E4", "cellsToolStripMenuItem1_Click", "D4:E4", "rdoDown",
            (r, c) => c is < 3 or > 4 || r < 3 ? (r, c) : r == 3 ? null : (r - 1, c));
        CommandCase(main, results, "Insert > Cells, entire column, D4", "cellsToolStripMenuItem1_Click", "D4", "rdoColumn", (r, c) => c < 3 ? (r, c) : c == 3 ? null : (r, c - 1));
        CommandCase(main, results, "Insert > Cells, entire row, D4", "cellsToolStripMenuItem1_Click", "D4", "rdoRow", (r, c) => r < 3 ? (r, c) : r == 3 ? null : (r - 1, c));
        CommandCase(main, results, "Edit > Delete cells, shift cells left, D4:D6", "deleteSpecialToolStripMenuItem_Click", "D4:D6", "rdoLeft",
            (r, c) => r is < 3 or > 5 || c < 3 ? (r, c) : (r, c + 1));
        CommandCase(main, results, "Edit > Delete cells, shift cells up, D4:E4", "deleteSpecialToolStripMenuItem_Click", "D4:E4", "rdoUp",
            (r, c) => c is < 3 or > 4 || r < 3 ? (r, c) : (r + 1, c));
        CommandCase(main, results, "Edit > Delete cells, entire column, D4", "deleteSpecialToolStripMenuItem_Click", "D4", "rdoColumn", (r, c) => c < 3 ? (r, c) : (r, c + 1));
        CommandCase(main, results, "Edit > Delete cells, entire row, D4", "deleteSpecialToolStripMenuItem_Click", "D4", "rdoRow", (r, c) => r < 3 ? (r, c) : (r + 1, c));
        HistoryCase(main, app, results);
        OtherSheetCase(main, app, results);
        PromptGridCase(main, app, results);
        PlacementCases(main, app, results);
        SortCases(main, results);
        HiddenSortCases(main, app, results);
        DeleteSheetCase(main, results);
        HiddenColumnCases(main, results);

        // Every case is run and what it showed is printed before the first failure stops the checks
        foreach ((_, string description) in results.Where(result => !result.Passed)) Console.WriteLine("OBSERVED " + description);
        Console.WriteLine("progress: source cases");
        SourceCases(main, app, results);
        results.Add((AnsweredBoxes.Count == 0, "no unexpected message box appeared" + (AnsweredBoxes.Count == 0 ? "" : ": " + string.Join(" | ", AnsweredBoxes.Take(4)))));
        foreach ((bool passed, string description) in results) check(passed, description);
    }

    static void ApplyFunctionCase(frmMain main, object app, List<(bool, string)> results, string label, string selection, string expression, int column, double[] expected)
    {
        (Form child, WorkbookView view) = Grid(main);
        IGrid grid = (IGrid)child;
        string letter = Letter(column);
        Snapshot before = Locked(view, sheet => { Fill(sheet); return Take(sheet); });
        string taken = Locked(view, sheet => Select(view, sheet, selection));
        results.Add((taken == selection, $"{label}: the worksheet's selection is {selection} in that order: {taken}"));

        grid.EnsureActive(); Application.DoEvents();
        (bool completed, string destination) = ApplyFunction(main, app, grid, expression);
        Application.DoEvents();
        results.Add((completed, $"{label}: Apply Function runs to its end"));
        results.Add((destination == "AfterSelection, the current sheet", $"{label}: the destination offered and taken is the current sheet after the selection: {destination}"));

        Snapshot written = Locked(view, Take);
        int rows = before.Values.GetLength(0), columns = before.Values.GetLength(1);
        bool titled = Equals(written.Values[0, column], Title);
        List<string> wrong = new();
        for (int i = 0; i < expected.Length; i++)
            if (written.Values[i + 1, column] is not double value || Math.Abs(value - expected[i]) > 1e-10)
                wrong.Add($"{letter}{i + 2} {Show(written.Values[i + 1, column])} for {Show(expected[i])}");
        for (int row = expected.Length + 1; row < rows; row++)
            if (written.Values[row, column] != null) wrong.Add($"{letter}{row + 1} {Show(written.Values[row, column])} for a blank");
        results.Add((titled && wrong.Count == 0, $"{label}: the title is written to {letter}1 and the ten results to {letter}2:{letter}11, in the order of the selection" +
            (titled ? "" : $": {letter}1 is {Show(written.Values[0, column])}") + (wrong.Count == 0 ? "" : ": " + string.Join("; ", wrong.Take(6)))));
        List<string> unmoved = new();
        for (int row = 0; row < rows; row++)
            for (int c = 0; c < columns - 1; c++)
            {
                int now = c >= column ? c + 1 : c;
                if (!Equals(before.Values[row, c], written.Values[row, now]))
                    unmoved.Add($"{Letter(c)}{row + 1} {Show(before.Values[row, c])} is {Show(written.Values[row, now])} in {Letter(now)}{row + 1}");
            }
        results.Add((unmoved.Count == 0, $"{label}: the write keeps every value, those from column {letter} on one column to the right" +
            (unmoved.Count == 0 ? "" : $": {unmoved.Count} wrong: " + string.Join("; ", unmoved.Take(6)))));

        UndoRedoUndo(child, view, results, label, before, written);
    }

    // Iain's report of 24 December 2026. A whole column reaches down to the last used row of its sheet, which a longer column sets: the
    // results end with the data of the selected columns. They were filled with "*" down to that row.
    static void WholeColumnCase(frmMain main, object app, List<(bool, string)> results, string label, string selection, string expression, int column, string[] expected)
    {
        (Form child, WorkbookView view) = Grid(main);
        string taken = Locked(view, sheet =>
        {
            double?[][] data = { new double?[] { 1, 2, null, 4, 5 }, new double?[] { 10, 20, 30, 40 }, Enumerable.Range(1, 11).Select(i => (double?)i).ToArray() };
            for (int c = 0; c < data.Length; c++)
            {
                sheet.Cells[0, c].Value = "abc".Substring(c, 1);
                for (int i = 0; i < data[c].Length; i++) if (data[c][i] is double value) sheet.Cells[i + 1, c].Value = value;
            }
            return Select(view, sheet, selection);
        });
        results.Add((taken == selection, $"{label}: the worksheet's selection is {selection}: {taken}"));
        ((IGrid)child).EnsureActive(); Application.DoEvents();
        bool completed = ApplyFunction(main, app, (IGrid)child, expression).Item1;
        Application.DoEvents();
        string[] written = Locked(view, sheet => Enumerable.Range(1, expected.Length).Select(row => sheet.Cells[row, column].Text).ToArray());
        results.Add((completed && written.SequenceEqual(expected), $"{label}, {expression}: the results stand beside the data, with * for a missing value among them and nothing below them, down to the sheet's last used row: "
            + string.Join(" ", written.Select(text => text.Length == 0 ? "-" : text))));
    }

    // One Edit > Undo back to the sheet as it was before the command, Edit > Redo to the sheet as the command left it, and Undo again
    static void UndoRedoUndo(Form child, WorkbookView view, List<(bool, string)> results, string label, Snapshot before, Snapshot after)
    {
        results.Add((Can(child, "CanUndo"), $"{label}: Edit > Undo is available after the command"));
        Edit(child, "undoToolStripMenuItem_Click");
        results.Add(Same($"{label}: one Edit > Undo puts {Region} back as it was, values, formulas, number formats and column widths", before, Locked(view, Take)));
        results.Add((Can(child, "CanRedo"), $"{label}: Edit > Redo is available after the Undo"));
        Edit(child, "redoToolStripMenuItem_Click");
        results.Add(Same($"{label}: Edit > Redo makes {Region} again what the command left", after, Locked(view, Take)));
        Edit(child, "undoToolStripMenuItem_Click");
        results.Add(Same($"{label}: Edit > Undo after the Redo puts {Region} back as it was once more", before, Locked(view, Take)));
    }

    static void CommandCase(frmMain main, List<(bool, string)> results, string label, string handler, string selection, string? choice, Func<int, int, (int, int)?> from)
    {
        (Form child, WorkbookView view) = Grid(main);
        Snapshot before = Locked(view, sheet => { Fill(sheet); return Take(sheet); });
        Locked(view, sheet => Select(view, sheet, selection));
        ((IGrid)child).EnsureActive(); Application.DoEvents();
        bool answered = Command(child, handler, choice);
        results.Add((answered, $"{label}: the command runs" + (choice == null ? "" : " with its dialog answered")));
        Snapshot after = Locked(view, Take);
        // Where each value is after the command. A formula's value is left out: it may refer to a cell the command deleted.
        List<string> wrong = new();
        int rows = before.Values.GetLength(0), columns = before.Values.GetLength(1);
        for (int row = 0; row < rows; row++)
            for (int c = 0; c < columns; c++)
            {
                (int Row, int Column)? source = from(row, c);
                bool known = source == null || (source.Value.Row < rows && source.Value.Column < columns);
                if (!known) continue; // from beyond the region that is compared
                object? expected = source == null ? null : before.Values[source.Value.Row, source.Value.Column];
                bool formula = source != null && before.Formulas[source.Value.Row, source.Value.Column].StartsWith('=');
                if (!formula && !Equals(expected, after.Values[row, c])) wrong.Add($"{Letter(c)}{row + 1} {Show(after.Values[row, c])} for {Show(expected)}");
            }
        results.Add((wrong.Count == 0, $"{label}: the cells are where the command puts them" + (wrong.Count == 0 ? "" : $": {wrong.Count} wrong: " + string.Join("; ", wrong.Take(6)))));
        UndoRedoUndo(child, view, results, label, before, after);
    }

    // A command made outside the worksheet's undo history would leave the earlier commands to be undone at addresses that have since
    // moved. Here an operation's write is followed by Insert > Row, and the two are undone in turn.
    static void HistoryCase(frmMain main, object app, List<(bool, string)> results)
    {
        const string label = "an operation's write, then Insert > Row";
        (Form child, WorkbookView view) = Grid(main);
        IGrid grid = (IGrid)child;
        Snapshot before = Locked(view, sheet => { Fill(sheet); return Take(sheet); });
        Locked(view, sheet => Select(view, sheet, "A1:A10"));
        grid.EnsureActive(); Application.DoEvents();
        ((IUserInterface)app).OutputFrame(Written(), true, false, "*", null, RelativePosition.AfterSelection);
        Application.DoEvents();
        Snapshot written = Locked(view, Take);
        results.Add((Equals(written.Values[0, 1], "Written") && Equals(written.Values[2, 1], 1.5) && Equals(written.Values[11, 2], Second[0]),
            $"{label}: the write is in column B and the cells from there on are one column to the right"));
        Locked(view, sheet => Select(view, sheet, "B5"));
        Command(child, "rowToolStripMenuItem_Click", null);
        Snapshot inserted = Locked(view, Take);
        results.Add((inserted.Values[4, 0] == null && Equals(inserted.Values[5, 0], First[4]), $"{label}: the row is inserted at row 5"));
        Edit(child, "undoToolStripMenuItem_Click");
        results.Add(Same($"{label}: the first Edit > Undo takes the row out and leaves the write", written, Locked(view, Take)));
        Edit(child, "undoToolStripMenuItem_Click");
        results.Add(Same($"{label}: the second Edit > Undo puts {Region} back as it was before the write", before, Locked(view, Take)));
    }

    // Undo and Redo of an operation's write while another sheet of the workbook is in front: they act on the sheet that was written
    static void OtherSheetCase(frmMain main, object app, List<(bool, string)> results)
    {
        const string label = "an operation's write, undone and redone from another sheet";
        (Form child, WorkbookView view) = Grid(main);
        IWorksheet data = Locked(view, sheet => sheet);
        Edit(child, "sheetToolStripMenuItem_Click"); // Insert > Sheet, which brings the new sheet to the front
        IWorksheet other = Locked(view, sheet => sheet);
        Locked(view, _ => view.ActiveWorksheet = data);
        Snapshot before = Locked(view, sheet => { Fill(sheet); return Take(sheet); });
        Locked(view, sheet => Select(view, sheet, "A1:A10"));
        ((IGrid)child).EnsureActive(); Application.DoEvents();
        ((IUserInterface)app).OutputFrame(Written(), true, false, "*", null, RelativePosition.AfterSelection);
        Application.DoEvents();
        Snapshot written = Locked(view, _ => Take(data));
        Locked(view, _ => view.ActiveWorksheet = other);
        Application.DoEvents();
        results.Add((!ReferenceEquals(other, data) && ReferenceEquals(Locked(view, sheet => sheet), other) && Can(child, "CanUndo"),
            $"{label}: the other sheet is in front and Edit > Undo is available"));
        Edit(child, "undoToolStripMenuItem_Click");
        results.Add(Same($"{label}: Edit > Undo puts {Region} of the written sheet back as it was", before, Locked(view, _ => Take(data))));
        Edit(child, "redoToolStripMenuItem_Click");
        results.Add(Same($"{label}: Edit > Redo writes to that sheet again", written, Locked(view, _ => Take(data))));
        Edit(child, "undoToolStripMenuItem_Click");
        results.Add(Same($"{label}: Edit > Undo after the Redo puts it back once more", before, Locked(view, _ => Take(data))));
    }

    static DataFrame Written()
    {
        DataFrame frame = new();
        DoubleVariable variable = new(3, "Written");
        for (int i = 0; i < 3; i++) variable.SetData(i, i + 0.5);
        frame.Variables.Add(variable);
        return frame;
    }

    // The grid that a prompt shows for data that are typed, here the first prompt of the r by c chi-square test for typed counts. Its
    // right-click menu is the main window's; what Ctrl+Z does in it is its command manager's Undo.
    static void PromptGridCase(frmMain main, object app, List<(bool, string)> results)
    {
        const string label = "the grid of a prompt for typed data";
        FieldInfo inputting = typeof(frmMain).GetField("inputtingData", Members)!;
        bool seen = false, busy = false;
        DateTime patience = DateTime.UtcNow.AddSeconds(40);
        using System.Windows.Forms.Timer user = new() { Interval = 65 };
        user.Tick += (_, _) =>
        {
            if (busy) return;
            WorkbookView? view = (bool)inputting.GetValue(main)! ? Descendants(main).OfType<WorkbookView>().FirstOrDefault(grid => grid.Name == "grid" && grid.Visible) : null;
            if (view != null && !seen)
            {
                seen = busy = true;
                try { PromptGridChecks(main, view, results, label); }
                catch (Exception error) { results.Add((false, $"{label}: the checks run to their end: {error.GetBaseException().Message}")); }
                finally { busy = false; }
            }
            if (seen || DateTime.UtcNow > patience)
            {
                // Return from the prompt: the test itself is not run
                user.Stop();
                typeof(frmMain).GetMethod("cmdClose_Click", Members)!.Invoke(main, new object?[] { null, EventArgs.Empty });
            }
        };
        user.Start();
        try { ((ITemplateProcessor)new TemplateProcessor((ITemplateHost)app)).Execute(TemplateFactory.Operations["ExactChiRbyCScreen"], new ParameterBag()); }
        catch (Exception error) when (Returned(error)) { }
        finally { user.Stop(); }
        Application.DoEvents();
        results.Add((seen, $"{label}: the prompt shows its grid"));
    }

    static void PromptGridChecks(frmMain main, WorkbookView view, List<(bool, string)> results, string label)
    {
        const string blank = "blank,blank,blank";
        string[] Rows() => Locked(view, sheet => Enumerable.Range(0, 6).Select(r => string.Join(",", Enumerable.Range(0, 3).Select(c => Show(sheet.Cells[r, c].Value)))).ToArray());
        (bool, string) Are(string description, string[] expected)
        {
            string[] found = Rows();
            return (found.SequenceEqual(expected), $"{label}: {description}" + (found.SequenceEqual(expected) ? "" : $": {string.Join(" / ", found)} for {string.Join(" / ", expected)}"));
        }
        Locked(view, sheet =>
        {
            for (int r = 0; r < 4; r++)
                for (int c = 0; c < 3; c++)
                    sheet.Cells[r, c].Value = (r + 1) * 10.0 + c;
            return 0;
        });
        string[] original = Rows();
        // A command of the grid's own history, as the typing of a value is: the clearing of B2
        Locked(view, sheet => view.ActiveCommandManager.Execute(view.ActiveCommandManager.CreateCommandClearContents(sheet.Cells["B2"])));
        string[] cleared = Rows();
        results.Add((cleared[1] == "20,blank,22" && view.ActiveCommandManager.CanUndo, $"{label}: a cell is cleared by a command of the grid's undo history: row 2 is {cleared[1]}"));

        Locked(view, sheet => Select(view, sheet, "A2"));
        results.Add((Command(main, "insertContextMenuItem_Click", "rdoRow"), $"{label}: Insert... of the right-click menu runs with its dialog answered, entire row"));
        results.Add(Are("the row is inserted at row 2", new[] { cleared[0], blank, cleared[1], cleared[2], cleared[3], cleared[4] }));
        view.ActiveCommandManager.Undo(); Application.DoEvents();
        results.Add(Are("the first Undo takes the inserted row out and leaves the cleared cell", cleared));
        view.ActiveCommandManager.Undo(); Application.DoEvents();
        results.Add(Are("the second Undo puts the cleared cell back", original));

        Locked(view, sheet => Select(view, sheet, "A2"));
        results.Add((Command(main, "deleteContextMenuItem_Click", "rdoRow"), $"{label}: Delete... of the right-click menu runs with its dialog answered, entire row"));
        results.Add(Are("row 2 is deleted", new[] { original[0], original[2], original[3], original[4], original[5], blank }));
        view.ActiveCommandManager.Undo(); Application.DoEvents();
        results.Add(Are("one Undo puts the deleted row back", original));
    }

    static (Form, WorkbookView) Grid(frmMain main)
    {
        Form child = (Form)typeof(frmMain).GetMethod("CreateGrid", Members, new[] { typeof(string) })!.Invoke(main, new object?[] { "Undo data" })!;
        return (child, (WorkbookView)child.GetType().GetField("workbookView", Members)!.GetValue(child)!);
    }

    static T Locked<T>(WorkbookView view, Func<IWorksheet, T> read)
    {
        view.GetLock();
        try { return read(view.ActiveWorksheet); }
        finally { view.ReleaseLock(); }
    }

    // Selects the areas in the order given and returns the selection the worksheet then has
    static string Select(WorkbookView view, IWorksheet sheet, string selection)
    {
        view.RangeSelection = sheet.Cells[selection];
        // The active cell is in the area selected last, as it is after a Ctrl+drag
        IRange last = view.RangeSelection.Areas.Cast<IRange>().Last();
        sheet.Cells[last.Row, last.Column].Activate();
        return string.Join(",", view.RangeSelection.Areas.Cast<IRange>().Select(area => area.Address.Replace("$", "")));
    }

    static bool Can(Form child, string property) => (bool)child.GetType().GetProperty(property, Members)!.GetValue(child)!;

    // The handler of a menu item of the worksheet's Edit menu
    static void Edit(Form child, string handler)
    {
        child.GetType().GetMethod(handler, Members)!.Invoke(child, new object?[] { null, EventArgs.Empty });
        Application.DoEvents();
    }

    // The handler of a menu item of the worksheet; where the command asks in a dialog, the choice named is made in it and OK pressed
    static bool Command(Form child, string handler, string? choice)
    {
        bool answered = choice == null;
        DateTime patience = DateTime.UtcNow.AddSeconds(20);
        using System.Windows.Forms.Timer user = new() { Interval = 50 };
        user.Tick += (_, _) =>
        {
            Form? dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(form => form is frmInsertCells or frmDeleteSpecial && form.Visible);
            if (dialog != null && !answered)
            {
                answered = true;
                ((RadioButton)dialog.Controls.Find(choice!, true).Single()).Checked = true;
                ((Button)dialog.Controls.Find("cmdOK", true).Single()).PerformClick();
            }
            else if (dialog != null && DateTime.UtcNow > patience)
            {
                // Return, so that a dialog that was not answered cannot hold the checks
                user.Stop();
                dialog.Close();
            }
        };
        if (choice != null) user.Start();
        try { child.GetType().GetMethod(handler, Members)!.Invoke(child, new object?[] { null, EventArgs.Empty }); }
        finally { user.Stop(); }
        Application.DoEvents();
        return answered;
    }

    // The sheet of the cases: two columns of ten numbers that start on different rows, with other numbers against their ends; two more
    // occupied columns beyond them with a number format and a set width; a text and a formula further right, and a formula in column A
    // that refers to cells the commands move
    static void Fill(IWorksheet sheet)
    {
        for (int i = 0; i < 10; i++)
        {
            sheet.Cells[i, 0].Value = First[i];
            sheet.Cells[11 + i, 1].Value = Second[i];
            sheet.Cells[2 + i, 3].Value = Third[i];
            sheet.Cells[2 + i, 4].Value = Fourth[i];
        }
        sheet.Cells["A11"].Value = 9001.0; sheet.Cells["A12"].Value = 9002.0;
        sheet.Cells["B10"].Value = 9003.0; sheet.Cells["B11"].Value = 9004.0; sheet.Cells["B22"].Value = 9005.0;
        sheet.Cells["G5"].Value = "a note";
        sheet.Cells["H3"].Formula = "=D3+E3";
        sheet.Cells["A24"].Formula = "=D3+E12";
        sheet.Cells["E3:E12"].NumberFormat = "0.00";
        sheet.Cells["B1"].ColumnWidth = 7; sheet.Cells["C1"].ColumnWidth = 5; sheet.Cells["E1"].ColumnWidth = 14;
    }

    static Snapshot Take(IWorksheet sheet)
    {
        IRange region = sheet.Cells[Region];
        int rows = region.RowCount, columns = region.ColumnCount;
        object?[,] values = new object?[rows, columns];
        string[,] formulas = new string[rows, columns], formats = new string[rows, columns];
        for (int row = 0; row < rows; row++)
            for (int c = 0; c < columns; c++)
            {
                IRange cell = region[row, c];
                values[row, c] = cell.Value; formulas[row, c] = cell.Formula; formats[row, c] = cell.NumberFormat;
            }
        return new Snapshot(values, formulas, formats, Enumerable.Range(0, columns).Select(c => region[0, c].ColumnWidth).ToArray());
    }

    static (bool, string) Same(string description, Snapshot expected, Snapshot found)
    {
        List<string> differences = new();
        for (int row = 0; row < expected.Values.GetLength(0); row++)
            for (int c = 0; c < expected.Values.GetLength(1); c++)
            {
                string cell = Letter(c) + (row + 1);
                if (!Equals(expected.Values[row, c], found.Values[row, c])) differences.Add($"{cell} {Show(found.Values[row, c])} for {Show(expected.Values[row, c])}");
                else if (expected.Formulas[row, c] != found.Formulas[row, c]) differences.Add($"{cell} formula {found.Formulas[row, c]} for {expected.Formulas[row, c]}");
                if (expected.Formats[row, c] != found.Formats[row, c]) differences.Add($"{cell} format {found.Formats[row, c]} for {expected.Formats[row, c]}");
            }
        for (int c = 0; c < expected.Widths.Length; c++)
            if (Math.Abs(expected.Widths[c] - found.Widths[c]) > 1e-9) differences.Add($"column {Letter(c)} width {Show(found.Widths[c])} for {Show(expected.Widths[c])}");
        return (differences.Count == 0, description + (differences.Count == 0 ? "" : $": {differences.Count} differences: " + string.Join("; ", differences.Take(8))));
    }

    // Apply Function as the menu runs it: the selection is the data, the expression and the column name are typed into their boxes, and
    // Run is pressed at each prompt; the destination is what its picker offers
    static (bool, string) ApplyFunction(frmMain main, object app, IGrid grid, string expression)
    {
        ITemplateHost host = (ITemplateHost)app;
        FieldInfo inputting = typeof(frmMain).GetField("inputtingData", Members)!;
        Button run = (Button)typeof(frmMain).GetField("cmdCalculate", Members)!.GetValue(main)!;
        string destination = "(no destination was asked for)";
        DateTime patience = DateTime.UtcNow.AddSeconds(30);
        using BoxWatcher boxes = new(main);
        using System.Windows.Forms.Timer user = new() { Interval = 65 };
        user.Tick += (_, _) =>
        {
            if (DateTime.UtcNow > patience)
            {
                // Return, so that a prompt that was not answered cannot hold the checks
                user.Stop();
                typeof(frmMain).GetMethod("cmdClose_Click", Members)!.Invoke(main, new object?[] { null, EventArgs.Empty });
                return;
            }
            if (!(bool)inputting.GetValue(main)!) return;
            Control[] shown = Descendants(main).Where(control => control.Visible).ToArray();
            foreach (TextBox box in shown.OfType<TextBox>())
                if (box.Tag is StringParameter asked)
                    box.Text = asked.Name == "expression" ? expression : asked.Name == "new_column_name" ? Title : box.Text;
            ctlPickAWindow? picker = shown.OfType<ctlPickAWindow>().SingleOrDefault();
            if (picker != null)
            {
                PaneAndPosition picked = (PaneAndPosition)typeof(ctlPickAWindow).GetMethod("SelectedPaneAndPosition", Members)!.Invoke(picker, null)!;
                destination = picked.WritePosition + (picked.Pane.Equals(grid.SelectedPane) ? ", the current sheet" : ", another sheet");
            }
            run.PerformClick();
        };
        user.Start();
        try { return (((ITemplateProcessor)new TemplateProcessor(host)).Execute(TemplateFactory.Operations["ApplyFunction"], new ParameterBag()) != null, destination); }
        catch (Exception error) when (Returned(error)) { return (false, destination); }
        finally { user.Stop(); }
    }

    // What the main window throws to leave an operation when Return is pressed at a prompt; the menu's own caller takes it
    static bool Returned(Exception error) => error.GetBaseException().GetType().Name == "CloseCurrentOperationException";

    static IEnumerable<Control> Descendants(Control control) => control.Controls.Cast<Control>().SelectMany(child => Descendants(child).Prepend(child));
    static string Letter(int column) => ((char)('A' + column)).ToString();
    // A1: a value edited while Apply Function's prompts are open is never left beside a result worked out from the old value; and when
    // another sheet is brought forward meanwhile, the results still go beside the data, on its own sheet
    static void SourceCases(frmMain main, object app, List<(bool, string)> results)
    {
        stackWindow ??= new StackWindow();
        foreach (bool atDestination in new[] { false, true })
        {
            string stage = atDestination ? "while the destination is offered" : "while the expression is asked";
            Console.WriteLine("progress: A3 changed " + stage);
            (Form child, WorkbookView view) = Grid(main);
            IGrid grid = (IGrid)child;
            Snapshot before = Locked(view, sheet => { Fill(sheet); return Take(sheet); });
            Locked(view, sheet => Select(view, sheet, "A1:A10"));
            grid.EnsureActive(); Application.DoEvents();
            Action edit = () => Locked(view, sheet => sheet.Cells["A3"].Value = 20.0);
            (bool completed, _, bool refused) = ApplyFunctionDuring(main, app, "X1*2", atDestination ? null : edit, atDestination ? edit : null);
            Application.DoEvents();
            Snapshot after = Locked(view, Take);
            List<string> changed = new();
            for (int row = 0; row < before.Values.GetLength(0); row++)
                for (int c = 0; c < before.Values.GetLength(1); c++)
                    if (!(row == 2 && c == 0) && !Equals(before.Values[row, c], after.Values[row, c]))
                        changed.Add($"{Letter(c)}{row + 1} {Show(before.Values[row, c])} is {Show(after.Values[row, c])}");
            results.Add((!completed && refused, $"A3 changed {stage}: Apply Function refuses, saying the data changed"));
            results.Add((Equals(after.Values[2, 0], 20.0) && changed.Count == 0,
                $"A3 changed {stage}: the change is kept and nothing is written" + (changed.Count == 0 ? "" : ": " + string.Join("; ", changed.Take(6)))));
        }

        {
            (Form child, WorkbookView view) = Grid(main);
            IGrid grid = (IGrid)child;
            Console.WriteLine("progress: another sheet brought forward");
            double[] other = { 9, 8, 7, 6, 5, 4, 3, 2, 1, 0.5 };
            IWorksheet first = Locked(view, sheet => { Fill(sheet); return sheet; });
            IWorksheet second = Locked(view, sheet =>
            {
                IWorksheet added = sheet.Workbook.Worksheets.Add();
                for (int i = 0; i < other.Length; i++)
                    added.Cells[i, 0].Value = other[i];
                return added;
            });
            Locked(view, _ => view.ActiveSheet = first);
            Locked(view, sheet => Select(view, sheet, "A1:A10"));
            Pane source = grid.SelectedPane;
            Snapshot secondBefore = Locked(view, _ => Take(second));
            grid.EnsureActive(); Application.DoEvents();
            Action bringForward = () => Locked(view, _ => { view.ActiveSheet = second; view.RangeSelection = second.Cells["A1:A10"]; return 0; });
            (bool completed, PaneAndPosition? offered, bool refused) = ApplyFunctionDuring(main, app, "X1*2", bringForward, null);
            Application.DoEvents();
            Snapshot firstAfter = Locked(view, _ => Take(first)), secondAfter = Locked(view, _ => Take(second));
            int column = Enumerable.Range(0, firstAfter.Values.GetLength(1)).FirstOrDefault(c => Equals(firstAfter.Values[0, c], Title), -1);
            bool doubled = column >= 0 && Enumerable.Range(0, First.Length).All(i => firstAfter.Values[i + 1, column] is double value && Math.Abs(value - 2 * First[i]) < 1e-10);
            results.Add((completed && !refused, "another sheet brought forward while the expression is asked: Apply Function runs to its end"));
            results.Add((offered != null && source.Equals(offered.Pane), $"another sheet brought forward: the destination offered first is the sheet the data came from: {offered?.Pane}"));
            results.Add((doubled, "another sheet brought forward: twice A1:A10 is written beside the data on its own sheet" + (column < 0 ? ": no result title there" : $", in {Letter(column)}")));
            results.Add(Same("another sheet brought forward: the sheet brought forward is left as it was", secondBefore, secondAfter));
        }

        {
            // A2, A3: B2's result is older than A2 and B3 was entered while calculation was manual; the analysis reads current results
            Console.WriteLine("progress: manual calculation");
            (Form child, WorkbookView view) = Grid(main);
            IGrid grid = (IGrid)child;
            Locked(view, sheet =>
            {
                double[] inputs = { 2, 5, 12 };
                for (int i = 0; i < inputs.Length; i++)
                    sheet.Cells[i, 0].Value = inputs[i];
                sheet.Cells["B1"].Formula = "=A1*2";
                sheet.Cells["B2"].Formula = "=A2*2";
                sheet.Workbook.WorkbookSet.Calculate();
                sheet.Workbook.WorkbookSet.Calculation = Calculation.Manual;
                sheet.Cells["A2"].Value = 20.0;
                sheet.Cells["B3"].Formula = "=A3*3";
                return Select(view, sheet, "B1:B3");
            });
            try
            {
                grid.EnsureActive(); Application.DoEvents();
                (bool completed, _, bool refused) = ApplyFunctionDuring(main, app, "X1", null, null);
                Application.DoEvents();
                Snapshot after = Locked(view, Take);
                double[] expected = { 4, 40, 36 };
                bool current = Enumerable.Range(0, 3).All(i => after.Values[i + 1, 2] is double value && Math.Abs(value - expected[i]) < 1e-10);
                results.Add((completed && !refused, "manual calculation: Apply Function on formula results runs to its end"));
                results.Add((current, "manual calculation: it uses the current results 4, 40, 36, as F9 gives them: "
                    + string.Join(",", Enumerable.Range(1, 3).Select(row => Show(after.Values[row, 2])))));
                results.Add((Locked(view, sheet => sheet.Workbook.WorkbookSet.Calculation) == Calculation.Manual, "manual calculation: the workbook keeps calculating manually"));
            }
            finally { Locked(view, sheet => sheet.Workbook.WorkbookSet.Calculation = Calculation.Automatic); }
        }
    }

    // Apply Function with something done once when its expression is asked and once when its destination is offered. A message box
    // titled Data changed is answered with OK. Returns whether the operation ran to its end, the destination offered and whether it refused.
    static (bool, PaneAndPosition?, bool) ApplyFunctionDuring(frmMain main, object app, string expression, Action? atExpression, Action? atDestination)
    {
        ITemplateHost host = (ITemplateHost)app;
        FieldInfo inputting = typeof(frmMain).GetField("inputtingData", Members)!;
        Button run = (Button)typeof(frmMain).GetField("cmdCalculate", Members)!.GetValue(main)!;
        PaneAndPosition? offered = null;
        bool asked = false, placed = false;
        DateTime patience = DateTime.UtcNow.AddSeconds(30);
        using BoxWatcher boxes = new(main);
        using System.Windows.Forms.Timer user = new() { Interval = 65 };
        user.Tick += (_, _) =>
        {
            if (DateTime.UtcNow > patience)
            {
                user.Stop();
                typeof(frmMain).GetMethod("cmdClose_Click", Members)!.Invoke(main, new object?[] { null, EventArgs.Empty });
                return;
            }
            if (!(bool)inputting.GetValue(main)!) return;
            Control[] shown = Descendants(main).Where(control => control.Visible).ToArray();
            foreach (TextBox field in shown.OfType<TextBox>())
                if (field.Tag is StringParameter prompt)
                {
                    if (prompt.Name == "expression")
                    {
                        if (!asked) { asked = true; atExpression?.Invoke(); }
                        field.Text = expression;
                    }
                    else if (prompt.Name == "new_column_name")
                        field.Text = Title;
                }
            ctlPickAWindow? picker = shown.OfType<ctlPickAWindow>().SingleOrDefault();
            if (picker != null)
            {
                if (!placed) { placed = true; atDestination?.Invoke(); }
                offered = (PaneAndPosition)typeof(ctlPickAWindow).GetMethod("SelectedPaneAndPosition", Members)!.Invoke(picker, null)!;
            }
            run.PerformClick();
        };
        user.Start();
        try { return (((ITemplateProcessor)new TemplateProcessor(host)).Execute(TemplateFactory.Operations["ApplyFunction"], new ParameterBag()) != null, offered, boxes.Refused); }
        catch (Exception error) when (Returned(error)) { return (false, offered, boxes.Refused); }
        finally { user.Stop(); }
    }

    delegate bool ThreadWindow(IntPtr window, IntPtr parameter);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread, ThreadWindow callback, IntPtr parameter);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int count);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetClassName(IntPtr window, System.Text.StringBuilder text, int count);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);

    static readonly List<string> AnsweredBoxes = new();

    // Answers the messages an operation shows while it runs, also when the prompt timer that pressed Run is still on the stack (A1):
    // a native box and the main window's own message, from a timer of its own. The refusal "Data changed" is
    // answered with OK; any other message is kept in AnsweredBoxes and answered with Cancel, No or OK.
    // For a hang: a hidden window on the window's thread, captioned StatsDirectTestsStack, that writes that thread's stack to the log
    // when sent the registered message StatsDirectTestsDumpStack. A wait that still answers sent messages then shows where it is.
    static StackWindow? stackWindow;
    sealed class StackWindow : NativeWindow
    {
        static readonly uint DumpStack = RegisterWindowMessage("StatsDirectTestsDumpStack");
        public StackWindow() => CreateHandle(new CreateParams { Caption = "StatsDirectTestsStack" });
        protected override void WndProc(ref Message m)
        {
            if ((uint)m.Msg == DumpStack)
            {
                Console.WriteLine("STACK " + Environment.StackTrace.Replace(Environment.NewLine, " | "));
                Console.Out.Flush();
                m.Result = (IntPtr)1;
                return;
            }
            base.WndProc(ref m);
        }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);

    sealed class BoxWatcher : IDisposable
    {
        const string Refusal = "changed after StatsDirect read it";
        // A timer of its own on the window's thread: its ticks run inside the box's modal loop while the prompt timer's tick that pressed
        // Run is still on the stack. (A separate thread cannot be used: on the tests' hidden desktop it does not see the window's boxes.)
        readonly System.Windows.Forms.Timer timer = new() { Interval = 50 };
        readonly HashSet<IntPtr> seen = new();
        bool refused;
        public bool Refused => refused;
        /// <summary>The words of the last box that was shown</summary>
        public string Said { get; private set; } = "";

        public BoxWatcher(frmMain main)
        {
            timer.Tick += (_, _) =>
            {
                EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
                {
                    System.Text.StringBuilder name = new(64), caption = new(256), text = new(1024);
                    GetClassName(window, name, name.Capacity);
                    if (name.ToString() != "#32770" || !IsWindowVisible(window)) return true;
                    GetWindowText(window, caption, caption.Capacity);
                    IntPtr item = GetDlgItem(window, 0xFFFF);
                    if (item != IntPtr.Zero) GetWindowText(item, text, text.Capacity);
                    Said = text.ToString();
                    // A box with only OK gives that button the id of Cancel (2), so that Esc closes it: the button is pressed by its own id.
                    int ok = 0;
                    EnumChildWindows(window, (child, _) =>
                    {
                        System.Text.StringBuilder label = new(32);
                        GetWindowText(child, label, label.Capacity);
                        if (label.ToString() == "OK") { ok = GetDlgCtrlID(child); return false; }
                        return true;
                    }, IntPtr.Zero);
                    if (caption.ToString() == "Data changed" && text.ToString().Contains(Refusal) && ok != 0) { refused = true; PostMessage(window, 0x0111 /* WM_COMMAND */, (IntPtr)ok, IntPtr.Zero); return true; }
                    if (seen.Add(window)) AnsweredBoxes.Add(caption + ": " + text.ToString().Replace("\r", " ").Replace("\n", " "));
                    foreach (int answer in new[] { 2, 7, 1 }) PostMessage(window, 0x0111 /* WM_COMMAND */, (IntPtr)answer, IntPtr.Zero);
                    return true;
                }, IntPtr.Zero);
                if (!(bool)typeof(frmMain).GetField("waitingForModalMessage", Members)!.GetValue(main)!) return;
                string message = ((Label)typeof(frmMain).GetField("lblModalMessageText", Members)!.GetValue(main)!).Text;
                Button[] buttons = new[] { "cmdModalMessage1", "cmdModalMessage2", "cmdModalMessage3" }
                    .Select(field => (Button)typeof(frmMain).GetField(field, Members)!.GetValue(main)!).Where(button => button.Visible).ToArray();
                if (message.Contains(Refusal)) { refused = true; ((Button)typeof(frmMain).GetField("cmdModalMessage1", Members)!.GetValue(main)!).PerformClick(); return; }
                AnsweredBoxes.Add("in the window: " + message.Replace("\r", " ").Replace("\n", " "));
                buttons.LastOrDefault()?.PerformClick();
            };
            timer.Start();
        }

        public void Dispose() { timer.Stop(); timer.Dispose(); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr dialog, int item);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr control);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr window, ThreadWindow callback, IntPtr parameter);

    static string Show(object? value) => value == null ? "blank" : Convert.ToString(value, CultureInfo.InvariantCulture)!;
}

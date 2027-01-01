using System.Runtime.InteropServices;
using StatsDirect.Templates;
using StatsDirect.TemplateProcessing;
using StatsDirect.UI;

internal static partial class Program
{
    /// <summary>Closes a check's own documents as a user does, without the question whether to save.</summary>
    static void CloseDocuments(IEnumerable<Form> documents)
    {
        foreach (var document in documents.ToList())
        {
            document.GetType().GetProperty("Dirty", Internal)?.SetValue(document, false);
            document.Close();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ComboBoxInfo { public int size; public int left, top, right, bottom; public int buttonLeft, buttonTop, buttonRight, buttonBottom; public int state; public IntPtr combo, item, list; }
    [DllImport("user32.dll")] static extern bool GetComboBoxInfo(IntPtr combo, ref ComboBoxInfo info);

    /// <summary>The choices of a box that its text area or its opened list cuts off, as Windows gives the room for the text beside the arrow.</summary>
    static IEnumerable<string> CutChoices(ComboBox box)
    {
        ComboBoxInfo info = new() { size = Marshal.SizeOf<ComboBoxInfo>() };
        if (!GetComboBoxInfo(box.Handle, ref info)) throw new InvalidOperationException("Windows does not describe the box");
        int room = info.right - info.left, opened = box.DropDownWidth - (box.Items.Count > box.MaxDropDownItems ? SystemInformation.VerticalScrollBarWidth : 0);
        using Graphics g = box.CreateGraphics();
        foreach (string text in box.Items.Cast<object>().Select(box.GetItemText).Where(text => !string.IsNullOrWhiteSpace(text)))
        {
            // a box that draws its own choices does so with GDI+, which leaves a sixth of an em before the text
            int needs = box is ComboBoxEx ? (int)Math.Ceiling(g.MeasureString(text, box.Font, PointF.Empty, StringFormat.GenericTypographic).Width + box.Font.SizeInPoints * g.DpiX / 72 / 6)
                : TextRenderer.MeasureText(text, box.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            if (needs > room || needs > opened) yield return $"{text} ({needs} for {room} in the box, {opened} in the list)";
        }
    }

    static IEnumerable<Step> WithInnerSteps(IEnumerable<Step> steps) => steps.SelectMany(step => new[] { step }.Concat(step is IterationStep inner ? WithInnerSteps(inner.Steps) : []));

    /// <summary>
    /// Every list of choices in the program, made as an analysis makes it: the box shows its longest choice whole beside its arrow, and with its caption it stays within the window.
    /// Until 5.4.36 no box could be wider than 300 on a screen at 100%, which cut off the longest choices.
    /// </summary>
    static void CheckListsOfChoices(frmMain main, object app)
    {
        var user = (Control)Field(main, "pnlUser");
        Type maker = typeof(frmMain).Assembly.GetType("StatsDirect.UI.InlineParameterPreparer", true);
        var processor = new TemplateProcessor((ITemplateHost)app);
        string folder = Environment.GetEnvironmentVariable("STATSDIRECT_PICTURES");
        int before = main.Width;
        main.Width = main.LogicalToDeviceUnits(1000);   // in a narrow window a box is held back, and only its opened list shows a long choice whole
        int lists = 0; var cut = new List<string>(); var outside = new List<string>(); var widest = new List<(int width, string name)>();
        foreach (Operation operation in TemplateFactory.Operations.Values.OrderBy(o => o.Name, StringComparer.Ordinal))
            foreach (OptionParameter choice in WithInnerSteps(operation.Steps).OfType<ParametersStep>().SelectMany(s => s.Parameters).OfType<OptionParameter>().Where(p => p.OptionFormatType == OptionFormatType.Dropdown))
            {
                Call(main, "StartCombinedParameters");
                try
                {
                    choice.Accept((IParameterVisitor)Activator.CreateInstance(maker, new ParameterBag(), main, processor));
                    Control table = user.Controls["table"];
                    var layout = (TableLayoutPanel)table.Controls[choice.Column - 1];   // a choice may be asked for beside others
                    ComboBox box = layout.Controls.OfType<ComboBox>().Single(); Label caption = layout.Controls.OfType<Label>().Single();
                    lists++;
                    cut.AddRange(CutChoices(box).Select(text => $"{operation.Name}: {text}"));
                    int row = layout.PreferredSize.Width;
                    if (row > main.ClientSize.Width) outside.Add($"{operation.Name} ({row} of {main.ClientSize.Width})");
                    widest.Add((box.Width, $"{operation.Name} {box.Width} beside \"{caption.Text}\", {row} of {main.ClientSize.Width}"));
                    if (folder != null)
                    {
                        using Bitmap picture = new(box.Width, box.Height);
                        box.SelectedIndex = Enumerable.Range(0, box.Items.Count).MaxBy(i => box.GetItemText(box.Items[i]).Length);
                        box.DrawToBitmap(picture, new Rectangle(Point.Empty, picture.Size));
                        picture.Save(Path.Combine(folder, operation.Name + "-" + choice.Name + ".png"));
                    }
                }
                finally { Call(main, "ClearCombinedParameters"); user.ResumeLayout(); }
            }
        main.Width = before;

        // The boxes in the dialogs and their parts have a size of their own
        int boxes = 0; var parts = new List<string>();
        foreach (Type type in typeof(frmMain).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(UserControl)) && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) != null).OrderBy(t => t.Name, StringComparer.Ordinal))
        {
            Control part;   // left to the end of the check: some parts can only be closed after they have been given their data
            try { part = (Control)Activator.CreateInstance(type); }
            catch (Exception ex) { Console.WriteLine("      " + type.Name + " is not made on its own: " + (ex.InnerException ?? ex).Message); continue; }
            IEnumerable<Control> Inside(Control c) => c.Controls.Cast<Control>().SelectMany(child => new[] { child }.Concat(Inside(child)));
            foreach (ComboBox box in Inside(part).OfType<ComboBox>().Where(b => b.Items.Count > 0 && (b.DrawMode == DrawMode.Normal || b is ComboBoxEx)))
            {
                boxes++;
                cut.AddRange(CutChoices(box).Select(text => $"{type.Name}.{box.Name}: {text}"));
            }
            parts.Add(type.Name);
            if (folder != null && part.Width > 0 && part.Height > 0)
            {
                using Bitmap picture = new(part.Width, part.Height);
                part.DrawToBitmap(picture, part.ClientRectangle);
                picture.Save(Path.Combine(folder, "part-" + type.Name + ".png"));
            }
        }
        Console.WriteLine($"      {parts.Count} parts of dialogs with {boxes} filled boxes: " + string.Join(", ", parts));
        Console.WriteLine($"      {lists} lists of choices; the widest: " + string.Join("; ", widest.OrderByDescending(w => w.width).Take(5).Select(w => w.name)));
        Check(lists > 15 && boxes > 5 && cut.Count == 0, $"each of the {lists} lists of choices and {boxes} boxes in dialogs shows its longest choice whole {string.Join("; ", cut.Take(5))}{(cut.Count > 5 ? $"; and {cut.Count - 5} more" : "")}");
        Check(outside.Count == 0, "each list of choices and its caption stay within the window " + string.Join("; ", outside.Take(5)));

        var goodness = new StatsDirect.Builtins.ChiSquareGoodnessOfFitOptions { Df = 1, Categories = 2, N = 30 };
        goodness.X.Add("1"); goodness.X.Add("2"); goodness.Xn.Add(10); goodness.Xn.Add(20); goodness.Xe.Add(15); goodness.Xe.Add(15);
        using (var part = new ctlChiGFOptions(goodness))
        {
            ListView list = part.Controls.OfType<Control>().SelectMany(control => control.Controls.OfType<Control>().Prepend(control)).OfType<ListView>().Single();
            int columns = list.Columns.Cast<ColumnHeader>().Sum(column => column.Width);
            Check(columns <= list.ClientSize.Width && columns > list.ClientSize.Width - list.Columns.Count, $"the columns of the goodness of fit list fill its width ({columns} of {list.ClientSize.Width})");
        }
    }

    // The boxes and lists in which values are typed or chosen are made after the window has been scaled to the screen.  Until 5.4.23 they kept
    // the size that suits a screen at 100%: at 250% a date showed its last seven characters, and Convert Units less than half of a pair of units.
    static async Task CheckEntryBoxes(frmMain main, object app)
    {
        // Some checks before this one dispose of their forms without closing them.  The program would still offer those as windows for output.
        var listed = (ICollection<WindowInformation>)Get(app, "Windows");
        foreach (var gone in listed.Where(w => Get(w, "Window") is Control { IsDisposed: true }).ToList()) Check(listed.Remove(gone), "a form that a check disposed of is taken off the list of windows");
        CheckListsOfChoices(main, app);
        var childrenBefore = main.MdiChildren.ToList();
        CloseDocuments(new[] { (Form)Call(main, "CreateGrid") });   // the list of windows for output must not offer a workbook that was closed
        var mine = (Form)Call(main, "CreateGrid");
        await Task.Delay(150);
        var workbook = (SpreadsheetGear.Windows.Forms.WorkbookView)Field(mine, "workbookView");
        var user = (Control)Field(main, "pnlUser");
        var close = (Button)Field(main, "cmdClose");
        IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(child => new[] { child }.Concat(All(child)));
        int Needs(Control c, string text) => TextRenderer.MeasureText(text, c.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
        try
        {
            foreach (string name in new[] { "Dates", "ConvertUnits", "SizeSurvival", "FillSeries", "Chi2by2" })
            {
                mine.Activate(); await Task.Delay(150);   // a document closed by the check before this one can bring another to the front
                workbook.GetLock();
                try
                {
                    for (int r = 0; r < 5; r++) workbook.ActiveWorksheet.Cells[r, 0].Formula = r == 0 ? "Event" : r + "/3/97";
                    workbook.RangeSelection = workbook.ActiveWorksheet.Cells["A1:A5"];
                }
                finally { workbook.ReleaseLock(); }
                bool done = false; Exception failure = null;
                main.BeginInvoke(() =>
                {
                    try { Call(main, "DoOperationOnceOrUntilCancelled", TemplateFactory.Operations[name], null); }
                    catch (Exception ex) { failure = ex.InnerException ?? ex; }
                    finally { done = true; }
                });
                bool Asks() => (bool)Field(main, "inputtingData");
                for (int i = 0; i < 100 && !done && !Asks(); i++)
                {
                    await Task.Delay(50);
                    if ((bool)Field(main, "selectingData")) ((Button)Field(main, "cmdOK")).PerformClick();
                    else if ((AnswerMessageBox("Worksheet Data Selection") ?? AnswerMessageBox("Operation terminated")) is string said) Console.WriteLine($"      {name}: message box '{said.Replace("\r\n", " ")}'");
                }
                await Task.Delay(100);
                if (!Asks()) Console.WriteLine($"      {name}: title '{main.Text}', active {main.ActiveMdiChild?.Text}, ended {done}, selecting {Field(main, "selectingData")}, message {(true.Equals(Field(main, "waitingForModalMessage")) ? ((Label)Field(main, "lblModalMessageText")).Text : "none")}, {((Label)Field(main, "lblSelectionMessage")).Text}");
                Check(failure == null && !done && Asks(), name + " asks for its values in the panel " + failure);
                var boxes = All(user).Where(c => c.Visible).ToList();
                foreach (TextBox box in boxes.OfType<TextBox>())
                    if (box.Tag is DateParameter)
                    {
                        string longest = new DateTime(2028, 12, 28, 22, 58, 58).ToString();
                        Check(box.ClientSize.Width >= Needs(box, longest), $"{name}: the box for a date shows a date with a time whole ({box.ClientSize.Width} for {Needs(box, longest)})");
                    }
                    else
                    {
                        int meant = box.Tag is StringParameter ? 250 : 100;
                        Check(box.Width == main.LogicalToDeviceUnits(meant), $"{name}: a box is as wide as on a screen at 100%, scaled to this one ({box.Width} at {main.DeviceDpi} dpi)");
                    }
                foreach (ComboBox list in boxes.OfType<ComboBox>().Where(c => c.Tag is OptionParameter))
                {
                    string longest = list.Items.Cast<object>().Select(list.GetItemText).OrderByDescending(text => Needs(list, text)).First();
                    int room = list.Width - SystemInformation.VerticalScrollBarWidth;
                    Check(room >= Needs(list, longest), $"{name}: the list shows its longest entry whole ({room} for {Needs(list, longest)}: {longest})");
                }
                foreach (Label words in boxes.OfType<Label>().Where(c => c.MaximumSize.Width > 0))
                    Check(words.MaximumSize.Width == main.LogicalToDeviceUnits(500), $"{name}: the words above a box have the width meant for them ({words.MaximumSize.Width})");
                for (int i = 0; i < 60 && !done; i++) { if (Asks()) close.PerformClick(); await Task.Delay(50); }
                Check(done && failure == null, name + " ends with Return " + failure);
            }
        }
        finally
        {
            if ((bool)Field(main, "inputtingData")) { close.PerformClick(); await Task.Delay(150); }   // after a failure the window can close
            CloseDocuments(main.MdiChildren.Except(childrenBefore));
        }
    }
}

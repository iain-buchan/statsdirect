using StatsDirect.Templates;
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

    // The boxes and lists in which values are typed or chosen are made after the window has been scaled to the screen.  Until 5.4.23 they kept
    // the size that suits a screen at 100%: at 250% a date showed its last seven characters, and Convert Units less than half of a pair of units.
    static async Task CheckEntryBoxes(frmMain main, object app)
    {
        // Some checks before this one dispose of their forms without closing them.  The program would still offer those as windows for output.
        var listed = (ICollection<WindowInformation>)Get(app, "Windows");
        foreach (var gone in listed.Where(w => Get(w, "Window") is Control { IsDisposed: true }).ToList()) Check(listed.Remove(gone), "a form that a check disposed of is taken off the list of windows");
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

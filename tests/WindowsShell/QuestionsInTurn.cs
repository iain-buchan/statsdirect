using StatsDirect.Templates;
using StatsDirect.UI;
using System.Drawing;
using System.Runtime.InteropServices;

internal static partial class Program
{
    /// <summary>Counts how often a window is emptied before it is drawn, which is seen as a flash.</summary>
    sealed class EmptiedWatch : NativeWindow
    {
        public int Times;
        public EmptiedWatch(Control watched) => AssignHandle(watched.Handle);
        protected override void WndProc(ref Message m)
        {
            const int WM_ERASEBKGND = 0x14;
            if (m.Msg == WM_ERASEBKGND) Times++;
            base.WndProc(ref m);
        }
    }

    // Until 5.4.28 a click on Run chose the first option of a question that had no answer yet, so that the next click went on with it: a Poisson
    // regression of counts without their exposure.  And after each selection the toolbar came back until the next question, so that the worksheet
    // moved up and down again and was drawn anew.
    static async Task CheckQuestionsInTurn(frmMain main)
    {
        var childrenBefore = main.MdiChildren.ToList();
        var mine = (Form)Call(main, "CreateGrid");
        await Task.Delay(200);
        var workbook = (SpreadsheetGear.Windows.Forms.WorkbookView)Field(mine, "workbookView");
        var user = (Control)Field(main, "pnlUser"); var bar = (Control)Field(main, "pnlSelection"); var toolbar = (Control)Field(main, "toolStrip");
        var run = (Button)Field(main, "cmdCalculate"); var ok = (Button)Field(main, "cmdOK"); var words = (Label)Field(main, "lblSelectionMessage");
        var hint = (Label)Field(main, "lblOkOrRightMouse"); var documents = main.Controls.OfType<MdiClient>().Single();
        var ordinary = mine.BackColor;
        bool done = true; Exception failure = null;
        int moved = 0, toolbars = 0, bars = 0; var said = new List<string>();
        void Moved(object sender, EventArgs e) => moved++;
        void Toolbar(object sender, EventArgs e) => toolbars++;
        void Bar(object sender, EventArgs e) => bars++;
        void Said(object sender, EventArgs e) => said.Add(words.Text);
        IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(child => new[] { child }.Concat(All(child)));
        List<RadioButton> Options() => All(user).OfType<RadioButton>().Where(o => o.Visible).ToList();
        bool Asks() => (bool)Field(main, "inputtingData");
        bool Selects(string what) => (bool)Field(main, "selectingData") && words.Text.StartsWith(what, StringComparison.Ordinal);
        async Task<bool> Until(Func<bool> met) { for (int i = 0; i < 200 && !met(); i++) await Task.Delay(25); return met(); }
        async Task<bool> Start(string name)
        {
            mine.Activate(); await Task.Delay(100);
            done = false; failure = null;
            main.BeginInvoke(() =>
            {
                try { Call(main, "DoOperationOnceOrUntilCancelled", TemplateFactory.Operations[name], null); }
                catch (Exception ex) { failure = ex.InnerException ?? ex; }
                finally { done = true; }
            });
            return await Until(() => Asks() || (bool)Field(main, "selectingData"));
        }
        async Task<string> Refusal(string title)
        {
            for (int i = 0; i < 100; i++) { await Task.Delay(50); if (AnswerMessageBox(title) is string why) return why; }
            return null;
        }
        async Task Take(string range)
        {
            workbook.GetLock();
            try { workbook.RangeSelection = workbook.ActiveWorksheet.Cells[range]; }
            finally { workbook.ReleaseLock(); }
            await Task.Delay(100);
            moved = toolbars = bars = 0; said.Clear();
            ok.PerformClick();
        }
        workbook.GetLock();
        try
        {
            var cells = workbook.ActiveWorksheet.Cells;
            string[] titles = { "Infections", "Bed-days", "Surgical", "Intensive care" };
            double[] infections = { 18, 23, 8, 11, 11, 4, 15, 21, 9, 61, 49, 23 }, days = { 21400, 12800, 1900, 8200, 5100, 600, 14600, 9300, 1200, 30500, 17900, 3100 };
            for (int c = 0; c < titles.Length; c++) cells[0, c].Value = titles[c];
            for (int r = 0; r < days.Length; r++)
            {
                cells[r + 1, 0].Value = infections[r]; cells[r + 1, 1].Value = days[r];
                cells[r + 1, 2].Value = r % 3 == 1 ? 1.0 : 0.0; cells[r + 1, 3].Value = r % 3 == 2 ? 1.0 : 0.0;
            }
        }
        finally { workbook.ReleaseLock(); }
        documents.SizeChanged += Moved; documents.LocationChanged += Moved; toolbar.VisibleChanged += Toolbar; bar.VisibleChanged += Bar; words.TextChanged += Said;
        EmptiedWatch sheet = null, document = null;
        try
        {
            // A question without an answer
            Check(await Start("PoissonRegression") && Asks() && !done, "Poisson regression asks its questions first " + failure);
            await Task.Delay(100);
            var options = Options(); var question = options[0].Parent; Color plain = question.BackColor, marked = Color.FromArgb(192, 255, 255);
            foreach (var answered in options.Where(o => o.Checked)) answered.Checked = false;   // an earlier check in this session has chosen one
            Check(options.Count == 2 && options.All(o => o.Parent == question && !o.Checked) && question.Parent is GroupBox { Text: "Response data" }
                && options[1].Text.StartsWith("Counts of events and exposure (person-time)", StringComparison.Ordinal) && question.Parent.Top < All(user).OfType<CheckBox>().Min(o => o.Top),
                "it asks at the top, under a heading, whether the counts have an exposure, and no longer whether the data are grouped");
            for (int click = 1; click <= 2; click++)
            {
                run.PerformClick(); await Task.Delay(150);
                Check(Asks() && !done && options.All(o => !o.Checked), "Run chooses nothing for the user, click " + click);
                Check(options.All(o => o.BackColor == marked) && options[0].Focused && options[0].AutoCheck && options[0].TabStop, "the options are marked, and have the keyboard");
                Check(question.Parent.Text == "Response data - please choose one" && question.Parent.Width > TextRenderer.MeasureText(question.Parent.Text, question.Parent.Font).Width, "the heading says what to do");
            }
            options[1].PerformClick(); await Task.Delay(50);
            Check(options[1].Checked && !options[0].Checked && question.BackColor == plain && options.All(o => o.BackColor != marked) && question.Parent.Text == "Response data", "the mark goes with the answer");

            // One selection after another, the first of them refused
            run.PerformClick();
            Check(await Until(() => Selects("Select data for RESPONSE")), "the response is asked for");
            await Task.Delay(200);
            await Take("A:B");
            Check(await Refusal("StatsDirect Data Selection") is string two && two.Contains("you must select 1 column", StringComparison.Ordinal), "two columns are refused where one is asked for");
            Check(await Until(() => Selects("Select data for RESPONSE")), "the response is asked for again");
            await Task.Delay(200);
            Check(moved == 0 && toolbars == 0 && bars == 0, $"the worksheet stays where it is while the reason is read, {moved} {toolbars} {bars}");
            Check(bar.Visible && hint.Visible && !toolbar.Visible && mine.BackColor == SystemColors.Info && mine.BackColor != ordinary, "the bar and the colour of the worksheet show that cells are asked for");
            sheet = new EmptiedWatch(workbook); document = new EmptiedWatch(mine);
            foreach (var (range, next) in new[] { ("A:A", "Select data for EXPOSURE"), ("B:B", "Select data for PREDICTORS") })
            {
                sheet.Times = document.Times = 0;
                await Take(range);
                Check(await Until(() => Selects(next)), next);
                await Task.Delay(200);
                Check(moved == 0 && toolbars == 0 && bars == 0, $"{next}: the worksheet stays where it is, {moved} {toolbars} {bars}");
                Check(sheet.Times == 0 && document.Times == 0, $"{next}: and is not emptied, {sheet.Times} {document.Times}");
                Check(mine.BackColor == SystemColors.Info && hint.Visible && !said.Contains("Calculating..."), $"{next}: nothing else changes in between");
            }
            sheet.ReleaseHandle(); document.ReleaseHandle(); sheet = document = null;
            await Take("C:D");
            Check(await Until(() => done || main.ActiveMdiChild is IReport && !(bool)Get(main, "InOperation")) && failure == null && main.ActiveMdiChild is IReport, "the report comes to the front " + failure);
            await Task.Delay(200);
            Check(said.SequenceEqual(new[] { "Calculating..." }) && toolbars == 0 && bars == 1 && !bar.Visible, $"the bar says that StatsDirect calculates, and goes when the report comes, without the toolbar in between: {string.Join("|", said)} {toolbars} {bars}");
            Check(mine.BackColor == ordinary && Field(main, "panelInView").Equals(Field(main, "currentPanelType")), "the worksheet has its own colour again");
            if (!done) ((Button)Field(main, "cmdClose")).PerformClick();
            Check(await Until(() => done), "the run is left with Return");

            // Cancel at the second question
            Check(await Start("PoissonRegression") && Asks() && Options()[1].Checked, "the answer about the exposure is offered again in the same session");
            run.PerformClick();
            Check(await Until(() => Selects("Select data for RESPONSE")), "the response is asked for again");
            await Take("A:A");
            Check(await Until(() => Selects("Select data for EXPOSURE")) && hint.Visible && mine.BackColor == SystemColors.Info, "and the exposure");
            ((Button)Field(main, "cmdCancel")).PerformClick();
            Check(await Until(() => !bar.Visible) && Field(main, "panelInView").Equals(Field(main, "currentPanelType")) && mine.BackColor == ordinary, "after Cancel the bar and the colour go");
            if (!done) ((Button)Field(main, "cmdClose")).PerformClick();
            Check(await Until(() => done) && failure == null && await Until(() => toolbar.Visible) && main.ActiveMdiChild == mine, "and the worksheet has its toolbar again " + failure);

            // A result for the worksheet
            Check(await Start("TransformLog") && Selects("Select"), "a transformation asks for its data");
            await Take("B:B");
            Check(await Until(() => done || Asks()) && failure == null, "and where to put the result " + failure);
            await Task.Delay(100);
            Check(done || !bar.Visible && toolbars == 0, "that question takes the place of the bar, without the toolbar in between, " + toolbars);
            if (!done) run.PerformClick();
            Check(await Until(() => done || !(bool)Get(main, "InOperation")) && failure == null, "the result is written " + failure);
            if (!done) ((Button)Field(main, "cmdClose")).PerformClick();
            Check(await Until(() => done && toolbar.Visible) && !bar.Visible && mine.BackColor == ordinary && Field(main, "panelInView").Equals(Field(main, "currentPanelType")), "the toolbar and the worksheet's own colour are back");
        }
        finally
        {
            sheet?.ReleaseHandle(); document?.ReleaseHandle();
            documents.SizeChanged -= Moved; documents.LocationChanged -= Moved; toolbar.VisibleChanged -= Toolbar; bar.VisibleChanged -= Bar; words.TextChanged -= Said;
            CloseDocuments(main.MdiChildren.Except(childrenBefore)); await Task.Delay(200);
        }
    }
}

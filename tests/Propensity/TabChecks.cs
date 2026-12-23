using System.Text.Json;
using Microsoft.Web.WebView2.WinForms;
using SpreadsheetGear;
using StatsDirect.UI;
using StatsDirect.UI.HtmlHelp;
using System.Windows.Forms;

// The guide's tab among the other documents of the main window, and what the worksheet reader accepts.  The main window stays
// offscreen; nothing is sent as keystrokes and the pointer is not used.
internal static partial class Program
{
    private static async Task Tab(frmMain main)
    {
        var file = Submenu(main.MainMenuStrip.Items, "File");
        var item = Submenu(Submenu(Submenu(main.MainMenuStrip.Items, "Analysis").DropDownItems, "Regression and Correlation").DropDownItems, Title);
        ToolStripItem Merged(string name) => file.DropDownItems.Find(name, false).SingleOrDefault();
        frmPropensity guide = null;
        WebView2 browser = null;
        async Task<string> Js(string code) => await browser.CoreWebView2.ExecuteScriptAsync(
            "(()=>{const q=s=>document.querySelector(s),role=x=>q('[data-role='+x+']')?.dataset.bound;" + code + "})()");
        Task Until(string code, string label) => Wait(async () => await Js("return !!(" + code + ")") == "true", label);
        async Task Click(string selector)
        {
            var literal = JsonSerializer.Serialize(selector);
            await Wait(async () => await Js($"return !!(q({literal}) && !q({literal}).disabled)") == "true", selector + " enabled");
            await Js($"q({literal}).click()");
            await Task.Delay(75);
        }
        async Task<frmPropensity> Open(int guides)
        {
            item.PerformClick();
            try
            {
                await Wait(() => Task.FromResult(main.ActiveMdiChild is frmPropensity current && current.Visible &&
                    main.MdiChildren.OfType<frmPropensity>().Count() == guides &&
                    ((WebView2)current.Controls["browser"]).CoreWebView2 != null), "the command opens the guide as the tab in front");
            }
            catch (TimeoutException)
            {
                // What the main window was doing instead, for the log of a run on a slow machine.
                throw new TimeoutException("the command opens the guide as the tab in front; the command is " + (item.Enabled ? "enabled" : "disabled") +
                    ", in front: " + (main.ActiveMdiChild == null ? "nothing" : main.ActiveMdiChild.GetType().Name + " '" + main.ActiveMdiChild.Text + "'") +
                    ", guides open: " + main.MdiChildren.OfType<frmPropensity>().Count() + " of " + guides + " expected, documents: " + main.MdiChildren.Length +
                    ", message shown: " + (AnswerMessageBox(Title) ?? "none"));
            }
            guide = (frmPropensity)main.ActiveMdiChild;
            browser = (WebView2)guide.Controls["browser"];
            await Until("document.readyState==='complete' && (q('#pool') || q('#reload'))", "the guide has read its worksheet");
            return guide;
        }
        const string emptyRoles = "['exposure','outcome','baseline','id'].every(k=>role(k)==='')";

        // A new, empty workbook is the first thing that a new user may try the command on.
        var blank = (frmSpreadsheetGear)main.CreateGrid("New workbook");
        var tabs = (TabControl)blank.WindowInformation.TabPage.Parent;
        async Task Front(StatsDirectForm document)
        {
            tabs.SelectedTab = document.WindowInformation.TabPage;
            await Wait(() => Task.FromResult(main.ActiveMdiChild == document && tabs.SelectedTab == document.WindowInformation.TabPage),
                "tab in front: " + document.Text);
        }
        Check(Merged("propensityClose") == null && Merged("propensityPrint") == null, "the guide's File commands are not in the menu while no guide is in front");
        Check(item.Enabled && item.Available, "the command is offered for a new, empty workbook");
        await Open(1);
        await Until("q('#reload') && document.body.innerText.includes('Use column headings in row 1 with one observation per row below.') && " +
            "document.body.innerText.includes('Help → Example workbook')", "an empty worksheet is explained, with the way to the worked example");
        Check(await Js("return !q('#pool') && !q('#next')") == "true", "nothing can be chosen from an empty worksheet");
        var view = blank.workbookView;
        var sheet = view.WithLock(() => view.ActiveWorksheet);
        await Front(blank);
        view.WithLock(() =>
        {
            var cells = sheet.Cells;
            cells["A1"].Value = "Group"; cells["B1"].Value = "Score"; cells["C1"].Value = "Age"; cells["E1"].Value = "Smoker";
            for (int r = 1; r <= 12; r++)
            {
                cells[r, 0].Value = r % 2 == 0 ? "treated" : "control";
                cells[r, 1].Value = 10.5 + r;
                cells[r, 2].Value = 30 + r;
                cells[r, 3].Value = "no heading";
                cells[r, 4].Value = r % 3 == 0;
            }
            cells["C4"].Value = "*";
        });
        await Front(guide);
        await Click("#reload");
        await Until("q('#pool') && ['A','B','C','E'].every(c=>q('[data-column='+c+']')) && !q('[data-column=D]') && " + emptyRoles,
            "after Reload worksheet the headed columns are listed, the column without a heading is not, and nothing is chosen");
        Check(await Js("return !/again/i.test(q('#notice').innerText)") == "true", "the first worksheet that can be read is not announced as a change to an earlier choice");

        // The File menu of the tab in front: the guide is not a document, so there is nothing to save; Close and Print are its own.
        Check(Merged("propensitySave") is { Enabled: false, Available: true } && Merged("propensitySaveAs") is { Enabled: false, Available: true },
            "Save and Save As are shown and not offered while the guide is in front");
        Check(Merged("propensityClose") is { Enabled: true, Available: true } && Merged("propensityPrint") is ToolStripMenuItem { Enabled: true, Available: true } print &&
            print.ShortcutKeys == (Keys.Control | Keys.P), "Close and Print are offered, Print with Ctrl+P");
        Check(!frmMain.ToolbarShownFor(guide) && !((ToolStrip)typeof(frmMain).GetField("toolStrip", Members)!.GetValue(main)!).Visible,
            "the main toolbar, which is the worksheet's, is not shown for the guide");
        Check(guide.WindowInformation.TabPage.ToolTipText == Title + " · " + blank.Text + " / " + sheet.Name, "the tab's tip names the workbook and the worksheet");
        Check(!guide.SaveContents() && !guide.Dirty, "the guide has nothing to save and never asks to be saved");
        await Until("q('#notice').innerText.includes('Use Design report or Run, then save the report to keep the analysis.')",
            "a request to save says where the analysis is kept");

        // F1 pressed in the page opens the chapter, as the Help button does.
        var help = (HelpService)typeof(SdApplication).GetField("htmlHelp", Members)!.GetValue(SdApplication.SoleInstance)!;
        await Js("document.dispatchEvent(new KeyboardEvent('keydown',{key:'F1',bubbles:true,cancelable:true}))");
        try
        {
            await Wait(() => Task.FromResult(help.IsVisible && help.View != null), "F1 in the guide opens the Help pane");
            await help.View.Ready.WaitAsync(TimeSpan.FromSeconds(25));
            await Wait(() => Task.FromResult(help.View.Browser.CoreWebView2?.Source == Chapter), "F1 shows the chapter of this analysis");
        }
        finally { help.Hide(); }
        Check(main.ActiveMdiChild == guide, "the guide stays in front when Help closes");

        // What the reader gives the page: the values as they are, every row in its place.
        var read = PropensitySheet.Read(blank);
        var byLetter = read.columns.ToDictionary(c => c.letter);
        Check(read.sheet == sheet.Name && !read.example && read.columns.Select(c => c.letter).SequenceEqual(new[] { "A", "B", "C", "E" }),
            "the reader takes the visible columns with a heading in row 1, and an ordinary workbook is not the Example");
        Check(byLetter["A"].values.Length == 12 && Equals(byLetter["A"].values[0], "control") && Equals(byLetter["B"].values[11], 22.5) &&
            Equals(byLetter["C"].values[2], "*") && Equals(byLetter["E"].values[2], "TRUE") && Equals(byLetter["E"].values[0], "FALSE"),
            "numbers, text, an asterisk and logical values arrive as they are, row by row");

        // A selection made with Ctrl held from the first click keeps the cursor's cell as its first area: that cell is not a
        // choice of its column.  A single cell added later is a choice.
        async Task Selected(string address, int areas, string expected, string label)
        {
            await Front(blank);
            view.WithLock(() => sheet.Cells[address].Select());
            Check(view.WithLock(() => view.RangeSelection.AreaCount) == areas, "the worksheet selection " + address + " has " + areas + " area(s)");
            await Front(guide);
            await Click("[data-role='baseline']");
            await Click("#useSelection");
            await Until("role('baseline')===" + JsonSerializer.Serialize(expected), label);
            // Each chosen column is returned to the list with its own remove button, for the next case.
            await Js("for(let i=0;i<40&&q('[data-remove]');i++)q('[data-remove]').click()");
            await Until(emptyRoles, "the chosen columns are removed again");
        }
        await Selected("A1,B3:C4", 2, "B,C", "the cell where the cursor stood before columns were added with Ctrl held is not taken as a column");
        await Selected("B3:C4,E2", 2, "B,C,E", "a single cell added afterwards with Ctrl held is a choice of its column");
        await Selected("B2,E2", 2, "B,E", "single cells chosen with Ctrl held are each a choice of their column");

        // Close in the File menu ends the analysis, and the tab that was in front before the guide comes back, wherever it stands.
        var second = (frmSpreadsheetGear)main.CreateGrid("Second workbook");
        var third = (frmSpreadsheetGear)main.CreateGrid("Third workbook");
        await Front(second);
        await Front(guide);
        var closing = guide;
        ((ToolStripMenuItem)Merged("propensityClose")).PerformClick();
        await Wait(() => Task.FromResult(closing.IsDisposed && !tabs.TabPages.Contains(closing.WindowInformation?.TabPage ?? new TabPage())),
            "Close in the File menu ends the analysis and removes its tab");
        await Wait(() => Task.FromResult(main.ActiveMdiChild == second), "the tab that was in front before the guide comes back to the front");
        Check(Merged("propensityClose") == null && !blank.IsDisposed && !third.IsDisposed, "the worksheet's own File menu is back, and the workbooks stay open");
        // An assistant's suggestion opens the guide only when the user chooses Continue to analysis, and for that worksheet.
        await Front(blank);
        var suggested = blank.CaptureWorksheetAnalysisTarget().Propose(main.WorksheetCommands().Single(command => command.IsGuide));
        await Task.Delay(300);
        Check(main.ActiveMdiChild == blank && !main.MdiChildren.OfType<frmPropensity>().Any(), "a suggestion of the guide opens nothing by itself");
        suggested.Open();
        await Wait(() => Task.FromResult(main.ActiveMdiChild is frmPropensity shown && shown.BoundTo(blank, sheet)
            && main.MdiChildren.OfType<frmPropensity>().Count() == 1), "Continue to analysis opens the guide for the worksheet, as the menu does");
        guide = (frmPropensity)main.ActiveMdiChild;
        browser = (WebView2)guide.Controls["browser"];
        await Wait(() => Task.FromResult(browser.CoreWebView2 != null), "the suggested guide has its page");
        await Until("q('#pool')", "the suggested guide has read the worksheet's columns");
        Check(await Js("return " + emptyRoles) == "true", "the suggested guide starts with no variable chosen, as its card says");
        guide.Close();
        await Wait(() => Task.FromResult(main.ActiveMdiChild == blank && !main.MdiChildren.OfType<frmPropensity>().Any()), "the worksheet comes back when the suggested guide is closed");
        await Front(second);
        third.Close();
        second.Close();

        // One tab for each worksheet: the command returns to the tab of the worksheet in front, and another worksheet of the
        // same workbook gets a tab of its own, named after its workbook and worksheet.
        await Front(blank);
        var first = await Open(1);
        // The two workbooks closed a moment ago left the tab row about to bring New workbook to the front, on its short timer.
        // The guide opened since then is the newer choice and stays in front (the worksheet used to come back over it).
        await Task.Delay(700);
        Check(main.ActiveMdiChild == first && tabs.SelectedTab == first.WindowInformation.TabPage,
            "a guide opened straight after other tabs were closed stays in front");
        await Front(blank);
        Check(await Open(1) == first, "the command chosen again from the same worksheet returns to its tab");
        await Front(blank);
        var extra = view.WithLock(() =>
        {
            var added = view.ActiveWorkbook.Worksheets.Add();
            added.Name = "Follow-up";
            added.Cells["A1"].Value = "Visit"; added.Cells["B1"].Value = "Weight";
            added.Cells["A2"].Value = 1; added.Cells["B2"].Value = 70.5;
            view.ActiveWorksheet = added;
            return added;
        });
        var other = await Open(2);
        Check(other != first && other.Text == Title + " · " + blank.Text + " / Follow-up" && first.Text == Title,
            "another worksheet of the same workbook gets a tab of its own, named after the workbook and the worksheet");
        await Until("q('#pool') && q('[data-column=A]') && q('[data-column=B]') && !q('[data-column=C]') && q('#source').innerText.includes('Follow-up')",
            "the second guide works with the second worksheet");
        await Front(blank);
        view.WithLock(() => view.ActiveWorksheet = sheet);
        Check(await Open(2) == first, "back on the first worksheet, the command returns to the first guide");

        // What the reader refuses, each with what to do.  The same copy in memory is changed; nothing is saved.
        await Front(blank);
        string Refused(Action change, Action restore)
        {
            view.WithLock(change);
            try { PropensitySheet.Read(blank, sheet); return null; }
            catch (InvalidDataException error) { return error.Message; }
            finally { view.WithLock(restore); }
        }
        Check(Refused(() => sheet.Cells["B3"].Formula = "=1/0", () => sheet.Cells["B3"].Value = 12.5) == "Check the value in B3 before starting the analysis.",
            "a cell with an error value is named");
        Check(Refused(() => sheet.Cells["A6"].EntireRow.Hidden = true, () => sheet.Cells["A6"].EntireRow.Hidden = false) ==
            "Row 6 is hidden. Clear filters and unhide rows or copy the intended cohort to a separate worksheet.", "a hidden row stops the analysis and is named");
        Check(Refused(() => { sheet.Workbook.WorkbookSet.Calculation = Calculation.Manual; sheet.Cells["B3"].Formula = "=10+2.5"; },
                () => { sheet.Cells["B3"].Value = 12.5; sheet.Workbook.WorkbookSet.Calculation = Calculation.Automatic; }) ==
            "This sheet contains formulas with manual calculation. Check the results and copy the values to a separate worksheet.",
            "formulas under manual calculation are refused");
        Check(Refused(() => sheet.Cells[50001, 0].Value = "control", () => sheet.Cells[50001, 0].Clear()) ==
            "Choose a worksheet with up to 50,000 data rows. No rows were sampled.", "more than 50,000 data rows are refused, and no rows are sampled");
        Check(Refused(() => { for (int c = 5; c < 12; c++) sheet.Cells[0, c].Value = "Extra " + c; sheet.Cells[50000, 0].Value = "control"; },
                () => { for (int c = 5; c < 12; c++) sheet.Cells[0, c].Clear(); sheet.Cells[50000, 0].Clear(); }) ==
            "Choose a smaller worksheet with up to 500,000 data cells under visible headings. No rows were sampled.",
            "more than 500,000 data cells are refused, and no rows are sampled");
        var again = PropensitySheet.Read(blank, sheet);
        Check(again.columns.Count == 4 && again.columns[0].values.Length == 12, "the worksheet reads as before once each change is undone");
        Check(Refused(() => sheet.Visible = SheetVisibility.Hidden, () => { sheet.Visible = SheetVisibility.Visible; view.ActiveWorksheet = sheet; }) ==
            "The source worksheet must be visible.", "a hidden worksheet is refused");

        // The guide of a worksheet that has changed asks for a reload, and a hidden row is explained there.
        view.WithLock(() => sheet.Cells["A6"].EntireRow.Hidden = true);
        await Front(first);
        guide = first; browser = (WebView2)first.Controls["browser"];
        await Until("q('#reload') && document.body.innerText.includes('Row 6 is hidden.')", "the guide of a worksheet with a row hidden since says which row and offers Reload worksheet");
        await Front(blank);
        view.WithLock(() => sheet.Cells["A6"].EntireRow.Hidden = false);
        await Front(first);
        await Click("#reload");
        await Until("q('#pool') && !q('#reload')", "with the row shown again, Reload worksheet returns to the variables");

        // Closing the workbook ends its guides: an analysis cannot outlive its data.
        await Front(blank);
        // The test's own changes are not offered for saving: the workbook is closed as one that has none.
        typeof(StatsDirectForm).GetProperty("Dirty")!.GetSetMethod(true)!.Invoke(blank, new object[] { false });
        blank.Close();
        await Wait(() => Task.FromResult(first.IsDisposed && other.IsDisposed && !main.MdiChildren.OfType<frmPropensity>().Any()),
            "closing the workbook closes the guides of its worksheets");

        // With a report in front there is no worksheet to analyse: the command says so, as the other analyses do, and opens nothing.
        var report = (frmReportWebView)main.CreateReport();
        await Wait(() => Task.FromResult(main.ActiveMdiChild == report), "a new report is in front");
        // The report's page is given its time to load: the test ends soon after, and a page still loading then would fail at the close.
        await report.LearningReport.Ready.WaitAsync(TimeSpan.FromSeconds(45));
        main.BeginInvoke(new Action(main.ShowPropensity));
        string refusal = null;
        await Wait(() => Task.FromResult((refusal = AnswerMessageBox(Title)) != null), "the command answers with a report in front");
        Check(refusal == frmPropensity.NoWorksheet && refusal == "Please open or select a data workbook first.",
            "with a report in front the command asks for a data workbook: " + refusal);
        await Wait(() => Task.FromResult(AnswerMessageBox(Title) == null && main.ActiveMdiChild == report && !main.MdiChildren.OfType<frmPropensity>().Any()),
            "the message is closed with OK, no guide is opened and the report stays in front");
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetCurrentThreadId")] private static extern uint ThisThread();
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "EnumThreadWindows")] private static extern bool ThreadWindows(uint thread, ThreadWindowFound found, IntPtr parameter);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern int WindowClass(IntPtr window, System.Text.StringBuilder text, int count);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern int WindowCaption(IntPtr window, System.Text.StringBuilder text, int count);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetDlgItemTextW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern int DialogItemText(IntPtr dialog, int item, System.Text.StringBuilder text, int count);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostToWindow(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    private delegate bool ThreadWindowFound(IntPtr window, IntPtr parameter);
    private static readonly HashSet<IntPtr> answeredBoxes = new();

    /// <summary>The text of a message box of this program with the given title, which is closed as its OK does; null when none is
    /// open that has not been answered already (the pattern of tests/WindowsShell).</summary>
    private static string AnswerMessageBox(string title)
    {
        IntPtr box = IntPtr.Zero;
        ThreadWindows(ThisThread(), (window, _) =>
        {
            var name = new System.Text.StringBuilder(64);
            var caption = new System.Text.StringBuilder(256);
            WindowClass(window, name, name.Capacity);
            WindowCaption(window, caption, caption.Capacity);
            if (name.ToString() != "#32770" || caption.ToString() != title || answeredBoxes.Contains(window)) return true;
            box = window;
            return false;
        }, IntPtr.Zero);
        if (box == IntPtr.Zero) return null;
        var text = new System.Text.StringBuilder(2048);
        DialogItemText(box, 0xFFFF, text, text.Capacity);   // the message's own text
        answeredBoxes.Add(box);
        PostToWindow(box, 0x0010, IntPtr.Zero, IntPtr.Zero);   // WM_CLOSE: a box with OK alone closes as its OK does
        return text.ToString();
    }
}

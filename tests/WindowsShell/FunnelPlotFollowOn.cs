using System.Reflection;
using System.Text.Json;
using StatsDirect.Templates;
using StatsDirect.UI;

internal static partial class Program
{
    // The funnel plot that follows a logistic regression (5.4.16), run through the main window as a user runs it: a logistic
    // regression from the menu on a worksheet of eight invented hospitals, then Funnel plot chosen in the Further analysis drop-down
    // and Run.  The follow-on asks for the unit column as a selection and then shows its choices in the top bar, which Run takes as
    // they are offered.  The run must finish and put its report, with the table of units and the chart, into the report window.  The
    // numbers are checked in tests/RScript; this is where the definition meets the program's own dialogs and report window.
    static async Task CheckFunnelPlotFollowOn(frmMain main, Form grid)
    {
        var combo = (ComboBox)Field(main, "cboOperation");
        var childrenBefore = main.MdiChildren.ToList();
        var mine = (Form)Call(main, "CreateGrid");   // a worksheet of the check's own: a heading row, then 32 rows
        await Task.Delay(150);
        var workbook = (SpreadsheetGear.Windows.Forms.WorkbookView)Field(mine, "workbookView");
        string[] titles = { "operations", "deaths", "older", "urgent", "hospital" };
        string[] hospitals = { "Ashby", "Brook", "Calder", "Dene", "Eskdale", "Firth", "Garth", "Holme" };   // four risk groups each
        double[] operations = { 160, 120, 80, 40, 80, 48, 24, 8, 270, 270, 225, 135, 8, 16, 24, 32, 96, 72, 48, 24, 210, 180, 120, 90, 60, 30, 18, 12, 144, 96, 48, 32 };
        double[] deaths = { 6, 11, 9, 9, 3, 5, 3, 2, 10, 23, 23, 30, 0, 1, 3, 7, 3, 6, 5, 5, 14, 29, 23, 36, 1, 1, 1, 1, 3, 5, 3, 4 };
        workbook.GetLock();
        try
        {
            var sheet = workbook.ActiveWorksheet;
            for (int c = 0; c < titles.Length; c++) sheet.Cells[0, c].Value = titles[c];
            for (int r = 0; r < 32; r++)
            {
                sheet.Cells[r + 1, 0].Value = operations[r]; sheet.Cells[r + 1, 1].Value = deaths[r];
                sheet.Cells[r + 1, 2].Value = (double)(r % 2); sheet.Cells[r + 1, 3].Value = (double)(r % 4 / 2);
                sheet.Cells[r + 1, 4].Value = hospitals[r / 4];
            }
        }
        finally { workbook.ReleaseLock(); }
        var report = (Form)Call(main, "CreateReport");   // the runs' report, ready before they append to it
        var view = Field(report, "view");
        await ((Task)Get(view, "Ready")).WaitAsync(TimeSpan.FromSeconds(45));
        var browser = (Microsoft.Web.WebView2.WinForms.WebView2)Field(view, "Browser");
        var finished = new List<string>();   // the analyses the main window reports as completed
        Action<Operation> note = operation => finished.Add(operation.Name);
        EventInfo completedEvent = typeof(frmMain).GetEvent("AnalysisCompleted", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)!;
        completedEvent.GetAddMethod(true)!.Invoke(main, new object[] { note });
        try
        {
            Check(TemplateFactory.Operations.TryGetValue("LogisticRegression", out Operation regression) & TemplateFactory.Operations.ContainsKey("LogisticRegressionFunnelPlot"),
                  "the logistic regression and its funnel plot are known operations");
            mine.Activate(); await Task.Delay(150);   // the worksheet in front, as when an analysis is chosen from the menu
            (bool completed, Exception failure, int requests) = await RunAsTheMenuDoes(main, workbook, regression, new Queue<string>(new[] { "A1:A33", "B1:B33", "C1:D33" }), () => Task.CompletedTask);
            Console.WriteLine($"      logistic regression: {requests} request(s) answered; run {(completed ? "finished" : "did not finish")}" + (failure == null ? "" : "; threw " + failure));
            Check(completed && failure == null && finished.Contains("LogisticRegression"), "a logistic regression of grouped data runs from the menu on the worksheet of invented hospitals");
            Console.WriteLine("      Further analysis offers: " + string.Join(" | ", combo.Items.Cast<object>().Select(i => combo.GetItemText(i))));
            Check(combo.Items.Cast<SDListItem>().Any(i => i.Operation == "LogisticRegressionFunnelPlot" && combo.GetItemText(i) == "Funnel plot"),
                  "Funnel plot is offered in the Further analysis drop-down after a logistic regression");

            // Funnel plot is chosen in the drop-down and Run pressed.  It asks for the unit column, then offers its choices; after each
            // run the program offers the same follow-on again with the choices just made, as it does for every follow-on, so that
            // another plot of the same model is one Run away.  Three runs: as offered; observed/expected with over-dispersion; and the
            // risk-adjusted proportion about a typed target.  The fourth offer is left with Return.
            string offeredTarget = null;
            // A user of 5.4.29 found the menu of the new chart hard to get rid of: the plot's choices were offered again meanwhile.
            int faultsBefore = unhandled;
            var pages = new PageMenuChecks(main, (MenuStrip)Field(main, "mnuMain"), (ToolStripMenuItem)Field(main, "fileToolStripMenuItem"), browser, "a report",
                "(()=>{const r=document.querySelector('.report-body').getBoundingClientRect();return [Math.max(r.left+4,4),Math.max(r.top,0)+6];})()", Check, () => unhandled - faultsBefore);
            var asked = await RunFunnelPlot(main, mine, workbook, finished, "LogisticRegressionFunnelPlot", "E1:E33",
                () => { report.Activate(); return ChartMenuCloses(pages, view, "the menu of a chart, while the plot's choices are offered again"); }, new Action<Control>[] {
                null,
                user =>
                {
                    Radio(user, "Observed/expected against expected events (binomial limits)").Checked = true;
                    OverDispersion(user).Checked = true;
                    Box(user, LeastCases).Text = "100";
                },
                user =>
                {
                    Radio(user, "Risk-adjusted proportion against number of cases (binomial limits)").Checked = true;
                    Radio(user, "A proportion that I enter").Checked = true;
                    OverDispersion(user).Checked = false;
                    var box = Box(user, "Target proportion");
                    offeredTarget = box.Text;
                    box.Text = "0.08";
                    Box(user, LeastCases).Text = "1";
                } });
            Check(asked.failure == null && asked.ended && finished.Count(f => f == "LogisticRegressionFunnelPlot") == 3
                && asked.requests.SequenceEqual(new[] { "selection", "choices", "choices", "choices", "choices offered again" }),
                  "Funnel plot runs from the Further analysis drop-down: it asks once for the unit column, Run takes its choices, and each run offers the plot again for other choices");
            Check(asked.offered.Count == 4 && asked.offered[0].Contains("(o) Risk-adjusted proportion against number of cases (binomial limits)", StringComparison.Ordinal)
                && asked.offered[0].Contains("(o) Overall proportion of events in these data", StringComparison.Ordinal) && asked.offered[0].Contains("[ ] Allow for over-dispersion between units?", StringComparison.Ordinal)
                && !asked.offered[0].Contains("Label 'Target proportion", StringComparison.Ordinal) && asked.offered[0].EndsWith("TextBox '1', Label '" + LeastCases + "'", StringComparison.Ordinal),
                  "its choices open on the risk-adjusted proportion about the overall proportion, without over-dispersion and with every unit shown, and the box for a typed target is out of sight until that is chosen");
            Check(asked.atRun.Count == 3 && !asked.atRun[1].Contains("Target proportion", StringComparison.Ordinal) && asked.atRun[1].EndsWith("TextBox '100', Label '" + LeastCases + "'", StringComparison.Ordinal)
                && asked.atRun[1].Contains("(o) Observed/expected against expected events (binomial limits)", StringComparison.Ordinal) && asked.atRun[1].Contains("[x] Allow for over-dispersion", StringComparison.Ordinal),
                  "with observed/expected chosen the questions about a target proportion leave the top bar");
            Check(asked.offered[2].Contains("(o) Observed/expected against expected events (binomial limits)", StringComparison.Ordinal) && asked.offered[2].Contains("[x] Allow for over-dispersion", StringComparison.Ordinal)
                && !asked.offered[2].Contains("Target proportion", StringComparison.Ordinal) && asked.offered[2].EndsWith("TextBox '100', Label '" + LeastCases + "'", StringComparison.Ordinal),
                  "the plot is offered again with the choices of the run before, the least number of cases among them");
            Check(offeredTarget == "0.1011" && asked.atRun[2].Contains("(o) A proportion that I enter", StringComparison.Ordinal) && asked.atRun[2].Contains("TextBox '0.08'", StringComparison.Ordinal),
                  "choosing a proportion that I enter brings the box into the top bar with the overall proportion, 0.1011, offered; 0.08 is typed there");
            Check(asked.offered[3].Contains("(o) A proportion that I enter", StringComparison.Ordinal) && asked.offered[3].Contains("TextBox '0.08'", StringComparison.Ordinal),
                  "the next offer keeps the typed target, 0.08, for another plot about it");

            string text = await ReportText(browser, "Units outside the 99.8% limits", 3);
            string[] results = text.Split(new[] { "Logistic regression - funnel plot" }, StringSplitOptions.None).Skip(1).ToArray();
            foreach (string r in results) Console.WriteLine("      report: " + string.Join(" / ", r.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(11)));
            Check(results.Length == 3, "the report window holds the three funnel plot results");
            Check(results[0].Contains("Units (hospital) = 8", StringComparison.Ordinal) && results[0].Contains("Cases = 2820", StringComparison.Ordinal)
                && results[0].Contains("Events observed = 285", StringComparison.Ordinal) && results[0].Contains("(overall proportion)", StringComparison.Ordinal)
                && results[0].Contains("Limits: exact binomial", StringComparison.Ordinal) && hospitals.All(h => results[0].Contains(h, StringComparison.Ordinal))
                && results[0].Contains("above 99.8% limit", StringComparison.Ordinal) && results[0].Contains("Units outside the 99.8% limits = 1", StringComparison.Ordinal),
                  "the first shows the eight hospitals with their cases, the exact limits about the overall proportion, and the one unit beyond the outer limits");
            Check(results[1].Contains("Plot: observed/expected against expected events", StringComparison.Ordinal) && results[1].Contains("(observed = expected)", StringComparison.Ordinal)
                && results[1].Contains("Over-dispersion factor (phi) =", StringComparison.Ordinal) && results[1].Contains("on the arcsine square root scale", StringComparison.Ordinal)
                && results[1].Contains("allowing for over-dispersion between units", StringComparison.Ordinal),
                  "the second shows observed/expected with the over-dispersion factor and the variance between units");
            const string leftOut = "1 unit with fewer than 100 cases is not shown on the plot. It is in the table and in all the calculations.";
            Check(results[1].Contains(leftOut, StringComparison.Ordinal) && results[1].Contains("Units (hospital) = 8", StringComparison.Ordinal) && hospitals.All(h => results[1].Contains(h, StringComparison.Ordinal))
                && !results[0].Contains("not shown", StringComparison.Ordinal) && !results[2].Contains("not shown", StringComparison.Ordinal),
                  "the hospital of 80 cases that is left off the second plot is in its table still, and the report says so; the other two plots leave nothing out");
            Check(results[2].Contains("Target = 0.08", StringComparison.Ordinal) && results[2].Contains("(entered)", StringComparison.Ordinal) && results[2].Contains("Limits: exact binomial", StringComparison.Ordinal)
                && !results[2].Contains("Over-dispersion factor", StringComparison.Ordinal),
                  "the third shows the funnel about the typed target of 0.08, with exact limits");
            string charts = JsonSerializer.Deserialize<string>(await browser.CoreWebView2.ExecuteScriptAsync(
                "JSON.stringify([...document.querySelectorAll('#results svg, #results img')].map(e => e.tagName.toLowerCase() + ':' + (e.tagName.toLowerCase() === 'svg' ? e.textContent.replace(/\\s+/g, ' ').slice(0, 300) : (e.getAttribute('alt') || '') + ' ' + (e.getAttribute('src') || '').slice(0, 30))))"))!;
            Console.WriteLine("      pictures in the report: " + (charts.Length > 1200 ? charts.Substring(0, 1200) : charts));
            int pictures = 0;
            for (int at = charts.IndexOf("Funnel plot of deaths by hospital", StringComparison.Ordinal); at >= 0; at = charts.IndexOf("Funnel plot of deaths by hospital", at + 1, StringComparison.Ordinal)) pictures++;
            Check(pictures == 3 && charts.Contains("Firth", StringComparison.Ordinal),
                  "each result has its funnel chart in the report, titled and naming the unit beyond the outer limits");
            string axes = JsonSerializer.Deserialize<string>(await browser.CoreWebView2.ExecuteScriptAsync(
                "[...document.querySelectorAll('#results svg')].map(e => (e.textContent.replace(/\\s+/g, ' ').match(/(Number of cases|Expected events)( \\([^)]*\\))?/) || ['none'])[0]).join(' | ')"))!;
            Check(axes == "Number of cases | Expected events (units with fewer than 100 cases not shown) | Number of cases", "the plot itself says that small units are left out, under its axis: " + axes);
        }
        finally
        {
            completedEvent.GetRemoveMethod(true)!.Invoke(main, new object[] { note });
            Call(main, "CloseCurrentOperation");
            await Task.Delay(50);
            foreach (var child in main.MdiChildren.Except(childrenBefore).ToList()) child.Dispose();   // the check's worksheet and report
            await Task.Delay(50);
            grid?.Activate();
        }
    }

    /// <summary>Chooses Funnel plot in the Further analysis drop-down and presses Run, as a user does after the regression, and answers
    /// what it asks: the unit column with its range and OK, and each offer of its choices, changed first by that offer's action if one is
    /// given, with Run.  The offer after the last action is left with Return.  A second asking for the column, or choices that Run did
    /// not take (no run finished since), are recorded and left, so that a fault cannot hang the suite.</summary>
    static async Task<(bool ended, Exception failure, List<string> requests, List<string> offered, List<string> atRun)> RunFunnelPlot(
        frmMain main, Form sheet, SpreadsheetGear.Windows.Forms.WorkbookView workbook, List<string> finished, string operation, string unitColumn, params Action<Control>[] choose) =>
        await RunFunnelPlot(main, sheet, workbook, finished, operation, unitColumn, null, choose);

    /// <param name="asTheyWait">What the user does while the choices are offered again, before Return.</param>
    static async Task<(bool ended, Exception failure, List<string> requests, List<string> offered, List<string> atRun)> RunFunnelPlot(
        frmMain main, Form sheet, SpreadsheetGear.Windows.Forms.WorkbookView workbook, List<string> finished, string operation, string unitColumn, Func<Task> asTheyWait, Action<Control>[] choose)
    {
        var combo = (ComboBox)Field(main, "cboOperation");
        bool done = false; Exception failure = null; var requests = new List<string>(); var offered = new List<string>(); var atRun = new List<string>();
        main.BeginInvoke(() =>
        {
            try
            {
                combo.SelectedItem = combo.Items.Cast<SDListItem>().First(i => i.Operation == operation);
                Call(main, "DoCalculateInternal");   // Run, with the report of the regression in front
            }
            catch (Exception ex) { failure = ex is TargetInvocationException thrown ? thrown.InnerException : ex; }
            finally { done = true; }
        });
        var run = (Button)Field(main, "cmdCalculate"); var ok = (Button)Field(main, "cmdOK"); var close = (Button)Field(main, "cmdClose"); var cancel = (Button)Field(main, "cmdCancel");
        var message = (Label)Field(main, "lblSelectionMessage"); var modalText = (Label)Field(main, "lblModalMessageText"); var modalFirst = (Button)Field(main, "cmdModalMessage1");
        var user = (Control)Field(main, "pnlUser");
        int runs = 0, finishedAtRun = -1;
        for (int i = 0; i < 1200 && !done; i++)
        {
            await Task.Delay(50);
            if (done) break;
            bool inputting = (bool)Field(main, "inputtingData"), selecting = (bool)Field(main, "selectingData"), modal = (bool)Field(main, "waitingForModalMessage");
            if (!inputting && !selecting && !modal) continue;
            if (modal)
            {
                requests.Add("message: " + modalText.Text.Replace("\r\n", " "));
                Console.WriteLine("      message in the top bar: '" + modalText.Text.Replace("\r\n", " ") + "' -> '" + modalFirst.Text + "'");
                modalFirst.PerformClick();
            }
            else if (selecting)
            {
                bool again = requests.Contains("selection");
                requests.Add(again ? "selection again" : "selection");
                if (!again) Check(main.ActiveMdiChild == sheet && TabsInView(main), "the worksheet comes to the front of the report when its column is asked for, and the tabs stay in view (5.4.22)");
                Console.WriteLine("      selection asked: '" + message.Text + "'" + (again ? " again; Cancel" : " -> " + unitColumn));
                if (again) { cancel.PerformClick(); await Task.Delay(100); continue; }
                workbook.GetLock();
                try { workbook.RangeSelection = workbook.ActiveWorksheet.Cells[unitColumn]; }
                finally { workbook.ReleaseLock(); }
                await Task.Delay(50);
                ok.PerformClick();
            }
            else
            {
                string state = Choices(user);
                int finishedNow = finished.Count(f => f == operation);
                if (runs > 0 && finishedNow == finishedAtRun)
                {
                    requests.Add("choices refused");
                    Console.WriteLine("      Run did not take the choices: " + state + "; Return");
                    close.PerformClick(); await Task.Delay(100); continue;
                }
                offered.Add(state);
                if (offered.Count == 1) Check(TabsInView(main), "the tabs stay in view above the choices of the plot (5.4.22)");
                Console.WriteLine("      choices offered: " + state);
                if (runs >= choose.Length)
                {
                    requests.Add("choices offered again");
                    if (asTheyWait != null) try { await asTheyWait(); } catch (Exception ex) { failure = ex; }
                    close.PerformClick(); await Task.Delay(100); continue;   // Return
                }
                requests.Add("choices");
                if (choose[runs] != null)
                {
                    choose[runs](user); await Task.Delay(200);
                    Console.WriteLine("      choices at Run:   " + Choices(user));
                }
                atRun.Add(Choices(user));
                runs++; finishedAtRun = finishedNow;
                run.PerformClick();
            }
            await Task.Delay(100);
        }
        Console.WriteLine($"      funnel plot: asked {string.Join(", ", requests)}; {(done ? "ended" : "did not end")}" + (failure == null ? "" : "; threw " + failure));
        return (done, failure, requests, offered, atRun);
    }

    /// <summary>The question of the funnel plots about the units that the plot shows.</summary>
    const string LeastCases = "Show units with at least this many cases";

    /// <summary>The box that a question in the top bar is answered in, found by the start of the question's words.</summary>
    static TextBox Box(Control root, string question)
    {
        Control label = Find(root, c => c is Label && c.Visible && c.Text.StartsWith(question, StringComparison.Ordinal)) ?? throw new Exception("no question '" + question + "' in the top bar");
        return (TextBox)Find(root, c => c is TextBox && c.Visible && ReferenceEquals(c.Tag, label.Tag)) ?? throw new Exception("no box for '" + question + "' in the top bar");
    }

    static CheckBox OverDispersion(Control root) => (CheckBox)Find(root, c => c is CheckBox && c.Text.StartsWith("Allow for over-dispersion", StringComparison.Ordinal)) ?? throw new Exception("no over-dispersion choice in the top bar");

    static Control Find(Control root, Func<Control, bool> wanted)
    {
        foreach (Control child in root.Controls)
        {
            if (wanted(child)) return child;
            if (Find(child, wanted) is Control found) return found;
        }
        return null;
    }

    static RadioButton Radio(Control root, string label) => (RadioButton)Find(root, c => c is RadioButton && c.Text == label) ?? throw new Exception("no choice '" + label + "' in the top bar");

    static string Choices(Control root)   // the choices in view in the top bar, with what is chosen; one marked as wrong by the program is named
    {
        var parts = new List<string>();
        void Walk(Control c)
        {
            foreach (Control child in c.Controls)
            {
                if (child.Visible && child is not Panel and not TableLayoutPanel)
                    parts.Add((child is RadioButton radio ? (radio.Checked ? "(o) " : "( ) ") + radio.Text
                             : child is CheckBox box ? (box.Checked ? "[x] " : "[ ] ") + box.Text
                             : child.GetType().Name + (string.IsNullOrEmpty(child.Text) ? "" : " '" + child.Text.Replace("\r\n", " ").Replace("\n", " ") + "'"))
                             + (child.BackColor == Color.FromArgb(192, 255, 255) ? " <marked invalid>" : ""));
                Walk(child);
            }
        }
        Walk(root);
        return string.Join(", ", parts);
    }

    static async Task<string> ReportText(Microsoft.Web.WebView2.WinForms.WebView2 browser, string marker, int times)   // the report's text once the marker is there that many times
    {
        string text = "";
        for (int i = 0; i < 100; i++)
        {
            text = JsonSerializer.Deserialize<string>(await browser.CoreWebView2.ExecuteScriptAsync("document.getElementById('results').innerText"))!;
            int count = 0;
            for (int at = text.IndexOf(marker, StringComparison.Ordinal); at >= 0; at = text.IndexOf(marker, at + 1, StringComparison.Ordinal)) count++;
            if (count >= times) break;
            await Task.Delay(100);
        }
        return text;
    }
}

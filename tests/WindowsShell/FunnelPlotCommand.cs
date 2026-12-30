using System.Text.Json;
using StatsDirect.Templates;
using StatsDirect.UI;

internal static partial class Program
{
    // Funnel (Compare Units) in the Graphics menu (5.4.25), run through the main window as a user runs it.  First a table as a pivot
    // table gives it, one row a hospital and a line of totals below, its columns chosen whole, as a click on their headings chooses them; then single
    // cases, one row each, about a target that is typed.  The numbers are checked in tests/RScript; this is where the menu, the
    // choices in the top bar, the selections and the report window meet.  All data are invented.
    static async Task CheckFunnelPlotCommand(frmMain main)
    {
        var childrenBefore = main.MdiChildren.ToList();
        var graphics = ((MenuStrip)Field(main, "mnuMain")).Items.OfType<ToolStripMenuItem>().Single(item => item.Text.Replace("&", "") == "Graphics");
        string[] entries = graphics.DropDownItems.OfType<ToolStripMenuItem>().Select(item => item.Text.Replace("&", "")).ToArray();
        int forest = Array.IndexOf(entries, "Forest (Meta-analysis)"), at = Array.IndexOf(entries, "Funnel (Compare Units)");
        Check(forest >= 0 && at == forest + 1, "Funnel (Compare Units) is in the Graphics menu, after Forest (Meta-analysis)");
        var command = graphics.DropDownItems.OfType<ToolStripMenuItem>().ElementAt(at);

        var mine = (Form)Call(main, "CreateGrid");
        await Task.Delay(150);
        var workbook = (SpreadsheetGear.Windows.Forms.WorkbookView)Field(mine, "workbookView");
        string[] hospitals = { "Ashby", "Brook", "Calder", "Dene", "Eskdale", "Firth", "Garth", "Holme", "Grand Total" };
        double[] deaths = { 35, 13, 86, 11, 19, 102, 4, 15, 285 }, operations = { 400, 160, 900, 80, 240, 600, 120, 320, 2820 };
        (string name, int cases, int died)[] surgeons = { ("Adams", 60, 4), ("Baker", 45, 3), ("Clark", 1, 1) };
        workbook.GetLock();
        try
        {
            var sheet = workbook.ActiveWorksheet;
            string[] titles = { "hospital", "deaths", "operations", null, "surgeon", "died" };
            for (int c = 0; c < titles.Length; c++) if (titles[c] != null) sheet.Cells[0, c].Value = titles[c];
            for (int r = 0; r < hospitals.Length; r++) { sheet.Cells[r + 1, 0].Value = hospitals[r]; sheet.Cells[r + 1, 1].Value = deaths[r]; sheet.Cells[r + 1, 2].Value = operations[r]; }
            int row = 1;
            foreach (var (name, cases, died) in surgeons)
                for (int k = 0; k < cases; k++, row++) { sheet.Cells[row, 4].Value = name; sheet.Cells[row, 5].Value = k < died ? 1.0 : 0.0; }
        }
        finally { workbook.ReleaseLock(); }
        var report = (Form)Call(main, "CreateReport");
        var view = Field(report, "view");
        await ((Task)Get(view, "Ready")).WaitAsync(TimeSpan.FromSeconds(45));
        var browser = (Microsoft.Web.WebView2.WinForms.WebView2)Field(view, "Browser");
        string keep = Environment.GetEnvironmentVariable("STATSDIRECT_FUNNEL_SVG");   // a folder for pictures of the choices and the report
        void Picture(Control control, string file)
        {
            if (string.IsNullOrEmpty(keep) || control.Width < 1 || control.Height < 1) return;
            using var picture = new Bitmap(control.Width, control.Height);
            control.DrawToBitmap(picture, new Rectangle(Point.Empty, control.Size));
            picture.Save(Path.Combine(keep, file), System.Drawing.Imaging.ImageFormat.Png);
        }
        try
        {
            Check(TemplateFactory.Operations.TryGetValue("FunnelPlot", out Operation funnel), "the funnel plot of proportions is a known operation");
            var offered = new List<string>(); var messages = new List<string>();
            mine.Activate(); await Task.Delay(150);
            var grouped = await RunAsTheMenuDoes(main, workbook, funnel, new Queue<string>(new[] { "A:A", "B:B", "C:C" }), () => Task.CompletedTask, () => command.PerformClick(), messages, null,
                user => { offered.Add(Choices(user)); Picture(main, "choices.png"); });
            Console.WriteLine($"      a table: {grouped.requests} request(s) answered; run {(grouped.completed ? "finished" : "did not finish")}{(grouped.failure == null ? "" : "; threw " + grouped.failure)}; choices offered: {string.Join(" || ", offered)}; messages: {string.Join(" | ", messages)}");
            Check(grouped.completed && grouped.failure == null && grouped.requests == 4 && messages.Count == 0 && offered.Count == 1,
                  "the command runs from the menu: one set of choices, then the unit, the events and the total, each a whole column");
            Check(offered[0].Contains("(o) Grouped (i.e. number of events", StringComparison.Ordinal) && offered[0].Contains("( ) Individual (i.e. one case in each row", StringComparison.Ordinal)
                && offered[0].Contains("(o) Overall proportion of events in these data", StringComparison.Ordinal) && offered[0].Contains("[ ] Allow for over-dispersion between units?", StringComparison.Ordinal)
                && !offered[0].Contains("Label 'Target proportion", StringComparison.Ordinal) && offered[0].EndsWith("TextBox '1', Label '" + LeastCases + "'", StringComparison.Ordinal),
                  "the choices open on grouped data about the overall proportion, without over-dispersion and with every unit shown, and the box for a target is out of sight");
            string text = await ReportText(browser, "not adjusted for differences in risk", 1);
            Console.WriteLine("      report: " + string.Join(" / ", text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(40)));
            Check(text.Contains("Funnel plot of proportions", StringComparison.Ordinal) && text.Contains("Units (hospital) = 8", StringComparison.Ordinal) && text.Contains("Cases = 2820", StringComparison.Ordinal)
                && text.Contains("Events = 285", StringComparison.Ordinal) && text.Contains("(overall proportion)", StringComparison.Ordinal) && hospitals.Take(8).All(h => text.Contains(h, StringComparison.Ordinal))
                && text.Contains("Units outside the 95% limits = 3", StringComparison.Ordinal) && text.Contains("Units outside the 99.8% limits = 2", StringComparison.Ordinal)
                && text.Contains("The line \"Grand Total\" was left out: it holds the totals of the other lines.", StringComparison.Ordinal),
                  "the report has the eight hospitals, how many lie outside the limits, and that the line of totals was left out");
            string svg = JsonSerializer.Deserialize<string>(await browser.CoreWebView2.ExecuteScriptAsync("[...document.querySelectorAll('#results svg')].map(e => e.textContent.replace(/\\s+/g, ' ')).join(' || ')"))!;
            Check(svg.Contains("Funnel plot of deaths by hospital", StringComparison.Ordinal) && svg.Contains("Firth", StringComparison.Ordinal) && svg.Contains("Holme", StringComparison.Ordinal) && !svg.Contains("Dene", StringComparison.Ordinal),
                  "the chart is in the report and names the two hospitals beyond the outer limits");

            // the same table selected without its headings: the first hospital's name is read as one, so the numbers have a row more
            mine.Activate(); await Task.Delay(150);
            var headless = await RunAsTheMenuDoes(main, workbook, funnel, new Queue<string>(new[] { "A2:A10", "B2:B10" }), () => Task.CompletedTask, () => command.PerformClick(), messages, null, null);
            Console.WriteLine($"      without headings: {headless.requests} request(s) answered; messages: {string.Join(" | ", messages).Replace("\r\n", " ")}");
            Check(messages.Count == 1 && messages[0].Contains("each selected column must provide 8 data rows. This selection provides 9 rows.", StringComparison.Ordinal)
                && messages[0].EndsWith("Row 2 was read as the heading of the column that this selection is matched to. If that row holds data, cancel, and select each column together with its heading.", StringComparison.Ordinal),
                  "a table selected without its headings is not taken with its first hospital missing, and the message says which row was read as a heading");
            messages.Clear();

            offered.Clear();
            mine.Activate(); await Task.Delay(150);
            var single = await RunAsTheMenuDoes(main, workbook, funnel, new Queue<string>(new[] { "E1:E107", "F1:F107" }), () => Task.CompletedTask, () => command.PerformClick(), messages, null,
                user =>
                {
                    Radio(user, "Individual (i.e. one case in each row, with 0 [no event] or 1 [event])").Checked = true;
                    Radio(user, "A proportion that I enter").Checked = true;
                    Box(user, "Target proportion").Text = "0.07";
                    offered.Add(Choices(user)); Picture(main, "choices-individual.png");
                });
            Console.WriteLine($"      single cases: {single.requests} request(s) answered; run {(single.completed ? "finished" : "did not finish")}{(single.failure == null ? "" : "; threw " + single.failure)}; choices at Run: {string.Join(" || ", offered)}; messages: {string.Join(" | ", messages)}");
            Check(single.completed && single.failure == null && single.requests == 3 && messages.Count == 0 && offered.Count == 1 && offered[0].Contains("TextBox '0.07'", StringComparison.Ordinal),
                  "for single cases it asks for the unit and the outcome only, and a target that is typed brings its box into the top bar");
            text = await ReportText(browser, "not adjusted for differences in risk", 2);
            string second = text.Split(new[] { "Funnel plot of proportions" }, StringSplitOptions.None).Last();
            Console.WriteLine("      report: " + string.Join(" / ", second.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(24)));
            Check(second.Contains("Units (surgeon) = 3", StringComparison.Ordinal) && second.Contains("Cases = 106", StringComparison.Ordinal) && second.Contains("Events = 8", StringComparison.Ordinal)
                && second.Contains("Target = 0.07 (entered)", StringComparison.Ordinal) && second.Contains("Units outside the 95% limits = 0", StringComparison.Ordinal) && !second.Contains("above 9", StringComparison.Ordinal)
                && second.Contains("Just outside a line on the plot, but by less than one event, so not counted as outside that limit: Clark.", StringComparison.Ordinal),
                  "a surgeon whose only case had the event is not marked as outside the limits, and the report says why");

            // the same, with surgeons of fewer than 50 cases left off the plot; then with more cases asked for than any of them has
            offered.Clear();
            async Task<string> Fewer(string least, int reports)
            {
                mine.Activate(); await Task.Delay(150);
                var again = await RunAsTheMenuDoes(main, workbook, funnel, new Queue<string>(new[] { "E1:E107", "F1:F107" }), () => Task.CompletedTask, () => command.PerformClick(), messages, null,
                    user => { offered.Add(Choices(user)); Box(user, LeastCases).Text = least; }, "Funnel plot");
                Console.WriteLine($"      at least {least} cases: {again.requests} request(s) answered; run {(again.completed ? "finished" : "did not finish")}{(again.failure == null ? "" : "; threw " + again.failure)}; messages: {string.Join(" | ", messages).Replace("\r\n", " ")}");
                return (await ReportText(browser, "not adjusted for differences in risk", reports)).Split(new[] { "Funnel plot of proportions" }, StringSplitOptions.None).Last();
            }
            second = await Fewer("50", 3);
            Check(messages.Count == 0 && offered.Count == 1 && offered[0].EndsWith("TextBox '1', Label '" + LeastCases + "'", StringComparison.Ordinal) && second.Contains("Units (surgeon) = 3", StringComparison.Ordinal) && second.Contains("Cases = 106", StringComparison.Ordinal)
                && surgeons.All(s => second.Contains(s.name, StringComparison.Ordinal)) && !second.Contains("Just outside a line on the plot", StringComparison.Ordinal)
                && second.Contains("2 units with fewer than 50 cases are not shown on the plot. They are in the table and in all the calculations.", StringComparison.Ordinal),
                  "surgeons of fewer than 50 cases are left off the plot, stay in the table and in the totals, and the report says so");
            await Fewer("5000", 3);
            Check(messages.Count == 1 && messages[0].Contains("The plot would be empty: no unit has 5000 cases or more. The largest has 60. Enter a smaller number of cases.", StringComparison.Ordinal),
                  "a number of cases that no unit has is refused, with the largest unit's: " + string.Join(" | ", messages));
            messages.Clear();

            // The worked example as the Help tells a user to draw it: Help > Example workbook, its Graphics sheet, the command, Run, and the
            // three columns.  The sheet's other columns go on for a hundred rows below them.
            offered.Clear();
            Call(main, "OpenExampleWorkbook");
            await Task.Delay(300);
            var example = main.ActiveMdiChild!;
            var exampleBook = (SpreadsheetGear.Windows.Forms.WorkbookView)Field(example, "workbookView");
            string columns;
            exampleBook.GetLock();
            try
            {
                exampleBook.ActiveWorkbook.Worksheets["Graphics"].Select();
                var sheet = exampleBook.ActiveWorksheet;
                int first = Enumerable.Range(0, 60).Single(c => sheet.Cells[0, c].Text == "Hospital");
                columns = string.Join("|", Enumerable.Range(first, 3).Select(c => sheet.Cells[0, c].EntireColumn.Address.Replace("$", "") + "=" + sheet.Cells[0, c].Text));
            }
            finally { exampleBook.ReleaseLock(); }
            Check(!ReferenceEquals(example, mine) && columns.EndsWith("Operations", StringComparison.Ordinal) && columns.Contains("=Deaths|", StringComparison.Ordinal), "the Example workbook opens from the Help menu with the worked example on its Graphics sheet: " + columns);
            var worked = await RunAsTheMenuDoes(main, exampleBook, funnel, new Queue<string>(columns.Split('|').Select(c => c.Split('=')[0])), () => Task.CompletedTask, () => command.PerformClick(), messages, null,
                user => { offered.Add(Choices(user)); Radio(user, "Grouped (i.e. number of events and number of cases of a unit in each row)").Checked = true; });
            text = await ReportText(browser, "not adjusted for differences in risk", 4);
            string third = text.Split(new[] { "Funnel plot of proportions" }, StringSplitOptions.None).Last();
            Console.WriteLine("      report: " + string.Join(" / ", third.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(24)));
            Check(worked.completed && worked.failure == null && worked.requests == 4 && messages.Count == 0 && offered.Count == 1 && offered[0].Contains("(o) Individual", StringComparison.Ordinal) && offered[0].Contains("(o) Overall", StringComparison.Ordinal)
                && third.Contains("Units (Hospital) = 8", StringComparison.Ordinal) && third.Contains("Cases = 2820", StringComparison.Ordinal) && third.Contains("Target = 0.101064 (overall proportion)", StringComparison.Ordinal)
                && System.Text.RegularExpressions.Regex.IsMatch(third, @"Hospital F\s+600\s+102\s+0\.17\s+0\.076763 to 0\.124953\s+0\.06413 to 0\.140052\s+above 99\.8% limit") && third.Contains("Units outside the 99.8% limits = 2", StringComparison.Ordinal)
                && !third.Contains("left out", StringComparison.Ordinal),
                  "the worked example gives the figures of the Help, the layout of the last run is offered first, and the empty rows below the hospitals are not said to be left out");
            if (!string.IsNullOrEmpty(keep))
                await using (var png = File.Create(Path.Combine(keep, "report.png"))) await browser.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, png);
        }
        finally
        {
            Call(main, "CloseCurrentOperation");
            await Task.Delay(50);
            foreach (var child in main.MdiChildren.Except(childrenBefore).ToList()) child.Dispose();   // the check's worksheet and report
            await Task.Delay(50);
        }
    }
}

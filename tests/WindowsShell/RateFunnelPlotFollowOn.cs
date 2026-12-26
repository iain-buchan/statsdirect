using System.Reflection;
using System.Text.Json;
using StatsDirect.Templates;
using StatsDirect.UI;

internal static partial class Program
{
    // The funnel plot that follows a Poisson regression (5.4.28), run through the main window as a user runs it: the worked example of the
    // Help, infections and bed-days on three kinds of ward in ten invented hospitals, then Funnel plot from the Further analysis drop-down.
    // The numbers are checked in tests/RScript; this is where the definition meets the program's own dialogs and report window.
    static async Task CheckRateFunnelPlotFollowOn(frmMain main, Form grid)
    {
        const string plotName = "PoissonRegressionFunnelPlot", byRatio = "Observed/expected against expected events (Poisson limits)", byRate = "Risk-adjusted rate against expected events (Poisson limits)";
        var combo = (ComboBox)Field(main, "cboOperation");
        var childrenBefore = main.MdiChildren.ToList();
        var mine = (Form)Call(main, "CreateGrid");   // a worksheet of the check's own: a heading row, then 30 rows
        await Task.Delay(150);
        var workbook = (SpreadsheetGear.Windows.Forms.WorkbookView)Field(mine, "workbookView");
        string[] hospitals = { "Alder", "Birch", "Cedar", "Elm", "Hazel", "Laurel", "Maple", "Oak", "Rowan", "Willow" }, titles = { "Infections", "Bed-days", "Surgical", "Intensive care", "Hospital" };
        double[] days = { 21400, 12800, 1900, 8200, 5100, 600, 14600, 9300, 1200, 30500, 17900, 3100, 9700, 7600, 4800, 18300, 10400, 1500, 5300, 2900, 300, 25800, 15200, 2400, 12100, 6700, 900, 16900, 11500, 1700 };
        double[] infections = { 18, 23, 8, 11, 11, 4, 15, 21, 9, 61, 49, 23, 11, 15, 29, 17, 16, 9, 5, 6, 4, 13, 16, 8, 17, 11, 9, 24, 19, 14 };
        workbook.GetLock();
        try
        {
            var sheet = workbook.ActiveWorksheet;
            for (int c = 0; c < titles.Length; c++) sheet.Cells[0, c].Value = titles[c];
            for (int r = 0; r < 30; r++)
            {
                sheet.Cells[r + 1, 0].Value = infections[r]; sheet.Cells[r + 1, 1].Value = days[r];
                sheet.Cells[r + 1, 2].Value = r % 3 == 1 ? 1.0 : 0.0; sheet.Cells[r + 1, 3].Value = r % 3 == 2 ? 1.0 : 0.0;
                sheet.Cells[r + 1, 4].Value = hospitals[r / 3];
            }
        }
        finally { workbook.ReleaseLock(); }
        var report = (Form)Call(main, "CreateReport");   // the runs' report, ready before they append to it
        var view = Field(report, "view");
        await ((Task)Get(view, "Ready")).WaitAsync(TimeSpan.FromSeconds(45));
        var browser = (Microsoft.Web.WebView2.WinForms.WebView2)Field(view, "Browser");
        var finished = new List<string>();
        Action<Operation> note = operation => finished.Add(operation.Name);
        EventInfo completedEvent = typeof(frmMain).GetEvent("AnalysisCompleted", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)!;
        completedEvent.GetAddMethod(true)!.Invoke(main, new object[] { note });
        try
        {
            mine.Activate(); await Task.Delay(150);
            (bool completed, Exception failure, int requests) = await RunAsTheMenuDoes(main, workbook, TemplateFactory.Operations["PoissonRegression"], new Queue<string>(new[] { "A1:A31", "B1:B31", "C1:D31" }), () => Task.CompletedTask,
                options: panel => Radio(panel, "Counts of events and exposure (person-time), e.g. bed-days").Checked = true);
            Console.WriteLine($"      Poisson regression: {requests} request(s) answered; run {(completed ? "finished" : "did not finish")}" + (failure == null ? "" : "; threw " + failure));
            Check(completed && failure == null && finished.Contains("PoissonRegression") && combo.Items.Cast<SDListItem>().Any(i => i.Operation == plotName && combo.GetItemText(i) == "Funnel plot"),
                  "Funnel plot is offered in the Further analysis drop-down after a Poisson regression of counts with an exposure");

            // Three runs: as offered; observed/expected; and risk-adjusted rates about a typed target. The fourth offer is left with Return.
            string offeredTarget = null;
            var asked = await RunFunnelPlot(main, mine, workbook, finished, plotName, "E1:E31",
                null,
                user => Radio(user, byRatio).Checked = true,
                user =>
                {
                    Radio(user, byRate).Checked = true;
                    Radio(user, "A rate that I enter").Checked = true;
                    var box = (TextBox)Find(user, c => c is TextBox && c.Visible);
                    offeredTarget = box?.Text;
                    if (box != null) box.Text = "1.5";
                });
            Check(asked.failure == null && asked.ended && finished.Count(f => f == plotName) == 3 && asked.requests.SequenceEqual(new[] { "selection", "choices", "choices", "choices", "choices offered again" }),
                  "it asks once for the unit column, Run takes its choices, and each run offers the plot again for other choices");
            Check(asked.offered[0].Contains("(o) " + byRate, StringComparison.Ordinal) && asked.offered[0].Contains("( ) " + byRatio, StringComparison.Ordinal) && asked.offered[0].Contains("(o) Overall rate of events in these data", StringComparison.Ordinal)
                && !asked.offered[0].Contains("TextBox", StringComparison.Ordinal) && asked.offered[0].Contains("[ ] Allow for over-dispersion between units?", StringComparison.Ordinal),
                  "its choices open on the risk-adjusted rate, set against the overall rate unless another is entered");
            Check(asked.atRun[1].Contains("(o) " + byRatio, StringComparison.Ordinal) && !asked.atRun[1].Contains("Target rate", StringComparison.Ordinal) && !asked.atRun[1].Contains("TextBox", StringComparison.Ordinal),
                  "a target is asked for only with the rates");
            Check(offeredTarget == "1.768" && asked.atRun[2].Contains("Target rate per 1,000", StringComparison.Ordinal) && asked.atRun[2].Contains("TextBox '1.5'", StringComparison.Ordinal),
                  "a rate is asked for per 1,000 bed-days without a question about it, with the overall rate, 1.768, offered");

            string text = await ReportText(browser, "Units outside the 99.8% limits", 3);
            string[] results = text.Split(new[] { "Poisson regression - funnel plot" }, StringSplitOptions.None).Skip(1).ToArray();
            foreach (string r in results) Console.WriteLine("      report: " + string.Join(" / ", r.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(14)));
            Check(results.Length == 3 && results.All(r => r.Contains("Units (Hospital) = 10", StringComparison.Ordinal) && r.Contains("Events observed = 496", StringComparison.Ordinal) && r.Contains("Bed-days = 280600", StringComparison.Ordinal)
                    && r.Contains("Limits: exact Poisson", StringComparison.Ordinal) && r.Contains("Risk-adjusted rate per 1,000", StringComparison.Ordinal) && hospitals.All(h => r.Contains(h, StringComparison.Ordinal))),
                  "the report window holds the three results, each with the ten hospitals, their bed-days, their rates per 1,000 and exact Poisson limits");
            Check(results[0].Contains("(overall rate)", StringComparison.Ordinal) && results[1].Contains("(observed = expected)", StringComparison.Ordinal) && results[2].Contains("Target = 1.5 (entered)", StringComparison.Ordinal)
                && results.Take(2).All(r => r.Contains("Units outside the 99.8% limits = 2", StringComparison.Ordinal)),
                  "each says what its target is, and the same two hospitals are outside the outer limits on both plots");
            string charts = JsonSerializer.Deserialize<string>(await browser.CoreWebView2.ExecuteScriptAsync("[...document.querySelectorAll('#results svg')].map(e => e.textContent.replace(/\\s+/g, ' ')).join(' | ')"))!;
            Check(charts.Split('|').Length == 3 && charts.Split('|').All(c => c.Contains("Funnel plot of Infections by Hospital", StringComparison.Ordinal) && c.Contains("Elm", StringComparison.Ordinal) && c.Contains("Expected events", StringComparison.Ordinal))
                && charts.Split('|').Count(c => c.Contains("Risk-adjusted rate per 1,000", StringComparison.Ordinal)) == 2,
                  "each result has its funnel chart in the report, titled, with its axes named and the outlying hospital labelled");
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
}

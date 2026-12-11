using SpreadsheetGear.Windows.Forms;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private static async Task<JsonNode> ReadPairedPlot(ScriptAIPane pane)
    {
        await pane.Transcript.SettledAsync();
        return JsonNode.Parse(await pane.Transcript.Browser.CoreWebView2.ExecuteScriptAsync("""
            (() => {
                const figure = document.querySelector('.paired-difference-plot');
                if (!figure) return null;
                const line = figure.querySelector('line[stroke-dasharray]');
                const zero = line && [...figure.querySelectorAll('text')].find(t => t.textContent === '0' && t.getAttribute('x') === line.getAttribute('x1'));
                return {
                    caption: figure.querySelector('figcaption').textContent,
                    label: figure.querySelector('svg').getAttribute('aria-label'),
                    dots: Array.from(figure.querySelectorAll('circle'), c => [+c.dataset.value, +c.getAttribute('cx'), +c.getAttribute('cy')]),
                    bars: Array.from(figure.querySelectorAll('rect'), r => +r.dataset.count),
                    zero: zero ? [+zero.getAttribute('y'), +line.getAttribute('y1')] : null
                };
            })()
            """));
    }

    private static async Task CheckExampleDecisionPlot(frmMain main, ScriptAIPane pane, frmSpreadsheetGear example, WorkbookView view, string trace)
    {
        var before = WorksheetAnalysisDataTraffic(trace);
        var browser = pane.Transcript.Browser.CoreWebView2;
        void Select(string address) => WithWorksheet(view, sheet => { view.RangeSelection = sheet.Cells[address]; return true; });
        async Task<JsonNode> Plot(int count)
        {
            await CheckPairedDifferenceCard(pane, count, expectShapiroWilk: true);
            await browser.ExecuteScriptAsync("document.querySelector('button[data-choice=plot]').focus()");
            await ClickWorksheetAction(pane, "plot");
            await WaitForWorksheetEvidence(pane, "paired-interval", "Hide paired differences");
            var plot = await ReadPairedPlot(pane);
            Check(plot.S("caption").Contains("PEFR Before − PEFR After", StringComparison.OrdinalIgnoreCase)
                && plot.S("label").Contains($"{count} complete pairs", StringComparison.Ordinal)
                && await browser.ExecuteScriptAsync("document.activeElement.matches('button[data-choice=plot][aria-expanded=true]')") == "true",
                $"the {count}-pair plot names the subtraction order, exposes a text equivalent and keeps keyboard focus");
            return plot;
        }
        Select("A2:B10");
        var nine = await Plot(9);
        Check(nine.A("dots").Select(p => p[0].GetValue<double>()).SequenceEqual([-2, 12, 41, 59, 63, 72, 76, 76, 108]),
            "the nine plotted PEFR differences match the public workbook and include its negative difference");
        Check(nine["zero"] is JsonArray zero && zero[0].GetValue<double>() < zero[1].GetValue<double>(),
            "the nine-pair plot labels zero at the top of its dashed line, clear of the −2 at the end of the axis");
        var old = await WorksheetActionSnapshot(pane);
        Select("A2:B6");
        await PostWorksheetAction(pane, old.S("token"), "plot");
        await WaitForWorksheetEvidence(pane, "paired-interval", "5 complete pairs", "Plot paired differences");
        Check(await ReadPairedPlot(pane) == null, "a new selection retires the nine-pair picture and rejects its queued click");
        var five = await Plot(5);
        var points = five.A("dots");
        Check(points.Select(p => p[0].GetValue<double>()).SequenceEqual([12, 41, 76, 76, 108])
            && points[2][1].GetValue<double>() == points[3][1].GetValue<double>()
            && points[2][2].GetValue<double>() != points[3][2].GetValue<double>(),
            "the five-pair plot shows both values of 76 at the same x and separate heights");
        await ClickWorksheetAction(pane, "plot");
        await WaitForWorksheetEvidence(pane, "paired-interval", "Plot paired differences");
        Check(await ReadPairedPlot(pane) == null && before.SequenceEqual(WorksheetAnalysisDataTraffic(trace)) && !main.InOperation,
            "opening, refreshing and closing the local plots neither calls the provider nor starts an analysis");

        await ClickWorksheetAction(pane, "normal");
        await WaitForWorksheetAction(pane, "confirm");
        var history = (JsonArray)Field(Field(pane, "chat"), "Messages");
        string during = null;
        await ContinueWorksheetAnalysis(main, pane, "Paired Student t test",
            duringSetup: () => during ??= history.Last()["worksheetDecision"]?.ToJsonString());
        await Wait(() => history.Last().S("text").Contains("analysis has run", StringComparison.Ordinal), "the native PEFR paired analysis completed");
        var saved = history.Last()["worksheetDecision"];
        Check(during != null && during == saved?.ToJsonString() && saved.S("method") == "Paired Student t test"
            && saved.S("selection").Contains("Parametric · A2:B6 · 5 complete pairs", StringComparison.Ordinal)
            && saved.S("reason").Contains("No evidence against a normal distribution of the differences.", StringComparison.Ordinal)
            && saved.S("reason").Contains("mean difference", StringComparison.Ordinal),
            "Continue and the completed report keep the selected paired t method, range, count and reason");
        await pane.Transcript.SettledAsync();
        Check(await browser.ExecuteScriptAsync("document.querySelector('.worksheet-decision')?.innerText.includes('mean difference')") == "true"
            && before.SequenceEqual(WorksheetAnalysisDataTraffic(trace)),
            "the decision remains visible in the conversation after Run with data sharing restricted");

        example.Activate();
        await WorksheetReply(pane, KnownPairedQuestion);
        var request = LastWorksheetRequest(trace);
        Check(!request.ToJsonString().Contains("worksheetDecision", StringComparison.Ordinal)
            && !request.ToJsonString().Contains("Parametric · A2:B6", StringComparison.Ordinal),
            "the following provider request excludes the local decision record");
        await WaitForWorksheetAction(pane, "paired-interval");
        await ClickWorksheetAction(pane, "non-normal");
        await WaitForWorksheetAction(pane, "confirm");
        await ContinueWorksheetAnalysis(main, pane, "Wilcoxon signed ranks test",
            verifyImmediateResult: () => Wait(() => history.Last().S("text").Contains("Wilcoxon signed ranks test analysis has run", StringComparison.Ordinal),
                "the alternate PEFR analysis completed"));
        var alternate = history.Last()["worksheetDecision"];
        Check(alternate.S("method") == "Wilcoxon signed ranks test" && alternate.S("reason").Contains("roughly symmetric", StringComparison.Ordinal)
            && !alternate.S("reason").Contains("paired t test", StringComparison.OrdinalIgnoreCase),
            "choosing the alternate branch retains the signed-rank rationale, including its symmetry assumption");
    }

    // 99 close differences and one far one once stacked 99 points in a column over 1,000 px tall at 440 px wide,
    // pushing the method buttons out of reach. They are now counted in the histogram used above 100 pairs,
    // where the far difference's bar of 1 must stay visible beside the bar of 99.
    private static async Task CheckCrowdedPairedPlot(ScriptAIPane pane, Action<double[]> select)
    {
        select([.. Enumerable.Range(0, 99).Select(i => 10 + i / 10.0), 400]);
        await WaitForWorksheetEvidence(pane, "paired-interval", "100 complete pairs", "Plot paired differences");
        await ClickWorksheetAction(pane, "plot");
        await WaitForWorksheetEvidence(pane, "paired-interval", "Hide paired differences");
        var plot = await ReadPairedPlot(pane);
        int[] bars = [.. plot.A("bars").Select(n => n.GetValue<int>())];
        var size = JsonNode.Parse(await pane.Transcript.Browser.CoreWebView2.ExecuteScriptAsync("""
            (() => {
                const figure = document.querySelector('.paired-difference-plot');
                const [, , width, height] = figure.querySelector('svg').getAttribute('viewBox').split(' ').map(Number);
                const methods = [...document.querySelectorAll('button[data-choice=normal], button[data-choice=non-normal]')];
                return { height: 440 * height / width, methods: methods.length,
                    far: +([...figure.querySelectorAll('rect')].at(-1)?.getAttribute('height') ?? 0),
                    reach: Math.max(...methods.map(b => b.getBoundingClientRect().bottom)) - figure.getBoundingClientRect().top };
            })()
            """));
        Check(plot.A("dots").Count == 0 && bars.Sum() == 100 && bars[^1] == 1 && size["far"].GetValue<double>() >= 3
            && size["height"].GetValue<double>() <= 176 && size["methods"].GetValue<int>() == 2 && size["reach"].GetValue<double>() <= 400,
            "100 close differences and one far one are counted in a short histogram that shows the far one and keeps the method buttons in reach");
        await ClickWorksheetAction(pane, "plot");
        await WaitForWorksheetEvidence(pane, "paired-interval", "Plot paired differences");
    }

    private static void CheckPairedPlotInputs(frmMain main)
    {
        var grid = (frmSpreadsheetGear)main.CreateGrid("Paired plot edge cases");
        try
        {
            var view = (WorkbookView)Field(grid, "workbookView");
            WithWorksheet(view, sheet =>
            {
                sheet.Cells["A1:B6"].Value = new object[,] {
                    { "Measure", "Measure" }, { 8, 8 }, { 12, 11 }, { 38, null }, { null, 15 }, { 21, 12 } };
                sheet.Cells["A3"].EntireRow.Hidden = true;
                view.RangeSelection = sheet.Cells["A1:B6"];
                return true;
            });
            var plot = grid.SelectedPairedDifferencePlot();
            Check(plot.A("values").Select(v => v.GetValue<double>()).SequenceEqual([0, 9])
                && plot.S("first") == "Measure (A)" && plot.S("second") == "Measure (B)",
                "the plot keeps zero, skips the hidden and unmatched rows, and distinguishes identical headings");
            WithWorksheet(view, sheet =>
            {
                sheet.Cells["D1:D101"].Value = 7;
                sheet.Cells["E1:E101"].Value = 3;
                sheet.Cells["A3"].EntireRow.Hidden = false;
                view.RangeSelection = sheet.Cells["D1:E101"];
                return true;
            });
            plot = grid.SelectedPairedDifferencePlot();
            Check(plot.A("bins").Count == 1 && plot.A("bins")[0].GetValue<int>() == 101 && plot["min"].GetValue<double>() == 4
                && plot["max"].GetValue<double>() == 4, "all 101 equal differences occupy a single bin");
            WithWorksheet(view, sheet =>
            {
                sheet.Cells["D1"].Value = -1e308;
                sheet.Cells["D2"].Value = 1e308;
                return true;
            });
            var bins = grid.SelectedPairedDifferencePlot().A("bins");
            Check(bins.Count == 16 && bins[0].GetValue<int>() == 1 && bins[^1].GetValue<int>() == 1
                && bins.Sum(v => v.GetValue<int>()) == 101, "a span larger than Double.MaxValue keeps both extremes and all pairs");
        }
        finally { CloseTestDocument(grid); }
    }
}

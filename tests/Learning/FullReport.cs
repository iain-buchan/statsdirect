using System.Text.Json;
using StatsDirect.Templates;
using StatsDirect.UI;

internal static partial class Program
{
    // D2 at 10,001 sections (Codex's retest of f7995dbe): a report window that holds 10,000 sections, as many as a report holds, refuses
    // a further result from R, from the tutor, from an analysis and from Add Text, and a report with no unsaved changes still has none,
    // so closing it asks nothing. A report with unsaved changes keeps them marked.
    static async Task TestFullReport(frmMain main)
    {
        const int full = 10000;
        string folder = Path.Combine(Path.GetTempPath(), "StatsDirect-full-report-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "Full report.html");
        var entries = Enumerable.Range(0, full).Select(i => new { title = "Text", operation = "", helpContextId = 0, html = $"<p>FULL_{i:D5}</p>" }).ToArray();
        File.WriteAllText(file, "<!DOCTYPE html><html><head><title>Full report</title></head><body><p>Full report</p>" +
            "<script type=\"application/json\" id=\"statsdirect-report-data\">" + JsonSerializer.Serialize(new { version = 1, entries }) + "</script></body></html>");
        byte[] before = File.ReadAllBytes(file);
        // An analysis's refused result is reported in StatsDirect's message box: answer it
        using var answer = new System.Windows.Forms.Timer { Interval = 40 };
        var messages = new List<string>();
        answer.Tick += (_, _) =>
        {
            if (!(bool)Field(main, "waitingForModalMessage")) return;
            messages.Add(((Label)Field(main, "lblModalMessageText")).Text);
            ((Button)Field(main, "cmdModalMessage1")).PerformClick();
        };
        var report = (frmReportWebView)main.CreateReport();
        try
        {
            answer.Start();
            await report.LoadHtmlAsync(file, false);
            bool clean = !report.Dirty;
            var refusals = new List<string>();
            async Task Refused(string source, Func<Task> append)
            {
                try { await append(); }
                catch (InvalidOperationException ex) when (ex.Message.Contains("This report holds 10,000 sections")) { if (!report.Dirty) refusals.Add(source); }
            }
            await Refused("R", () => report.AppendROutputAsync("<p>R_EXTRA</p>"));
            await Refused("the tutor", () => report.AppendLearningResultAsync("<p>TUTOR_EXTRA</p>", "TUnpaired", null, () => { }));
            await Refused("an analysis", () =>
            {
                ((IReport)report).AppendRenderable(new ReportVectorPicture("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"><rect width=\"10\" height=\"10\"/></svg>", 10, 10), 0, null, null);
                return (Task)Field(report, "lastItem");
            });
            await report.LearningReport.Browser.CoreWebView2.ExecuteScriptAsync("window.statsDirectReportHost.post({action:'addText'}),true");
            await Task.Delay(500);
            for (int i = 0; i < 100 && messages.Count == 0; i++) await Task.Delay(50);
            int sections = (await report.LearningReport.CallAsync("snapshot")).GetProperty("entries").GetArrayLength();
            Check(clean && refusals.Count == 3 && !report.Dirty && sections == full && File.ReadAllBytes(file).AsSpan().SequenceEqual(before)
                && messages.Count == 1 && messages[0].Contains("This report holds 10,000 sections"),
                "a report of 10,000 sections refuses a further result from R, the tutor, an analysis and Add Text, and an unchanged report stays unchanged: "
                + string.Join(", ", refusals) + "; dirty " + report.Dirty + ", sections " + sections + ", messages " + messages.Count);
            // A report with unsaved changes keeps them marked when a result is refused
            await report.LearningReport.CallAsync("load", new { entries = entries.Take(full - 1).ToArray() });
            await report.LearningReport.AppendAsync("<p>EDIT_FULL</p>", "Edit", "", 0);
            for (int i = 0; i < 100 && !report.Dirty; i++) await Task.Delay(30);
            bool kept = false;
            try { await report.AppendROutputAsync("<p>R_EXTRA_AGAIN</p>"); }
            catch (InvalidOperationException ex) when (ex.Message.Contains("This report holds 10,000 sections")) { kept = report.Dirty; }
            Check(kept, "a full report with unsaved changes still has them after a further result is refused");
        }
        finally
        {
            answer.Stop();
            CloseTestDocument(report);
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }
}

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
            ReportVectorPicture Picture() => new("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"><rect width=\"10\" height=\"10\"/></svg>", 10, 10);
            await Refused("an analysis", () =>
            {
                ((IReport)report).AppendRenderable(Picture(), 0, null, null);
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
            // "Start another run" ends at a full report (the Mac's finding in Codex's retest): the result an analysis gives a full report
            // ends the batch in the same call, before the run returns, so the batch neither clears the worksheet's selection nor asks again
            var batch = (CheckBox)Field(main, "chkBatchMode");
            int known = report.LearningReport.Sections;
            batch.Checked = true;
            ((IReport)report).AppendRenderable(Picture(), 0, null, null);
            bool ended = !batch.Checked;
            try { await (Task)Field(report, "lastItem"); } catch (InvalidOperationException) { }
            for (int i = 0; i < 100 && messages.Count < 2; i++) await Task.Delay(50);
            Check(known == full && ended && !report.Dirty && messages.Count == 2 && messages[1].Contains("This report holds 10,000 sections"),
                "a full report ends a batch of runs as soon as an analysis gives it a result, before the next run could clear the selection: sections known "
                + known + ", batch ended " + ended + ", dirty " + report.Dirty + ", messages " + messages.Count);
            // A report with unsaved changes keeps them marked when a result is refused
            await report.LearningReport.CallAsync("load", new { entries = entries.Take(full - 2).ToArray() }, report.LearningReport.LoadTimeout(full - 2));
            // With room for them, results go in and the batch goes on, also when they come faster than the page takes them in; the result
            // with no room ends the batch at once, counting those still on their way, and none twice (Codex's retest of ea420743)
            batch.Checked = true;
            var items = new List<Task>();
            void Analysis() { ((IReport)report).AppendRenderable(Picture(), 0, null, null); items.Add((Task)Field(report, "lastItem")); }
            Analysis(); Analysis();
            bool goesOn = batch.Checked;
            Analysis();
            bool endsAtOnce = !batch.Checked;
            batch.Checked = false;
            await items[0]; await items[1];
            try { await items[2]; } catch (InvalidOperationException) { }
            for (int i = 0; i < 100 && (!report.Dirty || messages.Count < 3); i++) await Task.Delay(50);
            Check(goesOn && endsAtOnce && report.LearningReport.Sections == full && report.LearningReport.SectionsWithPending == full && messages.Count == 3
                && (await report.LearningReport.CallAsync("snapshot")).GetProperty("entries").GetArrayLength() == full,
                "with room for them, results go in and a batch of runs goes on even when they come faster than the page takes them in; the result with no room ends it at once: "
                + "goes on " + goesOn + ", ends at once " + endsAtOnce + ", sections " + report.LearningReport.Sections + ", with those on their way " + report.LearningReport.SectionsWithPending);
            bool kept = false;
            try { await report.AppendROutputAsync("<p>R_EXTRA_AGAIN</p>"); }
            catch (InvalidOperationException ex) when (ex.Message.Contains("This report holds 10,000 sections")) { kept = report.Dirty; }
            Check(kept, "a full report with unsaved changes still has them after a further result is refused");
            // Undo at the cap (Codex's retest of dc510bdd): at 10,000 sections, a deletion, a new result in its place and Undo made 10,001,
            // a report StatsDirect cannot open again. Undo is refused before anything changes, for one deletion and for several at once, and
            // says why; an Undo that still fits brings its section back; a report of more sections is never saved, as HTML or as a notebook.
            var view = report.LearningReport;
            async Task<string> Script(string code) => await view.Browser.CoreWebView2.ExecuteScriptAsync(code);
            async Task<List<string>> Ids() => (await view.CallAsync("snapshot")).GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToList();
            async Task Delete(params string[] ids) { await Script("window.statsDirectReportHost.post({action:'editBodies',edits:[],remove:" + JsonSerializer.Serialize(ids) + "}),true"); await Task.Delay(200); }
            async Task Undo() { await Script("window.statsDirectReportHost.post({action:'undoText'}),true"); await Task.Delay(300); }
            async Task Tutor(string html) => await report.AppendLearningResultAsync(html, "TUnpaired", null, () => { });
            string Status() => ((Label)Field(report, "status")).Text;
            await view.CallAsync("load", new { entries }, view.LoadTimeout(full));
            var ids = await Ids();
            await Delete(ids[0]);
            await Tutor("<p>TUTOR_AFTER_DELETE</p>");
            for (int i = 0; i < 100 && !report.Dirty; i++) await Task.Delay(30);
            string revision = await Script("revision"); bool dirty = report.Dirty;
            await Undo();
            var after = await Ids();
            Check(ids.Count == full && after.Count == full && !after.Contains(ids[0]) && await Script("revision") == revision && dirty && report.Dirty
                && await Script("undo.length+','+redo.length") == "\"1,0\""
                && Status().StartsWith("Nothing was undone: bringing back the deleted section would take this report to 10,001 sections, more than the 10,000"),
                "at 10,000 sections, Undo of a deletion whose place a new result took is refused before anything changes, and says why: "
                + after.Count + " sections, dirty " + report.Dirty + ", status " + Status());
            await Delete(after[1], after[2]);
            await Tutor("<p>TUTOR_AFTER_DELETE_2</p>");
            await Tutor("<p>TUTOR_AFTER_DELETE_3</p>");
            revision = await Script("revision");
            await Undo();
            var several = await Ids();
            bool refusedSeveral = several.Count == full && !several.Contains(after[1]) && !several.Contains(after[2]) && await Script("revision") == revision
                && Status().StartsWith("Nothing was undone: bringing back 2 deleted sections would take this report to 10,002 sections");
            await Delete(several[3]);
            await Undo();
            var fits = await Ids();
            Check(refusedSeveral && fits.Count == full && fits.Contains(several[3]) && await Script("undo.length+','+redo.length") == "\"2,1\"",
                "Undo of several deleted sections that no longer fit is refused too, and an Undo that still fits brings its section back: "
                + several.Count + " then " + fits.Count + " sections, status " + Status());
            await Script("entries.push({...structuredClone(entries[0]),id:crypto.randomUUID()}),true");
            string over = Path.Combine(folder, "Over.html");
            string refusedHtml = null, refusedNotebook = null;
            try { await view.SaveAsync(over, "Over", "html"); } catch (InvalidOperationException ex) { refusedHtml = ex.Message; }
            try { await view.NotebookSnapshotAsync("Over"); } catch (InvalidOperationException ex) { refusedNotebook = ex.Message; }
            Check(!File.Exists(over) && refusedHtml?.Contains("This report has 10,001 sections, more than the 10,000 StatsDirect can open again, so it was not saved") == true
                && refusedNotebook?.Contains("so it was not saved") == true,
                "a report of more than 10,000 sections is never saved, as HTML or as a notebook: " + refusedHtml + " | " + refusedNotebook);
        }
        finally
        {
            answer.Stop();
            CloseTestDocument(report);
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }
}

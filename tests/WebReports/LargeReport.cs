using System.Diagnostics;
using System.Text.Json;

internal static partial class Program
{
    // D2 at its upper boundary (Codex's retest of 506ad5de). A report file of 10,000 small results, as many as a report holds, opens
    // within its time limit with every result in its place: adding a whole report used to protect the whole region again after each
    // result, so a report of 5,000 results did not open. The editor saves a report while its page holds up to 30 million characters
    // and writes a file of at most 30 MB, the limit for opening one; a larger report is refused with a message and stays open, and one it can save opens again whole.
    private static async Task CheckLargeReport()
    {
        const int count = 10000, saveable = 1000;
        var entries = Enumerable.Range(0, count).Select(i => new
        {
            title = "Paired t test", operation = "TPaired", helpContextId = 0,
            html = $"<p>LARGE_{i:D5}</p><table><tr><th>Mean difference</th><th>95% CI</th><th>P</th></tr>" +
                $"<tr><td>{i}.25</td><td>{i}.1 to {i}.4</td><td>0.{i % 1000:D3}</td></tr></table>"
        }).ToArray();
        async Task<(int sections, bool ordered, long characters)> Shown(int n)
        {
            JsonElement shown = await Js("(()=>{const e=[...document.querySelectorAll('.report-entry')],n=" + n + ",at=(i,t)=>!!e[i]?.textContent.includes(t);" +
                "return [e.length,at(0,'LARGE_00000')&&at(n>>1,'LARGE_'+String(n>>1).padStart(5,'0'))&&at(n-1,'LARGE_'+String(n-1).padStart(5,'0')),document.documentElement.outerHTML.length];})()");
            return (shown[0].GetInt32(), shown[1].GetBoolean(), shown[2].GetInt64());
        }

        string file = System.IO.Path.Combine(output, "large-report.html");
        File.WriteAllText(file, "<!DOCTYPE html><html><head><title>Large report</title></head><body><p>Large report</p>" +
            "<script type=\"application/json\" id=\"statsdirect-report-data\">" + JsonSerializer.Serialize(new { version = 1, entries }) + "</script></body></html>");
        var clock = Stopwatch.StartNew();
        await view.OpenHtmlAsync(File.ReadAllText(file), "Large report");
        double opened = clock.Elapsed.TotalSeconds;
        var large = await Shown(count);
        Console.WriteLine($"      a file of 10,000 results ({new FileInfo(file).Length:N0} bytes) opened in {opened:F1} s of its {view.LoadTimeout(count).TotalSeconds:F0} s; its page holds {large.characters:N0} characters");
        Check(large.sections == count && large.ordered && view.LoadTimeout(count) > view.RequestTimeout,
            "a report file of 10,000 results, as many as a report holds, opens within its time limit with every result in its place");

        bool refused = false;
        try { await view.SaveAsync(System.IO.Path.Combine(output, "large-report-refused.html"), "Large report", "html"); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("too large to export")) { refused = true; }
        Check(refused && (await Shown(count)).sections == count, "a report too large to save in one file is refused with a message, and stays open");

        await view.CallAsync("load", new { entries = entries.Take(saveable).ToArray() });
        string saved = System.IO.Path.Combine(output, "large-report-saved.html");
        clock.Restart();
        await view.SaveAsync(saved, "Large report", "html");
        double wrote = clock.Elapsed.TotalSeconds;
        await view.CallAsync("load", new { entries = Array.Empty<object>() });
        clock.Restart();
        await view.OpenHtmlAsync(File.ReadAllText(saved), "Large report");
        double reopened = clock.Elapsed.TotalSeconds;
        var again = await Shown(saveable);
        Console.WriteLine($"      1,000 results saved in {wrote:F1} s ({new FileInfo(saved).Length:N0} bytes) and opened again in {reopened:F1} s");
        Check(again.sections == saveable && again.ordered, "a report of 1,000 results is saved by the editor and opened again with every result in its place");
        await view.CallAsync("load", new { entries = Array.Empty<object>() });
    }
}

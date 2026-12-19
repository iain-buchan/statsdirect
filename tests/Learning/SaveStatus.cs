using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    // D4, host contract 3: both save labels follow the latest save. A save that meets a record changed in another window says that a
    // separate copy was saved, a save that cannot be written says that nothing was, and the next save that is written says saved. A failed
    // main save is never acknowledged as saved.
    static async Task TestSaveStatus(LearningService service, LearningView view)
    {
        const string copy = "Saved a separate copy. Export your record before closing.", failed = "Not saved. Export your record before closing.", saved = "Saved on this PC";
        async Task<string> Labels() => (await JS(view, "[document.getElementById('saveStatus').textContent,document.getElementById('optionSaved')?.textContent].join('|')")).GetValue<string>();
        async Task<string> EditAndWait(string title, string expected)
        {
            await JS(view, $"document.getElementById('courseTitle').value={JsonValue.Create(title).ToJsonString()};document.getElementById('courseTitle').dispatchEvent(new Event('input'));true");
            string labels = "";
            for (int i = 0; i < 100 && labels != expected + "|" + expected; i++) { await Task.Delay(50); labels = await Labels(); }
            return labels;
        }
        string record = Path.Combine(service.Storage, "portfolio.json"), kept = File.ReadAllText(record);
        var earlierCopies = Directory.GetFiles(service.Storage, "portfolio-conflict-*.json").ToHashSet();
        try
        {
            var other = JsonNode.Parse(kept)!;
            other["training"]!["courseTitle"] = "Changed in another window";
            File.WriteAllText(record, other.ToJsonString());
            string labels = await EditAndWait("Edited after another window saved", copy);
            Check(labels == copy + "|" + copy && File.ReadAllText(record).Contains("Changed in another window"),
                "a save that meets a record changed in another window says in both labels that a separate copy was saved: " + labels);
            File.WriteAllText(record, kept);   // the other window's change is undone, so this window's next save is no conflict
            labels = await EditAndWait("Edited again", saved);
            Check(labels == saved + "|" + saved, "the next save that is written says saved in both labels: " + labels);
            File.SetAttributes(record, File.GetAttributes(record) | FileAttributes.ReadOnly);
            labels = await EditAndWait("Edited while the record cannot be written", failed);
            Check(labels == failed + "|" + failed && !File.ReadAllText(record).Contains("Edited while the record cannot be written"),
                "a save that cannot be written says in both labels that nothing was saved: " + labels);
        }
        finally
        {
            File.SetAttributes(record, File.GetAttributes(record) & ~FileAttributes.ReadOnly);
            foreach (string recovery in Directory.GetFiles(service.Storage, "portfolio-conflict-*.json").Where(file => !earlierCopies.Contains(file))) File.Delete(recovery);
        }
        string final = await EditAndWait("Local assessment course", saved);
        Check(final == saved + "|" + saved && service.State?["training"].S("courseTitle") == "Local assessment course",
            "once the record can be written again, the next save is written and says saved: " + final);
    }
}

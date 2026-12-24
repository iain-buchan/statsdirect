using StatsDirect.UI.WebReports;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class Program
{
    // A picture from the Graphical Model Designer carries its own diagram, so that a double-click, or Edit diagram in the menu, opens
    // it there again (Iain, 24 December 2026; diagram.mjs). The diagram stays with the picture in the saved report, its notebook and a
    // copy within StatsDirect. Word, a saved chart and the clipboard of other programs get the picture alone. A picture that carries
    // anything else is a chart like any other.
    private static async Task CheckDiagramPictures()
    {
        const string attribute = "data-statsdirect-diagram";
        // a name with what a sanitizer acts on: the ends of a comment, a character data section and a title, markup, and an address
        string name = "a --> b ]]> </title><b>&amp; url(http://invalid.example/x) \"q\" 'r' \u2013 Gr\u00f6\u00dfe \U0001F600";
        string Carry(string format, string title) => new JsonObject { ["format"] = format, ["version"] = 1, ["title"] = title }.ToJsonString().Replace("(", "\\u0028");
        string diagram = Carry("StatsDirect-DAG", name), second = Carry("StatsDirect-DAG", "Second");
        string With(string value) => " " + attribute + "=\"" + WebUtility.HtmlEncode(value) + "\"";
        string Picture(string attributes, string inner = "") => "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 200 100\" width=\"200\" height=\"100\"" + attributes +
            "><rect width=\"200\" height=\"100\" fill=\"#cde\"/>" + inner + "</svg>";
        async Task<string[]> Carried() => (await Js("[...document.querySelectorAll('#results [" + attribute + "]')].map(e=>e.localName+' '+e.getAttribute('" + attribute + "'))"))
            .EnumerateArray().Select(e => e.GetString()).ToArray();
        string[] one = { "svg " + diagram };

        await view.OpenHtmlAsync("<h2>Graphical model</h2>" + Picture(With(diagram)) + "<p>A chart</p>" + Picture("") + "<p>Not diagrams of the designer</p>" +
            Picture(With(Carry("Another-DAG", "x"))) + Picture(With("{not JSON")) + Picture("", "<g" + With(second) + "><rect width=\"5\" height=\"5\"/></g>") +
            "<p" + With(second) + ">A paragraph</p><p>Paste here</p>", "Diagrams");
        Check(await True("document.querySelectorAll('#results .report-media svg').length===5") && (await Carried()).SequenceEqual(one),
            "of five pictures the one that carries a diagram of the designer keeps it, whatever its name holds; another format, broken text, and the attribute on another element are removed");
        Check(JsonNode.Parse((await Carried())[0][4..])!["title"]!.GetValue<string>() == name, "the diagram's name reads back as it was");

        async Task<(double x, double y)> Centre(int picture)
        {
            JsonElement at = await Js($"(()=>{{const s=document.querySelectorAll('#results .report-media svg')[{picture}];s.scrollIntoView({{block:'center'}});const r=s.getBoundingClientRect();return {{x:r.left+r.width/2,y:r.top+r.height/2}}}})()");
            await Task.Delay(75);
            return (at.GetProperty("x").GetDouble(), at.GetProperty("y").GetDouble());
        }
        async Task Mouse(string type, (double x, double y) at, string button, int clicks) => await view.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
            JsonSerializer.Serialize(new { type, at.x, at.y, button, buttons = type != "mousePressed" ? 0 : button == "right" ? 2 : 1, clickCount = clicks }));
        FieldInfo shown = typeof(ReportView).GetField("contextMenu", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new Exception("ReportView no longer keeps the menu it shows in its contextMenu field");
        List<string> asked = new(), notices = new();
        void Asked(string text) => asked.Add(text);
        void Noticed(string text) => notices.Add(text);
        view.DiagramRequested += Asked;
        view.Notice += Noticed;
        try
        {
            async Task<ContextMenuStrip> RightClick(int picture)
            {
                var before = (ContextMenuStrip)shown.GetValue(view);
                var at = await Centre(picture);
                await Mouse("mousePressed", at, "right", 1);
                await Mouse("mouseReleased", at, "right", 1);
                for (DateTime until = DateTime.UtcNow.AddSeconds(10); DateTime.UtcNow < until; await Task.Delay(20))
                    if (shown.GetValue(view) is ContextMenuStrip now && now != before && now.Visible) return now;
                throw new Exception("no menu was shown: " + string.Join(" | ", notices));
            }
            async Task DoubleClick(int picture)
            {
                var at = await Centre(picture);
                for (int click = 1; click <= 2; click++)
                {
                    await Mouse("mousePressed", at, "left", click);
                    await Mouse("mouseReleased", at, "left", click);
                }
            }
            async Task Until(Func<bool> done, int seconds) { for (DateTime until = DateTime.UtcNow.AddSeconds(seconds); !done() && DateTime.UtcNow < until; ) await Task.Delay(20); }

            long revision = view.Revision;
            var menu = await RightClick(0);
            string[] items = menu.Items.OfType<ToolStripMenuItem>().Select(i => i.Text.Replace("&", "")).ToArray();
            var edit = menu.Items.OfType<ToolStripMenuItem>().SingleOrDefault(i => i.Text == "Edit &diagram");
            menu.Close();
            Check(edit is { Enabled: true } && items.SkipWhile(i => i != "Edit diagram").SequenceEqual(new[] { "Edit diagram", "Save chart as SVG…", "Save chart as PNG…" }),
                "a right-click on a diagram offers Edit diagram, above saving its picture: " + string.Join(" | ", items));
            edit.PerformClick();
            await Until(() => asked.Count > 0, 5);
            Check(asked.SequenceEqual(new[] { diagram }), "Edit diagram asks for the diagram that the picture carries");
            string saved = (await view.CallAsync("chartImage", new { format = "svg", scale = 1 })).GetString();
            Check(saved.Contains("<svg") && !saved.Contains(attribute), "Save chart as SVG writes the picture alone");

            menu = await RightClick(1);
            items = menu.Items.OfType<ToolStripMenuItem>().Select(i => i.Text.Replace("&", "")).ToArray();
            menu.Close();
            Check(!items.Contains("Edit diagram") && items.Contains("Save chart as SVG…"), "a right-click on a chart has no Edit diagram");
            string refused = "";
            try { await view.CallAsync("contextDiagram"); } catch (InvalidOperationException ex) { refused = ex.Message; }
            Check(refused == "No diagram is under the pointer.", "asking a chart for its diagram is refused in plain words");

            asked.Clear();
            await DoubleClick(0);
            await Until(() => asked.Count > 0, 5);
            await Task.Delay(200);
            Check(asked.SequenceEqual(new[] { diagram }), "a double-click on a diagram asks for it once");
            asked.Clear();
            await DoubleClick(1);
            await Task.Delay(400);
            Check(asked.Count == 0, "a double-click on a chart asks for nothing");
            Check(view.Revision == revision && notices.Count == 0, "none of this changes the report");
        }
        finally { view.DiagramRequested -= Asked; view.Notice -= Noticed; }

        // a copy within StatsDirect keeps the diagram, and other programs get the picture
        Check((await view.CallAsync("selectAll")).ValueKind == JsonValueKind.True, "the report is selected for a copy");
        JsonElement copy = await view.CallAsync("prepareClipboard", new { cut = false });
        string fragment = copy.GetProperty("html").GetString();
        string office = (await view.CallAsync("officeClipboard", new { html = fragment })).GetString();
        Check(fragment.Contains(attribute) && office.Contains("data:image/png") && !office.Contains(attribute), "a copy carries the diagram for StatsDirect's own paste, and not for other programs");
        string alone = (await view.CallAsync("officeClipboard", new { html = Picture(With(diagram)) })).GetString();
        using (var image = JsonDocument.Parse(alone))
            Check(image.RootElement.GetProperty("image").GetProperty("svg").GetString()!.Contains("<rect") && !alone.Contains(attribute), "the clipboard's SVG of a diagram copied alone is the picture alone");
        await Js("(()=>{const p=[...document.querySelectorAll('#results p')].at(-1);const r=document.createRange();r.selectNodeContents(p);r.collapse(false);getSelection().removeAllRanges();getSelection().addRange(r);})()");
        string token = (await view.CallAsync("preparePaste")).GetProperty("token").GetString();
        Check((await view.CallAsync("paste", new { token, payload = new { html = Picture(With(second)) + Picture(With(Carry("Another-DAG", "x"))), text = "" } })).GetBoolean() &&
            (await Carried()).SequenceEqual(new[] { "svg " + diagram, "svg " + second }), "a pasted diagram can be opened too, and a paste takes no other data with a picture");
        await view.CallAsync("command", new { name = "undo" });
        Check((await Carried()).SequenceEqual(one), "undo takes the pasted diagram away again");

        // the report's files
        string Path(string extension) => System.IO.Path.Combine(output, "diagram-pictures." + extension);
        await view.SaveAsync(Path("docx"), "Diagrams", "docx");
        using (var zip = ZipFile.OpenRead(Path("docx")))
        {
            string Text(ZipArchiveEntry entry) { using var reader = new StreamReader(entry.Open()); return reader.ReadToEnd(); }
            var vectors = zip.Entries.Where(e => e.FullName.EndsWith(".svg", StringComparison.Ordinal)).ToArray();
            Check(vectors.Length > 0 && vectors.All(e => Text(e).Contains("<svg") && !Text(e).Contains(attribute)) && !Text(zip.GetEntry("word/document.xml")!).Contains(attribute),
                "a Word file holds the picture alone");
        }
        await view.SaveAsync(Path("html"), "Diagrams", "html");
        await view.OpenHtmlAsync(await File.ReadAllTextAsync(Path("html")), "Diagrams");
        Check((await Carried()).SequenceEqual(one), "the saved report opens with its diagram");
        string notebook = ReportNotebook.Write(await view.NotebookSnapshotAsync("Diagrams"), "Diagrams", _ => throw new Exception("no result here has data"), "5.4.19-test");
        await view.OpenHtmlAsync("<p>Another report</p>", "Another");
        Check((await Carried()).Length == 0, "another report has none");
        await view.OpenNotebookAsync(ReportNotebookImport.Read(notebook, "Diagrams").Entries);
        Check((await Carried()).SequenceEqual(one), "the report's notebook opens with its diagram");
    }
}

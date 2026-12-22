using System.Text.Json.Nodes;
using StatsDirect.UI;

// What a diagram file and a workbook's diagram library must satisfy before StatsDirect accepts them.
internal static class ValidationChecks
{
    internal static int Run(string fixtures)
    {
        var runs = 0;
        void Expect(bool valid, Action check, string description)
        {
            try { check(); }
            catch (InvalidDataException) when (!valid) { runs++; return; }
            if (!valid) throw new Exception("Unexpected acceptance of " + description);
            runs++;
        }
        JsonObject Diagram(string file) => JsonNode.Parse(File.ReadAllText(Path.Combine(fixtures, "exchange", file))).AsObject();
        JsonObject Model(int n = 1)
        {
            var diagram = Diagram(n == 1 ? "windows-origin.json" : "mac-origin.json");
            var anchors = new JsonObject();
            foreach (var node in diagram["nodes"].AsArray().Where(node => node["link"] != null))
                anchors[node["id"].GetValue<string>()] = "_SDGM_" + (n * 100 + anchors.Count).ToString("x32");
            return new JsonObject { ["id"] = n.ToString("x32"), ["diagram"] = diagram, ["anchors"] = anchors };
        }
        JsonObject Library(int size = 1)
        {
            var models = new JsonArray();
            for (int n = 1; n <= size; n++) models.Add(Model(n));
            return new JsonObject { ["format"] = "StatsDirect-Workbook-DAG", ["version"] = 1, ["active"] = 1.ToString("x32"), ["models"] = models };
        }
        void TestDiagram(string description, Action<JsonObject> mutate, bool valid = false)
        {
            var d = Diagram("windows-origin.json");
            mutate(d);
            Expect(valid, () => GraphicalValidation.Diagram(d), description);
        }
        void TestLink(string description, Action<JsonNode> mutate, bool valid = false) =>
            TestDiagram(description, d => mutate(d["nodes"][0]["link"]), valid);
        void TestLibrary(string description, Action<JsonObject> mutate, bool valid = false)
        {
            var library = Library(2);
            mutate(library);
            Expect(valid, () => GraphicalValidation.Library(library), description);
        }

        foreach (string f in new[]{"windows-origin.json", "windows-return.json", "mac-origin.json", "mac-return.json"})
            Expect(true, () => GraphicalValidation.Diagram(Diagram(f)), f);
        Expect(true, () => GraphicalValidation.Library(Library(32)), "maximum number of models");
        Expect(false, () => GraphicalValidation.Library(Library(33)), "library overflow");
        Expect(false, () => GraphicalValidation.Library(Library(0)), "empty model list");
        Expect(false, () => GraphicalValidation.Diagram(null), "null diagram");
        TestLibrary("valid two-model workbook", l => l["active"] = 2.ToString("x32"), true);
        TestLibrary("extra property", l => l["extra"] = "ignored");
        TestLibrary("missing property", l => l.Remove("format"));
        TestLibrary("future version", l => l["version"] = 2);
        TestLibrary("active absent", l => l["active"] = 3.ToString("x32"));
        TestLibrary("model ID malformed", l => l["models"][1]["id"] = new string('X',32));
        TestLibrary("duplicate model ID", l => l["models"][1]["id"] = 1.ToString("x32"));
        TestLibrary("duplicate name across models", l => l["models"][1]["anchors"]["prior"] = l["models"][0]["anchors"]["A"].DeepClone());
        TestLibrary("duplicate name within model", l => l["models"][0]["anchors"]["B"] = l["models"][0]["anchors"]["A"].DeepClone());
        TestLibrary("unmeasured anchor", l => l["models"][1]["anchors"]["motivation"] = "_SDGM_" + new string('f',32));
        TestLibrary("foreign anchor", l => l["models"][0]["anchors"]["A"] = "=OtherFile!$A$1");
        TestLibrary("upper case anchor", l => l["models"][0]["anchors"]["A"] = "_SDGM_" + new string('B',32));
        TestLibrary("external link", l => l["models"][1]["anchors"].AsObject().Remove("prior"), true);
        TestLibrary("unlinked node with anchor", l => l["models"][0]["diagram"]["nodes"][0]["link"] = null);
        TestLibrary("inactive diagram invalid", l => l["models"][1]["diagram"]["groups"] = "true");
        TestDiagram("exact integral numbers", d => { d["version"] = JsonNode.Parse("1.0"); d["nodes"][1]["time"] = JsonNode.Parse("12.0"); }, true);
        TestDiagram("fractional position", d => d["nodes"][1]["x"] = -0.1M, true);
        TestDiagram("invalid version", d => d["version"] = "1");
        TestDiagram("missing nullable field", d => d["nodes"][1].AsObject().Remove("time"));
        TestDiagram("fractional sequence", d => d["nodes"][1]["time"] = 2.1);
        TestDiagram("exponent overflow", d => d["nodes"][0]["x"] = JsonNode.Parse("1e999"));
        TestDiagram("type confusion", d => d["nodes"][0]["y"] = true);
        TestDiagram("large position", d => d["nodes"][0]["x"] = -50001);
        TestDiagram("hidden linked node", d => d["nodes"][0]["hidden"] = true);
        TestDiagram("duplicate node", d => d["nodes"][1]["id"] = "A");
        TestDiagram("invalid node ID", d => d["nodes"][0]["id"] = "unrelated!");
        TestDiagram("node overflow", d => { while (d["nodes"].AsArray().Count < 81) d["nodes"].AsArray().Add(d["nodes"][0].DeepClone()); });
        TestDiagram("duplicate edge", d => d["edges"].AsArray().Add(new JsonArray("A","B")));
        TestDiagram("unknown endpoint", d => d["edges"].AsArray().Add(new JsonArray("A","Z")));
        TestDiagram("self-edge", d => d["edges"].AsArray().Add(new JsonArray("A","A")));
        TestDiagram("cycle", d => d["edges"].AsArray().Add(new JsonArray("D","B")));
        TestDiagram("unknown target", d => d["outcome"] = "Z");
        TestDiagram("target draft", d => d["outcome"] = d["exposure"].DeepClone(), true);
        TestDiagram("adjust for exposure", d => d["adjust"] = new JsonArray("B"));
        TestDiagram("duplicate adjustment", d => d["adjust"] = new JsonArray("A","A"));
        TestDiagram("surrogate split", d => d["title"] = "\uD800");
        TestDiagram("surrogate split in imported JSON", d => d["title"] = JsonNode.Parse("\"\\ud800\""));
        TestDiagram("empty name", d => d["nodes"][0]["label"] = "\uFEFF \n");
        TestDiagram("UTF-16 length boundary", d => d["title"] = new string('x',98)+"🔬", true);
        TestDiagram("UTF-16 length overflow", d => d["title"] = new string('x',99)+"🔬");
        TestDiagram("Unicode normalization collision", d => {
            d["nodes"][0]["link"]["sheet"] = "Étude";
            d["nodes"][1]["link"]["sheet"] = "E\u0301tude";
            d["nodes"][1]["link"]["column"] = "A";
        });
        TestLink("row 0 and no heading", l => { l["row"] = 0; l["heading"] = ""; }, true);
        TestLink("row 0 with heading", l => l["row"] = 0);
        TestLink("row overflow", l => l["row"] = 1048577);
        TestLink("non-integer row", l => l["row"] = 0.1);
        TestLink("max row and column", l => { l["row"] = 1048576; l["column"] = "XFD"; }, true);
        TestLink("column overflow", l => l["column"] = "XFE");
        TestLink("invalid heading", l => l["heading"] = "\u001F");
        TestLink("path not filename", l => l["workbook"] = "C:\\Personal\\Study.xlsx");
        TestLink("sheet missing", l => l["sheet"] = "");
        var raw = Library().ToJsonString();
        var duplicate = JsonNode.Parse(raw.Replace("\"version\":1", "\"version\":1,\"version\":1")).AsObject();
        Expect(false, () => GraphicalValidation.Library(duplicate), "duplicate keys");
        var reloaded = JsonNode.Parse(raw).AsObject();
        GraphicalValidation.Library(reloaded);
        if (raw != reloaded.ToJsonString()) throw new Exception("Changed raw diagram");
        if (GraphicalValidation.Integer(JsonNode.Parse("1.0"), 1) != 1) throw new Exception("Decimal integer");
        Console.WriteLine($"PASS {runs} diagram and embedded library validation checks. Inputs preserved.");
        return 0;
    }
}

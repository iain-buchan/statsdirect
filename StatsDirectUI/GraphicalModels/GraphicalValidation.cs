using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StatsDirect.UI;

// Validate the entire library before resolving workbook names. A diagram that
// isn't currently selected must be as safe to reopen as the active diagram.
internal static class GraphicalValidation
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static void Library(JsonObject library) => Validate(() =>
    {
        Fields(library, "format", "version", "active", "models");
        Require(Text(library["format"], 32) == "StatsDirect-Workbook-DAG" && Integer(library["version"], 1) == 1);
        var models = List(library["models"], 32);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in models)
        {
            var model = Fields(item, "id", "diagram", "anchors");
            string id = Text(model["id"], 32);
            Require(HexId(id) && ids.Add(id));
            var linked = CheckDiagram(model["diagram"]);
            var anchors = model["anchors"] as JsonObject ?? throw InvalidModel();
            Require(anchors.Count <= linked.Count);
            foreach (var pair in anchors)
            {
                // A missing anchor denotes an unconfirmed or external link.
                // Never accept a formula or cell address in place of a name.
                string name = Text(pair.Value, 38);
                Require(linked.Contains(pair.Key) && name.StartsWith("_SDGM_", StringComparison.Ordinal)
                    && HexId(name[6..]) && names.Add(name));
            }
        }
        Require(ids.Contains(Text(library["active"], 32)));
    });

    internal static void Diagram(JsonObject diagram) => Validate(() => CheckDiagram(diagram));

    private static HashSet<string> CheckDiagram(JsonNode value)
    {
        var diagram = Fields(value, "format", "version", "title", "nodes", "edges", "exposure", "outcome", "adjust", "groups");
        Require(Text(diagram["format"], 32) == "StatsDirect-DAG" && Integer(diagram["version"], 1) == 1);
        Text(diagram["title"], 100);
        Flag(diagram["groups"]);

        var graph = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var measured = new HashSet<string>(StringComparer.Ordinal);
        var linked = new HashSet<string>(StringComparer.Ordinal);
        var locations = new HashSet<(string book, string sheet, int row, string column)>();
        foreach (var item in List(diagram["nodes"], 80))
        {
            var node = Fields(item, "id", "label", "x", "y", "group", "time", "pin", "hidden", "link");
            string id = Text(node["id"], 50, true);
            Require(id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
                && graph.TryAdd(id, new HashSet<string>(StringComparer.Ordinal)));
            Text(node["label"], 160, true);
            Text(node["group"], 40);
            Require(Math.Abs(Number(node["x"])) <= 50000 && Math.Abs(Number(node["y"])) <= 50000);
            if (node["time"] != null) Integer(node["time"], 999);
            Flag(node["pin"]);
            if (!Flag(node["hidden"])) measured.Add(id);

            if (node["link"] == null) continue;
            Require(measured.Contains(id));
            var link = Fields(node["link"], "workbook", "sheet", "row", "column", "heading");
            string book = Text(link["workbook"], 512, true);
            string sheet = Text(link["sheet"], 100, true);
            string column = Text(link["column"], 3, true);
            int row = Integer(link["row"], 1048576);
            string heading = Text(link["heading"], 512);
            Require(!book.Contains('\\') && !book.Contains('/') && (row != 0 || heading.Length == 0));
            Require(column.All(c => c is >= 'A' and <= 'Z') && (column.Length < 3 || string.CompareOrdinal(column, "XFD") <= 0));
            Require(locations.Add((book.Normalize(), sheet.Normalize(), row, column)));
            linked.Add(id);
        }

        foreach (var item in List(diagram["edges"], 400))
        {
            var edge = List(item, 2);
            Require(edge.Count == 2);
            string from = Text(edge[0], 50), to = Text(edge[1], 50);
            Require(graph.TryGetValue(from, out var targets) && graph.ContainsKey(to) && targets.Add(to));
        }
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var complete = new HashSet<string>(StringComparer.Ordinal);
        void Visit(string id)
        {
            if (complete.Contains(id)) return;
            if (!visiting.Add(id)) throw new InvalidDataException("The graphical model contains a directed cycle.");
            foreach (string next in graph[id]) Visit(next);
            visiting.Remove(id);
            complete.Add(id);
        }
        foreach (string id in graph.Keys) Visit(id);

        // The editor also saves unfinished questions. Either endpoint can be
        // unset and the user can still be choosing two different variables.
        string exposure = Text(diagram["exposure"], 50), outcome = Text(diagram["outcome"], 50);
        Require((exposure.Length == 0 || measured.Contains(exposure)) && (outcome.Length == 0 || measured.Contains(outcome)));
        var adjusted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in List(diagram["adjust"], measured.Count))
        {
            string id = Text(item, 50);
            Require(id != exposure && id != outcome && measured.Contains(id) && adjusted.Add(id));
        }
        return linked;
    }

    private static JsonObject Fields(JsonNode node, params string[] keys)
    {
        var obj = node as JsonObject ?? throw InvalidModel();
        Require(obj.Count == keys.Length && obj.All(p => keys.Contains(p.Key, StringComparer.Ordinal)));
        return obj;
    }

    private static JsonArray List(JsonNode node, int max) =>
        node is JsonArray list && list.Count <= max ? list : throw InvalidModel();

    private static bool HexId(string id) => id.Length == 32 && id.All(char.IsAsciiHexDigitLower);

    private static string Text(JsonNode node, int max, bool required = false)
    {
        if (node is not JsonValue v || !v.TryGetValue<string>(out string s) || s == null) throw InvalidModel();
        Require(s.Length <= max && !s.Any(c => c < ' ' && c is not ('\t' or '\n' or '\r')));
        StrictUtf8.GetByteCount(s); // Reject isolated surrogate halves without changing text.
        if (required) Require(s.Any(c => c != '\uFEFF' && (!char.IsWhiteSpace(c) || c == '\u0085')));
        return s;
    }

    private static bool Flag(JsonNode node) =>
        node is JsonValue v && v.TryGetValue<bool>(out bool b) ? b : throw InvalidModel();

    private static double Number(JsonNode node)
    {
        if (node is not JsonValue v) throw InvalidModel();
        if (v.TryGetValue<double>(out double d)) return d;
        if (v.TryGetValue<int>(out int i)) return i;
        // A programmatically created JsonValue can hold another CLR numeric type.
        if (v.GetValueKind() == JsonValueKind.Number &&
            double.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
        throw InvalidModel();
    }

    internal static int Integer(JsonNode value, int max)
    {
        double n = Number(value);
        Require(n >= 0 && n <= max && double.IsInteger(n));
        return (int)n;
    }

    private static void Validate(Action check)
    {
        try { check(); }
        // JsonObject materializes its keys lazily. Duplicate keys and malformed
        // escapes can fail during enumeration even after JsonNode.Parse returned.
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or JsonException or FormatException or OverflowException)
        {
            throw InvalidModel();
        }
    }

    private static void Require(bool condition)
    {
        if (!condition) throw InvalidModel();
    }

    private static InvalidDataException InvalidModel() => new("Invalid or unsupported graphical model data.");
}

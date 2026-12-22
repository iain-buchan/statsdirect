using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SpreadsheetGear;

namespace StatsDirect.UI;

// One instance per open workbook. The XML part holds graph data; Excel defined
// names, not stale coordinates in that data, track structural worksheet edits.
internal sealed class GraphicalWorkbook
{
    private const string Format = "StatsDirect-Workbook-DAG";
    private const string Missing = "Missing column · ";
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly Regex CellReference = new(
        @"^=(?:'(?<sheet>(?:[^']|'')+)'|(?<plain>[\p{L}\p{M}\p{N}_\.]+))!\$(?<col>[A-Z]{1,3})\$(?<row>[1-9][0-9]{0,6})\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private JsonObject library;
    internal string Identity { get; } = Guid.NewGuid().ToString("N");
    internal bool HasModels => library != null;
    internal string ActiveId => library?["active"]?.GetValue<string>();

    internal bool Contains(string id) => HasModels && !string.IsNullOrEmpty(id) &&
        library["models"].AsArray().Any(model => Field(model, "id") == id);

    // The active diagram is a view preference. Include it on the next save
    // without making a clean workbook prompt for a save on close.
    internal void Activate(string id)
    {
        if (Contains(id)) library["active"] = id;
    }
    private static string Unique() => Guid.NewGuid().ToString("N");

    internal static GraphicalWorkbook Open(Stream stream)
    {
        try
        {
            var json = GraphicalPackage.Read(stream);
            if (json == null) return new();
            var root = JsonNode.Parse(json).AsObject();
            GraphicalValidation.Library(root);
            return new GraphicalWorkbook { library = root };
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or ArgumentException or InvalidOperationException)
        {
            throw new IOException("The graphical models in this workbook are incomplete or unsupported. The original workbook has been kept unchanged.", ex);
        }
    }

    // Do not evaluate a name as a formula or use a fallback address. Only
    // workbook-scoped, absolute, single-cell references within this book qualify.
    private static bool Position(IWorkbook book, string anchor, bool letters, out IWorksheet sheet,
        out int row, out string column)
    {
        sheet = null; row = 0; column = "";
        var name = book.Names[anchor];
        if (name == null || name.Visible || !string.Equals(name.Name, anchor, StringComparison.Ordinal)) return false;
        string formula = name.RefersTo;
        if (string.IsNullOrEmpty(formula) || formula.Length > 256) return false;
        var match = CellReference.Match(formula);
        if (!match.Success) return false;
        string tab = match.Groups["sheet"].Success ? match.Groups["sheet"].Value.Replace("''", "'") : match.Groups["plain"].Value;
        sheet = book.Worksheets.Cast<IWorksheet>().FirstOrDefault(s => s.Name == tab && s.Visible == SheetVisibility.Visible);
        if (sheet == null) return false;
        column = match.Groups["col"].Value;
        row = int.Parse(match.Groups["row"].Value, CultureInfo.InvariantCulture);
        int col = 0;
        foreach (var ch in column) col = col * 26 + ch - 'A' + 1;
        if (col > sheet.Cells.ColumnCount || row > sheet.Cells.RowCount) return false;
        var cell = sheet.Cells[row - 1, col - 1];
        if (cell.EntireColumn.Hidden || cell.EntireColumn.ColumnWidth <= 0) return false;
        if (letters) { row = 0; return true; }
        return !cell.EntireRow.Hidden && cell.EntireRow.RowHeight > 0 && !cell.HasFormula && !cell.HasArray && !cell.MergeCells;
    }

    private static IEnumerable<JsonObject> Nodes(JsonObject item) =>
        item["diagram"]["nodes"].AsArray().Select(n => n.AsObject());

    private static string Field(JsonNode o, string k) => o[k].GetValue<string>();
    private static int Row(JsonNode link) => GraphicalValidation.Integer(link["row"], 1048576);
    private static string Location(JsonNode l) => string.Join("\0", Field(l,"workbook").Normalize(), Field(l,"sheet").Normalize(), Row(l), Field(l,"column"));

    // This is a projection, so a broken reference cannot gradually overwrite
    // its original heading, become a different column or invalidate other links.
    private static string[] Resolve(IWorkbook book, string filename, JsonObject item)
    {
        var verified = new List<string>();
        var unverified = new List<JsonObject>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        var anchors = item["anchors"].AsObject();
        foreach (var node in Nodes(item))
        {
            if (node["link"] is not JsonObject link) continue;
            var id = Field(node, "id");
            var name = anchors[id]?.GetValue<string>();
            if (name != null && Position(book, name, Row(link) == 0, out var sheet, out int row, out var col))
            {
                var next = link.DeepClone().AsObject();
                next["workbook"] = filename; next["sheet"] = sheet.Name;
                next["row"] = row; next["column"] = col;
                if (used.Add(Location(next)))
                {
                    node["link"] = next;
                    verified.Add(id);
                    continue;
                }
            }
            unverified.Add(node);
        }
        foreach (var node in unverified)
        {
            var link = node["link"];
            var id = Field(node, "id");
            if (anchors[id] != null && !Field(link, "workbook").StartsWith(Missing, StringComparison.Ordinal))
                link["workbook"] = Missing + filename;
            if (!used.Add(Location(link)))
            {
                link["workbook"] = Missing + id + " · " + filename;
                if (!used.Add(Location(link))) throw new InvalidDataException("Review duplicate workbook links before saving.");
            }
        }
        return verified.ToArray();
    }

    internal JsonObject Preview(IWorkbook book, string filename)
    {
        if (!HasModels) return new JsonObject { ["active"] = "", ["models"] = new JsonArray() };
        var view = library.DeepClone().AsObject();
        foreach (JsonObject item in view["models"].AsArray())
        {
            item["verified"] = JsonSerializer.SerializeToNode(Resolve(book, filename, item));
            item.Remove("anchors");
        }
        return view;
    }

    internal void Write(Stream stream, IWorkbook book, string filename)
    {
        if (!HasModels) return;
        var document = library.DeepClone().AsObject();
        foreach (JsonObject item in document["models"].AsArray()) Resolve(book, filename, item);
        GraphicalValidation.Library(document);
        var json = document.ToJsonString(Json);
        GraphicalPackage.Write(stream, json);
        if (!string.Equals(GraphicalPackage.Read(stream), json, StringComparison.Ordinal))
            throw new IOException("The saved graphical models could not be verified.");
    }

    // A new anchor can only refer to a heading that the native reader actually
    // returned in this workbook revision. Reuse existing names on label edits.
    internal void Store(IWorkbook book, string filename, string id, string data, HashSet<string> verified,
        HashSet<(string sheet, int row, string col)> read)
    {
        var diagram = JsonNode.Parse(data, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false })?.AsObject();
        GraphicalValidation.Diagram(diagram);
        var next = library?.DeepClone().AsObject() ?? new JsonObject {
            ["format"] = Format, ["version"] = 1, ["models"] = new JsonArray()
        };
        var models = next["models"].AsArray();
        var old = models.OfType<JsonObject>().FirstOrDefault(m => Field(m, "id") == id);
        if (id != "" && old == null) throw new ArgumentException("This diagram is no longer in this workbook. Refresh and try again.");
        if (old == null && models.Count >= 32) throw new ArgumentException("A workbook can hold up to 32 graphical models.");
        if (old == null) id = Unique();
        var anchors = new JsonObject();
        var item = new JsonObject { ["id"] = id, ["diagram"] = diagram, ["anchors"] = anchors };
        var previousView = old?.DeepClone().AsObject();
        if (previousView != null) Resolve(book, filename, previousView);
        var create = new Dictionary<string, (string formula, bool letters)>();
        foreach (var node in Nodes(item))
        {
            if (node["link"] is not JsonObject link) continue;
            string variable = Field(node, "id");
            var previous = previousView == null ? null : Nodes(previousView).FirstOrDefault(n => Field(n,"id") == variable);
            var saved = old == null ? null : Nodes(old).FirstOrDefault(n => Field(n,"id") == variable);
            if (old?["anchors"]?[variable] is JsonNode prior &&
                (JsonNode.DeepEquals(previous?["link"], link) ||
                 (!verified.Contains(variable) && JsonNode.DeepEquals(saved?["link"], link))))
            {
                anchors[variable] = prior.DeepClone();
                continue;
            }
            if (!verified.Contains(variable)) continue;
            string sheet = Field(link, "sheet"), column = Field(link, "column");
            int row = Row(link);
            var choices = read.Where(h=>h.row == row && h.col == column && h.sheet.Normalize() == sheet.Normalize()).ToArray();
            if (choices.Length != 1 || !filename.Normalize().Equals(Field(link,"workbook").Normalize(), StringComparison.Ordinal))
                throw new ArgumentException("Read and confirm the column headings again before saving this diagram.");
            sheet = choices[0].sheet;
            string name = "_SDGM_" + Unique();
            anchors[variable] = name;
            create.Add(name, ("='" + sheet.Replace("'", "''") + "'!$" + column + "$" + Math.Max(1, row).ToString(CultureInfo.InvariantCulture), row == 0));
        }
        if (old == null) models.Add(item);
        else models[models.IndexOf(old)] = item;
        next["active"] = id;
        GraphicalValidation.Library(next);
        if (Encoding.UTF8.GetByteCount(next.ToJsonString(Json)) > 4 * 1024 * 1024)
            throw new ArgumentException("The graphical models in a workbook can occupy up to 4 MB.");
        var added = new List<IName>();
        try
        {
            foreach (var entry in create)
            {
                if (book.Names[entry.Key] != null) throw new InvalidOperationException();
                var anchor = book.Names.Add(entry.Key, entry.Value.formula);
                added.Add(anchor);
                anchor.Visible = false;
                if (!Position(book, entry.Key, entry.Value.letters, out _, out _, out _))
                    throw new ArgumentException("The worksheet could not keep that column link.");
            }
            library = next;
        }
        catch
        {
            foreach (var anchor in added) anchor.Delete();
            throw;
        }
        // Only remove an obsolete hidden name owned by this exact old model.
        if (old != null)
        {
            var kept = anchors.Select(kv => kv.Value.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
            foreach (var entry in old["anchors"].AsObject())
            {
                var name = entry.Value.GetValue<string>();
                if (!kept.Contains(name) && book.Names[name] is { Visible:false } former && former.Name == name)
                    former.Delete();
            }
        }
    }
}

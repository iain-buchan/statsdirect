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
    private const string Missing = "Missing column · ";
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly Regex CellReference = new(
        @"^=(?:'(?<sheet>(?:[^']|'')+)'|(?<plain>[\p{L}\p{M}\p{N}_\.]+))!\$(?<col>[A-Z]{1,3})\$(?<row>[1-9][0-9]{0,6})\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private JsonObject library;
    internal string Identity { get; } = Guid.NewGuid().ToString("N");
    // The names that the workbook has had while the Graphical Model Designer worked with it. A diagram that was drawn before the
    // workbook was first saved, or saved under another name, is linked to the earlier one.
    private readonly HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
    internal void Named(string name) => names.Add(name.Normalize());
    internal bool WasNamed(string name) => names.Contains(name.Normalize());
    internal bool HasModels => library != null;
    internal string ActiveId => library?["active"]?.GetValue<string>();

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
}

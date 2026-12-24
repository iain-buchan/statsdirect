using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace StatsDirect.UI;

/// <summary>
/// The report item of a diagram: its picture, what the editor's Total effect tab states, and the variables with their worksheet
/// columns. The editor's page sends the picture and the words. Nothing from it reaches a report unchecked or unescaped.
/// It is a picture with notes, not an analysis: the item has no operation and no run record.
/// </summary>
internal static class GraphicalReport
{
    internal const string Title = "Graphical model";
    /// <summary>The attribute in which a picture carries its diagram. The report editor and the Mac version use the same name (diagram.mjs).</summary>
    internal const string DiagramAttribute = "data-statsdirect-diagram";
    internal const int HelpContext = 1407;   // graphics/graphical_models.htm
    private const int PictureLimit = 4 * 1024 * 1024;
    private const string NotAPicture = "The diagram did not produce a picture that a report can take.";
    private const string Malformed = "The diagram's details could not be read. Refresh the diagram and try again.";
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    // What the editor draws with. Anything else is not a picture of ours.
    private static readonly HashSet<string> Elements = new(StringComparer.Ordinal) { "svg", "title", "defs", "marker", "g", "rect", "path", "text" };
    private static readonly HashSet<string> Attributes = new(StringComparer.Ordinal)
    {
        "viewBox", "width", "height", "x", "y", "rx", "d", "id", "class", "fill", "fill-opacity", "stroke", "stroke-width", "stroke-dasharray",
        "transform", "marker-end", "markerWidth", "markerHeight", "markerUnits", "refX", "refY", "orient",
        "text-anchor", "font-size", "font-family", "font-weight"
    };
    private static readonly HashSet<string> Roles = new(StringComparer.Ordinal) { "Exposure", "Outcome", "Unmeasured", "Adjusted", "Measured" };
    private static readonly Regex Marker = new(@"^url\(#[A-Za-z][\w-]{0,40}\)$", RegexOptions.CultureInvariant);
    private static readonly Regex Box = new(@"^0 0 (\d{1,6}(?:\.\d{1,6})?) (\d{1,6}(?:\.\d{1,6})?)$", RegexOptions.CultureInvariant);

    /// <summary>
    /// A diagram as a picture carries it, so that it can be opened again from the report: what a diagram file holds, checked, on
    /// one line of plain ASCII. The characters that the report's sanitizers act on are written as JSON escapes, so that no name in
    /// a diagram can cost the picture its diagram.
    /// </summary>
    internal static string Carried(string diagram)
    {
        try
        {
            var model = JsonNode.Parse(diagram) as JsonObject ?? throw new InvalidDataException(Malformed);
            GraphicalValidation.Diagram(model);
            return model.ToJsonString().Replace("(", "\\u0028", StringComparison.Ordinal);
        }
        // Not JSON, a property given twice, or not a diagram
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidDataException) { throw new InvalidDataException(Malformed); }
    }

    /// <summary>
    /// The picture as the report takes it: only the editor's own drawing elements, sized, with its corner at 0 0, and the diagram
    /// that it carries (<see cref="Carried"/>).
    /// </summary>
    internal static string Picture(string svg, string carried = null)
    {
        if (string.IsNullOrWhiteSpace(svg) || Encoding.UTF8.GetByteCount(svg) > PictureLimit) throw new InvalidDataException(NotAPicture);
        XElement image;
        try
        {
            // No document type and nothing fetched: the picture is one tree of elements and no more.
            using var reader = XmlReader.Create(new StringReader(svg), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            image = XElement.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (Exception ex) when (ex is XmlException or InvalidOperationException) { throw new InvalidDataException(NotAPicture); }
        if (image.Name != Svg + "svg" || image.DescendantNodes().Any(node => node is not (XElement or XText) || node is XCData))
            throw new InvalidDataException(NotAPicture);
        foreach (var element in image.DescendantsAndSelf())
        {
            if (element.Name.Namespace != Svg || !Elements.Contains(element.Name.LocalName)) throw new InvalidDataException(NotAPicture);
            foreach (var attribute in element.Attributes().ToArray())
            {
                if (attribute.IsNamespaceDeclaration)
                {
                    if (attribute.Value != Svg.NamespaceName) throw new InvalidDataException(NotAPicture);
                    continue;
                }
                string name = attribute.Name.LocalName, value = attribute.Value;
                if (attribute.Name.Namespace != XNamespace.None || !Attributes.Contains(name)) throw new InvalidDataException(NotAPicture);
                bool reference = value.Contains("url(", StringComparison.OrdinalIgnoreCase) || value.Contains(':');
                if (reference && !(name == "marker-end" && Marker.IsMatch(value))) throw new InvalidDataException(NotAPicture);
                // A class from the editor's page means nothing in a report, which has styles of its own.
                if (name == "class") attribute.Remove();
            }
        }
        var box = Box.Match((string)image.Attribute("viewBox") ?? "");
        if (!box.Success || (string)image.Attribute("width") != box.Groups[1].Value || (string)image.Attribute("height") != box.Groups[2].Value ||
            double.Parse(box.Groups[1].Value, CultureInfo.InvariantCulture) < 1 || double.Parse(box.Groups[2].Value, CultureInfo.InvariantCulture) < 1)
            throw new InvalidDataException(NotAPicture);
        if (carried != null) image.SetAttributeValue(DiagramAttribute, carried);
        return image.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>The item's HTML, from the page's "report" message.</summary>
    internal static string Html(JsonElement item)
    {
        try { return Build(item); }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            // A property that is missing or of another kind
            throw new InvalidDataException(Malformed);
        }
    }

    private static string Words(JsonElement value, int limit = 1200)
    {
        string text = value.ValueKind == JsonValueKind.String ? value.GetString() : throw new InvalidDataException(Malformed);
        if (text.Length > limit) throw new InvalidDataException(Malformed);
        return WebUtility.HtmlEncode(text);
    }

    private static string[] List(JsonElement value, int most)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > most) throw new InvalidDataException(Malformed);
        return value.EnumerateArray().Select(entry => Words(entry)).ToArray();
    }

    private static string Build(JsonElement item)
    {
        var html = new StringBuilder("<h2>" + Title + "</h2>");
        // The editor's own words for a diagram that was given no name are not a name: such a diagram goes in under the heading alone.
        string name = Words(item.GetProperty("title"), 100);
        if (name != "Untitled diagram") html.Append("<p><strong>").Append(name).Append("</strong></p>");
        html.Append(Picture(item.GetProperty("svg").GetString(), Carried(item.GetProperty("diagram").GetString())));

        string exposure = Words(item.GetProperty("exposure")), outcome = Words(item.GetProperty("outcome"));
        if (exposure.Length > 0 && outcome.Length > 0)
            html.Append("<p>Exposure: <strong>").Append(exposure).Append("</strong><br>Outcome: <strong>").Append(outcome).Append("</strong></p>");

        var sets = item.GetProperty("sets");
        if (sets.ValueKind != JsonValueKind.Array || sets.GetArrayLength() > 12) throw new InvalidDataException(Malformed);
        if (sets.GetArrayLength() > 0)
        {
            html.Append("<p>Minimal adjustment sets for the total effect:");
            foreach (var set in sets.EnumerateArray())
            {
                string[] names = List(set, 80);
                html.Append("<br>").Append(names.Length == 0 ? "No adjustment needed" : string.Join(" + ", names));
            }
            html.Append("</p>");
        }

        var own = item.GetProperty("own");
        if (own.ValueKind == JsonValueKind.Object)
        {
            string[] names = List(own.GetProperty("names"), 80);
            if (names.Length == 0) throw new InvalidDataException(Malformed);
            html.Append("<p>Adjusted for in this diagram: <strong>").Append(string.Join(" + ", names)).Append("</strong><br>")
                .Append(Words(own.GetProperty("title"), 100)).Append(". ").Append(Words(own.GetProperty("why"))).Append("</p>");
        }
        else if (own.ValueKind != JsonValueKind.Null) throw new InvalidDataException(Malformed);

        string[] unmeasured = List(item.GetProperty("unmeasured"), 80);
        if (unmeasured.Length > 0) html.Append("<p>Unmeasured variables: ").Append(string.Join(", ", unmeasured)).Append("</p>");
        foreach (string note in List(item.GetProperty("notes"), 8))
            if (note.Length > 0) html.Append("<p>").Append(note).Append("</p>");

        var variables = item.GetProperty("variables");
        if (variables.ValueKind != JsonValueKind.Array || variables.GetArrayLength() is 0 or > 80) throw new InvalidDataException(Malformed);
        var rows = variables.EnumerateArray().Select(variable => (
            Name: Words(variable.GetProperty("name")), Role: variable.GetProperty("role").GetString(),
            Column: Words(variable.GetProperty("column"), 200), Heading: Words(variable.GetProperty("heading"), 600),
            Workbook: Words(variable.GetProperty("workbook"), 600), Review: variable.GetProperty("review").GetBoolean())).ToArray();
        if (rows.Any(row => row.Name.Length == 0 || !Roles.Contains(row.Role) || (row.Column.Length == 0) != (row.Workbook.Length == 0)))
            throw new InvalidDataException(Malformed);
        string[] workbooks = rows.Where(row => row.Column.Length > 0).Select(row => row.Workbook).Distinct(StringComparer.Ordinal).ToArray();
        html.Append("<table><tr><th>Variable</th><th>Role</th>");
        if (workbooks.Length > 0) html.Append("<th>Worksheet column</th><th>Column heading</th>");
        html.Append("</tr>");
        foreach (var row in rows)
        {
            html.Append("<tr><td>").Append(row.Name).Append("</td><td>").Append(row.Role).Append("</td>");
            if (workbooks.Length > 0)
            {
                string column = row.Column.Length == 0 ? "Not linked"
                    : (workbooks.Length > 1 ? row.Workbook + " · " : "") + row.Column + (row.Review ? " (link to review)" : "");
                html.Append("<td>").Append(column).Append("</td><td>").Append(row.Heading).Append("</td>");
            }
            html.Append("</tr>");
        }
        html.Append("</table>");
        if (workbooks.Length == 1) html.Append("<p>The worksheet columns are in ").Append(workbooks[0]).Append(".</p>");
        return html.ToString();
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace StatsDirect.UI;

// The worksheet writer rebuilds the XLSX package. Read this part before opening
// the grid and put it back in the staged workbook before DocumentWrite commits it.
internal static class GraphicalPackage
{
    private const string Part = "customXml/statsdirect-graphical-models.xml";
    private const string Relationships = "xl/_rels/workbook.xml.rels";
    private const string ContentTypes = "[Content_Types].xml";
    private const string CustomXml = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXml";
    private const string XmlType = "application/xml";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace T = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XName Models = XName.Get("models", "urn:statsdirect:graphical-models:1");
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private const int JsonLimit = 4 * 1024 * 1024;
    private const int Base64Limit = (JsonLimit + 2) / 3 * 4;
    private const int ManifestLimit = 4 * 1024 * 1024;

    private static InvalidDataException Invalid() =>
        new("The workbook has invalid or incomplete graphical model data.");

    internal static string Read(Stream stream)
    {
        stream.Position = 0;
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var part = ModelPart(zip);
            string path = part?.FullName ?? Part;
            var relationships = Entry(zip, Relationships);
            var link = relationships == null ? null : FindLink(zip, Manifest(relationships, R + "Relationships"), path);
            if (part == null && link == null) return null;
            if (part == null || link == null) throw Invalid();
            var types = Manifest(Entry(zip, ContentTypes), T + "Types");
            if (!IsXml(Override(types, path) ?? XmlDefault(types))) throw Invalid();

            using var reader = Reader(part, Base64Limit + 4096);
            if (reader.MoveToContent() != XmlNodeType.Element ||
                reader.LocalName != Models.LocalName || reader.NamespaceURI != Models.NamespaceName)
                throw Invalid();
            string encoded = reader.ReadElementContentAsString();
            if (reader.MoveToContent() != XmlNodeType.None || encoded.Length > Base64Limit) throw Invalid();
            return Validate(Convert.FromBase64String(encoded));
        }
        catch (Exception ex) when (ex is XmlException or FormatException or DecoderFallbackException or JsonException)
        {
            throw Invalid();
        }
        finally { stream.Position = 0; }
    }

    // Only called on the temporary, readable and writable output of the
    // spreadsheet writer. Keep every other relationship and custom XML part.
    internal static void Write(Stream stream, string json)
    {
        stream.Position = 0;
        try
        {
            byte[] bytes = null;
            if (json != null)
            {
                if (json.Length > JsonLimit) throw Invalid();
                bytes = Utf8.GetBytes(json);
                Validate(bytes);
            }
            using var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true);
            var part = ModelPart(zip);
            string path = part?.FullName ?? Part;
            var relationships = Manifest(Entry(zip, Relationships), R + "Relationships");
            var types = Manifest(Entry(zip, ContentTypes), T + "Types");
            var link = FindLink(zip, relationships, path);
            var declaration = Override(types, path);
            if ((part == null) != (link == null)) throw Invalid();
            if (bytes == null)
            {
                if (path != Part) Entry(zip, "customXml/_rels/" + path["customXml/".Length..] + ".rels")?.Delete();
                part?.Delete();
                if (link != null) { link.Remove(); Replace(zip, Relationships, relationships); }
                if (declaration != null) { declaration.Remove(); Replace(zip, ContentTypes, types); }
                return;
            }

            if (link == null)
            {
                string id = "rIdStatsDirectModels";
                var used = relationships.Elements().Select(e => (string)e.Attribute("Id")).ToHashSet();
                for (int i = 2; used.Contains(id); i++) id = "rIdStatsDirectModels" + i;
                relationships.Add(new XElement(R + "Relationship", new XAttribute("Id", id),
                    new XAttribute("Type", CustomXml), new XAttribute("Target", "../" + path)));
                Replace(zip, Relationships, relationships);
            }
            if (!IsXml(declaration ?? XmlDefault(types)))
            {
                declaration?.Remove();
                types.Add(new XElement(T + "Override", new XAttribute("PartName", "/" + path),
                    new XAttribute("ContentType", XmlType)));
                Replace(zip, ContentTypes, types);
            }
            Replace(zip, path, new XElement(Models, Convert.ToBase64String(bytes)));
        }
        catch (Exception ex) when (ex is XmlException or FormatException or EncoderFallbackException or JsonException)
        {
            throw Invalid();
        }
        finally { stream.Position = 0; }
    }

    private static string Validate(byte[] bytes)
    {
        if (bytes.Length > JsonLimit) throw new InvalidDataException("Graphical models cannot exceed 4 MB per workbook.");
        string json = Utf8.GetString(bytes);
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
        if (doc.RootElement.ValueKind != JsonValueKind.Object) throw Invalid();
        return json;
    }

    // Excel replaces the author-supplied part name with customXml/itemN.xml.
    // Inspect only the XML root in those ZIP entries. An unrelated custom part
    // may contain arbitrarily large data, so don't load its body into memory.
    private static bool OfficeItem(string path)
    {
        const string prefix = "customXml/item";
        return path != null && path.Length > prefix.Length + 4 &&
            path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
            !path.AsSpan(prefix.Length, path.Length - prefix.Length - 4).ContainsAnyExceptInRange('0', '9');
    }

    private static ZipArchiveEntry ModelPart(ZipArchive zip)
    {
        var result = Entry(zip, Part);
        foreach (var entry in zip.Entries)
        {
            string path = entry.FullName;
            if (!OfficeItem(path)) continue;
            using var probe = XmlReader.Create(entry.Open(), Settings(Base64Limit + 4096));
            if (probe.MoveToContent() != XmlNodeType.Element || probe.NamespaceURI != Models.NamespaceName) continue;
            if (result != null || probe.LocalName != Models.LocalName ||
                !path.StartsWith("customXml/item", StringComparison.Ordinal) ||
                !path.EndsWith(".xml", StringComparison.Ordinal)) throw Invalid();
            result = Entry(zip, path);
        }
        return result;
    }

    // Only resolve exact ZIP entries. Never open a location supplied by a relationship.
    private static ZipArchiveEntry Entry(ZipArchive zip, string name)
    {
        ZipArchiveEntry result = null;
        foreach (var entry in zip.Entries)
        {
            string path = entry.FullName;
            if (!Candidate(path, name)) continue;
            if (result != null || path != name) throw Invalid();
            result = entry;
        }
        return result;
    }

    // Detect aliases only so we can reject them. Only exact, canonical names
    // are used when reading or updating the ZIP.
    private static bool Candidate(string path, string name)
    {
        if (string.IsNullOrEmpty(path)) return false;
        if (path.Contains('%')) path = Uri.UnescapeDataString(path);
        int suffix = path.AsSpan().IndexOfAny('?', '#');
        if (suffix >= 0) path = path[..suffix];
        path = path.Replace('\\', '/');
        if (path.TrimStart('/').Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
        if (!path.Contains("./") && !path.Contains("//")) return false;
        var parts = new List<string>();
        foreach (string segment in path.Split('/'))
        {
            if (segment is "" or ".") continue;
            if (segment != "..") parts.Add(segment);
            else if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
        }
        return string.Join("/", parts).Equals(name, StringComparison.OrdinalIgnoreCase);
    }

    private static XElement FindLink(ZipArchive zip, XElement relationships, string path)
    {
        XElement result = null;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rel in relationships.Elements(R + "Relationship"))
        {
            string id = (string)rel.Attribute("Id");
            if (string.IsNullOrWhiteSpace(id) || !ids.Add(id)) throw Invalid();
            string target = (string)rel.Attribute("Target");
            // A bare "customXml/..." target is relative to xl/workbook.xml.
            // It cannot refer to a package-root Office item.
            if (target?.StartsWith("customXml/", StringComparison.Ordinal) == true && OfficeItem(target)) continue;
            if (path != Part && Candidate(target, Part)) throw Invalid();
            if (!Candidate(target, path))
            {
                if ((string)rel.Attribute("Type") == CustomXml && target != null &&
                    (string)rel.Attribute("TargetMode") is null or "Internal")
                {
                    string other = target.StartsWith("../", StringComparison.Ordinal) ? target[3..]
                        : target.StartsWith('/') ? target[1..] : null;
                    if (OfficeItem(other) && zip.GetEntry(other) == null) throw Invalid();
                }
                continue;
            }
            if (result != null || (target != "../" + path && target != "/" + path) ||
                (string)rel.Attribute("Type") != CustomXml || (string)rel.Attribute("TargetMode") is not (null or "Internal"))
                throw Invalid();
            result = rel;
        }
        return result;
    }

    private static XElement Override(XElement types, string path)
    {
        var matches = types.Elements(T + "Override").Where(e => Candidate((string)e.Attribute("PartName"), path)).Take(2).ToArray();
        if (matches.Length == 0) return null;
        if (matches.Length > 1 || (string)matches[0].Attribute("PartName") != "/" + path) throw Invalid();
        return matches[0];
    }

    private static XElement XmlDefault(XElement types)
    {
        var matches = types.Elements(T + "Default").Where(e =>
            string.Equals((string)e.Attribute("Extension"), "xml", StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (matches.Length > 1) throw Invalid();
        return matches.FirstOrDefault();
    }

    private static bool IsXml(XElement declaration) => (string)declaration?.Attribute("ContentType") == XmlType;

    private static XmlReader Reader(ZipArchiveEntry entry, int limit)
    {
        if (entry == null || entry.Length > limit) throw Invalid();
        return XmlReader.Create(entry.Open(), Settings(limit));
    }

    private static XmlReaderSettings Settings(int limit) => new()
    {
        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = limit, CloseInput = true
    };

    private static XElement Manifest(ZipArchiveEntry entry, XName root)
    {
        using var reader = Reader(entry, ManifestLimit);
        var xml = XElement.Load(reader, LoadOptions.PreserveWhitespace);
        if (xml.Name != root) throw Invalid();
        return xml;
    }

    private static void Replace(ZipArchive zip, string path, XElement xml)
    {
        zip.GetEntry(path)?.Delete();
        using var output = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
        using var writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = Utf8 });
        xml.Save(writer);
    }
}

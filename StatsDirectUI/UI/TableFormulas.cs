using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace StatsDirect.UI;

// The worksheet component knows no Excel tables. A formula that names one, such as Table1[[#This Row],[Value]]*2, opened as #REF!: its cells
// could not be analysed, and a save wrote #REF! into the file. Here such formulas are read as ordinary references, the way Excel's own
// Convert to Range writes them, in a copy of the package. The file itself stays as it is. A reference without an ordinary form, such as one
// to a table of another workbook, gives way to the value that Excel saved.
// The component also refuses a workbook without styles as corrupt. The format allows one, and simple programs write it: the copy has plain styles.
internal static class TableFormulas
{
    internal sealed record Table(string Sheet, int Top, int Left, int Bottom, int Headers, int Totals, string[] Columns);

    private static readonly XmlReaderSettings Reading = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };

    /// <summary>The package with its table formulas as ordinary references, and with styles; null when it needs neither, or cannot be read here.</summary>
    internal static MemoryStream Read(Stream package)
    {
        try
        {
            package.Position = 0;
            return package.ReadByte() == 'P' && package.ReadByte() == 'K' ? Turned(package) : null;
        }
        // The worksheet component says what is wrong with a file that is damaged
        catch (Exception e) when (e is InvalidDataException or XmlException or IOException or FormatException or ArgumentException
            or InvalidOperationException or NotSupportedException or OverflowException) { return null; }
        finally { package.Position = 0; }
    }

    private static MemoryStream Turned(Stream package)
    {
        var changed = new Dictionary<string, byte[]>();
        using (var zip = new ZipArchive(package, ZipArchiveMode.Read, true))
        {
            var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in zip.Entries) entries.TryAdd(entry.FullName, entry);
            string main = Related(entries, "", "/officeDocument").Select(related => related.Part).FirstOrDefault();
            if (main == null || !entries.TryGetValue(main, out var bookEntry)) return null;
            var book = Load(bookEntry);
            var parts = Related(entries, main, "/worksheet").ToDictionary(related => related.Id, related => related.Part);
            var sheets = book.Descendants().Where(e => e.Name.LocalName == "sheet" && e.Parent.Name.LocalName == "sheets")
                .Select(e => (Name: (string)e.Attribute("name"), Id: e.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.NamespaceName != "")?.Value))
                .Where(sheet => sheet.Name != null && sheet.Id != null && parts.ContainsKey(sheet.Id) && entries.ContainsKey(parts[sheet.Id]))
                .Select(sheet => (sheet.Name, Part: parts[sheet.Id])).ToList();
            var tables = new Dictionary<string, Table>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, part) in sheets)
                foreach (var related in Related(entries, part, "/table"))
                    if (entries.TryGetValue(related.Part, out var tableEntry)) Add(tables, Load(tableEntry).Root, name);
            if (!Related(entries, main, "/styles").Any()) AddStyles(entries, main, changed);

            foreach (var (name, part) in tables.Count == 0 ? [] : sheets)
                if (Sheet(entries[part], name, tables) is { } sheet) changed[entries[part].FullName] = sheet;
            bool names = false;
            foreach (var name in book.Descendants().Where(e => e.Name.LocalName == "definedName").ToList())
                if (Turn(name.Value, null, 0, tables) is { } turned && turned != name.Value) { name.Value = turned; names = true; }
            if (names) changed[bookEntry.FullName] = Bytes(book);
        }
        if (changed.Count == 0) return null;

        var copy = new MemoryStream();
        package.Position = 0;
        package.CopyTo(copy);
        using (var zip = new ZipArchive(copy, ZipArchiveMode.Update, true))
            foreach (var (name, bytes) in changed)
            {
                using var part = (zip.GetEntry(name) ?? zip.CreateEntry(name)).Open();
                part.SetLength(0);
                part.Write(bytes);
            }
        copy.Position = 0;
        return copy;
    }

    private static XDocument Load(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, Reading);
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static byte[] Bytes(XDocument document)
    {
        using var written = new MemoryStream();
        document.Save(written, SaveOptions.DisableFormatting);
        return written.ToArray();
    }

    private static void AddStyles(Dictionary<string, ZipArchiveEntry> entries, string main, Dictionary<string, byte[]> changed)
    {
        int slash = main.LastIndexOf('/') + 1;
        string part = main[..slash] + "styles.xml";
        if (entries.ContainsKey(part) || !entries.TryGetValue("[Content_Types].xml", out var typesEntry)
            || !entries.TryGetValue(main[..slash] + "_rels/" + main[slash..] + ".rels", out var relatedEntry)) return;
        XDocument types = Load(typesEntry), related = Load(relatedEntry);
        types.Root.Add(new XElement(types.Root.Name.Namespace + "Override", new XAttribute("PartName", "/" + part),
            new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml")));
        related.Root.Add(new XElement(related.Root.Name.Namespace + "Relationship", new XAttribute("Id", "StatsDirectStyles"),
            new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"), new XAttribute("Target", "/" + part)));
        (changed[typesEntry.FullName], changed[relatedEntry.FullName]) = (Bytes(types), Bytes(related));
        changed[part] = Encoding.UTF8.GetBytes("<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
            + "<fonts count=\"1\"><font><sz val=\"11\"/><name val=\"Calibri\"/><family val=\"2\"/></font></fonts>"
            + "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>"
            + "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>"
            + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
            + "<cellXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/></cellXfs>"
            + "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>");
    }

    private static IEnumerable<(string Id, string Part)> Related(Dictionary<string, ZipArchiveEntry> entries, string part, string type)
    {
        int slash = part.LastIndexOf('/') + 1;
        if (!entries.TryGetValue(part[..slash] + "_rels/" + part[slash..] + ".rels", out var entry)) yield break;
        foreach (var related in Load(entry).Root.Elements())
            if (((string)related.Attribute("Type"))?.EndsWith(type, StringComparison.Ordinal) == true && (string)related.Attribute("TargetMode") != "External")
                yield return ((string)related.Attribute("Id"),
                    Uri.UnescapeDataString(new Uri(new Uri("http://package/" + part), (string)related.Attribute("Target")).AbsolutePath).TrimStart('/'));
    }

    private static void Add(Dictionary<string, Table> tables, XElement table, string sheet)
    {
        string name = (string)table.Attribute("displayName") ?? (string)table.Attribute("name");
        var area = Regex.Match((string)table.Attribute("ref") ?? "", @"^\$?([A-Z]{1,3})\$?(\d{1,7}):\$?([A-Z]{1,3})\$?(\d{1,7})\z", RegexOptions.CultureInvariant);
        if (string.IsNullOrEmpty(name) || !area.Success) return;
        int left = Column(area.Groups[1].Value), top = Row(area.Groups[2].Value), bottom = Row(area.Groups[4].Value);
        string[] columns = table.Elements().Where(e => e.Name.LocalName == "tableColumns").Elements().Where(e => e.Name.LocalName == "tableColumn")
            .Select(e => Decoded((string)e.Attribute("name") ?? "")).ToArray();
        int headers = (int?)table.Attribute("headerRowCount") ?? 1, totals = (int?)table.Attribute("totalsRowCount") ?? 0;
        if (columns.Length != Column(area.Groups[3].Value) - left + 1 || top + headers > bottom - totals) return;
        tables[name] = new Table(sheet, top, left, bottom, headers, totals, columns);
    }

    private static int Row(string digits) => int.Parse(digits, CultureInfo.InvariantCulture);
    private static int Column(string letters) => letters.Aggregate(0, (sum, letter) => sum * 26 + letter - 'A' + 1);
    private static string Letters(int column) => column == 0 ? "" : Letters((column - 1) / 26) + (char)('A' + (column - 1) % 26);
    // A line break in a heading is written _x000a_ in the file
    private static string Decoded(string text) =>
        Regex.Replace(text, "_x([0-9A-Fa-f]{4})_", match => ((char)Convert.ToInt32(match.Groups[1].Value, 16)).ToString());

    // The sheet with its table formulas turned; null when no formula of the sheet names a table
    private static byte[] Sheet(ZipArchiveEntry entry, string sheet, Dictionary<string, Table> tables)
    {
        bool named = false;
        using (var stream = entry.Open())
        using (var reader = XmlReader.Create(stream, Reading))
            while (!named && !reader.EOF)
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "f" && !reader.IsEmptyElement)
                {
                    string formula = reader.ReadElementContentAsString();
                    named = Turn(formula, sheet, 0, tables) != formula;
                }
                else reader.Read();
        if (!named) return null;

        var output = new MemoryStream();
        using (var stream = entry.Open())
        using (var reader = XmlReader.Create(stream, Reading))
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize }))
        {
            int row = 0;
            var valuesOnly = new HashSet<string>();   // the shared formulas that gave way to their values
            (Action Write, string Shared)? held = null;
            for (bool more = reader.Read(); more;)
            {
                bool element = reader.NodeType == XmlNodeType.Element;
                if (held != null && reader.NodeType is not (XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace))
                {
                    // Without a value in the file the formula stays, and shows its error
                    if (!element || reader.LocalName != "v" || reader.IsEmptyElement) held.Value.Write();
                    else if (held.Value.Shared != null) valuesOnly.Add(held.Value.Shared);
                    held = null;
                }
                if (element && reader.LocalName == "row") row = reader.GetAttribute("r") is { } number ? Row(number) : row + 1;
                if (element && reader.LocalName == "f")
                {
                    string prefix = reader.Prefix, space = reader.NamespaceURI, shared = reader.GetAttribute("t") == "shared" ? reader.GetAttribute("si") : null;
                    var attributes = new List<(string Prefix, string Name, string Space, string Value)>();
                    while (reader.MoveToNextAttribute()) attributes.Add((reader.Prefix, reader.LocalName, reader.NamespaceURI, reader.Value));
                    reader.MoveToElement();
                    if (!reader.IsEmptyElement)
                    {
                        void Write(string text)
                        {
                            writer.WriteStartElement(prefix, "f", space);
                            foreach (var a in attributes) writer.WriteAttributeString(a.Prefix, a.Name, a.Space, a.Value);
                            writer.WriteString(text);
                            writer.WriteEndElement();
                        }
                        string formula = reader.ReadElementContentAsString();   // the reader is at the node after the formula now
                        if (Turn(formula, sheet, row, tables) is { } turned) Write(turned);
                        else held = (() => Write(formula), shared);
                        more = !reader.EOF;
                        continue;
                    }
                    if (shared != null && valuesOnly.Contains(shared)) { more = reader.Read(); continue; }
                }
                Copy(reader, writer);
                more = reader.Read();
            }
        }
        return output.ToArray();
    }

    private static void Copy(XmlReader reader, XmlWriter writer)
    {
        switch (reader.NodeType)
        {
            case XmlNodeType.Element:
                bool empty = reader.IsEmptyElement;
                writer.WriteStartElement(reader.Prefix, reader.LocalName, reader.NamespaceURI);
                writer.WriteAttributes(reader, true);
                if (empty) writer.WriteEndElement();
                break;
            case XmlNodeType.EndElement: writer.WriteFullEndElement(); break;
            case XmlNodeType.Text: writer.WriteString(reader.Value); break;
            case XmlNodeType.CDATA: writer.WriteCData(reader.Value); break;
            case XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace: writer.WriteWhitespace(reader.Value); break;
            case XmlNodeType.Comment: writer.WriteComment(reader.Value); break;
            case XmlNodeType.ProcessingInstruction: writer.WriteProcessingInstruction(reader.Name, reader.Value); break;
        }
    }

    /// <summary>The formula with ordinary references in place of those to tables; null when one of them has no ordinary form.</summary>
    /// <param name="sheet">The sheet that holds the formula; null for a defined name, whose references carry their sheet</param>
    /// <param name="row">The row of the formula, for [#This Row]</param>
    internal static string Turn(string formula, string sheet, int row, IReadOnlyDictionary<string, Table> tables)
    {
        if (!formula.Contains('[') && !tables.Keys.Any(name => formula.Contains(name, StringComparison.OrdinalIgnoreCase))) return formula;
        var text = new StringBuilder();
        int mended = -1;
        for (int i = 0; i < formula.Length;)
        {
            int from = i;
            char c = formula[i];
            if (c is '"' or '\'')   // a text, or the name of a sheet; a doubled mark stands for the mark itself
            {
                for (i++; i < formula.Length && (formula[i] != c || i + 1 < formula.Length && formula[i + 1] == c); i++) if (formula[i] == c) i++;
                i++;
            }
            else if (c == '[') i = Close(formula, i) + 1;   // another workbook, [1]Sheet1!A1
            else if (NameStart(c))
            {
                while (i < formula.Length && NamePart(formula[i])) i++;
                string name = formula[from..i];
                bool elsewhere = from > 0 && formula[from - 1] is '!' or ']', brackets = i < formula.Length && formula[i] == '[';
                if (brackets || !elsewhere && tables.ContainsKey(name) && (i == formula.Length || formula[i] is not ('(' or '!')))
                {
                    if (elsewhere || !tables.TryGetValue(name, out var table)) return null;
                    int end = brackets ? Close(formula, i) : i - 1;
                    if (end >= formula.Length || Reference(table, brackets ? formula[(i + 1)..end] : "", sheet, row) is not { } reference)
                    {
                        if (mended == from) return null;
                        formula = formula[..i] + Mended(formula[i..], table);
                        mended = i = from;
                        continue;
                    }
                    text.Append(reference);
                    i = end + 1;
                    continue;
                }
            }
            else i++;
            text.Append(formula, from, Math.Min(i, formula.Length) - from);
        }
        return text.ToString();
    }

    private static bool NameStart(char c) => char.IsLetter(c) || c is '_' or '\\' || char.IsSurrogate(c);
    private static bool NamePart(char c) => NameStart(c) || char.IsDigit(c) || c is '.' or '?'
        || char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

    // The bracket that closes the one at the given place. An apostrophe takes away the meaning of the character after it.
    private static int Close(string text, int open)
    {
        int depth = 0, i = open;
        for (; i < text.Length; i++)
            if (text[i] == '\'') i++;
            else if (text[i] == '[') depth++;
            else if (text[i] == ']' && --depth == 0) break;
        return i;
    }

    // StatsDirect for Mac up to 1.3.1 saved the headings It's double and Time (hh:mm) as [It's double] and [Time (hh]:[mm)]. A reference that
    // cannot be read is read once more with the headings of its table as Excel writes them: [It''s double] and [Time (hh:mm)].
    private static string Mended(string text, Table table)
    {
        foreach (string heading in table.Columns.Where(heading => heading.IndexOfAny(['[', ']', '#', '\'', ':']) >= 0))
        {
            string right = "[" + Regex.Replace(heading, @"[\[\]#']", "'$0") + "]";
            text = text.Replace("[" + heading + "]", right).Replace("[" + heading.Replace(":", "]:[") + "]", right);
        }
        return text;
    }

    // What stands between the brackets after the name of a table: nothing, a column, or [items] and [columns]
    private static string Reference(Table table, string inside, string sheet, int row)
    {
        bool all = false, headers = false, data = false, totals = false, thisRow = false;
        int first = -1, last = -1;
        string rest = inside.Trim();
        if (rest.StartsWith('@')) { thisRow = true; rest = rest[1..].Trim(); if (rest != "" && rest[0] != '[') rest = "[" + rest + "]"; }
        else if (rest != "" && rest[0] != '[') rest = "[" + inside + "]";
        for (bool range = false; rest != "";)
        {
            if (rest[0] != '[') return null;
            int end = Close(rest, 0);
            if (end >= rest.Length) return null;
            string item = rest[1..end];
            rest = rest[(end + 1)..].TrimStart();
            if (item.StartsWith('#'))
            {
                if (range) return null;
                switch (item.Trim().ToLowerInvariant())
                {
                    case "#all": all = true; break;
                    case "#headers": headers = true; break;
                    case "#data": data = true; break;
                    case "#totals": totals = true; break;
                    case "#this row": thisRow = true; break;
                    default: return null;
                }
            }
            else
            {
                int column = Array.FindIndex(table.Columns, Same(Decoded(Regex.Replace(item, "'(.)", "$1", RegexOptions.Singleline))));
                if (column < 0 || first >= 0 && !range) return null;
                if (first < 0) first = column;
                last = column;
            }
            range = rest.StartsWith(':');
            if (rest == "") break;
            if (rest[0] is not (',' or ':') || range && (first < 0 || item.StartsWith('#'))) return null;
            rest = rest[1..].TrimStart();
            if (rest == "") return null;
        }
        if (first < 0) (first, last) = (0, table.Columns.Length - 1);
        if (first > last) (first, last) = (last, first);
        int top = table.Top + table.Headers, bottom = table.Bottom - table.Totals;
        string fix = "$";
        if (thisRow)
        {
            if (all || headers || data || totals || sheet == null || row < top || row > bottom) return null;
            (top, bottom, fix) = (row, row, "");
        }
        else if (all) (top, bottom) = (table.Top, table.Bottom);
        else if (headers || totals)
        {
            if (headers && table.Headers == 0 || totals && table.Totals == 0 || headers && totals && !data) return null;
            if (!data) (top, bottom) = headers ? (table.Top, top - 1) : (bottom + 1, table.Bottom);
            else (top, bottom) = (headers ? table.Top : top, totals ? table.Bottom : bottom);
        }
        string start = "$" + Letters(table.Left + first) + fix + top.ToString(CultureInfo.InvariantCulture),
            stop = "$" + Letters(table.Left + last) + fix + bottom.ToString(CultureInfo.InvariantCulture);
        return (sheet == table.Sheet ? "" : "'" + table.Sheet.Replace("'", "''") + "'!") + (start == stop ? start : start + ":" + stop);
    }

    private static Predicate<string> Same(string wanted)
    {
        string Folded(string name) => Regex.Replace(name, @"\s+", " ").Trim();
        return name => name.Equals(wanted, StringComparison.OrdinalIgnoreCase) || Folded(name).Equals(Folded(wanted), StringComparison.OrdinalIgnoreCase);
    }
}

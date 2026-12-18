using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace StatsDirect.UI.WebReports;

/// <summary>
/// The completed fenced code blocks of a reply, read by the program itself so that Open in R and Copy only use code found in its
/// own saved copy of the reply.  This mirrors the shared reference reader, Learning/Shared/Learning/code-blocks.mjs, rule for rule;
/// tests/CodeBlocks runs the shared examples (code-block-examples.json) through it, as the Mac host does through its own reader.
/// </summary>
internal static class CompletedCodeBlocks
{
    /// <summary>Whether the block's language is R; the code as the page shows it (leading tabs as spaces), which is what a click
    /// sends; and the code as the reply has it (leading tabs kept), which is what the program opens or copies.</summary>
    internal readonly record struct Block(bool R, string Shown, string Text)
    {
        /// <summary>The place of the block's first line among the lines of the reply.</summary>
        internal int FirstLine { get; init; }
    }

    /// <summary>Said when a clicked block cannot be matched to the saved reply. The Mac says the same sentence.</summary>
    internal const string Unmatched = "StatsDirect could not match that code block to the saved reply. Select the code in the conversation and copy it instead.";

    // The page's Markdown reader expands a line's leading tabs first: leading spaces, then a run of tabs, four spaces each.
    private static readonly Regex LeadingTabs = new(@"^( *)(\t+)", RegexOptions.Compiled);
    private static readonly Regex QuoteMarker = new(@"^ *>[ \t]?", RegexOptions.Compiled);
    // Any spaces, or a list marker and the spaces after it, then three or more backticks or tildes, then the label.
    private static readonly Regex Opening = new(@"^( *(?:(?:[-*+]|[0-9]{1,9}[.)]) {1,4})?)(`{3,}|~{3,})(.*)$", RegexOptions.Compiled);
    private static readonly Regex ClosingTail = new(@"^[`~]* *$", RegexOptions.Compiled);

    /// <summary>The code of each completed block as the reply has it: R blocks only, or every block.</summary>
    internal static string[] Read(string markdown, bool rOnly = true) =>
        ReadBlocks(markdown).Where(b => !rOnly || b.R).Select(b => b.Text).ToArray();

    /// <summary>The completed fenced blocks of a reply, in order. A block with no closing fence is not returned.</summary>
    internal static List<Block> ReadBlocks(string markdown) => ReadBlocks(markdown, out _);

    /// <summary>
    /// What to add to a reply that stopped, before the line that says so (learning-v2.1.1, HOST-CONTRACT.md, Code blocks, and
    /// the shared examples' "stopped" list): nothing when the reply ends outside any block, and otherwise the line that closes
    /// the block it ends inside, so that the line that follows is not read as code.  The closing line has "> " for each quote
    /// marker of the opener, the opener's indent and the opener's own fence; a line break comes first unless the reply already
    /// ends with one.  The Learning page and StatsDirect for Mac add the same characters.
    /// </summary>
    internal static string ClosingFence(string markdown)
    {
        ReadBlocks(markdown, out string closing);
        if (closing == null) return "";
        return (markdown.EndsWith('\n') || markdown.EndsWith('\r') ? "" : "\n") + closing;
    }

    private static List<Block> ReadBlocks(string markdown, out string closing)
    {
        closing = null;
        string[] original = (markdown ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        string[] lines = Array.ConvertAll(original, line => LeadingTabs.Replace(line, m => m.Groups[1].Value + new string(' ', 4 * m.Groups[2].Length), 1));
        var blocks = new List<Block>();
        for (int i = 0; i < lines.Length; i++)
        {
            // A fence may sit behind block-quote markers and at any indent; a backtick fence's label holds no backtick.
            var opening = Opening.Match(Unquote(lines[i], int.MaxValue, out int depth));
            if (!opening.Success || opening.Groups[2].Value[0] == '`' && opening.Groups[3].Value.Contains('`')) continue;
            int indent = opening.Groups[1].Length;
            string fence = opening.Groups[2].Value, pad = new string(' ', indent);
            string[] label = opening.Groups[3].Value.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            string language = label.Length > 0 ? label[0] : "";
            bool r = language.Equals("r", StringComparison.OrdinalIgnoreCase) || language.Equals("rscript", StringComparison.OrdinalIgnoreCase);
            var shown = new List<string>(); var text = new List<string>();
            bool closed = false;
            int firstLine = i + 1;
            while (++i < lines.Length)
            {
                // A line inside the block loses as many quote markers as its opener had, then the opener's indent, but only
                // when it begins with at least that many spaces; a line indented less is left as it is.
                string rest = Unquote(lines[i], depth, out _);
                if (Closes(rest, fence, indent)) { closed = true; break; }
                string code = rest.StartsWith(pad, StringComparison.Ordinal) ? rest[indent..] : rest;
                int removed = lines[i].Length - code.Length;
                shown.Add(code);
                // The reply's own characters when the removed prefix is literally there; otherwise the line as shown.
                text.Add(original[i].StartsWith(lines[i][..removed], StringComparison.Ordinal) ? original[i][removed..] : code);
            }
            if (closed) blocks.Add(new Block(r, string.Join("\n", shown), string.Join("\n", text)) { FirstLine = firstLine });
            else closing = string.Concat(Enumerable.Repeat("> ", depth)) + pad + fence;
        }
        return blocks;
    }

    /// <summary>
    /// Which block a click means (learning-v1.1.13, HOST-CONTRACT.md, Code blocks): an index among the R blocks when
    /// <paramref name="rOnly"/>, else among all blocks, or -1 for none, when the program says so and uses no other block.
    /// Open in R and Run (rOnly): the R block at the page's position, only when it shows the text the page sent and the R blocks
    /// before it show the code the page sent in <paramref name="before"/>, so that the code opened, and the code a script takes
    /// from that reply, is the code the page showed.  A page that sends no <paramref name="before"/> is matched by position and
    /// text alone.  The text is never looked for elsewhere: an earlier block with the same text would open a script without the
    /// code between them.  Copy (not rOnly): by text alone, the first block with that text, when every block with that text
    /// holds the same code of its own.
    /// </summary>
    internal static int Find(IReadOnlyList<Block> blocks, int position, string shown, bool rOnly = true, IReadOnlyList<string> before = null)
    {
        var list = rOnly ? blocks.Where(b => b.R).ToList() : blocks.ToList();
        if (!rOnly)
        {
            int first = list.FindIndex(b => b.Shown == shown);
            return first >= 0 && list.All(b => b.Shown != shown || b.Text == list[first].Text) ? first : -1;
        }
        if (position < 0 || position >= list.Count || list[position].Shown != shown) return -1;
        if (before == null) return position;
        if (before.Count != position) return -1;
        for (int i = 0; i < position; i++) if (list[i].Shown != before[i]) return -1;
        return position;
    }

    /// <summary>
    /// The page's <c>before</c> field: null when it is absent (an older page, matched by position and text alone); otherwise its
    /// strings, with <paramref name="valid"/> false when it is not a list of strings, which matches no block.
    /// </summary>
    internal static IReadOnlyList<string> Before(JsonElement message, out bool valid)
    {
        valid = true;
        if (!message.TryGetProperty("before", out var sent)) return null;
        if (sent.ValueKind != JsonValueKind.Array) { valid = false; return null; }
        var codes = new List<string>();
        foreach (var code in sent.EnumerateArray())
        {
            if (code.ValueKind != JsonValueKind.String) { valid = false; return null; }
            codes.Add(code.GetString());
        }
        return codes;
    }

    /// <summary>
    /// The page's <c>codes</c> field, sent with Copy all R code and Run all blocks: the code it shows in each R block of the
    /// reply, in order. Null when it is absent or not a list of strings, which matches no reply.
    /// </summary>
    internal static IReadOnlyList<string> Codes(JsonElement message)
    {
        if (!message.TryGetProperty("codes", out var sent) || sent.ValueKind != JsonValueKind.Array) return null;
        var codes = new List<string>();
        foreach (var code in sent.EnumerateArray())
        {
            if (code.ValueKind != JsonValueKind.String) return null;
            codes.Add(code.GetString());
        }
        return codes;
    }

    /// <summary>The same for a message read as a <see cref="JsonObject"/>: the Learning page's openRCode.</summary>
    internal static IReadOnlyList<string> Before(JsonObject message, out bool valid)
    {
        valid = true;
        if (message == null || !message.TryGetPropertyValue("before", out var sent)) return null;
        if (sent is not JsonArray array) { valid = false; return null; }
        var codes = new List<string>();
        foreach (var code in array)
        {
            if (code is not JsonValue value || !value.TryGetValue<string>(out var text)) { valid = false; return null; }
            codes.Add(text);
        }
        return codes;
    }

    // Removes up to `limit` block-quote markers (spaces, ">", one optional space or tab) from the start of a line.
    private static string Unquote(string line, int limit, out int depth)
    {
        depth = 0;
        while (depth < limit)
        {
            var marker = QuoteMarker.Match(line);
            if (!marker.Success) break;
            line = line[marker.Length..]; depth++;
        }
        return line;
    }

    // A closing fence: spaces (at most three more than the opener's indent), the opener's own fence, any further backticks or
    // tildes, then only spaces.
    private static bool Closes(string line, string fence, int indent)
    {
        int spaces = 0;
        while (spaces < line.Length && line[spaces] == ' ') spaces++;
        return spaces <= indent + 3 && line.AsSpan(spaces).StartsWith(fence, StringComparison.Ordinal) && ClosingTail.IsMatch(line[(spaces + fence.Length)..]);
    }
}

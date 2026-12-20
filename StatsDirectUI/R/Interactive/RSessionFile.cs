#nullable enable
using StatsDirect.Configuration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StatsDirect.R.Interactive;

/// <summary>An R session file that could not be read, with words for the user.</summary>
internal sealed class RSessionFileException : IOException
{
    internal RSessionFileException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>
/// The StatsDirect R session file (.sdrsession), version 1, the same on Windows and on the Mac (R-SESSION-FILE.md beside this file is
/// its specification).  A ZIP archive that holds the Script, what the Console showed with its charts, R's variables as R itself saved
/// them, the worksheet data the Script reads, and the names of the packages that were attached.  Opening one shows it again and runs
/// nothing.  A reader takes the entries the manifest names, each up to its limit in the bytes actually read, and writes them under
/// names of its own: nothing is ever extracted by the name an archive gives.
/// </summary>
internal static class RSessionFile
{
    internal const string Extension = ".sdrsession";
    internal const string Filter = "StatsDirect R session (*.sdrsession)|*.sdrsession";
    internal const string Format = "statsdirect-r-session";
    internal const int Version = 1;
    internal const string ManifestEntry = "session.json", ScriptEntry = "script.R", ConsoleEntry = "console.json",
        WorkspaceEntry = "workspace.RData", DataEntry = "script.worksheet-data.csv";

    internal const int ConsoleEntryLimit = 500;
    internal const long ManifestLimit = 1024 * 1024, ScriptLimit = 8L * 1024 * 1024, ConsoleLimit = 24L * 1024 * 1024,
        ChartLimit = 20L * 1024 * 1024, WorkspaceLimit = 2L * 1024 * 1024 * 1024, DataLimit = 2L * 1024 * 1024 * 1024;

    internal const string NewerMessage = "This R session was saved by a newer StatsDirect.";
    private const string NotASession = "This file is not a StatsDirect R session.";

    /// <summary>One thing the Console showed: a command ("input"), text R wrote ("output"), a notice ("notice") or a chart ("chart"),
    /// whose Chart is the path of its picture on this computer.  Run numbers the command an entry belongs to, where it is known.</summary>
    internal sealed record Entry(string Type, string Text = "", string? Prompt = null, string? Stream = null, string? Chart = null,
        string? Mime = null, string? Label = null, long? Run = null);

    /// <summary>A session, to write or as read.  Workspace and Data are paths on this computer, or null where the session has none.</summary>
    internal sealed record Content(string Title, DateTime SavedUtc, string Platform, string AppVersion, string RVersion,
        IReadOnlyList<string> Packages, string Script, IReadOnlyList<Entry> Console, string? Workspace, string? Data, string Hash = "");

    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Regex PackageName = new(@"\A[A-Za-z][A-Za-z0-9.]{0,99}\z", RegexOptions.CultureInvariant);

    /// <summary>The names an R package can have, of those a session file gives; anything else is left out.</summary>
    internal static IReadOnlyList<string> PackageNames(IEnumerable<string> names) =>
        names.Where(name => PackageName.IsMatch(name)).Distinct(StringComparer.Ordinal).Take(500).ToList();

    /// <summary>Writes a session to a new file.</summary>
    internal static void Write(string path, Content content)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, false, Encoding.UTF8);
        var entries = new List<Dictionary<string, object?>>();
        var charts = new List<(string Name, string Path)>();
        foreach (var entry in content.Console.Take(ConsoleEntryLimit))
        {
            var item = new Dictionary<string, object?> { ["type"] = entry.Type };
            switch (entry.Type)
            {
                case "input": item["prompt"] = entry.Prompt ?? "> "; item["text"] = entry.Text; break;
                case "output": item["stream"] = entry.Stream == "stderr" ? "stderr" : "stdout"; item["text"] = entry.Text; break;
                case "notice": item["text"] = entry.Text; break;
                case "chart":
                    if (entry.Chart == null || !File.Exists(entry.Chart) || new FileInfo(entry.Chart).Length > ChartLimit) continue;
                    bool png = entry.Mime == "image/png";
                    string name = "charts/" + (charts.Count + 1).ToString("0000", CultureInfo.InvariantCulture) + (png ? ".png" : ".svg");
                    charts.Add((name, entry.Chart));
                    item["entry"] = name; item["mime"] = png ? "image/png" : "image/svg+xml"; item["label"] = entry.Label ?? "";
                    break;
                default: continue;
            }
            if (entry.Run is long run) item["run"] = run;
            entries.Add(item);
        }
        var manifest = new Dictionary<string, object?>
        {
            ["format"] = Format, ["version"] = Version,
            ["savedUtc"] = content.SavedUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            ["app"] = new Dictionary<string, object?> { ["platform"] = content.Platform, ["version"] = content.AppVersion },
            ["title"] = content.Title,
            ["r"] = new Dictionary<string, object?> { ["version"] = content.RVersion, ["packages"] = PackageNames(content.Packages) },
            ["script"] = ScriptEntry, ["console"] = ConsoleEntry,
            ["workspace"] = content.Workspace == null ? null : WorkspaceEntry,
            ["data"] = content.Data == null ? null : DataEntry
        };
        AddText(zip, ManifestEntry, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
        AddText(zip, ScriptEntry, content.Script);
        byte[] console = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?> { ["entries"] = entries });
        if (console.LongLength > ConsoleLimit) throw new RSessionFileException("The Console's output is too large to save in an R session. Clear the Console's output, then save the session again.");
        using (var to = zip.CreateEntry(ConsoleEntry, CompressionLevel.Optimal).Open()) to.Write(console);
        foreach (var (name, source) in charts) AddFile(zip, name, source, CompressionLevel.Optimal, ChartLimit);
        // R has compressed its variables already
        if (content.Workspace != null) AddFile(zip, WorkspaceEntry, content.Workspace, CompressionLevel.NoCompression, WorkspaceLimit);
        if (content.Data != null) AddFile(zip, DataEntry, content.Data, CompressionLevel.Optimal, DataLimit);
    }

    private static void AddText(ZipArchive zip, string name, string text)
    {
        using var to = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        to.Write(Utf8.GetBytes(text));
    }

    private static void AddFile(ZipArchive zip, string name, string source, CompressionLevel level, long limit)
    {
        using var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (from.Length > limit) throw new RSessionFileException(TooLarge(name));
        using var to = zip.CreateEntry(name, level).Open();
        from.CopyTo(to);
    }

    private static string TooLarge(string name) => name == WorkspaceEntry
        ? "R's variables are larger than an R session file holds (2 GB), so the session was not saved."
        : "The session was not saved: " + name + " is larger than an R session file holds.";

    /// <summary>
    /// Reads a session.  The Script and the Console's record come back in memory; charts, R's variables and the worksheet data are
    /// written into the folder given, under names chosen here.  A file that is not a session, one a newer StatsDirect saved, and one
    /// that holds anything a session never holds (an entry named by an absolute path, a parent folder, a backslash or a drive, an
    /// encrypted entry, a link, two entries of one name) is refused with <see cref="RSessionFileException"/>.
    /// </summary>
    internal static Content Read(string path, string folder)
    {
        // The hash is of the bytes that are then read: nothing can write to the file while it is open here
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        string hash = Convert.ToHexString(SHA256.HashData(stream));
        stream.Position = 0;
        ZipArchive zip;
        try { zip = new ZipArchive(stream, ZipArchiveMode.Read, false, Encoding.UTF8); }
        catch (InvalidDataException error) { throw new RSessionFileException(NotASession, error); }
        using (zip)
        {
            try { return Read(zip, folder) with { Hash = hash }; }
            catch (InvalidDataException error) { throw new RSessionFileException("This R session file is damaged and was not opened.", error); }
            catch (JsonException error) { throw new RSessionFileException("This R session file is damaged and was not opened.", error); }
            // A value of a kind the reader did not expect, anywhere in a file from elsewhere, is a damaged file and never an error of the program's
            catch (InvalidOperationException error) { throw new RSessionFileException("This R session file is damaged and was not opened.", error); }
        }
    }

    private static Content Read(ZipArchive zip, string folder)
    {
        var byName = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            string name = entry.FullName;
            if (!IsSafeName(name)) throw Refused("it holds an entry whose name is not one a session uses");
            if (entry.IsEncrypted) throw Refused("it holds an encrypted entry");
            // The upper sixteen bits are the Unix file mode, where a writer gave one: a symbolic link is refused
            if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000) throw Refused("it holds a link");
            if (!byName.TryAdd(name, entry)) throw Refused("it holds two entries with the same name");
        }
        if (!byName.TryGetValue(ManifestEntry, out var manifestEntry)) throw new RSessionFileException(NotASession);
        using var manifest = JsonDocument.Parse(ReadBytes(manifestEntry, ManifestLimit));
        var root = manifest.RootElement;
        if (root.ValueKind != JsonValueKind.Object || Text(root, "format") != Format) throw new RSessionFileException(NotASession);
        // Only the format and its version decide: the application's own version differs between the platforms
        // (a version that is not a number is not a session's: TryGetInt32 itself throws for anything but a number)
        if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number) || number < 1)
            throw new RSessionFileException(NotASession);
        if (number > Version) throw new RSessionFileException(NewerMessage);

        ZipArchiveEntry Named(string property, bool required)
        {
            string? name = Text(root, property);
            if (name == null) return required ? throw Refused("it does not say where its " + property + " is") : null!;
            return byName.TryGetValue(name, out var found) && !name.EndsWith('/') ? found : throw Refused("its " + property + " is missing");
        }

        string script = Decode(ReadBytes(Named("script", true), ScriptLimit));
        var entries = new List<Entry>();
        using (var console = JsonDocument.Parse(ReadBytes(Named("console", true), ConsoleLimit)))
        {
            if (console.RootElement.ValueKind != JsonValueKind.Object || !console.RootElement.TryGetProperty("entries", out var list)
                || list.ValueKind != JsonValueKind.Array) throw Refused("its Console record is not one a session holds");
            if (list.GetArrayLength() > ConsoleEntryLimit) throw Refused("its Console record is longer than a session holds");
            int charts = 0;
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                long? run = item.TryGetProperty("run", out var r) && r.ValueKind == JsonValueKind.Number && r.TryGetInt64(out long n) ? n : null;
                switch (Text(item, "type"))
                {
                    case "input": entries.Add(new("input", Text(item, "text") ?? "", Prompt: Text(item, "prompt") ?? "> ", Run: run)); break;
                    case "output": entries.Add(new("output", Text(item, "text") ?? "", Stream: Text(item, "stream") == "stderr" ? "stderr" : "stdout", Run: run)); break;
                    case "notice": entries.Add(new("notice", Text(item, "text") ?? "", Run: run)); break;
                    case "chart":
                        string? name = Text(item, "entry"), mime = Text(item, "mime");
                        if (name == null || mime is not ("image/svg+xml" or "image/png")) throw Refused("it holds a chart of a kind a session never holds");
                        if (!byName.TryGetValue(name, out var chart) || name.EndsWith('/')) throw Refused("one of its charts is missing");
                        // A chart is only ever shown as a picture, so nothing inside an SVG runs or is fetched
                        string file = Path.Combine(folder, "chart-" + (++charts).ToString("0000", CultureInfo.InvariantCulture) + (mime == "image/png" ? ".png" : ".svg"));
                        Extract(chart, file, ChartLimit);
                        entries.Add(new("chart", Chart: file, Mime: mime, Label: Text(item, "label") ?? "", Run: run));
                        break;
                    // an entry of a kind this version does not know is left out
                }
            }
        }

        string? workspace = null, data = null;
        if (Named("workspace", false) is { } workspaceEntry)
        {
            workspace = Path.Combine(folder, WorkspaceEntry);
            Extract(workspaceEntry, workspace, WorkspaceLimit);
        }
        if (Named("data", false) is { } dataEntry)
        {
            data = Path.Combine(folder, DataEntry);
            Extract(dataEntry, data, DataLimit);
        }

        DateTime saved = DateTime.TryParse(Text(root, "savedUtc"), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var when) ? when : DateTime.UtcNow;
        string platform = "", appVersion = "", rVersion = "";
        var packages = new List<string>();
        if (root.TryGetProperty("app", out var app) && app.ValueKind == JsonValueKind.Object)
            (platform, appVersion) = (Text(app, "platform") ?? "", Text(app, "version") ?? "");
        if (root.TryGetProperty("r", out var rInfo) && rInfo.ValueKind == JsonValueKind.Object)
        {
            rVersion = Text(rInfo, "version") ?? "";
            if (rInfo.TryGetProperty("packages", out var names) && names.ValueKind == JsonValueKind.Array)
                packages.AddRange(names.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.String).Select(p => p.GetString()!));
        }
        return new Content(Text(root, "title") ?? "", saved, platform, appVersion, rVersion, PackageNames(packages), script, entries, workspace, data);
    }

    private static RSessionFileException Refused(string why) => new("This R session file was not opened: " + why + ".");

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Whether an archive's entry has a name a session can hold: a relative path of plain names with forward slashes.</summary>
    internal static bool IsSafeName(string name)
    {
        if (name.Length is 0 or > 240 || name[0] == '/' || name.Contains('\\') || name.Contains(':') || name.Any(char.IsControl)) return false;
        string[] parts = name.Split('/');
        // a folder's own entry ends in a slash
        for (int i = 0; i < parts.Length; i++)
            if (parts[i].Length == 0 ? i != parts.Length - 1 : parts[i] is "." or ".." || parts[i].EndsWith('.') || parts[i].EndsWith(' ')) return false;
        return true;
    }

    private static string Decode(byte[] bytes)
    {
        var text = bytes.AsSpan();
        if (text.StartsWith(Encoding.UTF8.Preamble)) text = text[3..];
        try { return Utf8.GetString(text); }
        catch (DecoderFallbackException error) { throw new RSessionFileException("This R session file was not opened: its Script is not text.", error); }
    }

    // The limit is on the bytes read, whatever size the archive claims for the entry
    private static byte[] ReadBytes(ZipArchiveEntry entry, long limit)
    {
        using var from = entry.Open();
        using var to = new MemoryStream();
        Copy(from, to, limit, entry.FullName);
        return to.ToArray();
    }

    private static void Extract(ZipArchiveEntry entry, string file, long limit)
    {
        using var from = entry.Open();
        using var to = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        Copy(from, to, limit, entry.FullName);
    }

    private static void Copy(Stream from, Stream to, long limit, string name)
    {
        byte[] buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = from.Read(buffer, 0, buffer.Length)) > 0)
        {
            if ((total += read) > limit) throw Refused(name + " is larger than a session holds");
            to.Write(buffer, 0, read);
        }
    }

    /// <summary>The SHA-256 of a file, in hexadecimal.</summary>
    internal static string Hash(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    // The session files this user's StatsDirect has written, by hash: one of these opens with its variables without a question, for
    // loading R variables can run code, and a file from anywhere else is asked about first.  A file changed since it was written no
    // longer has its hash.
    private static string KnownFile => Path.Combine(SDConfiguration.MyStatsDirectFolder, "R sessions saved here.txt");
    private static readonly object KnownLock = new();

    internal static bool IsKnown(string hash)
    {
        lock (KnownLock)
        {
            try { return File.Exists(KnownFile) && File.ReadLines(KnownFile).Any(line => string.Equals(line.Trim(), hash, StringComparison.OrdinalIgnoreCase)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    /// <summary>Notes a session file this StatsDirect has just written.  A list that cannot be written only means a question later.</summary>
    internal static void Remember(string hash)
    {
        lock (KnownLock)
        {
            try
            {
                var known = File.Exists(KnownFile) ? File.ReadAllLines(KnownFile).Select(line => line.Trim()).Where(line => line.Length == 64).ToList() : new List<string>();
                known.RemoveAll(line => string.Equals(line, hash, StringComparison.OrdinalIgnoreCase));
                known.Add(hash);
                if (known.Count > 2000) known.RemoveRange(0, known.Count - 2000);
                Directory.CreateDirectory(Path.GetDirectoryName(KnownFile)!);
                string temporary = KnownFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllLines(temporary, known);
                File.Move(temporary, KnownFile, true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}

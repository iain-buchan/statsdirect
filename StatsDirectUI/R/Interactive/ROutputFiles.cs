#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace StatsDirect.R.Interactive;

/// <summary>The files a command leaves in the R folder, found by comparing the folder before and after it, for the console and the Rscript
/// runner alike: a chart file the user named becomes a card with an immutable copy, any other file a notice with a link.  Each session emits
/// the events returned here through its own Emit, so they carry that session's envelope.</summary>
internal static class ROutputFiles
{
    internal readonly record struct FileStamp(long Length, long Written);

    /// <summary>An event for a session to emit as its own: the type and the fields before the envelope is added.</summary>
    internal readonly record struct OutputEvent(string Type, Dictionary<string, object?> Fields);

    // Discover named file-device charts separately from the console's active-device snapshots.
    // Auto-device files can still be open/incomplete, and belong only to the snapshot mechanism.
    // The old runner's fixed names too: a template's R analysis finishing meanwhile is not this command's output
    internal static bool InternalOutput(string name) => Regex.IsMatch(name,
        @"^(?:console-(?:plots-)?[0-9a-f]{32}-|Rplot-[0-9a-f]{32}-|(?:continue|script)-[0-9a-f]{32}\.r$|(?:script|open-in-r)\.r$|(?:results|error)\.txt$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The folder's files by full path, with their size and time of writing, leaving out the sessions' own files.</summary>
    internal static Dictionary<string, FileStamp> Snapshot(string workingDirectory)
    {
        var files = new Dictionary<string, FileStamp>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var file in new DirectoryInfo(workingDirectory).GetFiles())
                if (!InternalOutput(file.Name)) files[file.FullName] = new(file.Length, file.LastWriteTimeUtc.Ticks);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return files;
    }

    /// <summary>One budget across automatic and explicit file devices. Open still uses the private originals.</summary>
    internal sealed class PreviewBudget
    {
        internal long Remaining { get; private set; } = 20 * 1024 * 1024;

        internal async Task<string?> ReadAsync(string path, string mime)
        {
            long bytes = new FileInfo(path).Length;
            if (bytes > Remaining) return null;
            Remaining -= bytes;
            return "data:" + mime + ";base64," + Convert.ToBase64String(await File.ReadAllBytesAsync(path));
        }
    }

    internal sealed record Before(Dictionary<string, FileStamp> Files, long Position, string Source);
    internal static Before Begin(string folder, string output, string source) => new(Snapshot(folder), RNamedCharts.Position(output), source);

    private static IEnumerable<(string Path, string? Capture)> Changes(string working, string output, Before before)
    {
        var captured = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, copy) in RNamedCharts.Read(output, before.Position))
        {
            string path = Path.Combine(working, name);
            captured.Add(path);
            yield return (path, copy);
        }
        foreach (var (path, stamp) in Snapshot(working))
            if (!captured.Contains(path) && (!before.Files.TryGetValue(path, out var earlier) || earlier != stamp))
                yield return (path, null);
    }

    internal static async Task<List<OutputEvent>> ChangedAsync(string workingDirectory, string output, Before before, uint commandId,
        PreviewBudget budget, string sessionId, long generation, Func<long> nextFilePlot, Func<bool> live)
    {
        var events = new List<OutputEvent>();
        foreach (var (path, capture) in Changes(workingDirectory, output, before))
        {
            if (!live()) return events;
            string name = Path.GetFileName(path), extension = Path.GetExtension(path).ToLowerInvariant();
            bool decodeRaster = extension is ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".tif" or ".tiff";
            string? mime = extension switch { ".svg" => "image/svg+xml", ".png" => "image/png", ".pdf" => "application/pdf", _ => decodeRaster ? "image/png" : null };
            // Unverified files (for example writeLines producing an SVG) remain available
            // for manual use. A name in source alone is never proof for Add output to report.
            if (mime == null || capture == null && !before.Source.Contains(name, StringComparison.OrdinalIgnoreCase))
            {
                events.Add(new("notice", new() { ["text"] = "File in the R folder: " + name, ["filePath"] = path, ["label"] = name }));
                continue;
            }
            try
            {
                if (new FileInfo(capture ?? path).Length == 0) continue;
                // The immutable asset, rather than the user's overwriteable filename,
                // is the exact revision later opened/copied from this card.
                long id = nextFilePlot();
                string snapshot = Path.Combine(output, $"console-{sessionId}-{generation}-file-{id}{extension}");
                if (capture != null) File.Move(capture, snapshot);
                else File.Copy(path, snapshot, overwrite: false);
                string? preview = null, previewPath = null;
                if (mime != "application/pdf" && new FileInfo(snapshot).Length <= budget.Remaining)
                {
                    if (decodeRaster)
                    {
                        // Match the previous output pane: decode the original pixels,
                        // retain its original file and publish PNG for browser/clipboard use.
                        previewPath = Path.Combine(output, $"console-{sessionId}-{generation}-file-{id}-preview.png");
                        await Task.Run(() =>
                        {
                            using var image = System.Drawing.Image.FromFile(snapshot);
                            if ((long)image.Width * image.Height > 32_000_000)
                                throw new ArgumentException("This image is too large to preview.");
                            image.Save(previewPath, System.Drawing.Imaging.ImageFormat.Png);
                        });
                    }
                    preview = await budget.ReadAsync(previewPath ?? snapshot, mime);
                }
                var fields = new Dictionary<string, object?>
                {
                    ["plotId"] = $"{sessionId}-{generation}-file-{id}", ["revision"] = 1,
                    ["mime"] = mime, ["preview"] = preview, ["path"] = snapshot,
                    ["uri"] = new Uri(snapshot).AbsoluteUri, ["originalPath"] = path, ["label"] = name
                };
                if (previewPath != null) fields["previewPath"] = previewPath;
                if (capture != null) fields["commandId"] = commandId;
                else events.Add(new("notice", new() { ["text"] = "The source of " + name + " is uncertain. It will not be added to the report." }));
                events.Add(new("plot", fields));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.ExternalException or OutOfMemoryException)
            {
                // GDI+ also reports malformed/unsupported image data as OutOfMemoryException.
                events.Add(new("notice", new() { ["text"] = "File written: " + name + ". Its preview could not be read: " + error.Message, ["filePath"] = path, ["label"] = name }));
            }
        }
        return events;
    }
}

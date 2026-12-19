#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace StatsDirect.R;

/// <summary>
/// R session data is temporary (Iain's ruling of 19 December 2026, for both platforms): the files the R console, the R pane and the script
/// runner write for themselves, and R's own temporary folders, go when StatsDirect closes, and what a crash or a forced close left goes when
/// StatsDirect next starts.  What the user saves stays: files they name from R, and saved sessions, reports and notebooks.  Only the
/// generated names below are ever removed, and never anything a running StatsDirect may still be using: a leftover goes only when it was
/// last touched before the earliest start of the StatsDirect processes still running, which no file of theirs can be.
/// </summary>
internal static class RHousekeeping
{
    /// <summary>The folders in the temp folder that the R processes StatsDirect starts get as TMPDIR, so R's own temporary folder lies inside.</summary>
    internal const string TempFolderPrefix = "StatsDirect-R-temp-";
    /// <summary>The folders in the temp folder where worksheet data and R exchange data files.</summary>
    internal const string DataFolderPrefix = "StatsDirect-R-data-";

    // The sessions' and the runner's own files in the R folder, by their complete generated names, which are not names a user gives.
    private static readonly Regex SessionFile = new(
        @"^(?:console-(?:plots-)?[0-9a-f]{32}-.+|Rplot-[0-9a-f]{32}-[0-9]+-[0-9]+\.(?:svg|pdf)|(?:continue|script)-[0-9a-f]{32}\.r)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SessionFolder = new(@"^StatsDirect-R-(?:temp|data)-[0-9a-f]{32}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly object sync = new();
    private static readonly HashSet<string> ownIds = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ownFolders = new(StringComparer.OrdinalIgnoreCase);
    private static bool swept;

    /// <summary>A session or run of this process, by the identity (32 hexadecimal digits) in the names of its files in the R folder, which
    /// go when StatsDirect closes.</summary>
    internal static void Own(string id) { lock (sync) ownIds.Add(id); }

    /// <summary>A temporary folder of this process, which goes when StatsDirect closes if its session has not removed it before.</summary>
    internal static void OwnFolder(string path) { lock (sync) ownFolders.Add(path); }

    /// <summary>When StatsDirect starts, in the background: what earlier sessions left.  Once per process, as is <see cref="SweepOnce"/>.</summary>
    internal static void AtStart(string rFolder) => Task.Run(() => SweepOnce(rFolder));

    /// <summary>Before the first R session or run of a process: what earlier sessions left, if StatsDirect's start has not swept already.</summary>
    internal static void SweepOnce(string rFolder)
    {
        lock (sync) { if (swept) return; swept = true; }
        Sweep(rFolder, Path.GetTempPath(), Cutoff(includeThisProcess: true));
    }

    /// <summary>When StatsDirect closes: this process's own session files and folders, then whatever no other running StatsDirect may own.</summary>
    internal static void AtClose(string rFolder)
    {
        string[] ids, folders;
        lock (sync) { ids = ownIds.ToArray(); folders = ownFolders.ToArray(); }
        try
        {
            if (ids.Length > 0 && Directory.Exists(rFolder))
                foreach (FileInfo file in new DirectoryInfo(rFolder).EnumerateFiles())
                    if (SessionFile.IsMatch(file.Name) && ids.Any(id => file.Name.Contains(id, StringComparison.OrdinalIgnoreCase)))
                        Delete(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        foreach (string folder in folders) DeleteFolder(folder);
        Sweep(rFolder, Path.GetTempPath(), Cutoff(includeThisProcess: false));
    }

    /// <summary>
    /// The time (UTC) before which no running StatsDirect can have touched a file of its own: the earliest start among the StatsDirect
    /// processes running, this one counted or not; the end of time when none counts; null, and so nothing swept, when a StatsDirect of this
    /// Windows session cannot say when it started.  Another user's StatsDirect has its own folders and does not count.
    /// </summary>
    internal static DateTime? Cutoff(bool includeThisProcess)
    {
        using Process self = Process.GetCurrentProcess();
        DateTime earliest = DateTime.MaxValue;
        foreach (string name in new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "StatsDirect", self.ProcessName })
            foreach (Process process in Process.GetProcessesByName(name))
                using (process)
                {
                    if (process.Id == self.Id && !includeThisProcess) continue;
                    try
                    {
                        if (process.SessionId != self.SessionId) continue;
                        DateTime started = process.StartTime.ToUniversalTime();
                        if (started < earliest) earliest = started;
                    }
                    catch (InvalidOperationException) { }   // it has ended meanwhile
                    catch (Win32Exception) { return null; }
                }
        return earliest;
    }

    /// <summary>Removes the generated R session files of the R folder, and the R temp and data folders of the temp folder, last touched
    /// before the cutoff; nothing when there is no cutoff.</summary>
    internal static void Sweep(string rFolder, string tempFolder, DateTime? cutoffUtc)
    {
        if (cutoffUtc is not DateTime cutoff) return;
        try
        {
            if (Directory.Exists(rFolder))
                foreach (FileInfo file in new DirectoryInfo(rFolder).EnumerateFiles())
                    if (SessionFile.IsMatch(file.Name) && Touched(file) < cutoff) Delete(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        try
        {
            if (Directory.Exists(tempFolder))
                foreach (DirectoryInfo folder in new DirectoryInfo(tempFolder).EnumerateDirectories("StatsDirect-R-*"))
                    if (SessionFolder.IsMatch(folder.Name) && Touched(folder) < cutoff) DeleteFolder(folder.FullName);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>When the item was last touched: the later of its creation and its last writing.  A copy keeps its original's time of
    /// writing, but is created when it is made.</summary>
    private static DateTime Touched(FileSystemInfo item) => item.CreationTimeUtc > item.LastWriteTimeUtc ? item.CreationTimeUtc : item.LastWriteTimeUtc;

    private static void Delete(FileInfo file)
    {
        try { file.Delete(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Removes a folder and all in it; links inside are removed as links.  A file still held stays, for a later sweep.</summary>
    internal static void DeleteFolder(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        if (!Directory.Exists(path)) lock (sync) ownFolders.Remove(path);
    }
}

/// <summary>
/// A folder of the temp folder that an R process StatsDirect starts gets as TMPDIR, which R takes before TMP and TEMP: R's own temporary
/// folder then lies inside it and goes with it, even when R is stopped by force and cannot remove its own.
/// </summary>
internal sealed class RTempFolder : IDisposable
{
    internal string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), RHousekeeping.TempFolderPrefix + Guid.NewGuid().ToString("N"));

    internal RTempFolder() => RHousekeeping.OwnFolder(Path);

    /// <summary>Makes the folder, if it has gone, and gives it to the process about to start.</summary>
    internal void Give(ProcessStartInfo start)
    {
        Directory.CreateDirectory(Path);
        start.Environment["TMPDIR"] = Path;
    }

    /// <summary>Removes the folder when a process that outlives its starter ends; StatsDirect's close removes it otherwise.</summary>
    internal void DisposeWhenExited(Process process)
    {
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => Dispose();
        if (process.HasExited) Dispose();
    }

    public void Dispose() => RHousekeeping.DeleteFolder(Path);
}

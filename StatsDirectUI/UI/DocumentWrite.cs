using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace StatsDirect.UI;

// Stage in the destination directory so the commit is a same-volume rename.
// A failure anywhere before the rename leaves the previous document intact.
internal static class DocumentWrite
{
    internal static void Save(string destination, Action<string> write)
    {
        string temp = Temporary(destination);
        try { write(temp); Commit(temp, destination); }
        finally { Discard(temp); }
    }

    internal static async Task SaveAsync(string destination, Func<string, Task> write)
    {
        string temp = Temporary(destination);
        try { await write(temp); Commit(temp, destination); }
        finally { Discard(temp); }
    }

    internal static WorkbookSource SaveWorkbook(string destination, Action<string> write, WorkbookSource expected)
    {
        string temp = Temporary(destination);
        try
        {
            write(temp);
            var version = WorkbookSource.Capture(temp);
            Commit(temp, destination, expected);
            return version;
        }
        finally { Discard(temp); }
    }

    private static string Temporary(string destination) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination)),
        ".statsdirect-" + Guid.NewGuid().ToString("N") + Path.GetExtension(destination));

    private static void Discard(string temp)
    {
        try { File.Delete(temp); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void Commit(string temp, string destination, WorkbookSource expected = null)
    {
        using (var stream = new FileStream(temp, FileMode.Open, FileAccess.Write, FileShare.None))
            stream.Flush(flushToDisk: true);
        // Keep a file symlink pointing at the workbook instead of replacing the link itself.
        string target = File.Exists(destination) ? File.ResolveLinkTarget(destination, true)?.FullName ?? destination : destination;
        // MoveFileEx cannot overwrite an open file, even our own check handle.
        // Serialize the check and swap across StatsDirect processes on this PC.
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(target).ToUpperInvariant())));
        using var gate = new Mutex(false, @"Local\StatsDirect-Save-" + key);
        try
        {
            if (!gate.WaitOne(0)) throw new IOException("Another window is saving this file. Please try again.");
        }
        catch (AbandonedMutexException) { /* We acquired it. Check the existing file before replacing it. */ }
        try
        {
            expected?.CheckUnchanged(target);
            File.Move(temp, target, overwrite: true);
        }
        finally { gate.ReleaseMutex(); }
    }
}

// Identify aliases by filesystem identity, and stale data by content (a sync
// client can preserve the time and size).
internal sealed class WorkbookSource
{
    private readonly byte[] hash;
    private readonly (uint volume, ulong id)? identity;
    internal WorkbookSource(FileStream file)
    {
        identity = Identity(file);
        hash = SHA256.HashData(file);
    }

    internal static WorkbookSource Capture(string file)
    {
        using var input = File.OpenRead(file);
        return new WorkbookSource(input);
    }

    internal bool Matches(string original, string candidate)
    {
        if (string.Equals(Path.GetFullPath(original), Path.GetFullPath(candidate), StringComparison.OrdinalIgnoreCase))
            return true;
        if (identity == null) return false;
        try
        {
            using var input = new FileStream(candidate, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Identity(input) == identity;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal void CheckUnchanged(string file)
    {
        try
        {
            using var current = File.OpenRead(file);
            if (!SHA256.HashData(current).AsSpan().SequenceEqual(hash)) throw new WorkbookChangedException();
        }
        catch (FileNotFoundException) { throw new WorkbookChangedException(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Information
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        public uint Volume, HighLength, LowLength, Links, HighId, LowId;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out Information info);

    private static (uint volume, ulong id)? Identity(FileStream file)
    {
        if (!GetFileInformationByHandle(file.SafeFileHandle, out var info) || (info.HighId | info.LowId) == 0) return null;
        return (info.Volume, ((ulong)info.HighId << 32) | info.LowId);
    }
}

internal sealed class WorkbookChangedException() : IOException(
    "The workbook on disk has changed or moved. Save your edits under another name before reopening the file.");

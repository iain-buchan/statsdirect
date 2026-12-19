using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace StatsDirect.UI;

// Stage in the destination directory so the commit is a same-volume rename.
// A failure anywhere before the rename leaves the previous document intact.
// Windows does not let you delete or rename the file where it is, so a save cannot replace it safely (DocumentWrite.CheckReplaceable).
internal sealed class DocumentNotReplaceableException(string path) : UnauthorizedAccessException(
    "StatsDirect cannot save over " + Path.GetFileName(path) + ", because Windows does not let you delete or replace that file. "
    + "The file is unchanged. Use Save As to save under another name or in another folder.");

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

    // The staged file sits beside the document. When the document has access rules of its own (its owner restricted who may
    // open it), the staged file is created with the same rules before anything is written to it, so that the new contents are
    // never open to more people than the document is (Codex's audit, R5).
    internal static string Temporary(string destination)
    {
        string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination)), ".statsdirect-" + Guid.NewGuid().ToString("N") + Path.GetExtension(destination));
        Stage(temp, destination);
        return temp;
    }

    internal static void Stage(string staged, string destination)
    {
        if (!File.Exists(destination)) return;
        CheckReplaceable(destination);
        var current = new FileInfo(destination).GetAccessControl(AccessControlSections.Access);
        var own = current.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier));
        if (own.Count == 0 && !current.AreAccessRulesProtected) return; // inherited rules only: the staged file inherits the same
        if (!current.AreAccessRulesProtected)
        {
            // Explicit rules beside inherited ones, such as a deny: the staged file inherits the folder's rules as the document does and
            // takes its explicit rules before anything is written into it
            using (new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            var staging = new FileInfo(staged).GetAccessControl(AccessControlSections.Access);
            foreach (FileSystemAccessRule rule in own) staging.AddAccessRule(rule);
            new FileInfo(staged).SetAccessControl(staging);
            return;
        }
        var rules = new FileSecurity();
        rules.SetAccessRuleProtection(current.AreAccessRulesProtected, preserveInheritance: false);
        foreach (FileSystemAccessRule rule in own) rules.AddAccessRule(rule);
        using (new FileInfo(staged).Create(FileMode.CreateNew, FileSystemRights.Write, FileShare.None, 4096, FileOptions.None, rules)) { }
    }

    // A document that Windows does not let you delete or rename where it is (Delete denied to you on the file, in a folder that does not
    // let you delete its files, as an administrator may set up a shared drive) cannot be replaced, so its save is refused before
    // anything is written: the document, its access rules and the window's changes are kept, and nothing is left beside it. Writing
    // over it in place instead could leave neither version whole if the save stopped part way (Codex's review). Office needs the same
    // right to save over a file.
    private static void CheckReplaceable(string destination)
    {
        string target = File.ResolveLinkTarget(destination, true)?.FullName ?? destination;
        using SafeFileHandle probe = CreateFile(target, 0x00010000 /* DELETE */, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero);
        if (probe.IsInvalid && Marshal.GetLastWin32Error() == 5 /* ERROR_ACCESS_DENIED */)
            throw new DocumentNotReplaceableException(destination);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);

    // Puts a finished staged file in place of the document. An existing document is replaced by ReplaceFile, which keeps its
    // access rules, attributes and creation time, so a document restricted to its owner stays restricted; if they cannot be
    // kept, nothing is replaced. The document waits under a backup name meanwhile and is put back if the replacement stops part
    // way. A new document is moved into place.
    internal static void Replace(string staged, string destination)
    {
        if (!File.Exists(destination)) { File.Move(staged, destination); return; }
        string backup = staged + ".previous";
        try { File.Replace(staged, destination, backup, ignoreMetadataErrors: false); }
        catch when (!File.Exists(destination) && File.Exists(backup))
        {
            File.Move(backup, destination);
            throw;
        }
        try { File.Delete(backup); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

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
            Replace(temp, target);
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

    // A file read in full through this handle: its identity, and the hash of exactly the bytes read.
    internal WorkbookSource(FileStream file, byte[] content)
    {
        identity = Identity(file);
        hash = SHA256.HashData(content);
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

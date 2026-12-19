using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
// A save that Windows does not let StatsDirect make safely: the file may not be deleted or renamed where it is
// (DocumentWrite.CheckReplaceable), or the new version cannot be given the file's own access rules (DocumentWrite.Exchange).
internal sealed class DocumentNotReplaceableException(string path, string reason = "Windows does not let you delete or replace that file")
    : UnauthorizedAccessException("StatsDirect cannot save over " + Path.GetFileName(path) + ", because " + reason + ". "
    + "The file is unchanged. Use Save As to save under another name or in another folder.")
{
    internal const string RulesLost = "Windows does not let you give the new version that file's own permissions";
}

internal static class DocumentWrite
{
    // Whether a save may replace a file is settled as it starts, when its name has just been chosen: a name that was free then is only
    // ever added. So a file that someone else saves there while StatsDirect prepares its own (a PDF, an R conversion, a large report)
    // is kept, and the save is refused (found by the Mac session and Codex). A caller that prepares its contents before it calls here
    // looks first, and says in `replaces` whether there was a file.
    internal static void Save(string destination, Action<string> write, bool? replaces = null)
    {
        bool mayReplace = replaces ?? File.Exists(destination);
        string temp = Temporary(destination);
        try { write(temp); Commit(temp, destination, mayReplace); }
        finally { Discard(temp); }
    }

    internal static async Task SaveAsync(string destination, Func<string, Task> write, bool? replaces = null)
    {
        bool mayReplace = replaces ?? File.Exists(destination);
        string temp = Temporary(destination);
        try { await write(temp); Commit(temp, destination, mayReplace); }
        finally { Discard(temp); }
    }

    internal static WorkbookSource SaveWorkbook(string destination, Action<string> write, WorkbookSource expected, bool? replaces = null)
    {
        bool mayReplace = expected != null || (replaces ?? File.Exists(destination)); // the version expected is checked as it is replaced
        string temp = Temporary(destination);
        try
        {
            write(temp);
            var version = WorkbookSource.Capture(temp);
            Commit(temp, destination, mayReplace, expected);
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
        FileSecurity current = Rules(destination);
        if (current == null || !HasOwnRules(current)) return; // inherited rules only: the staged file inherits its folder's
        var own = current.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier));
        if (!current.AreAccessRulesProtected)
        {
            // Explicit rules beside inherited ones, such as a deny: the staged file inherits the folder's rules as the document does and
            // takes its explicit rules before anything is written into it
            using (new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            var staging = new FileInfo(staged).GetAccessControl(AccessControlSections.Access);
            foreach (FileSystemAccessRule rule in own) staging.AddAccessRule(rule);
            try { new FileInfo(staged).SetAccessControl(staging); }
            catch (UnauthorizedAccessException)
            {
                Discard(staged);
                throw new DocumentNotReplaceableException(destination, DocumentNotReplaceableException.RulesLost);
            }
            return;
        }
        var rules = new FileSecurity();
        rules.SetAccessRuleProtection(current.AreAccessRulesProtected, preserveInheritance: false);
        foreach (FileSystemAccessRule rule in own) rules.AddAccessRule(rule);
        try { using (new FileInfo(staged).Create(FileMode.CreateNew, FileSystemRights.Write, FileShare.None, 4096, FileOptions.None, rules)) { } }
        catch (UnauthorizedAccessException)
        {
            // a folder may let you make files but not with rules of your choosing; one that does not let you make files says so itself
            using (new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            Discard(staged);
            throw new DocumentNotReplaceableException(destination, DocumentNotReplaceableException.RulesLost);
        }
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

    // Puts a finished staged file in place of the document. A new document is moved into place, which never replaces a file.
    internal static void Replace(string staged, string destination, bool mayReplace = true)
    {
        if (!mayReplace || !File.Exists(destination))
        {
            try { File.Move(staged, destination); return; }
            catch (IOException) when (File.Exists(destination)) { throw Appeared(destination); }
        }
        string backup = staged + ".previous";
        Exchange(staged, destination, backup);
        Discard(backup);
    }

    internal static IOException Appeared(string destination) => new("StatsDirect has not saved " + Path.GetFileName(destination)
        + ", because a file with that name appeared while it was being saved. That file is unchanged. Save again to replace it, or use another name.");

    // Puts the staged file in place of an existing document, which is kept under the backup name. ReplaceFile keeps the document's
    // access rules, attributes and creation time, so a document restricted to its owner stays restricted. If it stops part way the
    // document is put back.
    // Some shared folders let you change their files but not who may open them. There Windows cannot copy the rules, and ReplaceFile
    // would refuse every save over a file, so the replacement goes on without the copy when the rules are settled already, and is
    // refused, with nothing replaced, when the document has rules that the new version would lose.
    internal static void Exchange(string staged, string destination, string backup)
    {
        bool settled = RulesSettled(staged, destination), mayChangeRules = MayChangeRules(staged);
        if (!settled && !mayChangeRules) throw new DocumentNotReplaceableException(destination, DocumentNotReplaceableException.RulesLost);
        try { File.Replace(staged, destination, backup, ignoreMetadataErrors: !mayChangeRules); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!File.Exists(destination) && File.Exists(backup)) File.Move(backup, destination);
            bool inUse = (ex.HResult & 0xFFFF) == 32; // ERROR_SHARING_VIOLATION
            if (!settled || inUse || !MoveOver(staged, destination, backup)) throw;
        }
    }

    // For a disk or share that does not have ReplaceFile, once the rules are settled: a rename over the document, which keeps a copy.
    private static bool MoveOver(string staged, string destination, string backup)
    {
        if (File.GetAttributes(destination).HasFlag(FileAttributes.ReadOnly)) return false;
        try
        {
            File.Copy(destination, backup);
            File.Move(staged, destination, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (File.Exists(staged)) Discard(backup); // the document was not replaced
            return false;
        }
    }

    // Whether Windows need not copy the document's access rules: the disk keeps none, the document has none of its own, so that both
    // files have their folder's, or the staged file was given the same ones (Stage).
    private static bool RulesSettled(string staged, string destination)
    {
        if (File.GetAttributes(destination).HasFlag(FileAttributes.Encrypted) && !File.GetAttributes(staged).HasFlag(FileAttributes.Encrypted)) return false;
        FileSecurity document = Rules(destination);
        if (document == null || !HasOwnRules(document)) return true;
        FileSecurity replacement = Rules(staged);
        return replacement != null && replacement.AreAccessRulesProtected == document.AreAccessRulesProtected && Own(replacement).SequenceEqual(Own(document));

        static IEnumerable<(string, AccessControlType, FileSystemRights)> Own(FileSecurity rules) =>
            rules.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .Select(rule => (rule.IdentityReference.Value, rule.AccessControlType, rule.FileSystemRights));
    }

    private static bool HasOwnRules(FileSecurity rules) => rules.AreAccessRulesProtected
        || rules.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier)).Count > 0;

    // A file's access rules, or null where the disk or share keeps none: FAT32 and exFAT, as on most USB sticks and memory cards.
    private static FileSecurity Rules(string file)
    {
        using (SafeFileHandle handle = CreateFile(file, 0, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero))
            if (!handle.IsInvalid && GetVolumeInformationByHandleW(handle, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero, out uint flags, IntPtr.Zero, 0)
                && (flags & 0x00000008 /* FILE_PERSISTENT_ACLS */) == 0) return null;
        try { return new FileInfo(file).GetAccessControl(AccessControlSections.Access); }
        catch (UnauthorizedAccessException) { throw new DocumentNotReplaceableException(file, DocumentNotReplaceableException.RulesLost); }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException) { return null; }
    }

    // Whether Windows lets you change who may open the staged file, as ReplaceFile does to give it the document's rules.
    private static bool MayChangeRules(string staged)
    {
        using SafeFileHandle probe = CreateFile(staged, 0x00040000 /* WRITE_DAC */, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero);
        return !probe.IsInvalid || Marshal.GetLastWin32Error() != 5 /* ERROR_ACCESS_DENIED */;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetVolumeInformationByHandleW(SafeFileHandle file, IntPtr name, int nameSize, IntPtr serial, IntPtr longest, out uint flags,
        IntPtr system, int systemSize);

    private static void Discard(string temp)
    {
        try { File.Delete(temp); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void Commit(string temp, string destination, bool mayReplace, WorkbookSource expected = null)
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
            Replace(temp, target, mayReplace);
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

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
    // What a save may replace is settled as it starts, when its name has just been chosen (ChosenName). A caller that prepares its
    // contents before it calls here looks first, and passes what it found as `chosen`.
    internal static void Save(string destination, Action<string> write, ChosenName chosen = null)
    {
        chosen ??= new ChosenName(destination);
        string temp = Temporary(destination);
        try { write(temp); Commit(temp, destination, chosen); }
        finally { Discard(temp); }
    }

    internal static async Task SaveAsync(string destination, Func<string, Task> write, ChosenName chosen = null)
    {
        chosen ??= new ChosenName(destination);
        string temp = Temporary(destination);
        try { await write(temp); Commit(temp, destination, chosen); }
        finally { Discard(temp); }
    }

    internal static WorkbookSource SaveWorkbook(string destination, Action<string> write, WorkbookSource expected, ChosenName chosen = null)
    {
        chosen = expected != null ? null : chosen ?? new ChosenName(destination); // the version expected is checked as it is replaced
        string temp = Temporary(destination);
        try
        {
            write(temp);
            var version = WorkbookSource.Capture(temp);
            Commit(temp, destination, chosen, expected);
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
    internal static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);

    // Puts a finished staged file in place of the document, which must still be as it was when its name was `chosen`, or be the version
    // `expected` of an open workbook. A new document is moved into place, which never replaces a file. Without either, as for a file of
    // StatsDirect's own, any version is replaced.
    internal static void Replace(string staged, string destination, ChosenName chosen = null, WorkbookSource expected = null)
    {
        string target = Target(destination);
        using var alone = new Turn(target);
        expected?.CheckUnchanged(target);
        if (!(chosen?.Replaces(target) ?? File.Exists(target)))
        {
            try { File.Move(staged, target); return; }
            catch (IOException) when (File.Exists(target)) { throw ChosenName.Appeared(target); }
        }
        string backup = staged + ".previous";
        Exchange(staged, target, backup);
        Discard(backup);
    }

    // Keep a file symlink pointing at the document instead of replacing the link itself.
    private static string Target(string destination) => File.Exists(destination) ? File.ResolveLinkTarget(destination, true)?.FullName ?? destination : destination;

    // One save at a time looks at a file and replaces it, across StatsDirect processes on this PC. Two that did so at the same moment would
    // both find the version that they are to replace, and the second would discard what the first saved (found by Codex). MoveFileEx cannot
    // overwrite an open file, even our own check handle, so the file itself cannot be held. Release it on the thread that took it, which may
    // take it again meanwhile.
    internal static IDisposable Alone(string file) => new Turn(Target(file));

    private sealed class Turn : IDisposable
    {
        private readonly Mutex gate;

        internal Turn(string file)
        {
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(file).ToUpperInvariant())));
            gate = new Mutex(false, @"Local\StatsDirect-Save-" + key);
            try
            {
                if (gate.WaitOne(0)) return;
            }
            catch (AbandonedMutexException) { return; /* We acquired it. Check the existing file before replacing it. */ }
            gate.Dispose();
            throw new IOException("Another window is saving this file. Please try again.");
        }

        public void Dispose()
        {
            gate.ReleaseMutex();
            gate.Dispose();
        }
    }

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

    internal static void Commit(string temp, string destination, ChosenName chosen, WorkbookSource expected = null)
    {
        using (var stream = new FileStream(temp, FileMode.Open, FileAccess.Write, FileShare.None))
            stream.Flush(flushToDisk: true);
        Replace(temp, destination, chosen, expected);
    }
}

// What was at a name as it was chosen for a save: nothing, or the version of a file that the person agreed to replace. The save puts its
// own file there only while that is still so. A name that was free is only ever added, and a file that has changed since is kept, so a
// save that takes a while (a PDF, an R conversion, a large report) never discards what someone else saves there meanwhile (found by the
// Mac session and Codex). A file deleted meanwhile leaves a free name.
internal sealed class ChosenName
{
    // A version is its contents, as a sync client can keep the time and size. Its size and time have to do for a file that another
    // program has locked, for a large one, as reading it twice could hold up a save to a slow share, and for one that is only in the
    // cloud, as reading it would fetch it, or fail without a connection.
    internal const long ReadInFull = 8L << 20;
    private const FileAttributes Elsewhere = FileAttributes.Offline
        | (FileAttributes)0x00040000 /* RECALL_ON_OPEN */ | (FileAttributes)0x00400000 /* RECALL_ON_DATA_ACCESS */;

    private readonly (long size, DateTime written)? stamp; // null: the name was free
    private readonly WorkbookSource contents;              // null: they were not read

    internal ChosenName(string destination)
    {
        stamp = Stamp(destination, out FileAttributes attributes);
        if (stamp == null || stamp.Value.size > ReadInFull || (attributes & Elsewhere) != 0) return;
        try
        {
            using var input = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            contents = new WorkbookSource(input);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // Whether the save now replaces a file there, or adds one. Refuses when a file is there that the person did not agree to replace.
    internal bool Replaces(string destination)
    {
        var now = Stamp(destination, out _);
        if (now == null) return false;
        if (stamp == null) throw Appeared(destination);
        if (contents == null ? now != stamp : !contents.IsAt(destination))
            throw NotSaved(destination, "that file changed while it was being saved. The changed file is kept.");
        return true;
    }

    internal static IOException Appeared(string destination) =>
        NotSaved(destination, "a file with that name appeared while it was being saved. That file is unchanged.");

    private static IOException NotSaved(string destination, string because) =>
        new("StatsDirect has not saved " + Path.GetFileName(destination) + ", because " + because + " Save again to replace it, or use another name.");

    // Read through a handle, which asks the disk or the share itself: by name, Windows may answer for a share from some seconds ago.
    // A handle for the attributes alone neither fetches a file from the cloud nor minds that another program has it locked.
    private static (long size, DateTime written)? Stamp(string file, out FileAttributes attributes)
    {
        attributes = 0;
        using SafeFileHandle handle = DocumentWrite.CreateFile(file, 0x00000080 /* FILE_READ_ATTRIBUTES */, FileShare.ReadWrite | FileShare.Delete,
            IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        attributes = File.GetAttributes(handle);
        return (RandomAccess.GetLength(handle), File.GetLastWriteTimeUtc(handle));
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
        if (!IsAt(file)) throw new WorkbookChangedException();
    }

    // Whether the file there holds exactly these contents. Nobody can write to it while it is read.
    internal bool IsAt(string file)
    {
        try
        {
            using var current = File.OpenRead(file);
            return SHA256.HashData(current).AsSpan().SequenceEqual(hash);
        }
        catch (FileNotFoundException) { return false; }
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

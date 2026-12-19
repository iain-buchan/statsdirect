#nullable enable
using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace StatsDirect.Utilities;

/// <summary>
/// Temporary directories created by StatsDirect. The open, exclusive lease is the ownership test.
/// A process crash closes it. Neither a timestamp nor a name in a user's working folder proves ownership.
/// </summary>
internal static class TemporaryWorkspace
{
    private const string Marker = ".statsdirect-lease";
    private static readonly ConcurrentDictionary<string, FileStream> Leases = new(StringComparer.OrdinalIgnoreCase);
    internal static string Root => Path.Combine(Path.GetTempPath(), "StatsDirect.work.v1");

    // Bind the marker to the original path and user. A copied directory is not ours to clean up.
    private static byte[] Identity(string path) => SHA256.HashData(Encoding.UTF8.GetBytes(
        string.Join('\n', Environment.MachineName, Environment.UserDomainName, Environment.UserName, Path.GetFullPath(path))));

    private static bool Link(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    internal static string Create(string prefix)
    {
        string root = Directory.CreateDirectory(Root).FullName;
        if (Link(root)) throw new IOException("The temporary workspace is a link. Choose a local temporary folder.");
        string folder = Path.Combine(root, prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        if (Link(folder)) throw new IOException("The temporary directory has been redirected.");
        string marker = Path.Combine(folder, Marker);
        FileStream? lease = null;
        try
        {
            lease = new FileStream(marker, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            lease.Write(Identity(folder));
            lease.Flush();
            if (!Leases.TryAdd(folder, lease)) throw new IOException("Temporary directory is in use.");
            return folder;
        }
        catch
        {
            try
            {
                if (lease != null) { lease.Dispose(); File.Delete(marker); }
                Directory.Delete(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    // Never expose an apparently abandoned workspace if the parent is interrupted between
    // Process.Start and recording which external process now needs the files.
    internal static Process StartExternal(string folder, ProcessStartInfo info)
    {
        if (!Leases.TryGetValue(folder, out var lease)) throw new IOException("The temporary workspace is no longer available.");
        try
        {
            lease.WriteByte(0);
            lease.Flush(true);
            var child = Process.Start(info) ?? throw new IOException("The external program could not be started.");
            Transfer(folder, child);
            return child;
        }
        catch
        {
            if (Leases.ContainsKey(folder)) lease.SetLength(32);
            throw;
        }
    }

    // A third-party program may outlive us. The identity of that process must survive a normal app exit.
    private static void Transfer(string folder, Process child)
    {
        if (!Leases.TryRemove(folder, out var lease)) return;
        using (lease)
        {
            try
            {
                lease.Position = 32;
                using var writer = new BinaryWriter(lease, Encoding.UTF8, leaveOpen: true);
                // An incomplete handoff must never qualify as a retired directory.
                writer.Write(child.Id);
                writer.Write(child.StartTime.ToUniversalTime().Ticks);
                writer.Flush();
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or IOException or UnauthorizedAccessException)
            {
                // A child can finish before its start time can be read. Leave uncertain transfers alone.
            }
        }
    }

    internal static void Release(string folder)
    {
        if (Leases.TryRemove(folder, out var lease))
        {
            lease.Dispose();
            Reclaim(folder);
        }
    }

    internal static void ReleaseOwned(string prefix)
    {
        foreach (string folder in Leases.Keys)
            if (Path.GetFileName(folder).StartsWith(prefix, StringComparison.Ordinal)) Release(folder);
    }

    internal static void Sweep(string prefix)
    {
        try
        {
            if (!Directory.Exists(Root) || Link(Root)) return;
            foreach (string folder in Directory.EnumerateDirectories(Root, prefix + "*"))
            {
                string name = Path.GetFileName(folder);
                if (name.StartsWith(prefix, StringComparison.Ordinal) &&
                    Guid.TryParseExact(name.AsSpan(prefix.Length), "N", out _)) Reclaim(folder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void Reclaim(string folder)
    {
        try
        {
            string marker = Path.Combine(folder, Marker);
            if (Link(folder) || Link(marker)) return;
            using (var file = new FileStream(marker, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                if (file.Length is not (32 or 44)) return;
                using var reader = new BinaryReader(file);
                if (!reader.ReadBytes(32).AsSpan().SequenceEqual(Identity(folder))) return;
                if (file.Length == 44)
                {
                    int id = reader.ReadInt32();
                    long started = reader.ReadInt64();
                    if (id <= 0 || started <= 0) return;
                    try
                    {
                        using var child = Process.GetProcessById(id);
                        if (child.StartTime.ToUniversalTime().Ticks == started) return;
                    }
                    catch (ArgumentException) { } // no process has this PID now
                    catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException) { return; }
                }
                // The marker stays locked until all payloads are gone. If a file is held, leave the marker for a retry.
                foreach (string path in Directory.EnumerateFileSystemEntries(folder))
                {
                    if (path.Equals(marker, StringComparison.OrdinalIgnoreCase)) continue;
                    if (Directory.Exists(path)) Directory.Delete(path, recursive: !Link(path));
                    else File.Delete(path);
                }
            }
            File.Delete(marker);
            Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static void ReclaimTransferred(string folder) => Reclaim(folder);
}

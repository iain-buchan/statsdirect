using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace StatsDirect.UI.Learning;

/// <summary>
/// Google's sign-in for Gemini, kept for the current Windows user from one session to the next until Disconnect, as the other
/// providers keep theirs. Google's program writes its sign-in files into the connection's private folder. They are kept here
/// as DPAPI ciphertext only, and put back into the next connection's private folder. Nothing in them is read, shown or logged.
/// </summary>
internal sealed class GeminiSignInStore(string folder)
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("StatsDirect Google Gemini sign-in v1");
    // Google's program names its sign-in files so, as seen on 21 December 2026. Under any other name nothing is kept,
    // and each connection asks for the sign-in as before.
    private const string Prefix = "antigravity-oauth-token";
    private const int Most = 8, Largest = 65536;
    private string SavedPath => Path.Combine(folder, "gemini-sign-in.bin");
    internal bool Exists => File.Exists(SavedPath);
    private static string Home(string profile) => Path.Combine(profile, ".gemini", "antigravity-cli");
    private static bool Named(string name) => name.Length <= 80 && name.StartsWith(Prefix, StringComparison.Ordinal)
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Keeps the sign-in files of a connection's private folder. False when there is none to keep, or it could not be kept.</summary>
    internal bool Save(string profile)
    {
        var clear = new MemoryStream();
        try
        {
            var home = new DirectoryInfo(Home(profile));
            if (!home.Exists || home.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            var files = home.GetFiles(Prefix + "*").Where(file => Named(file.Name) && !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                .OrderBy(file => file.Name, StringComparer.Ordinal).Take(Most + 1).ToArray();
            if (files.Length is 0 or > Most) return false;
            bool any = false;
            using (var writer = new BinaryWriter(clear, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(files.Length);
                foreach (var file in files)
                {
                    // Google's program may have the file open.
                    using var source = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    if (source.Length > Largest) return false;
                    var bytes = new byte[(int)source.Length];
                    source.ReadExactly(bytes);
                    any |= bytes.Length > 0;
                    writer.Write(file.Name);
                    writer.Write(bytes.Length);
                    writer.Write(bytes);
                    CryptographicOperations.ZeroMemory(bytes);
                }
            }
            if (!any) return false;
            var all = clear.ToArray();
            byte[] encrypted;
            try { encrypted = ProtectedData.Protect(all, Entropy, DataProtectionScope.CurrentUser); }
            finally { CryptographicOperations.ZeroMemory(all); }
            Directory.CreateDirectory(folder);
            string temporary = SavedPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, encrypted);
                File.Move(temporary, SavedPath, true);
                return true;
            }
            finally { File.Delete(temporary); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or NotSupportedException) { return false; }
        finally { CryptographicOperations.ZeroMemory(clear.GetBuffer()); }
    }

    /// <summary>
    /// Puts the kept sign-in files into a new connection's private folder. False when none is kept or it could not be used.
    /// A kept sign-in that cannot be read is removed: Google's page then opens as at a first connection.
    /// </summary>
    internal bool Restore(string profile)
    {
        byte[] clear = null;
        var written = new List<string>();
        try
        {
            byte[] encrypted;
            using (var file = new FileStream(SavedPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                if (file.Length is <= 0 or > 1 << 20) throw new InvalidDataException();
                encrypted = new byte[(int)file.Length];
                file.ReadExactly(encrypted);
            }
            clear = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
            using var reader = new BinaryReader(new MemoryStream(clear, false), Encoding.UTF8);
            int count = reader.ReadInt32();
            if (count is < 1 or > Most) throw new InvalidDataException();
            var files = new List<(string Name, byte[] Bytes)>();
            for (int i = 0; i < count; i++)
            {
                string name = reader.ReadString();
                int length = reader.ReadInt32();
                if (!Named(name) || length is < 0 or > Largest || files.Any(file => file.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException();
                var bytes = reader.ReadBytes(length);
                if (bytes.Length != length) throw new InvalidDataException();
                files.Add((name, bytes));
            }
            if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException();
            string home = Home(profile);
            Directory.CreateDirectory(home);
            foreach (var (name, bytes) in files)
            {
                // The folder is new: a file already there is not this connection's own.
                string path = Path.Combine(home, name);
                using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    written.Add(path);
                    target.Write(bytes);
                }
                CryptographicOperations.ZeroMemory(bytes);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or InvalidDataException
            or ArgumentException or NotSupportedException)
        {
            foreach (string path in written)
                try { File.Delete(path); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            // Unreadable, as distinct from absent or busy for a moment.
            if (ex is CryptographicException or InvalidDataException or EndOfStreamException or ArgumentException) Remove();
            return false;
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    /// <summary>Forgets the kept sign-in. False when the file is still there.</summary>
    internal bool Remove()
    {
        for (int attempt = 0; ; attempt++)
            try
            {
                File.Delete(SavedPath);
                return true;
            }
            catch (DirectoryNotFoundException) { return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 4) return false;
                Thread.Sleep(100);
            }
    }
}

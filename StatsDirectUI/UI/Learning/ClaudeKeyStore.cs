using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace StatsDirect.UI.Learning;

internal sealed class ClaudeKeyChangedException() : InvalidOperationException(
    "The saved Claude key changed in another window. Check AI Options and try again.");

/// <summary>One workspace key for the current Windows user. Only DPAPI ciphertext ever reaches the filesystem.</summary>
internal sealed class ClaudeKeyStore(string folder)
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("StatsDirect Claude API key v1");
    private string KeyPath => Path.Combine(folder, "claude-key.bin");
    internal bool Exists => File.Exists(KeyPath);

    // Compare the protected file, never the plaintext, across an asynchronous verification.
    // A damaged file can still be replaced or removed deliberately.
    internal string Version()
    {
        try
        {
            using var file = new FileStream(KeyPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return file.Length > 16384 ? "invalid" : Convert.ToHexString(SHA256.HashData(file));
        }
        catch (FileNotFoundException) { return ""; }
        catch (DirectoryNotFoundException) { return ""; }
        catch (Exception) { throw new InvalidOperationException("Could not check the saved Claude API key."); }
    }

    // Serialise only the final local comparison and update. Never hold a lock while contacting Anthropic.
    private FileStream BeginChange(string expected)
    {
        Directory.CreateDirectory(folder);
        var held = new FileStream(KeyPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
            1, FileOptions.DeleteOnClose);
        try
        {
            if (expected != null && Version() != expected) throw new ClaudeKeyChangedException();
            return held;
        }
        catch { held.Dispose(); throw; }
    }

    internal string Load()
    {
        byte[] clear = null;
        try
        {
            using var file = new FileStream(KeyPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length is <= 0 or > 16384) throw new InvalidDataException();
            var encrypted = new byte[(int)file.Length];
            file.ReadExactly(encrypted);
            clear = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
            return ClaudeClient.ValidateKey(Encoding.UTF8.GetString(clear));
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception)
        {
            throw new InvalidOperationException("The saved Claude API key could not be read. Remove or replace it in AI Options.");
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    internal string Save(string key, string expected = null)
    {
        byte[] clear = Encoding.UTF8.GetBytes(ClaudeClient.ValidateKey(key));
        try
        {
            var encrypted = ProtectedData.Protect(clear, Entropy, DataProtectionScope.CurrentUser);
            using var held = BeginChange(expected);
            string temporary = KeyPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, encrypted);
                File.Move(temporary, KeyPath, true);
                return Convert.ToHexString(SHA256.HashData(encrypted));
            }
            finally { File.Delete(temporary); }
        }
        catch (ClaudeKeyChangedException) { throw; }
        catch (Exception)
        {
            throw new InvalidOperationException("Could not protect and save the Claude API key for this Windows user.");
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    internal void Remove(string expected = null)
    {
        try
        {
            using var held = BeginChange(expected);
            File.Delete(KeyPath);
        }
        catch (ClaudeKeyChangedException) { throw; }
        catch (DirectoryNotFoundException) { }
        catch (Exception)
        {
            throw new InvalidOperationException("Could not remove the saved Claude API key. Close other StatsDirect windows and try again.");
        }
    }
}

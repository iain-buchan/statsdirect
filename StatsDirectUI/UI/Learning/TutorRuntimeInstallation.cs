using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI.Learning;

internal readonly record struct TutorInstallProgress(string Stage, long Received = 0, long? Total = null);

/// <summary>Installs the reviewed official runtime on demand, separately from account data.
/// Update the archive and extracted-file pins together after reviewing a new release.</summary>
internal sealed class TutorRuntimeInstallation
{
    internal const string Version = "0.177.1";
    internal const string Sha256 = "b7f015dde4ef5a901520f8859e96a4934af1ee7ada4a13010ee8e636d6fb31b8";
    internal const long DownloadBytes = 162936333;
    internal static readonly Uri DownloadUri = new("https://github.com/openai/codex/releases/download/rust-v" + Version + "/codex-app-server-package-x86_64-pc-windows-msvc.tar.gz");
    private static readonly Dictionary<string, (long Size, string Hash)> Files = new(StringComparer.Ordinal)
    {
        ["codex-package.json"] = (283, "be2e23491fdafba265db0620c6d4291fae46d4772eb20f0cdb446074cd3662c2"),
        ["bin/codex-app-server.exe"] = (300741424, "e15923a9bf1066ca872e349633d0ded23463f35f8fd371c4bbfa1106285ee597"),
        ["bin/codex-code-mode-host.exe"] = (67985712, "bb18ce745c9572de1d9a04f4d72015fe8c17ecad2ea1fdf6739773266a445762"),
        ["bin/codex-exec-server.exe"] = (86953776, "bc085534878d652244ce3d0b08422ded3ad0f61a78ff885ca705e5bcba42f637"),
        ["codex-path/rg.exe"] = (4074496, "a140ac0ec5346e6aa59e13bdb09f001237632bafcede54c13b885e08efcecf64"),
        ["codex-resources/codex-command-runner.exe"] = (2278192, "4db556bedc4e4063cf422466129d28e239f0c0a54beddef1c46bec47b8827aa8"),
        ["codex-resources/codex-windows-sandbox-setup.exe"] = (8751920, "d42c68044fd900bec1d8f9a4d7eb9ed1de82460715ad7a0b4d5a5e19c73309b3"),
        ["LICENSE"] = (10926, "d17f227e4df5da1600391338865ce0f3055211760a36688f816941d58232d8dc"),
        ["NOTICE"] = (242, "9d71575ecfd9a843fc1677b0efb08053c6ba9fd686a0de1a6f5382fd3c220915")
    };
    private readonly string root, notices;
    internal string DirectoryPath => Path.Combine(root, Version + "-" + Sha256[..12]);
    internal string Executable => Path.Combine(DirectoryPath, "bin", "codex-app-server.exe");
    private string Marker => Path.Combine(DirectoryPath, "STATSDIRECT-RUNTIME.sha256");
    internal TutorRuntimeInstallation(string root, string notices)
    { this.root = Path.GetFullPath(root); this.notices = notices; }

    // This cheap check never downloads or starts a process. Full hashes are checked
    // before launching the runtime, and incomplete installations have no marker.
    internal bool IsInstalled
    {
        get
        {
            try
            {
                if (!File.Exists(Marker) || new FileInfo(Marker).Length != Sha256.Length || File.ReadAllText(Marker) != Sha256) return false;
                foreach (var (name, pin) in Files)
                    if (!File.Exists(Path.Combine(DirectoryPath, name)) || new FileInfo(Path.Combine(DirectoryPath, name)).Length != pin.Size) return false;
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
    internal async Task<bool> IsValidAsync(CancellationToken token)
    {
        if (!IsInstalled) return false;
        try { await VerifyFilesAsync(DirectoryPath, token).ConfigureAwait(false); return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
    internal static async Task VerifyHashAsync(string path, string hash, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        string actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false));
        if (!actual.Equals(hash, StringComparison.OrdinalIgnoreCase)) throw new IOException("The ChatGPT component failed its integrity check. Please retry the download.");
    }
    private static async Task VerifyFilesAsync(string folder, CancellationToken token)
    {
        foreach (var (name, pin) in Files)
        {
            string path = Path.Combine(folder, name);
            if (!File.Exists(path) || new FileInfo(path).Length != pin.Size) throw new IOException("The ChatGPT component is incomplete. Please retry the download.");
            await VerifyHashAsync(path, pin.Hash, token).ConfigureAwait(false);
        }
    }
    internal static bool AllowedDownloadUri(Uri uri) => uri != null && uri.Scheme == "https" && uri.UserInfo.Length == 0 && uri.IsDefaultPort &&
        (uri.Host == "github.com" || uri.Host == "release-assets.githubusercontent.com" || uri.Host == "objects.githubusercontent.com");

    internal async Task InstallAsync(HttpClient client, IProgress<TutorInstallProgress> progress, CancellationToken token)
    {
        Directory.CreateDirectory(root);
        progress?.Report(new("Checking ChatGPT component…"));
        // A file lock also serialises independent StatsDirect processes. Cancellation
        // while waiting never interrupts another process's installation.
        await using var installLock = await AcquireLockAsync(token).ConfigureAwait(false);
        if (await IsValidAsync(token).ConfigureAwait(false)) return;
        string stage = Path.Combine(root, ".install-" + Guid.NewGuid().ToString("N"));
        string archive = Path.Combine(stage, "runtime.tar.gz"), unpacked = Path.Combine(stage, "unpacked");
        Directory.CreateDirectory(unpacked);
        try
        {
            await DownloadAsync(client, archive, progress, token).ConfigureAwait(false);
            progress?.Report(new("Verifying download…"));
            await VerifyHashAsync(archive, Sha256, token).ConfigureAwait(false);
            progress?.Report(new("Installing ChatGPT component…"));
            await ExtractAsync(archive, unpacked, token).ConfigureAwait(false);
            foreach (string name in new[] { "LICENSE", "NOTICE" }) File.Copy(Path.Combine(notices, name), Path.Combine(unpacked, name));
            await VerifyFilesAsync(unpacked, token).ConfigureAwait(false);
            progress?.Report(new("Checking OpenAI publisher…"));
            VerifySignature(Path.Combine(unpacked, "bin", "codex-app-server.exe"));
            token.ThrowIfCancellationRequested();
            await File.WriteAllTextAsync(Path.Combine(unpacked, "STATSDIRECT-RUNTIME.sha256"), Sha256, token).ConfigureAwait(false);
            // Only a complete, verified tree becomes visible. Keep the previous tree
            // until the move succeeds; never touch credentials or a different version.
            string previous = Path.Combine(stage, "previous");
            bool replaced = Directory.Exists(DirectoryPath);
            if (replaced) Directory.Move(DirectoryPath, previous);
            try { Directory.Move(unpacked, DirectoryPath); }
            catch { if (replaced) Directory.Move(previous, DirectoryPath); throw; }
            progress?.Report(new("ChatGPT component ready"));
        }
        finally { DeleteStage(stage); }
    }
    private async Task<FileStream> AcquireLockAsync(CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try { return new FileStream(Path.Combine(root, "install.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33) { await Task.Delay(200, token).ConfigureAwait(false); }
        }
    }
    internal static async Task DownloadAsync(HttpClient client, string path, IProgress<TutorInstallProgress> progress, CancellationToken token)
    {
        // GitHub release assets redirect to a signed CDN URL. Follow only reviewed
        // HTTPS hosts; the archive pin remains the authority for the downloaded bytes.
        Uri uri = DownloadUri;
        for (int redirects = 0; redirects <= 5; redirects++)
        {
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (!AllowedDownloadUri(response.RequestMessage?.RequestUri ?? uri)) throw new IOException("Unexpected ChatGPT download location.");
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                Uri next = response.Headers.Location;
                if (next != null && !next.IsAbsoluteUri) next = new Uri(uri, next);
                if (!AllowedDownloadUri(next)) throw new IOException("Unexpected ChatGPT download location.");
                uri = next; continue;
            }
            if (response.StatusCode != HttpStatusCode.OK) throw new IOException("The ChatGPT component could not be downloaded. Check your internet connection or organisation's download policy, then retry.");
            long? total = response.Content.Headers.ContentLength;
            if (total.HasValue && total != DownloadBytes) throw new IOException("The ChatGPT download has an unexpected size. Please retry.");
            progress?.Report(new("Downloading ChatGPT component", 0, DownloadBytes));
            await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
            byte[] buffer = new byte[81920]; long received = 0;
            var throttle = Stopwatch.StartNew();
            int count;
            while ((count = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
            {
                received += count;
                if (received > DownloadBytes) throw new IOException("The ChatGPT download has an unexpected size.");
                await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                if (throttle.ElapsedMilliseconds >= 100) { progress?.Report(new("Downloading ChatGPT component", received, DownloadBytes)); throttle.Restart(); }
            }
            if (received != DownloadBytes) throw new IOException("The ChatGPT download was incomplete. Please retry.");
            progress?.Report(new("Downloading ChatGPT component", received, DownloadBytes));
            return;
        }
        throw new IOException("Too many redirects downloading the ChatGPT component. Please retry.");
    }
    internal static async Task ExtractAsync(string archive, string destination, CancellationToken token)
    {
        await using var file = File.OpenRead(archive);
        await using var gzip = new GZipStream(file, CompressionMode.Decompress);
        await using var reader = new TarReader(gzip);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int entries = 0;
        TarEntry entry;
        while ((entry = await reader.GetNextEntryAsync(false, token).ConfigureAwait(false)) != null)
        {
            if (++entries > 16) throw new IOException("Unexpected files in the ChatGPT package.");
            string name = entry.Name;
            if (entry.EntryType == TarEntryType.Directory && name is "bin/" or "codex-path/" or "codex-resources/") continue;
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || !Files.TryGetValue(name, out var pin) || name is "LICENSE" or "NOTICE" || !seen.Add(name) || entry.Length != pin.Size)
                throw new IOException("Unexpected file in the ChatGPT package.");
            string path = Path.Combine(destination, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
            await entry.DataStream.CopyToAsync(output, token).ConfigureAwait(false);
        }
        if (seen.Count != Files.Count - 2) throw new IOException("The ChatGPT package is incomplete.");
    }
    // StatsDirect uses one version of the component. Each update used to leave the version before it behind, about 440 MB
    // a time. Folders that StatsDirect installed here under another version are removed once this version is in place:
    // those named version-hash whose marker names the same package.
    private static readonly Regex ComponentFolder = new(@"^\d+\.\d+\.\d+-[0-9a-f]{12}$", RegexOptions.CultureInvariant);
    // Only the names StatsDirect itself gives a staging folder: the prefix and a new identifier of 32 digits.
    private static readonly Regex StagingFolder = new(@"\A\.(install|remove)-[0-9a-f]{32}\z", RegexOptions.CultureInvariant);
    private int tidying;
    /// <summary>Removes earlier components in the background, once for this object. It never waits and never fails.</summary>
    internal Task RemoveSupersededAsync() => Interlocked.Exchange(ref tidying, 1) == 1 ? Task.CompletedTask : Task.Run(RemoveSuperseded);
    internal void RemoveSuperseded()
    {
        try
        {
            if (!IsInstalled) return;
            // Not waited for. While it is held here no StatsDirect is installing, so every staging folder is a leftover.
            using var installLock = new FileStream(Path.Combine(root, "install.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            foreach (string found in Directory.GetDirectories(root))
            {
                string path = found, name = Path.GetFileName(found);
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
                if (!StagingFolder.IsMatch(name))
                {
                    if (!ComponentFolder.IsMatch(name) || !Earlier(name) || !MarkedAs(path, name) || InUse(path)) continue;
                    // Renamed first, so that a removal that is cut short never leaves half a component under its own name.
                    path = Path.Combine(root, ".remove-" + Guid.NewGuid().ToString("N"));
                    try { Directory.Move(found, path); }
                    catch (IOException) { continue; }
                    catch (UnauthorizedAccessException) { continue; }
                }
                try { Directory.Delete(path, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    // Earlier by its numbers, so that 0.99.0 comes before 0.177.1. A later version, or this version from another package,
    // is the download of another StatsDirect on this account and stays.
    private static bool Earlier(string name) =>
        System.Version.TryParse(name[..name.LastIndexOf('-')], out var found) && found < System.Version.Parse(Version);
    // StatsDirect's marker holds the package's hash, and the folder's name ends with the start of that hash.
    private static bool MarkedAs(string folder, string name)
    {
        try
        {
            var marker = new FileInfo(Path.Combine(folder, "STATSDIRECT-RUNTIME.sha256"));
            if (!marker.Exists || marker.Length != 64 || (marker.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            string hash = File.ReadAllText(marker.FullName);
            return Regex.IsMatch(hash, @"\A[0-9a-f]{64}\z", RegexOptions.CultureInvariant) && hash.StartsWith(name[(name.LastIndexOf('-') + 1)..], StringComparison.Ordinal);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
    // A component with a program still running stays whole. Windows would let its folder be renamed, but the program keeps
    // its own file open, so that file cannot be opened here for writing with nothing shared.
    private static bool InUse(string folder)
    {
        var all = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (string file in Directory.EnumerateFiles(folder, "*", all))
        {
            try { using var probe = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
        }
        return false;
    }
    private void DeleteStage(string path)
    {
        // Cleanup is restricted to this attempt's direct child of the runtime root.
        if (Path.GetDirectoryName(Path.GetFullPath(path)) != root || !Path.GetFileName(path).StartsWith(".install-", StringComparison.Ordinal)) throw new IOException("Invalid installation cleanup path.");
        try { Directory.Delete(path, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
    internal static void VerifySignature(string path)
    {
        var file = new TrustFile { Size = (uint)Marshal.SizeOf<TrustFile>(), Path = path };
        IntPtr memory = Marshal.AllocHGlobal(Marshal.SizeOf<TrustFile>());
        try
        {
            Marshal.StructureToPtr(file, memory, false);
            var data = new TrustData { Size = (uint)Marshal.SizeOf<TrustData>(), Ui = 2, UnionChoice = 1, File = memory, Revocation = 1, Flags = 0x80 };
            Guid action = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            int result = WinVerifyTrust(new IntPtr(-1), ref action, ref data);
#pragma warning disable SYSLIB0057
            using var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            if (result != 0 || certificate.GetNameInfo(X509NameType.SimpleName, false) != "OpenAI OpCo, LLC")
                throw new IOException("The ChatGPT component's OpenAI publisher signature could not be verified. Please retry.");
        }
        finally { Marshal.DestroyStructure<TrustFile>(memory); Marshal.FreeHGlobal(memory); }
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TrustFile { internal uint Size; [MarshalAs(UnmanagedType.LPWStr)] internal string Path; internal IntPtr Handle, Subject; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TrustData { internal uint Size; internal IntPtr Policy, Client; internal uint Ui, Revocation, UnionChoice; internal IntPtr File; internal uint State; internal IntPtr StateData, Url; internal uint Flags, Context; internal IntPtr SignatureSettings; }
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
}

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI.Learning;

/// <summary>
/// Gets Google's Antigravity CLI for this Windows account when Continue with Google finds none, as the ChatGPT component
/// is got at its first sign-in (Iain, 22 December 2026: "Why make this more difficult than the OpenAI autoinstall?").
/// It does what Google's own installer does (https://antigravity.google/cli/install.ps1, as read on that day): it reads
/// Google's release list for this kind of processor, downloads the one program file that the list names, compares its
/// SHA-512 with the list's, and puts the file where Google's installer puts it. Beyond Google's installer, the file is
/// put there only if Google signed it. Unlike Google's installer it does not then run the program's own "install" step,
/// which prepares the user's terminal: StatsDirect starts the program itself, in a private folder, and changes nothing
/// else on the computer. A program that is already there is never replaced: Google's CLI updates itself.
/// </summary>
internal sealed class AntigravityInstallation
{
    /// <summary>Where Google's installer reads the release list.</summary>
    internal const string ReleaseHost = "antigravity-cli-auto-updater-974169037036.us-central1.run.app";
    /// <summary>The most that the release list and the program may hold. The program of version 1.6.2 has about 325 MB.</summary>
    internal const long LargestList = 64 * 1024, LargestProgram = 1L << 30;
    internal const string Unreachable = "Google's release list for the Antigravity CLI could not be read. Check your internet connection or your organisation's download policy, then retry.";
    internal const string Unexpected = "Google's release list for the Antigravity CLI is not as StatsDirect expects. Install the Antigravity CLI from Google's Get started page instead (see Help).";
    internal const string NotDownloaded = "The Antigravity CLI could not be downloaded. Check your internet connection or your organisation's download policy, then retry.";
    internal const string Stalled = "The download stopped. Check your internet connection, then retry.";
    internal const string WrongChecksum = "The download does not match Google's checksum, so StatsDirect has not installed it. Please retry.";
    internal const string NotSigned = "The downloaded program is not signed by Google, so StatsDirect has not installed it.";
    internal const string NoSuchProcessor = "Google offers the Antigravity CLI for 64-bit Intel, AMD and ARM processors only.";
    internal const string Ready = "Antigravity CLI ready";

    private readonly string root;
    private readonly Func<string, string> signer;
    /// <summary>Where the program belongs: the place that Google's installer uses, where StatsDirect looks for it.</summary>
    internal string Program { get; }
    /// <summary>The checks answer in Google's place. StatsDirect itself asks Google, and follows a new address only by its own rule.</summary>
    internal Func<HttpMessageHandler> Handler { get; init; } = () => new HttpClientHandler { AllowAutoRedirect = false };
    /// <summary>How long a download may bring nothing before it counts as stopped.</summary>
    internal TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>The computer's own processor, as Google's installer takes it, also where StatsDirect itself runs translated.</summary>
    internal Architecture Processor { get; init; } = RuntimeInformation.OSArchitecture;

    /// <param name="root">StatsDirect's own folder for the download while it is checked. Nothing of the download remains there.</param>
    /// <param name="program">The checks name their own place. StatsDirect itself uses the installed one.</param>
    /// <param name="signer">The name on the certificate that signed a file, or null.</param>
    internal AntigravityInstallation(string root, string program = null, Func<string, string> signer = null)
    {
        this.root = root;
        Program = program ?? AntigravityProcess.InstalledProgram;
        this.signer = signer ?? UpdateInstallerCheck.Signer;
    }

    internal bool IsInstalled => File.Exists(Program);

    internal Uri ReleaseList => Processor switch
    {
        Architecture.X64 => new("https://" + ReleaseHost + "/manifests/windows_amd64.json"),
        Architecture.Arm64 => new("https://" + ReleaseHost + "/manifests/windows_arm64.json"),
        _ => null
    };

    /// <summary>
    /// Google's own places, over HTTPS. The release list of 22 December 2026 names storage.googleapis.com. The others
    /// are that storage by its other address, Google's download servers and those that they pass a download on to. The
    /// place is a first check only, since anyone can keep files in Google's storage: the checksum and Google's signature
    /// decide.
    /// </summary>
    internal static bool GooglesAddress(Uri uri) => uri is { IsAbsoluteUri: true, IsDefaultPort: true } && uri.Scheme == "https" && uri.UserInfo.Length == 0
        && (uri.Host is ReleaseHost or "storage.googleapis.com" or "dl.google.com" or "antigravity.google"
            || new[] { ".storage.googleapis.com", ".antigravity.google", ".gvt1.com" }.Any(end => uri.Host.EndsWith(end, StringComparison.Ordinal)));

    /// <summary>The set-up window for Google's Antigravity CLI: the window in which the ChatGPT component is got.</summary>
    internal frmInstallTutor SetupWindow() => new(async (updates, token) =>
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromMinutes(60));
        try { await Task.Run(() => InstallAsync(updates, limit.Token), limit.Token); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new TimeoutException("The download took too long. Check your connection and retry."); }
    }, "Set up Google Gemini", frmInstallTutor.GeminiIntro, "Preparing the Antigravity CLI…", "Google Gemini setup could not finish: ");

    internal async Task InstallAsync(IProgress<TutorInstallProgress> progress, CancellationToken token)
    {
        if (IsInstalled) return;
        Uri list = ReleaseList ?? throw new IOException(NoSuchProcessor);
        Directory.CreateDirectory(root);
        progress?.Report(new("Reading Google's release list…"));
        // A file lock also keeps two StatsDirect windows or processes from installing at once.
        await using var installLock = await AcquireLockAsync(token).ConfigureAwait(false);
        if (IsInstalled) return;
        // Under the lock nothing else is installing here: what an interrupted installation left behind goes.
        foreach (string left in Directory.GetDirectories(root, ".install-*")) DeleteStage(left);
        string stage = Path.Combine(root, ".install-" + Guid.NewGuid().ToString("N")), staged = Path.Combine(stage, "agy.exe");
        Directory.CreateDirectory(stage);
        try
        {
            using var client = new HttpClient(Handler());
            var (address, sha512) = await ReadReleaseAsync(client, list, token).ConfigureAwait(false);
            await DownloadAsync(client, address, staged, progress, token).ConfigureAwait(false);
            progress?.Report(new("Verifying download…"));
            if (!string.Equals(await HashAsync(staged, token).ConfigureAwait(false), sha512, StringComparison.OrdinalIgnoreCase))
                throw new IOException(WrongChecksum);
            progress?.Report(new("Checking Google's signature…"));
            // The signature covers some hundreds of megabytes.
            if (await Task.Run(() => signer(staged), token).ConfigureAwait(false) != AntigravityProcess.Publisher) throw new IOException(NotSigned);
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Installing the Antigravity CLI…"));
            Directory.CreateDirectory(Path.GetDirectoryName(Program)!);
            // Never over a program that came meanwhile: Google's installer leaves an existing one alone too.
            try { File.Move(staged, Program, overwrite: false); }
            catch (IOException) when (File.Exists(Program)) { }
            progress?.Report(new(Ready));
        }
        finally { DeleteStage(stage); }
    }

    private static async Task<(Uri Address, string Sha512)> ReadReleaseAsync(HttpClient client, Uri list, CancellationToken token)
    {
        JsonNode release;
        try
        {
            using var response = await client.GetAsync(list, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK) throw new IOException(Unreachable);
            if (response.Content.Headers.ContentLength is > LargestList) throw new IOException(Unexpected);
            await using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var text = new MemoryStream();
            byte[] buffer = new byte[8192];
            int count;
            while ((count = await body.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
            {
                if (text.Length + count > LargestList) throw new IOException(Unexpected);
                text.Write(buffer, 0, count);
            }
            text.Position = 0;
            release = JsonNode.Parse(text);
        }
        catch (HttpRequestException) { throw new IOException(Unreachable); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new IOException(Unreachable); }
        catch (JsonException) { throw new IOException(Unexpected); }
        string sha512 = release.S("sha512");
        if (!Uri.TryCreate(release.S("url"), UriKind.Absolute, out var address) || !GooglesAddress(address)
            || sha512.Length != 128 || !sha512.All(Uri.IsHexDigit))
            throw new IOException(Unexpected);
        return (address, sha512);
    }

    private async Task DownloadAsync(HttpClient client, Uri address, string path, IProgress<TutorInstallProgress> progress, CancellationToken token)
    {
        const string stage = "Downloading the Antigravity CLI from Google";
        try
        {
            for (int redirects = 0; redirects <= 5; redirects++)
            {
                using var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
                {
                    Uri next = response.Headers.Location;
                    if (next != null && !next.IsAbsoluteUri) next = new Uri(address, next);
                    if (!GooglesAddress(next)) throw new IOException(Unexpected);
                    address = next;
                    continue;
                }
                if (response.StatusCode != HttpStatusCode.OK) throw new IOException(NotDownloaded);
                long? total = response.Content.Headers.ContentLength;
                if (total is > LargestProgram or 0) throw new IOException(Unexpected);
                progress?.Report(new(stage, 0, total));
                await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
                byte[] buffer = new byte[81920];
                long received = 0;
                var throttle = Stopwatch.StartNew();
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
                while (true)
                {
                    idle.CancelAfter(IdleTimeout);
                    int count;
                    try { count = await input.ReadAsync(buffer, idle.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new IOException(Stalled); }
                    catch (IOException) { throw new IOException(NotDownloaded); }
                    if (count == 0) break;
                    received += count;
                    if (received > (total ?? LargestProgram)) throw new IOException(Unexpected);
                    await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                    if (throttle.ElapsedMilliseconds >= 100) { progress?.Report(new(stage, received, total)); throttle.Restart(); }
                }
                if (total.HasValue && received != total) throw new IOException(NotDownloaded);
                progress?.Report(new(stage, received, total));
                return;
            }
            throw new IOException(NotDownloaded);
        }
        catch (HttpRequestException) { throw new IOException(NotDownloaded); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new IOException(Stalled); }
    }

    private static async Task<string> HashAsync(string path, CancellationToken token)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        return Convert.ToHexString(await SHA512.HashDataAsync(file, token).ConfigureAwait(false));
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

    private static void DeleteStage(string stage)
    {
        try { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

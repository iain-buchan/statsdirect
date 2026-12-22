using StatsDirect.UI.Learning;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

internal static partial class Program
{
    /// <summary>Answers in Google's place, with no network: the release list and the program file.</summary>
    private sealed class GoogleStandIn : HttpMessageHandler
    {
        internal readonly List<Uri> Asked = [];
        internal Func<HttpRequestMessage, HttpResponseMessage> Answer;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            lock (Asked) Asked.Add(request.RequestUri);
            return Task.FromResult(Answer(request));
        }
    }

    /// <summary>A download that brings its first bytes and then nothing more.</summary>
    private sealed class StallingStream(byte[] first) : Stream
    {
        private int given;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            if (given < first.Length)
            {
                int count = Math.Min(buffer.Length, first.Length - given);
                first.AsMemory(given, count).CopyTo(buffer);
                given += count;
                return count;
            }
            await Task.Delay(Timeout.Infinite, token);
            return 0;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class Told(List<TutorInstallProgress> reports) : IProgress<TutorInstallProgress>
    {
        public void Report(TutorInstallProgress value) { lock (reports) reports.Add(value); }
    }

    /// <summary>One set-up of Google's program in folders of its own. Made-up bytes stand for the program.</summary>
    private sealed class AntigravitySetupFixture
    {
        internal readonly string Folder = Path.Combine(root, "antigravity-setup-" + Guid.NewGuid().ToString("N"));
        internal string Stage => Path.Combine(Folder, "stage");
        internal string Program => Path.Combine(Folder, "account", "agy", "bin", "agy.exe");
        internal byte[] Bytes = RandomNumberGenerator.GetBytes(300_000);
        internal string Address = "https://storage.googleapis.com/antigravity-public/antigravity-cli/9.9.9-1/windows-x64/cli_windows_x64.exe";
        /// <summary>What the release list says, when not the true checksum, and the whole list, when not a proper one.</summary>
        internal string Sha512, List;
        internal string Signer = AntigravityProcess.Publisher;
        internal bool OwnSignatureCheck;
        internal HttpStatusCode ListStatus = HttpStatusCode.OK;
        internal Func<HttpRequestMessage, HttpResponseMessage> ProgramAnswer;
        internal Architecture Processor = Architecture.X64;
        internal TimeSpan Idle = TimeSpan.FromSeconds(60);
        internal readonly GoogleStandIn Google = new();
        internal readonly List<TutorInstallProgress> Reports = [];
        internal AntigravityInstallation Start()
        {
            string list = List ?? new JsonObject
            {
                ["version"] = "9.9.9", ["url"] = Address,
                ["sha512"] = Sha512 ?? Convert.ToHexString(SHA512.HashData(Bytes)).ToLowerInvariant()
            }.ToJsonString();
            Google.Answer = request => request.RequestUri.Host == AntigravityInstallation.ReleaseHost
                ? new HttpResponseMessage(ListStatus) { Content = new StringContent(list, Encoding.UTF8, "application/json") }
                : ProgramAnswer?.Invoke(request) ?? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Bytes) };
            return new AntigravityInstallation(Stage, Program, OwnSignatureCheck ? null : _ => Signer)
            { Handler = () => Google, IdleTimeout = Idle, Processor = Processor };
        }
        /// <summary>Nothing installed and nothing left of the download.</summary>
        internal bool Clean => !File.Exists(Program) && (!Directory.Exists(Stage) || Directory.GetDirectories(Stage).Length == 0);
        internal async Task<string> Outcome(CancellationToken token = default)
        {
            try { await Start().InstallAsync(new Told(Reports), token); return null; }
            catch (IOException error) { return error.Message; }
        }
    }

    // Continue with Google gets Google's program when it is missing (Iain, 22 December 2026: "Why make this more difficult
    // than the OpenAI autoinstall?"). No check here asks Google anything: a stand-in answers.
    private static async Task TestAntigravityInstall()
    {
        var f = new AntigravitySetupFixture();
        var setup = f.Start();
        Check(!setup.IsInstalled && setup.Program == f.Program
            && setup.ReleaseList.AbsoluteUri == "https://antigravity-cli-auto-updater-974169037036.us-central1.run.app/manifests/windows_amd64.json"
            && new AntigravityInstallation(f.Stage).Program == AntigravityProcess.InstalledProgram,
            "The set-up asks the release list that Google's own installer asks, and installs where StatsDirect looks for the program");
        Directory.CreateDirectory(Path.Combine(f.Stage, ".install-interrupted"));
        File.WriteAllText(Path.Combine(f.Stage, ".install-interrupted", "agy.exe"), "HALF A DOWNLOAD");
        await setup.InstallAsync(new Told(f.Reports), CancellationToken.None);
        Check(setup.IsInstalled && File.ReadAllBytes(f.Program).SequenceEqual(f.Bytes) && f.Google.Asked.Count == 2
            && f.Google.Asked[0] == setup.ReleaseList && f.Google.Asked[1].AbsoluteUri == f.Address
            && Directory.GetDirectories(f.Stage).Length == 0 && Directory.GetFiles(Path.GetDirectoryName(f.Program)).Length == 1,
            "The set-up downloads the one program that Google's list names, puts it where Google's installer does, and leaves nothing else behind, not even what an interrupted set-up left");
        Check(f.Reports[^1].Stage == AntigravityInstallation.Ready && f.Reports.Any(told => told.Total == f.Bytes.Length && told.Received == f.Bytes.Length)
            && f.Reports.Select(told => told.Stage).Distinct().SequenceEqual(["Reading Google's release list…", "Downloading the Antigravity CLI from Google",
                "Verifying download…", "Checking Google's signature…", "Installing the Antigravity CLI…", AntigravityInstallation.Ready]),
            "The set-up window is told each step and how far the download is");
        File.WriteAllText(f.Program, "ALREADY THERE");
        await f.Start().InstallAsync(null, CancellationToken.None);
        Check(File.ReadAllText(f.Program) == "ALREADY THERE" && f.Google.Asked.Count == 2, "A program that is already there is left alone, and Google is not asked");

        var both = new AntigravitySetupFixture();
        await Task.WhenAll(both.Start().InstallAsync(null, CancellationToken.None), both.Start().InstallAsync(null, CancellationToken.None));
        Check(File.ReadAllBytes(both.Program).SequenceEqual(both.Bytes) && both.Google.Asked.Count == 2 && Directory.GetDirectories(both.Stage).Length == 0,
            "Two set-ups at once download the program once");

        var wrong = new AntigravitySetupFixture { Sha512 = new string('0', 128) };
        Check(await wrong.Outcome() == AntigravityInstallation.WrongChecksum && wrong.Clean && wrong.Google.Asked.Count == 2,
            "A download that does not match the checksum in Google's list is not installed");
        foreach (string name in new[] { "Somebody Else LLC", "Google", null })
        {
            var unsigned = new AntigravitySetupFixture { Signer = name };
            Check(await unsigned.Outcome() == AntigravityInstallation.NotSigned && unsigned.Clean,
                "A download with the right checksum is not installed unless Google signed it: " + (name ?? "no signature"));
        }
        var own = new AntigravitySetupFixture { OwnSignatureCheck = true };
        Check(await own.Outcome() == AntigravityInstallation.NotSigned && own.Clean,
            "StatsDirect's own check of the signature is the one in use, and it refuses a file that nobody signed");

        string good = Convert.ToHexString(SHA512.HashData(f.Bytes));
        string Listing(string url, string sha512) => new JsonObject { ["version"] = "9.9.9", ["url"] = url, ["sha512"] = sha512 }.ToJsonString();
        foreach (var (what, list) in new[]
        {
            ("an address without HTTPS", Listing("http://storage.googleapis.com/antigravity-public/agy.exe", good)),
            ("an address that is not Google's", Listing("https://example.com/antigravity-public/agy.exe", good)),
            ("an address that only begins like Google's", Listing("https://storage.googleapis.com.example.com/agy.exe", good)),
            ("an address with a name and password", Listing("https://user:word@storage.googleapis.com/agy.exe", good)),
            ("an address with its own port", Listing("https://storage.googleapis.com:8443/agy.exe", good)),
            ("an address that is none", Listing("agy.exe", good)),
            ("a short checksum", Listing(f.Address, good[..64])),
            ("a checksum that is not one", Listing(f.Address, new string('z', 128))),
            ("no checksum", new JsonObject { ["version"] = "9.9.9", ["url"] = f.Address }.ToJsonString()),
            ("a list that is not JSON", "<html>Sign in</html>"),
            ("a list of another shape", "[1, 2, 3]"),
            ("a list that is too long", Listing(f.Address, good) + new string(' ', 70_000))
        })
        {
            var odd = new AntigravitySetupFixture { List = list };
            Check(await odd.Outcome() == AntigravityInstallation.Unexpected && odd.Clean && odd.Google.Asked.Count == 1,
                "Nothing is downloaded on " + what);
        }
        foreach (var status in new[] { HttpStatusCode.NotFound, HttpStatusCode.Forbidden, HttpStatusCode.InternalServerError })
        {
            var absent = new AntigravitySetupFixture { ListStatus = status };
            Check(await absent.Outcome() == AntigravityInstallation.Unreachable && absent.Clean && absent.Google.Asked.Count == 1,
                "Without Google's release list nothing is downloaded: " + (int)status);
        }
        var refused = new AntigravitySetupFixture { ProgramAnswer = _ => new HttpResponseMessage(HttpStatusCode.NotFound) };
        Check(await refused.Outcome() == AntigravityInstallation.NotDownloaded && refused.Clean, "A program that Google does not hand over is not installed");

        HttpResponseMessage Moved(string to)
        {
            var moved = new HttpResponseMessage(HttpStatusCode.Found);
            moved.Headers.Location = new Uri(to, UriKind.RelativeOrAbsolute);
            return moved;
        }
        var redirected = new AntigravitySetupFixture();
        redirected.ProgramAnswer = request => request.RequestUri.AbsoluteUri == redirected.Address ? Moved("https://dl.google.com/antigravity/agy.exe") : null;
        Check(await redirected.Outcome() == null && File.ReadAllBytes(redirected.Program).SequenceEqual(redirected.Bytes)
            && redirected.Google.Asked.Count == 3 && redirected.Google.Asked[2].AbsoluteUri == "https://dl.google.com/antigravity/agy.exe",
            "A download that Google sends on to another of its own addresses is followed");
        var elsewhere = new AntigravitySetupFixture { ProgramAnswer = _ => Moved("https://example.com/agy.exe") };
        Check(await elsewhere.Outcome() == AntigravityInstallation.Unexpected && elsewhere.Clean && elsewhere.Google.Asked.Count == 2,
            "A download that is sent on to an address that is not Google's is not followed");
        var circling = new AntigravitySetupFixture();
        circling.ProgramAnswer = _ => Moved(circling.Address);
        Check(await circling.Outcome() == AntigravityInstallation.NotDownloaded && circling.Clean && circling.Google.Asked.Count == 7,
            "A download that is sent on without end is given up");

        HttpResponseMessage Sized(byte[] bytes, long length)
        {
            var content = new StreamContent(new MemoryStream(bytes));
            content.Headers.ContentLength = length;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }
        var shortened = new AntigravitySetupFixture();
        shortened.ProgramAnswer = _ => Sized(shortened.Bytes, shortened.Bytes.Length + 10);
        Check(await shortened.Outcome() == AntigravityInstallation.NotDownloaded && shortened.Clean, "A download that ends early is not installed");
        var huge = new AntigravitySetupFixture();
        huge.ProgramAnswer = _ => Sized(huge.Bytes, AntigravityInstallation.LargestProgram + 1);
        Check(await huge.Outcome() == AntigravityInstallation.Unexpected && huge.Clean, "A program beyond any size that Google's has is not downloaded");

        var stalled = new AntigravitySetupFixture { Idle = TimeSpan.FromMilliseconds(400) };
        stalled.ProgramAnswer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StallingStream(stalled.Bytes[..5000])) };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Check(await stalled.Outcome() == AntigravityInstallation.Stalled && stalled.Clean && watch.Elapsed < TimeSpan.FromSeconds(20),
            "A download that stops coming is given up, and nothing of it is kept");
        var stopped = new AntigravitySetupFixture();
        stopped.ProgramAnswer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StallingStream(stopped.Bytes[..5000])) };
        using (var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(400)))
        {
            bool cancelled = false;
            try { await stopped.Start().InstallAsync(null, cancel.Token); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && stopped.Clean, "Cancel stops the download, and nothing of it is kept");
        }

        var arm = new AntigravitySetupFixture { Processor = Architecture.Arm64 };
        Check(await arm.Outcome() == null && arm.Google.Asked[0].AbsoluteUri.EndsWith("/manifests/windows_arm64.json", StringComparison.Ordinal),
            "On an ARM computer the set-up asks for Google's ARM program, as Google's installer does");
        var old = new AntigravitySetupFixture { Processor = Architecture.X86 };
        Check(await old.Outcome() == AntigravityInstallation.NoSuchProcessor && old.Clean && old.Google.Asked.Count == 0,
            "Where Google offers no program, Google is not asked");

        Check(new[] { "https://storage.googleapis.com/a/agy.exe", "https://dl.google.com/agy.exe", "https://antigravity.google/cli/agy.exe",
                "https://cdn.antigravity.google/agy.exe", "https://antigravity-public.storage.googleapis.com/agy.exe", "https://r4---sn-aigl6nzr.gvt1.com/edgedl/agy.exe",
                "https://" + AntigravityInstallation.ReleaseHost + "/agy.exe" }.All(text => AntigravityInstallation.GooglesAddress(new Uri(text)))
            && new[] { "http://storage.googleapis.com/a/agy.exe", "https://storage.googleapis.com.evil.example/agy.exe", "https://evilantigravity.google/agy.exe",
                "https://google.com.example/agy.exe", "https://storage.googleapis.com:444/agy.exe", "ftp://dl.google.com/agy.exe", "file:///C:/agy.exe",
                "https://evilgvt1.com/agy.exe", "https://gvt1.com.example/agy.exe", "https://sites.google.com/agy.exe", "https://run.app/agy.exe" }
                .All(text => !AntigravityInstallation.GooglesAddress(new Uri(text))) && !AntigravityInstallation.GooglesAddress(null),
            "Only Google's own addresses over HTTPS count as Google's");
    }

    // Google's real release list and program, into a folder of the checks' own, checked as StatsDirect checks it, never
    // started, and deleted. It downloads some 325 MB from Google, so it runs only on Iain's word for that run.
    private static async Task TestAntigravityRealDownload()
    {
        if (Environment.GetEnvironmentVariable("ANTIGRAVITY_DOWNLOAD_APPROVED") != "1")
        {
            Console.WriteLine("NOT RUN: the real download of Google's Antigravity CLI needs ANTIGRAVITY_DOWNLOAD_APPROVED=1");
            return;
        }
        string folder = Path.Combine(root, "antigravity-real-" + Guid.NewGuid().ToString("N")), program = Path.Combine(folder, "account", "agy", "bin", "agy.exe");
        var reports = new List<TutorInstallProgress>();
        var setup = new AntigravityInstallation(Path.Combine(folder, "stage"), program);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        try
        {
            await setup.InstallAsync(new Told(reports), limit.Token);
            long length = new FileInfo(program).Length;
            Console.WriteLine($"REAL DOWNLOAD {length} bytes in {watch.Elapsed.TotalSeconds:0} s from {setup.ReleaseList}; steps: {string.Join(" | ", reports.Select(told => told.Stage).Distinct())}");
            Check(setup.IsInstalled && length > 50_000_000 && reports[^1].Stage == AntigravityInstallation.Ready
                && reports.Any(told => told.Total == length && told.Received == length)
                && StatsDirect.UI.UpdateInstallerCheck.Signer(program) == AntigravityProcess.Publisher && Directory.GetDirectories(Path.Combine(folder, "stage")).Length == 0,
                "Google's real Antigravity CLI is downloaded, matches the checksum in Google's release list and carries Google's signature, and nothing else is left behind");
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        Check(!Directory.Exists(folder), "The downloaded program is deleted again");
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI.Learning;

// Google's own Antigravity CLI (the command-line program agy), as Google's installer for the CLI or StatsDirect's
// set-up at Continue with Google (AntigravityInstallation) put it there: the standard place for that user, and only a
// copy that Google signed. No PATH search, no copy shipped with StatsDirect, no account import, model API credentials
// or shared projects.
internal sealed class AntigravityProcess : IAntigravityPipe
{
    /// <summary>The name on the certificate that signs Google's program. A copy signed under any other name is not started.</summary>
    internal const string Publisher = "Google LLC";
    // Google's Get started page offers six things to set up, the Antigravity app first. A user who was told to install
    // "Google Antigravity" installed the app (22 December 2026), so every sentence names the CLI.
    // Continue with Google installs the CLI when it is missing (AntigravityInstallation). This is said when that was
    // stopped or could not finish, with the way to do it by hand.
    internal const string Missing = "The Antigravity CLI is not installed for this Windows account. Choose Continue with Google again to let StatsDirect install it, or install it yourself: on Google's Get started page choose Antigravity CLI, not the Antigravity app, which StatsDirect cannot use.";
    internal const string NotGoogles = "The Antigravity CLI on this computer is not signed by Google, so StatsDirect has not started it. Install the Antigravity CLI again from Google.";
    /// <summary>Google's page with the steps for installing the Antigravity CLI: the address that Help gives.</summary>
    internal const string GetStarted = "https://antigravity.google/docs/getting-started";
    /// <summary>Where Google's installer for Windows puts the program, for the user who ran it.</summary>
    internal static string InstalledProgram => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin", "agy.exe");
    internal const string Settings = """
        {"toolPermission":"strict","agentMode":"default","allowNonWorkspaceAccess":false,
         "useG1Credits":false,"enableTerminalSandbox":true,"disableSlashCommands":true,
         "permissions":{"deny":["read_file(*)","write_file(*)","read_url(*)","execute_url(*)","download_url(*)","command(*)","mcp(*)"]}}
        """;
    private const string FolderPrefix = "StatsDirect-Gemini-", OwnerFile = "owner.lock";
    // What Google's program reads from the folders above its working folder, by the documentation built into it:
    // GEMINI.md and AGENTS.md, from the working folder up to the top of a Git repository. Its own folders (.gemini,
    // .agents) count in the user's home, which is private here, and at the top of the workspace, which is new and
    // empty. Google's Antigravity app and other tools keep such folders in the user's profile, above every temporary
    // folder, and they are no obstacle. Until 5.4.13 they were: Continue with Google refused every such user, in words
    // that told them nothing they could do (a user's report of 22 December 2026).
    private static readonly string[] Inherited = ["AGENTS.md", "GEMINI.md", ".git"];
    private Process child;
    private bool runningServer, signedIn, kept, savedOnly;
    // Where the sign-in is kept between sessions; null for a connection that keeps none.
    private readonly GeminiSignInStore saved;
    private readonly DirectoryInfo folder;
    private FileStream owner;
    // Google's program, held open from the signature check until the connection closes.
    private FileStream program;
    public string Workspace { get; }
    internal string Profile => Path.Combine(folder.FullName, "home");
    internal string SettingsFile => Path.Combine(Profile, ".gemini", "antigravity-cli", "settings.json");
    internal ProcessStartInfo StartInfo { get; }

    internal AntigravityProcess() : this(InstalledProgram) { }

    /// <summary>The checks name their own copy of Google's program. StatsDirect itself uses only the installed one.</summary>
    internal AntigravityProcess(string executable, GeminiSignInStore saved = null)
    {
        if (!Path.IsPathFullyQualified(executable) || !File.Exists(executable)) throw new InvalidOperationException(Missing);
        this.saved = saved;
        SweepAbandoned(Path.GetTempPath(), TimeSpan.FromMinutes(10));
        folder = Directory.CreateTempSubdirectory(FolderPrefix);
        try
        {
            // Held open, unshared, for as long as this connection lives: it tells a later sweep that the folder has an owner.
            owner = new FileStream(Path.Combine(folder.FullName, OwnerFile), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            Workspace = folder.CreateSubdirectory("empty").FullName;
            // Never run in a document directory or under a development project.
            if (InheritedInstructions(folder) is string found) throw new InvalidOperationException(Inherits(found));
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile));
            File.WriteAllText(SettingsFile, Settings);
            StartInfo = new ProcessStartInfo(executable)
            {
                WorkingDirectory = Workspace, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false, true)
            };
            foreach (var flag in new[] { "acp", "--include-default-customizations=false", "--disable-telemetry", "--sandbox" })
                StartInfo.ArgumentList.Add(flag);
            var env = StartInfo.Environment;
            env.Clear();
            foreach (string name in new[] { "SystemRoot", "windir", "SystemDrive", "ComSpec", "PATHEXT", "OS", "PROCESSOR_ARCHITECTURE" })
                if (Environment.GetEnvironmentVariable(name) is string value) env[name] = value;
            env["PATH"] = Environment.SystemDirectory + ";" + Environment.GetFolderPath(Environment.SpecialFolder.Windows)
                + ";" + Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0");
            env["HOME"] = env["USERPROFILE"] = Profile;
            env["APPDATA"] = folder.CreateSubdirectory("roaming").FullName;
            env["LOCALAPPDATA"] = folder.CreateSubdirectory("local").FullName;
            env["TMP"] = env["TEMP"] = folder.CreateSubdirectory("temp").FullName;
            // Google's program updates itself in the background. It must not replace itself under a connection in use.
            env["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";
            // Google's program keeps a sign-in in Windows Credential Manager, where it would be shared with the user's own
            // Antigravity. Asked this way it keeps the sign-in in a file of its private home, which goes with the folder
            // when the connection closes. StatsDirect keeps its own protected copy until Disconnect.
            env["AGY_CLI_FORCE_FILE_TOKEN_STORAGE"] = "true";
        }
        catch { Dispose(); throw; }
    }

    /// <summary>The first instruction file or Git repository above this folder that Google's program would read. Null when there is none.</summary>
    internal static string InheritedInstructions(DirectoryInfo folder)
    {
        for (var parent = folder.Parent; parent != null; parent = parent.Parent)
            foreach (string name in Inherited)
            {
                string path = Path.Combine(parent.FullName, name);
                if (File.Exists(path) || Directory.Exists(path)) return path;
            }
        return null;
    }

    /// <summary>What the user is told when Google's program would read instructions from above the temporary folder.</summary>
    internal static string Inherits(string found)
    {
        string place = Path.GetDirectoryName(found);
        return Path.GetFileName(found) == ".git"
            ? $"Google Gemini was not started, because the Windows temporary folder is inside the Git repository {place}, and Google's program would read that project's instructions. Set the Windows temporary folder (TEMP) outside it, then choose Continue with Google again."
            : $"Google Gemini was not started, because Google's program would read {found} as instructions for StatsDirect's conversations. Move or rename that file, or set the Windows temporary folder (TEMP) outside {place}, then choose Continue with Google again.";
    }

    /// <summary>
    /// Removes the folders that a crashed or killed StatsDirect left behind. Each holds Antigravity's conversation files
    /// and logs, which a clean close removes. A folder whose owner file can be opened unshared has no running owner. A
    /// folder without the file is one being made at this moment, or one left by an earlier build: it goes once it is old.
    /// Nothing is read from any of them. A folder still in use by a stray process is left for the next time.
    /// </summary>
    internal static int SweepAbandoned(string root, TimeSpan unowned)
    {
        int removed = 0;
        try
        {
            foreach (string path in Directory.GetDirectories(root, FolderPrefix + "*"))
            {
                try
                {
                    var left = new DirectoryInfo(path);
                    if (left.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    string mark = Path.Combine(path, OwnerFile);
                    if (File.Exists(mark)) File.Open(mark, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();
                    else if (DateTime.UtcNow - left.CreationTimeUtc < unowned) continue;
                    left.Delete(recursive: true);
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return removed;
    }

    private void StartServer()
    {
        child = Process.Start(StartInfo);
        runningServer = true;
        // Never forward Google diagnostic text or sign-in links to StatsDirect's logs.
        _ = DrainAsync(child.StandardError.BaseStream);
    }

    // Google's sign-in step starts the browser with rundll32, which it finds on PATH. A browser started that way, when
    // none is open, would run inside this private environment for as long as it stays open. So the step gets a PATH
    // without rundll32: it then prints the address and waits, and StatsDirect opens the address itself, as it opens any
    // other link. Never use --no-browser, prompt for a code, or expose a terminal. Nothing printed goes to the UI or logs.
    internal ProcessStartInfo LoginInfo()
    {
        var login = new ProcessStartInfo(StartInfo.FileName)
        {
            WorkingDirectory = Workspace, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        login.Environment.Clear();
        foreach (var item in StartInfo.Environment) login.Environment[item.Key] = item.Value;
        login.Environment["PATH"] = Workspace;
        login.Environment.Remove("ComSpec");
        login.ArgumentList.Add("login");
        return login;
    }

    public async Task LoginAsync(Action check, CancellationToken token)
    {
        var login = LoginInfo();
        check();
        await HoldGooglesProgramAsync(token);
        check();
        // A sign-in kept from an earlier connection goes into this connection's private folder, and Google's page is not
        // opened. Whether Google still accepts it shows when the connection is made.
        if (saved?.Restore(Profile) != true)
        {
            // The check of a saved sign-in is never a reason to open Google's page.
            if (savedOnly) throw new GeminiSavedSignInException();
            child = Process.Start(login);
            child.StandardInput.Close();
            _ = FollowSignInAsync(child.StandardOutput, OpenSignIn);
            _ = DrainAsync(child.StandardError.BaseStream);
            await child.WaitForExitAsync(token);
            check();
            if (child.ExitCode != 0) throw new InvalidOperationException("Google sign-in was not completed.");
            child.Dispose();
            child = null;
        }
        signedIn = true;
        StartServer();
    }

    /// <summary>The connection is confirmed: its sign-in is kept, protected, for the next one.</summary>
    public void KeepSignIn() => kept = saved?.Save(Profile) == true;
    public void SavedSignInOnly() => savedOnly = true;

    /// <summary>Opens Google's sign-in page in the user's browser, from StatsDirect's own environment.</summary>
    internal Action<string> OpenSignIn { get; set; } = address =>
        Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();

    private static readonly Regex GoogleSignIn = new(@"^\s*(https://accounts\.google\.com/o/oauth2/[A-Za-z0-9/_-]{0,40}\?[\x21-\x7e]{1,4000})\s*$",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>
    /// The sign-in address in a line that Google's program printed, or null. Only Google's own sign-in page over https,
    /// with an answer that comes back to this computer, is ever opened.
    /// </summary>
    internal static string SignInAddressIn(string line)
    {
        if (line == null || line.Length > 8000) return null;
        try
        {
            var match = GoogleSignIn.Match(line);
            string found = match.Groups[1].Value;
            if (!match.Success || !Uri.TryCreate(found, UriKind.Absolute, out var address)
                || address.Scheme != Uri.UriSchemeHttps || address.Host != "accounts.google.com" || !address.IsDefaultPort
                || address.UserInfo.Length != 0 || address.Fragment.Length != 0) return null;
            foreach (string part in address.Query.TrimStart('?').Split('&'))
            {
                if (!part.StartsWith("redirect_uri=", StringComparison.Ordinal)) continue;
                return Uri.TryCreate(Uri.UnescapeDataString(part["redirect_uri=".Length..]), UriKind.Absolute, out var back)
                    && back.Scheme == Uri.UriSchemeHttp && back.Host is "localhost" or "127.0.0.1" && back.UserInfo.Length == 0
                    ? found : null;
            }
        }
        catch (Exception ex) when (ex is RegexMatchTimeoutException or UriFormatException) { }
        return null;
    }

    /// <summary>
    /// Reads what the sign-in step prints, to its end. The first sign-in address in it is opened once. Nothing else is
    /// used, and nothing of it is shown or kept.
    /// </summary>
    internal static async Task FollowSignInAsync(TextReader printed, Action<string> open)
    {
        try
        {
            bool opened = false;
            for (int line = 0; await printed.ReadLineAsync().ConfigureAwait(false) is string text; line++)
            {
                if (opened || line >= 200 || SignInAddressIn(text) is not string address) continue;
                opened = true;
                // Without a browser to open it the step goes on waiting, and the user cancels: the reading goes on too.
                try { open(address); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or FileNotFoundException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
    }

    /// <summary>
    /// Opens the program so that nothing can replace, rename or delete it, then checks that Google signed it. Google
    /// updates the program often, so no one version is required: the signature says whose it is. The file stays open
    /// until the connection closes, so that every start of this connection runs what was checked.
    /// </summary>
    internal async Task HoldGooglesProgramAsync(CancellationToken token)
    {
        if (program != null) return;
        var held = File.Open(StartInfo.FileName, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            // The signature covers some hundreds of megabytes: the reading stays off the window's thread.
            string signer = await Task.Run(() => UpdateInstallerCheck.Signer(StartInfo.FileName), token);
            if (signer != Publisher) throw new InvalidOperationException(NotGoogles);
            program = held;
            held = null;
        }
        finally { held?.Dispose(); }
    }

    private static async Task DrainAsync(Stream stream)
    {
        try { await stream.CopyToAsync(Stream.Null).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
    }

    public async Task WriteAsync(string json, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (File.ReadAllText(SettingsFile) != Settings || Directory.GetFileSystemEntries(Workspace).Length != 0)
            throw new GeminiConnectionException("Antigravity’s isolated workspace or permissions changed. Reconnect before sending.");
        if (!signedIn) throw new GeminiConnectionException("Sign in to Google first.");
        if (child == null)
        {
            // Resume only this connection's own temporary home. Starting ACP never opens a browser. The program is
            // still held from the signature check at sign-in, so the replacement process is the one that was checked.
            if (program == null) throw new GeminiConnectionException("Sign in to Google first.");
            token.ThrowIfCancellationRequested();
            StartServer();
        }
        // A cancelled write can finish after the next worker starts. It must only touch its own writer.
        var writer = child.StandardInput;
        await writer.WriteLineAsync(json.AsMemory(), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        await writer.FlushAsync(token).ConfigureAwait(false);
    }

    public async Task<string> ReadAsync(CancellationToken token)
    {
        string line = await child.StandardOutput.ReadLineAsync(token).ConfigureAwait(false);
        if (line?.Length > 1_000_000) throw new IOException("Oversized Antigravity message.");
        return line;
    }

    public void StopAgent()
    {
        if (TryStopAgent()) return;
        signedIn = false;
        throw new GeminiConnectionException("Antigravity did not stop. Reconnect before sending another question.");
    }

    private bool TryStopAgent()
    {
        try
        {
            if (child != null && !child.HasExited)
            {
                // Cancelling sign-in must leave the browser open.
                child.Kill(entireProcessTree: runningServer);
                if (!child.WaitForExit(2500)) return false;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
        {
            // A process may have exited between the check and Kill. Only reuse the
            // isolated profile if exit can be confirmed. Keep the handle for disposal otherwise.
            try { if (child?.HasExited != true) return false; }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
        }
        child?.Dispose();
        child = null;
        runningServer = false;
        return true;
    }

    public void Dispose()
    {
        signedIn = false;
        if (!TryStopAgent()) { child?.Dispose(); child = null; }
        // Google's program may have renewed the sign-in during the connection. One that was removed meanwhile stays removed.
        else if (kept && saved.Exists) saved.Save(Profile);
        kept = false;
        program?.Dispose();
        program = null;
        // From here the folder has no owner: what cannot be removed now is removed by a later sweep.
        owner?.Dispose();
        owner = null;

        // Only this object's freshly allocated, non-redirected directory is ever removed.
        if (folder.Parent?.FullName != Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()))
            || !folder.Name.StartsWith(FolderPrefix, StringComparison.Ordinal)) return;
        try
        {
            folder.Refresh();
            if (folder.Exists && !folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) folder.Delete(recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

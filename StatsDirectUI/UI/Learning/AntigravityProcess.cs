using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI.Learning;

// Prototype pin from Google's Windows x64 1.6.1 release manifest. No PATH search,
// global installation, account import, model API credentials or shared projects.
internal sealed class AntigravityProcess : IAntigravityPipe
{
    private const string Hash = "1BC7D46DA13A31C3520B108B31409274403A8DCB54266CD72E83E7415D5803D2542364E1880F0DDB51AA8DE537A6E989BC4F0265A854C127E3EF2D5CFA31C410";
    internal const string Settings = """
        {"toolPermission":"strict","agentMode":"default","allowNonWorkspaceAccess":false,
         "useG1Credits":false,"enableTerminalSandbox":true,"disableSlashCommands":true,
         "permissions":{"deny":["read_file(*)","write_file(*)","read_url(*)","execute_url(*)","download_url(*)","command(*)","mcp(*)"]}}
        """;
    private Process child;
    private bool runningServer, signedIn;
    private readonly DirectoryInfo folder;
    public string Workspace { get; }
    internal string Profile => Path.Combine(folder.FullName, "home");
    internal string SettingsFile => Path.Combine(Profile, ".gemini", "antigravity-cli", "settings.json");
    internal ProcessStartInfo StartInfo { get; }

    internal AntigravityProcess()
    {
        string executable = Environment.GetEnvironmentVariable("STATSDIRECT_PROTOTYPE_AGY") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin", "agy.exe");
        if (!Path.IsPathFullyQualified(executable) || !File.Exists(executable))
            throw new InvalidOperationException("The Google Antigravity CLI is missing. Use the prototype launcher with version 1.6.1.");
        folder = Directory.CreateTempSubdirectory("StatsDirect-Gemini-");
        try
        {
            Workspace = folder.CreateSubdirectory("empty").FullName;
            // Never run in a document directory or under a development project.
            for (var parent = folder.Parent; parent != null; parent = parent.Parent)
                foreach (string name in new[] { "AGENTS.md", "GEMINI.md", ".agents", ".gemini", ".agent", ".git" })
                    if (File.Exists(Path.Combine(parent.FullName, name)) || Directory.Exists(Path.Combine(parent.FullName, name)))
                        throw new InvalidOperationException("The temporary folder inherits project instructions. Choose an isolated temporary folder.");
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
        }
        catch { Dispose(); throw; }
    }

    private void StartServer()
    {
        child = Process.Start(StartInfo);
        runningServer = true;
        // Never forward Google diagnostic text or sign-in links to StatsDirect's logs.
        _ = DrainAsync(child.StandardError.BaseStream);
    }

    // Google's default login opens the system browser. Never use --no-browser, prompt
    // for a code, or expose a terminal. Neither diagnostic stream goes to the UI or logs.
    internal ProcessStartInfo LoginInfo()
    {
        var login = new ProcessStartInfo(StartInfo.FileName)
        {
            WorkingDirectory = Workspace, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        login.Environment.Clear();
        foreach (var item in StartInfo.Environment) login.Environment[item.Key] = item.Value;
        // Edge locates its profile through the Windows application data folders. Give only
        // the interactive browser bootstrap their normal values. HOME and USERPROFILE
        // still identify the disposable Google CLI home. Never pass these changes to ACP.
        login.Environment["LOCALAPPDATA"] = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        login.Environment["APPDATA"] = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        login.ArgumentList.Add("login");
        return login;
    }

    public async Task LoginAsync(Action check, CancellationToken token)
    {
        var login = LoginInfo();
        check();
        using var locked = File.Open(StartInfo.FileName, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Convert.ToHexString(SHA512.HashData(locked)) != Hash)
            throw new InvalidOperationException("The Antigravity component changed.");
        check();
        child = Process.Start(login);
        child.StandardInput.Close();
        _ = DrainAsync(child.StandardOutput.BaseStream);
        _ = DrainAsync(child.StandardError.BaseStream);
        await child.WaitForExitAsync(token);
        check();
        if (child.ExitCode != 0) throw new InvalidOperationException("Google sign-in was not completed.");
        child.Dispose();
        child = null;
        signedIn = true;
        StartServer();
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
            // Resume only this connection's own temporary home. Starting ACP never opens
            // a browser. Check the pin again before allowing a replacement process.
            using var locked = File.Open(StartInfo.FileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (Convert.ToHexString(SHA512.HashData(locked)) != Hash)
                throw new GeminiConnectionException("The Antigravity component changed.");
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

        // Only this object's freshly allocated, non-redirected directory is ever removed.
        if (folder.Parent?.FullName != Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()))
            || !folder.Name.StartsWith("StatsDirect-Gemini-", StringComparison.Ordinal)) return;
        try
        {
            folder.Refresh();
            if (folder.Exists && !folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) folder.Delete(recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

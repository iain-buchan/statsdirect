using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI;

/// <summary>One directory and one child process per legacy conversion.</summary>
internal sealed class LegacyConversion : IDisposable
{
    internal string Folder { get; } = Directory.CreateTempSubdirectory("StatsDirect-convert-").FullName;

    internal void Run(string executable, params string[] arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = Folder, UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Minimized
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        ExternalWait.Run(token => RunAsync(start, token), "Converting spreadsheet…", TimeSpan.FromMinutes(2));
    }

    internal static async Task<int> RunAsync(ProcessStartInfo start, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new IOException("The spreadsheet converter could not start.");
        try
        {
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw new IOException($"The spreadsheet converter exited with code {process.ExitCode}.");
            return process.ExitCode;
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited) { }
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            }
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(Folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Utilities.DiagnosticLog.Write("Could not remove the temporary spreadsheet conversion folder. " + ex.Message); }
    }
}

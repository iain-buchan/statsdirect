#nullable enable
using StatsDirect.Utilities;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.R;

/// <summary>Only private, leased directories are temporary. The user's R working folder is not a cache.</summary>
internal static class RHousekeeping
{
    internal const string TempFolderPrefix = "StatsDirect-R-temp-";
    internal const string DataFolderPrefix = "StatsDirect-R-data-";
    private static int swept;

    internal static string CreateFolder(string prefix) => TemporaryWorkspace.Create(prefix);
    internal static void DeleteFolder(string path) => TemporaryWorkspace.Release(path);

    internal static void AtStart(string rFolder) => Task.Run(() => SweepOnce(rFolder));

    internal static void SweepOnce(string rFolder)
    {
        if (Interlocked.Exchange(ref swept, 1) != 0) return;
        TemporaryWorkspace.Sweep(TempFolderPrefix);
        TemporaryWorkspace.Sweep(DataFolderPrefix);
    }

    internal static void AtClose(string rFolder)
    {
        TemporaryWorkspace.ReleaseOwned(TempFolderPrefix);
        TemporaryWorkspace.ReleaseOwned(DataFolderPrefix);
    }
}

/// <summary>
/// A folder of the temp folder that an R process StatsDirect starts gets as TMPDIR, which R takes before TMP and TEMP: R's own temporary
/// folder then lies inside it and goes with it, even when R is stopped by force and cannot remove its own.
/// </summary>
internal sealed class RTempFolder : IDisposable
{
    internal string Path { get; } = RHousekeeping.CreateFolder(RHousekeeping.TempFolderPrefix);

    /// <summary>Gives the private folder to the process about to start.</summary>
    internal void Give(ProcessStartInfo start)
    {
        start.Environment["TMPDIR"] = Path;
    }

    /// <summary>Removes the folder when a process that outlives its starter ends; StatsDirect's close removes it otherwise.</summary>
    internal void DisposeWhenExited(Process process)
    {
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => Dispose();
        if (process.HasExited) Dispose();
    }

    public void Dispose() => RHousekeeping.DeleteFolder(Path);
}

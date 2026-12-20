#nullable enable
using StatsDirect.Configuration;
using StatsDirect.UI;
using StatsDirect.Utilities;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace StatsDirect.R;

internal static class WorksheetRLauncher
{
    private const string ImportFolderPrefix = "StatsDirect-worksheet-r-";
    private const string ImportScriptName = "load-worksheet.r";
    private const string ProfileName = "profile.r";
    // The start-up file R is given through R_PROFILE_USER, in a folder of its own (also the R script window's RGui start-up file).
    internal const string StartupFileName = ProfileName;
    internal static string CreateImportFolder() => TemporaryWorkspace.Create(ImportFolderPrefix);

    internal static RVersion? FindRGui()
    {
        var version = InstalledRGui();
        if (version == null && RController.UserMightHaveInstalledR(token => RInstallation.ReadyAsync(InstalledRGui(), token)))
            version = InstalledRGui();
        return version;
    }

    private static RVersion? InstalledRGui()
    {
        RVersion? preferred = null;
        foreach (var candidate in RController.CheckR())
            if (File.Exists(candidate.GuiPath) && candidate.CompareTo(preferred) > 0)
                preferred = candidate;
        return preferred;
    }

    internal static void Launch(RVersion version, string? script, string? importFolder)
    {
        if ((script == null) != (importFolder == null))
            throw new ArgumentException("A worksheet import requires both the script and its data folder.");

        try
        {
            string workingDirectory = SDConfiguration.MyStatsDirectRFolder;
            Directory.CreateDirectory(workingDirectory);
            var start = new ProcessStartInfo(version.GuiPath)
            {
                UseShellExecute = false,
                WorkingDirectory = workingDirectory
            };
            start.ArgumentList.Add("--no-save");
            start.ArgumentList.Add("--no-restore");
            if (script != null && importFolder != null)
                start.Environment["R_PROFILE_USER"] = WriteStartupFiles(script, importFolder);

            if (importFolder != null)
                HandOver(importFolder, start);
            else
                Process.Start(start)?.Dispose();
        }
        catch
        {
            DeleteImportFolder(importFolder);
            throw;
        }
    }

    /// <summary>
    /// Writes R+'s import script and the start-up file RGui is given through R_PROFILE_USER, in the import folder, and returns the
    /// start-up file's path.  RULES.md 6.1: the start-up file takes the place of the user's.  It runs the user's own start-up file as R
    /// would, then the import.  Its own files are read without re-encoding, so the user's options(encoding = ) cannot change them.
    /// unlink() without expand = keeps R before 4.0 working.
    /// </summary>
    internal static string WriteStartupFiles(string script, string importFolder)
    {
        File.WriteAllText(Path.Combine(importFolder, ImportScriptName), script);
        string profile = Path.Combine(importFolder, ProfileName);
        File.WriteAllText(profile, $$"""
            local({
                folder <- dirname(Sys.getenv("R_PROFILE_USER"))
            {{UserProfileCode()}}
                script <- file.path(folder, "{{ImportScriptName}}")
                if (file.exists(script)) tryCatch({
                    # Keep worksheet headings in UTF-8 even with a non-Unicode R locale.  The connection is closed here, so that no R
                    # warns later about a connection left unused.
                    connection <- file(script, encoding = "native.enc")
                    lines <- tryCatch(readLines(connection, encoding = "UTF-8", warn = FALSE), finally = close(connection))
                    eval(parse(text = lines, encoding = "UTF-8"), envir = .GlobalEnv)
                }, finally = unlink(c(script, file.path(folder, "{{WorksheetRData.CsvFileName}}"))))
            })
            """);
        return profile;
    }

    /// <summary>
    /// R code for a start-up file that takes the place of the user's (RULES.md 6.1).  R processes started from the session get the
    /// user's own R_PROFILE_USER back, or none, so nothing StatsDirect set is inherited.  Then the user's own start-up file runs as R
    /// would run it: R_PROFILE_USER's file when the user set one, else ./.Rprofile, else ~/.Rprofile, in the global environment,
    /// printing what it prints.  The user's .First is left for R to run.
    /// </summary>
    internal static string UserProfileCode()
    {
        string own = Environment.GetEnvironmentVariable("R_PROFILE_USER") ?? "";
        // A StatsDirect start-up file is never the user's own: an R that an earlier StatsDirect started can pass one on to a StatsDirect
        // started from it, and the file would then run itself.
        if (IsStatsDirectStartupFile(own)) own = "";
        return $$"""
            local({
                own <- {{WorksheetRImport.QuotePath(own)}}
                if (nzchar(own)) Sys.setenv(R_PROFILE_USER = own) else Sys.unsetenv("R_PROFILE_USER")
                if (!nzchar(own)) own <- if (file.exists(".Rprofile")) ".Rprofile" else path.expand("~/.Rprofile")
                if (file.exists(own))
                    tryCatch(source(own, local = FALSE, print.eval = TRUE),
                        error = function(e) message("Error in ", own, ": ", conditionMessage(e)))
            })
            """;
    }

    // The R window's start-up file for RGui (RController.OpenInRProfile), or an R+ start-up file in an import folder.
    private static bool IsStatsDirectStartupFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            string full = Path.GetFullPath(path);
            if (string.Equals(full, Path.GetFullPath(Path.Combine(SDConfiguration.MyStatsDirectRFolder, RController.OpenInRProfileName)), StringComparison.OrdinalIgnoreCase))
                return true;
            string? folder = Path.GetDirectoryName(full);
            return folder != null && Path.GetFileName(folder).StartsWith(ImportFolderPrefix, StringComparison.OrdinalIgnoreCase)
                && string.Equals(Path.GetFileName(full), ProfileName, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    // RGui may outlive the application. Transfer the lease before allowing cleanup on exit.
    internal static void HandOver(string folder, ProcessStartInfo start)
    {
        var process = TemporaryWorkspace.StartExternal(folder, start);
        _ = DeleteImportAfterExitAsync(process, folder);
    }

    private static async Task DeleteImportAfterExitAsync(Process process, string folder)
    {
        try
        {
            using (process) await process.WaitForExitAsync().ConfigureAwait(false);
            TemporaryWorkspace.ReclaimTransferred(folder);
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { /* retry at next start */ }
    }

    internal static void DeleteLeftoverImports(bool atStart = false)
    {
        // with them, the folders an R session file was opened into or saved from (frmScript.Session.cs)
        if (atStart) { TemporaryWorkspace.Sweep(ImportFolderPrefix); TemporaryWorkspace.Sweep(UI.frmScript.SessionFolderPrefix); }
        else { TemporaryWorkspace.ReleaseOwned(ImportFolderPrefix); TemporaryWorkspace.ReleaseOwned(UI.frmScript.SessionFolderPrefix); }
    }

    internal static void DeleteImportFolder(string? folder)
    {
        if (folder != null) TemporaryWorkspace.Release(folder);
    }
}

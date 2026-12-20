using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StatsDirect.UI;

/// <summary>Save an R script and its named worksheet data. An interrupted two-file update
/// must never make an older script silently consume a newer data file.</summary>
internal static class ScriptDataTransaction
{
    private sealed record Versions(string ScriptBefore, string ScriptAfter, string DataBefore, string DataAfter);

    internal static string Journal(string script)
    {
        string name = Path.GetFileName(script).ToUpperInvariant();
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name)));
        return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(script)), ".statsdirect-" + key + ".pair");
    }

    private static string Hash(string path)
    {
        try
        {
            using var input = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(input));
        }
        catch (FileNotFoundException) { return null; }
    }

    private static void Flush(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
        file.Flush(true);
    }

    // No file name comes from a journal. Only an exact pair, or the precise in-between
    // state made by this save, is recognised. Never overwrite a later external edit.
    internal static void Recover(string script, Func<string, bool> consent)
    {
        string marker = Journal(script);
        if (!File.Exists(marker)) return;
        string data = frmScript.DataFileBeside(script);
        string backup = marker + ".previous.csv";
        using (var journal = new FileStream(marker, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            IOException Unknown() => new("An interrupted save could not be reconciled. Check the script and its worksheet data before reopening. Recovery file: " + marker);
            if (journal.Length is 0 or > 1024) throw Unknown();
            Versions record;
            try { record = JsonSerializer.Deserialize<Versions>(journal); }
            catch (JsonException) { throw Unknown(); }
            if (record?.ScriptAfter == null || record.DataAfter == null) throw Unknown();
            var current = Hash(script);
            var present = Hash(data);
            bool oldPair = current == record.ScriptBefore && present == record.DataBefore;
            bool newPair = current == record.ScriptAfter && present == record.DataAfter;
            if (!oldPair && !newPair)
            {
                if (current != record.ScriptBefore || present != record.DataAfter ||
                    Hash(backup) != record.DataBefore) throw Unknown();
                if (!consent("A save stopped before the script was replaced. Restore the matching worksheet data for "
                    + Path.GetFileName(script) + "? The newer data will be kept beside it in " + Path.GetFileName(marker) + ".recovered.csv."))
                    throw new OperationCanceledException("The interrupted save was left unchanged.");
                string recovered = marker + ".recovered.csv";
                if (File.Exists(recovered) || Hash(script) != current || Hash(data) != present || Hash(backup) != record.DataBefore) throw Unknown();
                if (record.DataBefore == null) File.Move(data, recovered);
                else DocumentWrite.Exchange(backup, data, recovered);
            }
            else if (File.Exists(backup))
            {
                if (Hash(backup) != record.DataBefore) throw Unknown();
                // Leave an unexpected recovery copy intact until the user confirms the cleanup.
                if (!consent("The script and its worksheet data match after an interrupted save. Remove the old recovery copy "
                    + Path.GetFileName(backup) + "?")) throw new OperationCanceledException("Recovery cancelled.");
                if (Hash(script) != current || Hash(data) != present || Hash(backup) != record.DataBefore) throw Unknown();
                File.Delete(backup);
            }
        }
        File.Delete(marker);
    }

    // `chosen` is what was at the script's name when it was chosen: a script that has appeared there since, or changed, is kept.
    internal static void Commit(string script, string stagedScript, string stagedData, byte[] expectedData, ChosenName chosen = null)
    {
        string data = frmScript.DataFileBeside(script);
        using var scriptAlone = DocumentWrite.Alone(script); // nobody else in StatsDirect saves over either until both are in place
        using var dataAlone = DocumentWrite.Alone(data);
        chosen ??= new ChosenName(script);
        chosen.Replaces(script); // refuses now, before anything is touched
        string marker = Journal(script);
        string backup = marker + ".previous.csv";
        if (File.Exists(backup)) throw new IOException("The recovery copy " + backup + " already exists. Save under a different name.");
        Flush(stagedScript);
        Flush(stagedData);
        var hashes = new Versions(Hash(script), Hash(stagedScript),
            expectedData == null ? null : Convert.ToHexString(expectedData), Hash(stagedData));
        bool complete = false;
        try
        {
            using var journal = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                JsonSerializer.Serialize(journal, hashes);
                journal.Flush(true);
                if (Hash(data) != hashes.DataBefore || Hash(script) != hashes.ScriptBefore)
                {
                    complete = true;
                    throw new IOException("The script or its data changed during the save. Save under a different name.");
                }
                if (hashes.DataBefore == null) File.Move(stagedData, data);
                else DocumentWrite.Exchange(stagedData, data, backup);
                try { DocumentWrite.Replace(stagedScript, script, chosen); }
                catch
                {
                    if (Hash(data) == hashes.DataAfter && Hash(backup) == hashes.DataBefore)
                    {
                        if (hashes.DataBefore == null) File.Delete(data);
                        else File.Move(backup, data, overwrite: true);
                    }
                    throw;
                }
                if (hashes.DataBefore != null) File.Delete(backup);
                complete = true;
            }
            catch
            {
                // Remove the journal only after a verified rollback. A script that is neither the one that was there nor the one staged
                // here is someone else's, and needs no recovery.
                string present = Hash(script);
                complete |= !File.Exists(backup) && Hash(data) == hashes.DataBefore
                    && (present == hashes.ScriptBefore || present != hashes.ScriptAfter);
                throw;
            }
        }
        finally
        {
            if (complete) File.Delete(marker);
        }
    }
}

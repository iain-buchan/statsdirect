using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using StatsDirect.UI;

// The save code (StatsDirectUI/UI/DocumentWrite.cs) in the places where Windows cannot copy a file's access rules to its new version, or
// keeps none: a folder whose files you may change but not who may open them, as an administrator may set up a shared drive; and, run as an
// administrator (GitHub's runner is one), a real share with only Change permission and real FAT32 and exFAT disks.
// With --all it fails unless it can test the real share and disks.
internal static class Program
{
    private static readonly SecurityIdentifier you = WindowsIdentity.GetCurrent().User!;
    private static readonly SecurityIdentifier ownerRights = new("S-1-3-4"), guests = new("S-1-5-32-546"), everyone = new("S-1-1-0");
    private const FileSystemRights Change = FileSystemRights.Modify | FileSystemRights.Synchronize, Read = FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize;
    private static readonly List<string> failures = [];
    private static int checks;

    private static void Check(bool ok, string what)
    {
        checks++;
        if (!ok) failures.Add(what);
        Console.WriteLine((ok ? "PASS " : "FAIL ") + what);
    }

    private static int Main(string[] arguments)
    {
        string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "SaveLocations-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        bool elevated = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        try
        {
            string plain = Folder(root, "Plain", (you, FileSystemRights.FullControl));
            Everyday(plain, "in a folder of your own");
            FromElsewhere(root, plain, plain, "in a folder of your own", mayChangeRules: true);

            string shared = Folder(root, "Shared", (you, Change), (ownerRights, Change));
            Everyday(shared, "in a folder that does not let you change permissions");
            FromElsewhere(root, shared, shared, "in a folder that does not let you change permissions", mayChangeRules: false);

            if (elevated)
            {
                Share(root);
                Disk(root, "fat32");
                Disk(root, "exfat");
            }
            else
            {
                Console.WriteLine("SKIP a real share, FAT32 and exFAT: they need an administrator");
                if (arguments.Contains("--all")) failures.Add("--all needs an administrator");
            }
        }
        catch (Exception ex) { failures.Add(ex.ToString()); Console.WriteLine("FAIL " + ex); }
        finally
        {
            foreach (string folder in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)) Own(folder);
            try { Directory.Delete(root, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Console.WriteLine("NOTE left behind: " + root); }
        }
        Console.WriteLine(failures.Count == 0 ? $"PASS {checks} save location checks" : $"FAILED {failures.Count} of {checks} save location checks");
        return failures.Count == 0 ? 0 : 1;
    }

    // A folder of yours whose files get the given rules and no others.
    private static string Folder(string root, string name, params (SecurityIdentifier Who, FileSystemRights Rights)[] files)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        var rules = new DirectorySecurity();
        rules.SetAccessRuleProtection(true, false);
        rules.AddAccessRule(new FileSystemAccessRule(you, FileSystemRights.FullControl, AccessControlType.Allow));
        foreach ((SecurityIdentifier who, FileSystemRights rights) in files)
            rules.AddAccessRule(new FileSystemAccessRule(who, rights, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.InheritOnly, AccessControlType.Allow));
        new DirectoryInfo(folder).SetAccessControl(rules);
        return folder;
    }

    private static void Own(string folder)
    {
        var rules = new DirectorySecurity();
        rules.SetAccessRuleProtection(true, false);
        rules.AddAccessRule(new FileSystemAccessRule(you, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        try { new DirectoryInfo(folder).SetAccessControl(rules); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string Rules(string file)
    {
        try { return Regex.Replace(new FileInfo(file).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access), @"S-1-5-21[-\d]+", "USER"); }
        catch (Exception ex) when (ex is not FileNotFoundException) { return "none (" + ex.GetType().Name + ")"; }
    }

    // Null when the file was saved, or why it was not.
    private static string? Save(string file, string text)
    {
        try { DocumentWrite.Save(file, temp => File.WriteAllText(temp, text)); return null; }
        catch (Exception ex) { return ex.GetType().Name + " 0x" + ex.HResult.ToString("X8") + ": " + ex.Message; }
    }

    private static bool Clean(string folder) => !Directory.EnumerateFiles(folder, ".statsdirect-*").Any();

    private static string Why(string? refusal) => refusal == null ? "" : " (" + refusal + ")";

    // What every place must do: save a new file and save over it, keep the version replaced when asked, and leave a read-only file and
    // one in use as they are.
    private static void Everyday(string folder, string where)
    {
        Console.WriteLine("== " + where);
        string file = Path.Combine(folder, "Report α.html");
        string? refusal = Save(file, "one");
        Check(refusal == null && File.ReadAllText(file) == "one" && Clean(folder), "a new file is saved " + where + Why(refusal));
        if (refusal != null) return;
        string rules = Rules(file);
        foreach (string version in new[] { "two", "three" })
        {
            refusal = Save(file, version);
            Check(refusal == null && File.ReadAllText(file) == version && Rules(file) == rules && Clean(folder), $"the file is saved over, as version {version}, " + where + Why(refusal));
        }
        string book = Path.Combine(folder, "Book.xlsx");
        File.WriteAllText(book, "old");
        refusal = null;
        try { DocumentWrite.SaveWorkbook(book, temp => File.WriteAllText(temp, "new"), WorkbookSource.Capture(book)); }
        catch (Exception ex) { refusal = ex.Message; }
        Check(refusal == null && File.ReadAllText(book) == "new" && Clean(folder), "a workbook is saved over " + where + Why(refusal));

        string staged = Path.Combine(folder, "staged.tmp"), previous = Path.Combine(folder, "previous.csv");
        File.WriteAllText(staged, "newer");
        refusal = null;
        try { DocumentWrite.Exchange(staged, book, previous); }
        catch (Exception ex) { refusal = ex.Message; }
        Check(refusal == null && File.ReadAllText(book) == "newer" && File.ReadAllText(previous) == "new" && !File.Exists(staged), "the version replaced is kept when asked " + where + Why(refusal));

        File.SetAttributes(file, FileAttributes.ReadOnly);
        refusal = Save(file, "four");
        Check(refusal != null && File.ReadAllText(file) == "three" && Clean(folder), "a read-only file is left as it is " + where + Why(refusal));
        File.SetAttributes(file, FileAttributes.Normal);
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) refusal = Save(file, "four");
        Check(refusal != null && File.ReadAllText(file) == "three" && Clean(folder), "a file in use is left as it is " + where + Why(refusal));
        refusal = Save(file, "four");
        Check(refusal == null && File.ReadAllText(file) == "four" && Clean(folder), "and is saved once it is free " + where + Why(refusal));
        Facts(folder);
    }

    // Files whose rules are not those that their folder would give them. "local" is the folder itself and "place" the way to it that is saved through.
    private static void FromElsewhere(string root, string local, string place, string where, bool mayChangeRules)
    {
        // restricted to you: kept so, or refused where Windows does not let you make such a file
        string source = Folder(root, "Source " + Guid.NewGuid().ToString("N")[..6], (you, FileSystemRights.FullControl));
        string made = Path.Combine(source, "Restricted to you.html"), restricted = Path.Combine(local, "Restricted to you.html");
        File.WriteAllText(made, "old");
        var own = new FileSecurity();
        own.SetAccessRuleProtection(true, false);
        own.AddAccessRule(new FileSystemAccessRule(you, FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(made).SetAccessControl(own);
        File.Move(made, restricted);
        string rules = Rules(restricted);
        string? refusal = Save(Path.Combine(place, "Restricted to you.html"), "new");
        if (refusal == null) Check(File.ReadAllText(restricted) == "new" && Same(Rules(restricted), rules) && Clean(local), "a file restricted to you is saved over and stays restricted " + where + Moved(rules, Rules(restricted)));
        else Check(!mayChangeRules && Told(refusal) && File.ReadAllText(restricted) == "old" && Rules(restricted) == rules && Clean(local), "a file restricted to you is left as it is, saying to use Save As, " + where + Why(refusal));

        // with a rule of its own beside its folder's
        string mixed = Path.Combine(source, "Own rule.html"), denied = Path.Combine(local, "Own rule.html");
        File.WriteAllText(mixed, "old");
        var ruled = new FileInfo(mixed).GetAccessControl(AccessControlSections.Access);
        ruled.AddAccessRule(new FileSystemAccessRule(guests, FileSystemRights.WriteData, AccessControlType.Deny));
        new FileInfo(mixed).SetAccessControl(ruled);
        File.Move(mixed, denied);
        rules = Rules(denied);
        refusal = Save(Path.Combine(place, "Own rule.html"), "new");
        if (mayChangeRules) Check(refusal == null && File.ReadAllText(denied) == "new" && Same(Rules(denied), rules) && Clean(local), "a file with a rule of its own is saved over and keeps it " + where + Why(refusal) + Moved(rules, Rules(denied)));
        else Check(Told(refusal) && File.ReadAllText(denied) == "old" && Rules(denied) == rules && Clean(local), "a file with a rule of its own, which its new version cannot be given, is left as it is, saying to use Save As, " + where + Why(refusal));

        // moved from folders that let in other people, as a colleague's file may be: with no rules of its own, it follows its new folder
        string fresh = Path.Combine(local, "Made here.html");
        File.WriteAllText(fresh, "new");
        foreach (bool more in new[] { true, false })
        {
            source = Folder(root, "Source " + Guid.NewGuid().ToString("N")[..6], more ? [(you, Change), (ownerRights, Change), (guests, Read)] : [(you, Change), (ownerRights, Change)]);
            made = Path.Combine(source, "Moved here.html");
            string moved = Path.Combine(local, "Moved here " + (more ? "more" : "fewer") + ".html");
            File.WriteAllText(made, "old");
            File.Move(made, moved);
            refusal = Save(Path.Combine(place, Path.GetFileName(moved)), "new");
            Check(refusal == null && File.ReadAllText(moved) == "new" && Clean(local) && Same(Rules(moved), Rules(fresh)), "a file moved from a folder with " + (more ? "more" : "fewer")
                + " people is saved over and follows its folder " + where + Why(refusal) + Moved(Rules(fresh), Rules(moved)));
        }
    }

    private static bool Told(string? refusal) => refusal?.Contains("own permissions") == true && refusal.Contains("The file is unchanged. Use Save As");

    // The same rules, whatever Windows notes about how they were inherited (the AI flag).
    private static bool Same(string a, string b) => a.Replace("AI", "") == b.Replace("AI", "");

    private static string Moved(string before, string after) => Same(before, after) ? "" : " [" + before + " -> " + after + "]";

    private static void Share(string root)
    {
        string top = Directory.CreateDirectory(Path.Combine(root, "On a share")).FullName, name = "SD" + Guid.NewGuid().ToString("N")[..8];
        string team = Folder(top, "Team", (you, FileSystemRights.FullControl), (everyone, Change));
        Run("net", $"share {name}=\"{top}\" /GRANT:Everyone,CHANGE");
        try
        {
            string place = @"\\localhost\" + name + @"\Team", where = "on a share that lets you change files but not permissions";
            Everyday(place, where);
            FromElsewhere(root, team, place, where, mayChangeRules: false);
        }
        finally { Run("net", $"share {name} /DELETE /Y"); }
    }

    private static void Disk(string root, string format)
    {
        string image = Path.Combine(root, format + ".vhd");
        char letter = "ZYXWVUTSRQPONMLKJIHG".First(c => !Directory.GetLogicalDrives().Contains(c + @":\"));
        Diskpart(root, $"create vdisk file=\"{image}\" maximum=100 type=expandable", $"select vdisk file=\"{image}\"", "attach vdisk", "create partition primary",
            $"format fs={format} quick label=SDTEST", $"assign letter={letter}");
        try
        {
            string folder = Directory.CreateDirectory(letter + @":\Saves").FullName;
            Check(string.Equals(new DriveInfo(letter + ":").DriveFormat, format, StringComparison.OrdinalIgnoreCase), "a real " + format + " disk is there");
            Everyday(folder, "on a " + format + " disk");
        }
        finally { Diskpart(root, $"select vdisk file=\"{image}\"", "detach vdisk"); }
    }

    // What Windows itself does here, for the record.
    private static void Facts(string folder)
    {
        string Try(Func<string> what) { try { return what(); } catch (Exception ex) { return ex.GetType().Name + " 0x" + ex.HResult.ToString("X8"); } }
        string a = Path.Combine(folder, "fact a"), b = Path.Combine(folder, "fact b"), c = Path.Combine(folder, "fact c");
        string Replace(bool ignore) => Try(() => { File.WriteAllText(a, "a"); File.WriteAllText(b, "b"); File.Delete(c); File.Replace(a, b, c, ignore); return "works"; });
        string strict = Replace(false), lenient = Replace(true);
        string over = Try(() => { File.WriteAllText(a, "a"); File.WriteAllText(b, "b"); File.SetAttributes(b, FileAttributes.ReadOnly); File.Move(a, b, true); return "replaces it"; });
        File.SetAttributes(b, FileAttributes.Normal);
        Console.WriteLine($"NOTE ReplaceFile {strict}; ignoring rules it cannot copy {lenient}; a rename over a read-only file {over}; rules {Rules(b)}");
        foreach (string file in new[] { a, b, c }) File.Delete(file);
    }

    private static void Diskpart(string root, params string[] commands)
    {
        string script = Path.Combine(root, "diskpart.txt");
        File.WriteAllLines(script, commands);
        Run("diskpart", "/s \"" + script + "\"");
    }

    private static void Run(string program, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException(program + " " + arguments + " failed: " + output);
    }
}

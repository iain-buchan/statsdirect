using System.Reflection;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using StatsDirect.UI;

// The save code (StatsDirectUI/UI/DocumentWrite.cs) in the places where Windows cannot copy a file's access rules to its new version, or
// keeps none: a folder whose files you may change but not who may open them, as an administrator may set up a shared drive; and, with --all
// on GitHub's runner, a real share with only Change permission, used by its administrator and by an ordinary person, and real FAT32 and
// exFAT disks. That part makes a share, disks and an account, so it runs on a throwaway machine only.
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
        bool all = arguments.Contains("--all"), throwaway = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true"
            && new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        try
        {
            string plain = Folder(root, "Plain", (you, FileSystemRights.FullControl));
            Everyday(plain, "in a folder of your own");
            BySizeAndTime(plain);
            Linked(plain);
            FromElsewhere(root, plain, plain, "in a folder of your own", mayChangeRules: true, you);

            string shared = Folder(root, "Shared", (you, Change), (ownerRights, Change));
            Everyday(shared, "in a folder that does not let you change permissions");
            FromElsewhere(root, shared, shared, "in a folder that does not let you change permissions", mayChangeRules: false, you);

            Renamed(plain);
            if (all && throwaway)
            {
                Share(root);
                Disk(root, "fat32");
                Disk(root, "exfat");
            }
            else
            {
                Console.WriteLine("SKIP a real share, FAT32 and exFAT: they need --all and GitHub's runner");
                if (all) failures.Add("--all needs GitHub's runner, as an administrator");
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

    // A folder of yours whose files get the given rules and no others. With "open", those people may also add files to it.
    private static string Folder(string root, string name, params (SecurityIdentifier Who, FileSystemRights Rights)[] files) => Folder(root, name, open: false, files);

    private static string Folder(string root, string name, bool open, (SecurityIdentifier Who, FileSystemRights Rights)[] files)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        var rules = new DirectorySecurity();
        rules.SetAccessRuleProtection(true, false);
        rules.AddAccessRule(new FileSystemAccessRule(you, FileSystemRights.FullControl, AccessControlType.Allow));
        foreach ((SecurityIdentifier who, FileSystemRights rights) in files)
            rules.AddAccessRule(new FileSystemAccessRule(who, rights, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, open ? PropagationFlags.None : PropagationFlags.InheritOnly, AccessControlType.Allow));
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

        string taken = Path.Combine(folder, "Taken.html");
        refusal = null;
        try { DocumentWrite.Save(taken, temp => { File.WriteAllText(temp, "ours"); File.WriteAllText(taken, "theirs"); }); }
        catch (IOException ex) { refusal = ex.Message; }
        Check(refusal?.Contains("appeared while it was being saved") == true && File.ReadAllText(taken) == "theirs" && Clean(folder), "a file that appears under a new name during the save is kept " + where + Why(refusal));
        refusal = Save(taken, "ours");
        Check(refusal == null && File.ReadAllText(taken) == "ours" && Clean(folder), "and is replaced when that name is chosen again " + where + Why(refusal));

        string other = Path.Combine(folder, "Other.html");
        string? SaveOverWhile(Action happens)
        {
            File.WriteAllText(taken, "before");
            try { DocumentWrite.Save(taken, temp => { File.WriteAllText(temp, "ours"); happens(); }); return null; }
            catch (IOException ex) { return ex.Message; }
        }
        foreach ((string what, Action happens) in new (string, Action)[]
        {
            ("that is written again", () => File.WriteAllText(taken, "theirs")),
            ("that is written again with the same size and time", () =>
            {
                DateTime time = File.GetLastWriteTimeUtc(taken);
                File.WriteAllText(taken, "theirs");
                File.SetLastWriteTimeUtc(taken, time);
            }),
            ("that another file is put in place of", () => { File.WriteAllText(other, "theirs"); File.Move(other, taken, overwrite: true); })
        })
        {
            refusal = SaveOverWhile(happens);
            Check(refusal?.Contains("that file changed while it was being saved") == true && File.ReadAllText(taken) == "theirs" && Clean(folder), "a file " + what + " during the save over it is kept " + where + Why(refusal));
        }
        refusal = SaveOverWhile(() => File.SetLastWriteTimeUtc(taken, DateTime.UtcNow.AddMinutes(1)));
        Check(refusal == null && File.ReadAllText(taken) == "ours" && Clean(folder), "a file that only gets a new time during the save is replaced " + where + Why(refusal));
        refusal = SaveOverWhile(() => File.Delete(taken));
        Check(refusal == null && File.ReadAllText(taken) == "ours" && Clean(folder), "a file that is deleted during the save is saved as a new one " + where + Why(refusal));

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
        foreach (bool sameWay in new[] { true, false }) TwoAtOnce(folder, sameWay, where);
        Facts(folder);
    }

    // A link to a file is saved where it points and stays a link, whichever way the save is made.
    private static void Linked(string folder)
    {
        string real = Path.Combine(folder, "Real.R"), link = Path.Combine(folder, "Link.R");
        File.WriteAllText(real, "before");
        try { File.CreateSymbolicLink(link, real); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Console.WriteLine("SKIP a link to a file, which only an administrator can make here: " + ex.Message); return; }
        foreach (bool prepared in new[] { false, true })
        {
            string text = prepared ? "prepared" : "saved";
            string? refusal = null;
            if (!prepared) refusal = Save(link, text);
            else
            {
                var chosen = new ChosenName(link);
                string temp = DocumentWrite.Temporary(link);
                try { File.WriteAllText(temp, text); DocumentWrite.Replace(temp, link, chosen); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { refusal = ex.Message; }
                finally { File.Delete(temp); }
            }
            Check(refusal == null && File.ReadAllText(real) == text && new FileInfo(link).LinkTarget == real && Clean(folder),
                "a link to a file is saved where it points and stays a link, " + (prepared ? "from a prepared file" : "through Save") + Why(refusal));
        }
    }

    // Two copies of StatsDirect save over the same version of a file at the same moment. Both would find the version that they are to
    // replace, so only one may look and replace at a time: the other's save is refused, and no save that was said to be done is lost.
    // Windows save in two ways: from a file prepared beside the document (a script), or through Save (most others).
    private static void TwoAtOnce(string folder, bool sameWay, string where)
    {
        const int rounds = 60;
        string file = Path.Combine(folder, "Both.ipynb");
        int lost = 0, saved = 0;
        string? wrong = null;
        for (int round = 0; round < rounds; round++)
        {
            File.WriteAllText(file, "before");
            using var ready = new Barrier(2);
            var done = new bool[2];
            void One(int who)
            {
                void Together(double milliseconds)
                {
                    if (!ready.SignalAndWait(TimeSpan.FromSeconds(20))) throw new TimeoutException();
                    for (var since = Stopwatch.StartNew(); since.Elapsed.TotalMilliseconds < milliseconds;) Thread.SpinWait(20);
                }
                string text = "version " + who;
                var chosen = new ChosenName(file);
                try
                {
                    if (who == 1 && !sameWay) DocumentWrite.Save(file, temp => { File.WriteAllText(temp, text); Together(0); }, chosen);
                    else
                    {
                        string temp = DocumentWrite.Temporary(file);
                        try { File.WriteAllText(temp, text); Together(sameWay ? 0 : round * 0.1); /* Save first has its file put on the disk */ DocumentWrite.Replace(temp, file, chosen); }
                        finally { File.Delete(temp); }
                    }
                    done[who] = true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            var other = new Thread(() => One(1));
            other.Start();
            One(0);
            other.Join();
            string now = File.ReadAllText(file);
            if (done[0] && done[1]) lost++;
            else if (done[0] || done[1]) saved++;
            if (now != (done[0] && done[1] ? now : done[0] ? "version 0" : done[1] ? "version 1" : "before")) wrong = now;
        }
        Check(lost == 0 && saved > 0 && wrong == null && Clean(folder), $"of two saves over a file at the same moment, {(sameWay ? "both from prepared files" : "one through Save")}, one is refused and none is lost "
            + where + $" ({rounds} times: one saved in {saved}, both said to be saved in {lost}{(wrong == null ? "" : ", wrong contents " + wrong)})");
    }

    // Versions that are told apart by size and time: the file is large, or another program has it locked as the save starts.
    private static void BySizeAndTime(string folder)
    {
        string large = Path.Combine(folder, "Large.csv"), locked = Path.Combine(folder, "Locked.csv"), cloud = Path.Combine(folder, "Cloud.csv");
        // The file there is from earlier: Windows often gives two writes within some milliseconds of each other the same time.
        void Earlier(string file) => File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-5));
        void Fill() { using (var file = File.Create(large)) file.SetLength(ChosenName.ReadInFull + 1); Earlier(large); }
        bool Read(string file) => typeof(ChosenName).GetField("contents", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(new ChosenName(file)) != null;
        string? refusal = null;
        Fill();
        try { DocumentWrite.Save(large, temp => { File.WriteAllText(temp, "ours"); using var theirs = File.OpenWrite(large); theirs.WriteByte(1); }); }
        catch (IOException ex) { refusal = ex.Message; }
        Check(!Read(large) && refusal?.Contains("that file changed while it was being saved") == true && new FileInfo(large).Length == ChosenName.ReadInFull + 1 && Clean(folder),
            "a large file that changes during the save over it is kept, and is not read to tell" + Why(refusal));
        Check((refusal = Save(large, "ours")) == null && File.ReadAllText(large) == "ours", "a large file that does not change is replaced" + Why(refusal));

        foreach (bool changes in new[] { false, true })
        {
            File.WriteAllText(locked, "before");
            Earlier(locked);
            refusal = null;
            var holder = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            try { DocumentWrite.Save(locked, temp => { File.WriteAllText(temp, "ours"); holder.Dispose(); if (changes) File.WriteAllText(locked, "theirs"); }); }
            catch (IOException ex) { refusal = ex.Message; }
            finally { holder.Dispose(); }
            Check(changes ? refusal?.Contains("that file changed while it was being saved") == true && File.ReadAllText(locked) == "theirs" : refusal == null && File.ReadAllText(locked) == "ours",
                "a file that another program has locked as the save starts is " + (changes ? "kept when that program changes it" : "replaced once it is free") + Why(refusal));
        }

        File.WriteAllText(cloud, "before");
        bool read = Read(cloud);
        File.SetAttributes(cloud, FileAttributes.Offline);
        Check(read && !Read(cloud), "a file that is only in the cloud is not fetched to tell its version");
        File.SetAttributes(cloud, FileAttributes.Normal);
    }

    // Files whose rules are not those that their folder would give them. "local" is the folder itself, "place" the way to it that is saved
    // through and "who" the person saving.
    private static void FromElsewhere(string root, string local, string place, string where, bool mayChangeRules, SecurityIdentifier who)
    {
        // restricted to you: kept so, or refused where Windows does not let you make such a file
        string source = Folder(root, "Source " + Guid.NewGuid().ToString("N")[..6], (you, FileSystemRights.FullControl), (who, FileSystemRights.FullControl));
        string made = Path.Combine(source, "Restricted to you.html"), restricted = Path.Combine(local, "Restricted to you.html");
        File.WriteAllText(made, "old");
        var own = new FileSecurity();
        own.SetAccessRuleProtection(true, false);
        foreach (SecurityIdentifier person in new[] { you, who }.Distinct()) own.AddAccessRule(new FileSystemAccessRule(person, FileSystemRights.FullControl, AccessControlType.Allow));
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
        if (mayChangeRules) Check(refusal == null && File.ReadAllText(denied) == "new" && OwnRules(Rules(denied)) == OwnRules(rules) && OwnRules(rules) != "" && Clean(local), "a file with a rule of its own is saved over and keeps it " + where + Why(refusal) + Moved(rules, Rules(denied)));
        else Check(Told(refusal) && File.ReadAllText(denied) == "old" && Rules(denied) == rules && Clean(local), "a file with a rule of its own, which its new version cannot be given, is left as it is, saying to use Save As, " + where + Why(refusal));

        // moved from folders that let in other people, as a colleague's file may be: with no rules of its own, it follows its new folder
        string fresh = Path.Combine(local, "Made here.html");
        File.WriteAllText(fresh, "new");
        foreach (bool more in new[] { true, false })
        {
            source = Folder(root, "Source " + Guid.NewGuid().ToString("N")[..6], more ? [(you, Change), (who, Change), (ownerRights, Change), (guests, Read)] : [(you, Change), (who, Change), (ownerRights, Change)]);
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

    // A file's own rules: those not marked as its folder's (ID).
    private static string OwnRules(string rules) => string.Concat(Regex.Matches(rules, @"\([^;]*;([^;]*);[^)]*\)").Where(rule => !rule.Groups[1].Value.Contains("ID")).Select(rule => rule.Value));

    private static string Moved(string before, string after) => Same(before, after) ? "" : " [" + before + " -> " + after + "]";

    // A share with Change permission for everyone, as many are. Its administrator may change permissions all the same. An ordinary person may
    // not, even on files of their own, which is what a user of a shared drive meets.
    private static void Share(string root)
    {
        string top = Directory.CreateDirectory(Path.Combine(root, "On a share")).FullName, share = "SD" + Guid.NewGuid().ToString("N")[..8], person = "sd" + Guid.NewGuid().ToString("N")[..8];
        (SecurityIdentifier, FileSystemRights)[] rights = [(you, FileSystemRights.FullControl), (everyone, FileSystemRights.FullControl)];
        string administrators = Folder(top, "Administrator", open: true, rights), persons = Folder(top, "Person", open: true, rights);
        Run("net", "share", share + "=" + top, "/GRANT:Everyone,CHANGE");
        try
        {
            string place = @"\\localhost\" + share + @"\Administrator", where = "on a share, as its administrator";
            Everyday(place, where);
            FromElsewhere(root, administrators, place, where, mayChangeRules: true, you);

            string secret = "Aa1!" + Guid.NewGuid().ToString("N")[..10], server = @"\\127.0.0.1\" + share;
            Run("net", "user", person, secret, "/add");
            try
            {
                Run("net", "use", server, secret, "/user:" + Environment.MachineName + @"\" + person);
                place = server + @"\Person";
                where = "on a share that lets a person change files but not permissions";
                Everyday(place, where);
                FromElsewhere(root, persons, place, where, mayChangeRules: false, (SecurityIdentifier)new NTAccount(Environment.MachineName, person).Translate(typeof(SecurityIdentifier)));
                string probe = Path.Combine(place, "Report α.html");
                bool refused = false;
                var rules = new FileInfo(probe).GetAccessControl(AccessControlSections.Access);
                rules.AddAccessRule(new FileSystemAccessRule(guests, Read, AccessControlType.Allow));
                try { new FileInfo(probe).SetAccessControl(rules); }
                catch (UnauthorizedAccessException) { refused = true; }
                Check(refused, "Windows does not let that person change permissions there, so this is the case that the save code must meet");
            }
            finally
            {
                Run("net", "use", server, "/delete", "/y");
                Run("net", "user", person, "/delete");
            }
        }
        finally { Run("net", "share", share, "/DELETE", "/Y"); }
    }

    // The rename for a disk or share without ReplaceFile. None of the places here needs it, so it is called by itself.
    private static void Renamed(string folder)
    {
        string staged = Path.Combine(folder, "renamed new"), document = Path.Combine(folder, "renamed"), previous = Path.Combine(folder, "renamed previous");
        var moveOver = typeof(DocumentWrite).GetMethod("MoveOver", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        bool Move() => (bool)moveOver.Invoke(null, [staged, document, previous])!;
        File.WriteAllText(staged, "new");
        File.WriteAllText(document, "old");
        Check(Move() && File.ReadAllText(document) == "new" && File.ReadAllText(previous) == "old" && !File.Exists(staged), "the rename used without ReplaceFile replaces the file and keeps the version replaced");
        File.Delete(previous);
        File.WriteAllText(staged, "newer");
        bool moved;
        using (new FileStream(document, FileMode.Open, FileAccess.Read, FileShare.Read)) moved = Move();
        Check(!moved && File.ReadAllText(document) == "new" && File.ReadAllText(staged) == "newer" && !File.Exists(previous), "that rename leaves a file in use, and the new version, as they are, with no copy beside them");
        File.SetAttributes(document, FileAttributes.ReadOnly);
        moved = Move();
        Check(!moved && File.ReadAllText(document) == "new" && File.ReadAllText(staged) == "newer" && !File.Exists(previous), "and so it does a read-only file");
        File.SetAttributes(document, FileAttributes.Normal);
        File.Delete(staged);
        File.Delete(document);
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
        Run("diskpart", "/s", script);
    }

    private static void Run(string program, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException(program + " " + arguments[0] + " failed: " + output); // the arguments may hold the account's password
    }
}

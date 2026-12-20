using StatsDirect.UI;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Saving and opening R sessions (.sdrsession): the reader against the test files both platforms share (SessionFiles/fixtures.json),
// then the real windows: File > Save R Session, File > Open, the question on closing and the question about a session from elsewhere.
internal static partial class Program
{
    const string BusyR = "R is busy or is waiting for an answer. Finish or stop that command first.";
    const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Type sessionFile = typeof(frmMain).Assembly.GetType("StatsDirect.R.Interactive.RSessionFile")!;

    static object ReadSessionFile(string path, string folder)
    {
        try { return sessionFile.GetMethod("Read", Statics, new[] { typeof(string), typeof(string) })!.Invoke(null, new object[] { path, folder })!; }
        catch (TargetInvocationException error) when (error.InnerException != null) { throw error.InnerException; }
    }

    static string FileHash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    // The evidence folder outlives a run: a folder or file of this check's own starts each run afresh
    static string FreshFolder(string name)
    {
        string folder = Path.Combine(artifacts, name);
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        return folder;
    }
    static string FreshFile(string name)
    {
        string file = Path.Combine(artifacts, name);
        File.Delete(file);
        return file;
    }

    static void CheckSessionFileFormat()
    {
        string fixtures = Path.Combine(AppContext.BaseDirectory, "SessionFiles");
        var words = new Dictionary<string, string>
        {
            ["newer-version"] = "This R session was saved by a newer StatsDirect.", ["not-a-session"] = "This file is not a StatsDirect R session.",
            ["unsafe-name"] = "name is not one a session uses", ["encrypted"] = "encrypted entry", ["link"] = "holds a link",
            ["same-name"] = "two entries with the same name", ["entry-missing"] = "is missing", ["too-large"] = "longer than a session holds",
            ["chart-kind"] = "chart of a kind a session never holds"
        };
        using var list = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixtures, "fixtures.json")));
        int number = 0, refused = 0;
        foreach (var file in list.RootElement.GetProperty("files").EnumerateArray())
        {
            string name = Text(file, "file"), folder = FreshFolder("session-read-" + ++number);
            if (Text(file, "result") == "opens") continue;
            string message = "";
            try { ReadSessionFile(Path.Combine(fixtures, name), folder); }
            catch (IOException error) { message = error.Message; }
            if (!message.Contains(words[Text(file, "reason")], StringComparison.Ordinal) || Directory.EnumerateFileSystemEntries(folder).Any())
                throw new InvalidOperationException(name + " was not refused as " + Text(file, "reason") + " with nothing written: " + message);
            refused++;
        }
        Check(refused == 16, "each of the 16 shared test files a session reader must refuse is refused in its own words, with nothing written");

        string valid = FreshFolder("session-read-valid");
        object content = ReadSessionFile(Path.Combine(fixtures, "valid.sdrsession"), valid);
        var entries = ((System.Collections.IEnumerable)Get(content, "Console")!).Cast<object>().ToArray();
        string script = (string)Get(content, "Script")!;
        Check((string)Get(content, "Title")! == "valid" && (string)Get(content, "RVersion")! == "4.6.2" && (string)Get(content, "Platform")! == "windows"
            && ((IEnumerable<string>)Get(content, "Packages")!).SequenceEqual(new[] { "splines", "stats", "graphics", "grDevices", "utils", "datasets", "methods", "base" })
            && ((DateTime)Get(content, "SavedUtc")!) == new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc)
            && ((string)Get(content, "Hash")!).Length == 64,
            "the shared valid session reads with its title, time, R version and package names, a name no package can have left out");
        Check(script.StartsWith("# StatsDirect worksheet data: script.worksheet-data.csv\n", StringComparison.Ordinal)
            && script.Contains("file(\"script.worksheet-data.csv\", encoding = \"native.enc\")", StringComparison.Ordinal) && script.Contains("café", StringComparison.Ordinal),
            "its Script names its worksheet data by the bare name of the entry");
        Check(string.Join(",", entries.Select(e => (string)Get(e, "Type")!)) == "input,input,output,input,output,notice,input,chart"
            && (string)Get(entries[2], "Text")! == "SESSION_X= 42 \n" && (string)Get(entries[4], "Stream")! == "stderr"
            && ((string)Get(entries[4], "Text")!).Contains("café warning", StringComparison.Ordinal) && (long?)Get(entries[7], "Run") == 4,
            "its Console record reads as four commands, their output, a notice and a chart, and an entry of an unknown kind is left out");
        string chart = (string)Get(entries[7], "Chart")!;
        Check(Path.GetDirectoryName(chart) == valid && Path.GetFileName(chart) == "chart-0001.svg" && File.ReadAllText(chart).Contains("<circle", StringComparison.Ordinal)
            && (string)Get(content, "Workspace")! == Path.Combine(valid, "workspace.RData") && new FileInfo(Path.Combine(valid, "workspace.RData")).Length > 50
            && File.ReadAllText((string)Get(content, "Data")!) == "dose,response\n1,2.5\n2,3.5\n3,5.25\n"
            && Directory.GetFiles(valid).Length == 3,
            "its chart, R variables and worksheet data are written under names the reader chooses, and an unknown entry is not written at all");
        string plain = FreshFolder("session-read-plain");
        object without = ReadSessionFile(Path.Combine(fixtures, "valid-no-variables-no-data.sdrsession"), plain);
        Check(Get(without, "Workspace") == null && Get(without, "Data") == null && Directory.GetFiles(plain).Length == 1,
            "a session saved without variables or worksheet data reads with neither");
    }

    static async Task<ConsoleHost> OpenSessionWindow(frmMain main, string path)
    {
        var before = main.MdiChildren.ToHashSet();
        if (!(bool)Call(main, "OpenFile", path, false)!) throw new InvalidOperationException("File > Open did not open " + path);
        var created = main.MdiChildren.Single(c => !before.Contains(c));
        var host = new ConsoleHost(created); hosts.Add(host);
        await host.Ready();
        await ((Task)Get(created, "PendingSessionRestore")!).WaitAsync(TimeSpan.FromSeconds(90));
        RememberWorker(host);
        // what the session raised while it was brought back is in the window's record before the journal starts from it
        Call(host.View, "ApplyQueuedSessionEvents");
        _ = host.Mark;
        await Wait(() => host.State == "ready", "The opened session's R did not become ready.", 30000);
        await host.WaitBrowserReady();
        return host;
    }

    // Closes the window and answers the question it asks, if it asks one, in the application's own banner
    static async Task<(bool Asked, string Question, string Buttons)> CloseAnswering(frmMain main, ConsoleHost host, string response, Action? close = null, Action<string>? asking = null)
    {
        bool answered = false; string question = "", buttons = ""; Exception? failure = null;
        using var timer = new System.Windows.Forms.Timer { Interval = 20 };
        timer.Tick += (_, _) =>
        {
            try
            {
                if (answered || !(bool)Get(main, "waitingForModalMessage")!) return;
                question = ((Label)Get(main, "lblModalMessageText")!).Text;
                var shown = new[] { "cmdModalMessage1", "cmdModalMessage2", "cmdModalMessage3" }.Select(name => (Button)Get(main, name)!).Where(b => b.Visible).ToArray();
                buttons = string.Join("|", shown.Select(b => (b.Text ?? "").Replace("&", "")));
                var button = shown.FirstOrDefault(b => (b.Text ?? "").Replace("&", "") == response)
                    ?? throw new InvalidOperationException("The close question has no answer " + response + ": " + question + " [" + buttons + "]");
                answered = true;
                asking?.Invoke(question);
                button.PerformClick();
            }
            catch (Exception error) { failure = error; timer.Stop(); }
        };
        timer.Start();
        if (close != null) close(); else host.Document.Close();
        try
        {
            await Wait(() => failure != null || host.Document.IsDisposed || answered && Get(host.Document, "PendingInteractiveClose") == null,
                "The R close request did not finish after its question was answered.", 60000);
        }
        catch (TimeoutException error)
        {
            throw new TimeoutException(error.Message + " (answered " + answered + ": " + question + " [" + buttons + "]; a question is showing: " + Get(main, "waitingForModalMessage")
                + "; the window's close is pending: " + (Get(host.Document, "PendingInteractiveClose") != null) + "; the program's close is pending: " + Get(main, "CloseIsPending") + ")");
        }
        timer.Stop();
        if (failure != null) throw failure;
        return (answered, question, buttons);
    }

    // The checks' own main window has no closing handlers (Program.Main), so quitting is checked in a program that keeps them, as
    // CheckApplicationClose does: it exits with zero only by the main window's own close.
    static async Task CheckQuitAsksAboutSession(string question)
    {
        string fixture = Directory.CreateDirectory(Path.Combine(artifacts, "session-quit-" + Guid.NewGuid().ToString("N"))).FullName;
        var start = new ProcessStartInfo(TestHost, "--real-session-quit") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        start.Environment["STATSDIRECT_INTERACTIVE_R_ARTIFACTS"] = fixture;
        start.Environment["WEBVIEW2_USER_DATA_FOLDER"] = Path.Combine(fixture, "webview");
        using var child = Process.Start(start)!;
        Task<string> output = child.StandardOutput.ReadToEndAsync();
        try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(150)); }
        catch (TimeoutException) { child.Kill(true); }
        string said = (await output).Trim();
        string Marker(string name) => File.Exists(Path.Combine(fixture, name)) ? File.ReadAllText(Path.Combine(fixture, name)) : "(none)";
        Check(Marker("cancelled") == question && Marker("carried-on") == "AFTER_QUIT=9",
            "quitting StatsDirect asks about an R session that holds work of the user's own; Cancel stops the quit, and R carries on (" + Marker("cancelled") + "; " + said + ")");
        Check(child.ExitCode == 0 && Marker("asked-again") == question,
            "quitting again asks again, and Don't Save lets StatsDirect close (exit " + child.ExitCode + "; " + Marker("asked-again") + "; " + said + ")");
    }

    // Runs in a program of its own (--real-session-quit), whose main window keeps its closing handlers and ends the program when it closes
    private static async Task QuitWithSession(frmMain main)
    {
        const string question = "Save this R session? The Script, the Console's output and charts, and R's variables are kept only if you save the session.";
        var host = await NewConsole(main);
        int mark = host.Mark;
        Call(host.Document, "ShowR", "quitValue <- 9\ncat('QUIT_CHECK=', quitValue, '\\n', sep = '')\n", "Session quit check", null, true);
        await host.Finished(mark);
        mark = host.Mark;
        await InvokeAsync(host.Document, "RunAISuggestionAsync", "cat('AI_BEFORE_QUIT\\n')");
        await host.Finished(mark);
        if ((bool)Get(host.Document, "Dirty")!) throw new InvalidOperationException("The Script changed, so the quit would ask the older question.");

        var quit = await CloseAnswering(main, host, "Cancel", () => main.Close());
        await Wait(() => !(bool)Get(main, "CloseIsPending")!, "The cancelled quit did not settle.");
        await Task.Delay(300);
        if (!quit.Asked || quit.Question != question || main.IsDisposed || !main.Visible || host.Document.IsDisposed || !host.Document.Visible
            || Get(host.Document, "PendingInteractiveClose") != null)
            throw new InvalidOperationException("Cancel did not stop the quit and leave the R window as it was: asked " + quit.Asked + " " + quit.Question);
        File.WriteAllText(Path.Combine(artifacts, "cancelled"), quit.Question);
        await host.Run("cat('AFTER_QUIT=', quitValue, '\\n', sep = '')", "AFTER_QUIT=9");
        File.WriteAllText(Path.Combine(artifacts, "carried-on"), "AFTER_QUIT=9");

        // The Console command has added to the Script, which is still work of a session with no file: the same question, and Don't Save
        // lets the main window close, which ends this program with zero.
        await CloseAnswering(main, host, "Don't Save", () => main.Close(), asked => File.WriteAllText(Path.Combine(artifacts, "asked-again"), asked));
        await Task.Delay(TimeSpan.FromSeconds(20));
        throw new TimeoutException("The main window did not close after Don't Save.");
    }

    static (HashSet<string> Names, JsonElement Manifest, JsonElement[] Console, string Script) SavedSession(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        string Read(string name) { using var reader = new StreamReader(zip.GetEntry(name)!.Open(), new UTF8Encoding(false, true)); return reader.ReadToEnd(); }
        return (zip.Entries.Select(e => e.FullName).ToHashSet(), JsonSerializer.Deserialize<JsonElement>(Read("session.json")),
            JsonSerializer.Deserialize<JsonElement>(Read("console.json")).GetProperty("entries").EnumerateArray().ToArray(), Read("script.R"));
    }

    static bool HasNotice(ConsoleHost host, string text) =>
        host.Events.Any(e => Kind(e) == "notice" && Text(e, "text").Contains(text, StringComparison.Ordinal));

    static async Task CheckSessionFiles(frmMain main)
    {
        CheckSessionFileFormat();
        var asked = new List<string>();
        var variables = DialogResult.Cancel;
        var answer = typeof(frmScript).GetProperty("SessionVariablesAnswer", Statics)!;
        answer.SetValue(null, (Func<string, DialogResult>)(path => { asked.Add(path); return variables; }));
        try { await CheckSessionWindows(main, asked, value => variables = value); }
        finally { answer.SetValue(null, null); }
    }

    static async Task CheckSessionWindows(frmMain main, List<string> asked, Action<DialogResult> answerVariables)
    {
        const string question = "Save this R session? The Script, the Console's output and charts, and R's variables are kept only if you save the session.";
        const string choices = "Save|Don't Save|Cancel";

        // Save: a window with work of the user's own
        var host = await NewConsole(main);
        await host.Start(); RememberWorker(host);
        string witness = FreshFile("session-ran.txt").Replace('\\', '/');
        await host.Run("library(splines); sessionValue <- 41 + 1; sessionLabel <- 'caf\\u00e9'; cat('SESSION_X=', sessionValue, '\\n', sep = '')", "SESSION_X=42");
        await host.Run("cat('ran', file = '" + witness + "'); plot(1:3, main = 'Session chart'); cat('PLOT_DONE\\n')", "PLOT_DONE");
        Check(File.Exists(witness) && host.Events.Any(e => Kind(e) == "plot") && (bool)Get(host.Document, "Dirty")!, "the session to save has run commands typed in the Console and drawn a chart");
        string saved = FreshFile("analysis.sdrsession");
        var chosen = new List<string?>();
        Set(host.Document, "RSessionFileChooser", (Func<string, string>)(current => { chosen.Add(current); return saved; }));
        host.Document.Activate();
        var file = (ToolStripMenuItem)Get(main, "fileToolStripMenuItem")!;
        var names = file.DropDownItems.Cast<ToolStripItem>().Select(item => item.Name ?? "").ToList();
        int save = names.IndexOf("SaveRSessionToolStripMenuItem");
        Check(save > 0 && names[save + 1] == "SaveRSessionAsToolStripMenuItem" && file.DropDownItems[save].Available && file.DropDownItems[save + 1].Available
            && (file.DropDownItems[save - 1].Text ?? "").Replace("&", "").StartsWith("Save as", StringComparison.OrdinalIgnoreCase)
            && (file.DropDownItems[save].Text ?? "").Replace("&", "") == "Save R Session" && (file.DropDownItems[save + 1].Text ?? "") == "Save R Session As...",
            "File has Save R Session and Save R Session As after Save As while an R window is active");
        file.DropDownItems[save].PerformClick();
        await Wait(() => File.Exists(saved) && !(bool)Get(host.Document, "Dirty")! && HasNotice(host, "(the R session is saved as analysis.sdrsession)"),
            "File > Save R Session did not save the session.", 60000);
        var first = SavedSession(saved);
        var manifest = first.Manifest;
        Check(first.Names.SetEquals(new[] { "session.json", "script.R", "console.json", "charts/0001.svg", "workspace.RData" })
            && Text(manifest, "format") == "statsdirect-r-session" && manifest.GetProperty("version").GetInt32() == 1
            && Text(manifest.GetProperty("app"), "platform") == "windows" && Text(manifest, "title") == "analysis"
            && System.Text.RegularExpressions.Regex.IsMatch(Text(manifest.GetProperty("r"), "version"), @"^\d+\.\d+\.\d+$")
            && manifest.GetProperty("r").GetProperty("packages").EnumerateArray().Select(p => p.GetString()).Contains("splines")
            && Text(manifest, "workspace") == "workspace.RData" && manifest.GetProperty("data").ValueKind == JsonValueKind.Null,
            "the saved session is a ZIP of its manifest, Script, Console record, chart and R variables, and names R's version and attached packages");
        Check(first.Console.Any(e => Text(e, "type") == "input" && Text(e, "text").Contains("sessionValue <- 41 + 1", StringComparison.Ordinal))
            && first.Console.Any(e => Text(e, "type") == "output" && Text(e, "text").Contains("SESSION_X=42", StringComparison.Ordinal))
            && first.Console.Count(e => Text(e, "type") == "chart" && Text(e, "entry") == "charts/0001.svg" && Text(e, "mime") == "image/svg+xml") == 1
            && first.Script.Contains("sessionValue <- 41 + 1", StringComparison.Ordinal),
            "its Console record holds the commands, their output and the chart, and its Script the commands typed in the Console");
        Check(chosen.Count == 1 && (string)Get(host.Document, "Path")! == saved && Directory.GetFiles(artifacts).Count(f => Path.GetFileName(f).StartsWith("analysis.sdrsession", StringComparison.OrdinalIgnoreCase)) == 1,
            "the window now shows the session file, which was written whole with no working file left beside it");
        string savedScript = ((string)Get(host.Document, "LearningScript")!).Replace("\r", "");
        var quiet = await CloseAnswering(main, host, "Cancel");
        await Wait(() => host.Document.IsDisposed, "A saved session window did not close.");
        Check(!quiet.Asked, "a window whose session is saved closes without a question");

        // Open: everything back, nothing run again
        File.Delete(witness);
        var opened = await OpenSessionWindow(main, saved);
        Check(asked.Count == 0, "a session this StatsDirect saved opens without a question about its variables");
        var shown = opened.Events;
        string output = (string)Get(opened.Session, "OutputDirectory")!;
        var chart = shown.FirstOrDefault(e => Kind(e) == "plot");
        Check(shown.Any(e => Kind(e) == "inputEcho" && Text(e, "origin") == "restored" && Text(e, "text").Contains("sessionValue <- 41 + 1", StringComparison.Ordinal))
            && string.Concat(shown.Where(e => Kind(e) == "output").Select(e => Text(e, "text"))).Contains("SESSION_X=42", StringComparison.Ordinal)
            && HasNotice(opened, "Nothing was run again."),
            "the opened session shows its commands and their output again, and says that nothing was run again");
        Check(chart.ValueKind == JsonValueKind.Object && Path.GetDirectoryName(Text(chart, "path")) == output && File.Exists(Text(chart, "path"))
            && Text(chart, "preview").StartsWith("data:image/svg+xml;base64,", StringComparison.Ordinal),
            "its chart is shown again from a copy in the new session's own output folder");
        Check(!File.Exists(witness) && ((string)Get(opened.Document, "LearningScript")!).Replace("\r", "") == savedScript
            && !(bool)Get(opened.Document, "Dirty")! && (string)Get(opened.Document, "Path")! == saved,
            "opening a session runs none of its commands, and its Script is as it was saved, with nothing unsaved");
        var page = await opened.Snapshot();
        Check(page.GetProperty("history").GetArrayLength() == 0, "the saved commands are not offered for recall as commands typed here");
        Set(opened.Document, "RSessionFileChooser", (Func<string, string>)(current => { chosen.Add("unexpected"); return null!; }));
        await opened.Run("cat('RESTORED=', sessionValue, ' ', nchar(sessionLabel), ' ', utf8ToInt(substr(sessionLabel, 4, 4)), ' ', 'package:splines' %in% search(), '\\n', sep = '')",
            "RESTORED=42 4 233 TRUE");
        Check(true, "R's variables are loaded and the package the session had attached is attached again");

        // Close: the session question, in its own words
        var cancelled = await CloseAnswering(main, opened, "Cancel");
        Check(cancelled.Asked && cancelled.Question == question && cancelled.Buttons == choices && !opened.Document.IsDisposed && (bool)Get(opened.Document, "Dirty")!,
            "closing a session with a new command asks Save this R session? with Save, Don't Save and Cancel, and Cancel keeps the window");
        string before = FileHash(saved);
        var kept = await CloseAnswering(main, opened, "Save");
        await Wait(() => opened.Document.IsDisposed, "The session window did not close after Save.");
        var second = SavedSession(saved);
        Check(kept.Asked && FileHash(saved) != before && chosen.Count == 1 && second.Script.Contains("RESTORED=", StringComparison.Ordinal)
            && second.Console.Any(e => Text(e, "type") == "output" && Text(e, "text").Contains("RESTORED=42", StringComparison.Ordinal))
            && second.Console.Count(e => Text(e, "type") == "chart") == 1,
            "Save in the question writes the session to its own file without asking for a name, with the earlier output, the chart and the new command");

        // A session from elsewhere: asked about its variables first
        string elsewhere = FreshFile("from-elsewhere.sdrsession");
        File.Copy(saved, elsewhere);
        using (var zip = ZipFile.Open(elsewhere, ZipArchiveMode.Update))
        using (var writer = new StreamWriter(zip.CreateEntry("note.txt").Open())) writer.Write("changed since StatsDirect wrote it");
        int windows = main.MdiChildren.Length;
        answerVariables(DialogResult.Cancel);
        Check(!(bool)Call(main, "OpenFile", elsewhere, false)! && asked.Count == 1 && asked[0] == elsewhere && main.MdiChildren.Length == windows,
            "a session file StatsDirect did not write asks about its variables first, and Cancel opens nothing");
        answerVariables(DialogResult.No);
        string unchanged = FileHash(elsewhere);
        var without = await OpenSessionWindow(main, elsewhere);
        await without.Run("cat('WITHOUT=', exists('sessionValue'), ' ', 'package:splines' %in% search(), '\\n', sep = '')", "WITHOUT=FALSE TRUE");
        Check(asked.Count == 2 && HasNotice(without, "R's variables were not loaded, as you chose.") && HasNotice(without, "Nothing was run again.")
            && string.Concat(without.Events.Where(e => Kind(e) == "output").Select(e => Text(e, "text"))).Contains("SESSION_X=42", StringComparison.Ordinal),
            "Open Without Variables shows the Script and the Console's output, loads no variable, and says so");
        var nameAsked = new List<string>();
        Set(without.Document, "RSessionFileChooser", (Func<string, string>)(current => { nameAsked.Add(current); return null!; }));
        bool replaced = await (Task<bool>)Call(without.Document, "SaveSessionAsync", false)!;
        Check(!replaced && nameAsked.Count == 1 && string.Equals(Path.GetFullPath(nameAsked[0]), Path.GetFullPath(elsewhere), StringComparison.OrdinalIgnoreCase)
            && FileHash(elsewhere) == unchanged,
            "a session opened without its variables is not saved over its file unasked: Save R Session asks for a name, and Cancel leaves the file as it was");
        var discarded = await CloseAnswering(main, without, "Don't Save");
        await Wait(() => without.Document.IsDisposed, "Don't Save did not close the session window.");
        Check(discarded.Asked && discarded.Question == question && FileHash(elsewhere) == unchanged && !SavedSession(elsewhere).Script.Contains("WITHOUT=", StringComparison.Ordinal),
            "Don't Save closes the window and leaves the session file as it was");
        answerVariables(DialogResult.Yes);
        var loaded = await OpenSessionWindow(main, elsewhere);
        await loaded.Run("cat('WITH=', sessionValue, '\\n', sep = '')", "WITH=42");
        Check(asked.Count == 3, "Load Variables loads them");
        await CloseAnswering(main, loaded, "Don't Save");
        await Wait(() => loaded.Document.IsDisposed, "The loaded session window did not close.");

        // The rule for asking: only work of the user's own
        var written = await NewConsole(main);
        int mark = written.Mark;
        Call(written.Document, "ShowR", "ownValue <- 5\ncat('OWN_SCRIPT=', ownValue, '\\n', sep = '')\n", "Session rule check", null, true);
        await written.Finished(mark); RememberWorker(written);
        await Wait(() => written.Output(mark).Contains("OWN_SCRIPT=5", StringComparison.Ordinal), "The script StatsDirect wrote did not run.");
        var unasked = await CloseAnswering(main, written, "Cancel");
        await Wait(() => written.Document.IsDisposed, "A window that only ran StatsDirect's own script did not close.");
        Check(!unasked.Asked, "a window that only ran a script StatsDirect wrote closes without a question");

        var assisted = await NewConsole(main);
        mark = assisted.Mark;
        Call(assisted.Document, "ShowR", "ownValue <- 5\ncat('OWN_SCRIPT=', ownValue, '\\n', sep = '')\n", "Session rule check", null, true);
        await assisted.Finished(mark); RememberWorker(assisted);
        mark = assisted.Mark;
        await InvokeAsync(assisted.Document, "RunAISuggestionAsync", "aiValue <- ownValue + 2; cat('AI_RAN=', aiValue, '\\n', sep = '')");
        await assisted.Finished(mark);
        await Wait(() => assisted.Output(mark).Contains("AI_RAN=7", StringComparison.Ordinal), "The AI Assist code did not run.");
        string fromAI = FreshFile("assisted.sdrsession");
        Set(assisted.Document, "RSessionFileChooser", (Func<string, string>)(current => fromAI));
        Check(!(bool)Get(assisted.Document, "Dirty")!, "AI Assist code runs without changing the Script");
        var afterAI = await CloseAnswering(main, assisted, "Save");
        await Wait(() => assisted.Document.IsDisposed, "The window did not close after saving its session.", 60000);
        var kept2 = SavedSession(fromAI);
        Check(afterAI.Asked && afterAI.Question == question && afterAI.Buttons == choices
            && kept2.Console.Any(e => Text(e, "type") == "output" && Text(e, "text").Contains("AI_RAN=7", StringComparison.Ordinal)) && kept2.Names.Contains("workspace.RData"),
            "after AI Assist code has run, closing asks about the session, and Save asks for a name and saves it");

        var suggested = await NewConsole(main);
        Set(suggested.Document, "AIWrittenScript", true);
        Call(suggested.Document, "ShowR", "suggestedValue <- 3\ncat('SUGGESTED=', suggestedValue, '\\n', sep = '')\n", "AI suggestion — review before running", null, false);
        await suggested.TwoFrames();
        Check(Call(suggested.Document, "QuestionOnClose")!.ToString() == "None", "a script an assistant wrote, opened and not yet run, is nothing to ask about");
        mark = suggested.Mark;
        Call(suggested.Document, "RunR");
        await suggested.Finished(mark); RememberWorker(suggested);
        await Wait(() => Call(suggested.Document, "QuestionOnClose")!.ToString() == "Session", "Running an assistant's script was not taken as work of the user's own.");
        var afterRun = await CloseAnswering(main, suggested, "Don't Save");
        await Wait(() => suggested.Document.IsDisposed, "The AI suggestion window did not close.");
        Check(afterRun.Asked && afterRun.Question == question && suggested.Output(mark).Contains("SUGGESTED=3", StringComparison.Ordinal),
            "once the user has run a script an assistant wrote, closing asks about the session, though the Script is unchanged");

        // Quitting asks about such a session too, and Cancel stops the quit: in a program of its own, with the main window's real closing
        await CheckQuitAsksAboutSession(question);

        // A busy R is not interrupted
        var busy = await NewConsole(main);
        await busy.Start(); RememberWorker(busy);
        string unsaved = FreshFile("busy.sdrsession");
        Set(busy.Document, "RSessionFileChooser", (Func<string, string>)(current => unsaved));
        mark = await busy.Submit("Sys.sleep(30)");
        await Wait(() => busy.State == "busy", "R did not become busy.");
        string refusal = "";
        try { await (Task<bool>)Call(busy.Document, "SaveSessionAsync", true)!; }
        catch (InvalidOperationException error) { refusal = error.Message; }
        Check(refusal == BusyR && !File.Exists(unsaved) && busy.State == "busy", "a session is not saved while R is busy: nothing is written and R runs on");
        await busy.Stop(mark);
        await CloseAnswering(main, busy, "Don't Save");
        await Wait(() => busy.Document.IsDisposed, "The busy-check window did not close.");

        // Worksheet data travel in the file, and the opened Script reads a copy of the window's own
        var launcher = typeof(frmMain).Assembly.GetType("StatsDirect.R.WorksheetRLauncher")!;
        string import = (string)launcher.GetMethod("CreateImportFolder", Statics)!.Invoke(null, null)!;
        try
        {
            string csv = Path.Combine(import, "worksheet-data.csv");
            const string rows = "dose,response\n1,2.5\n2,3.5\n3,5.25\n";
            File.WriteAllText(csv, rows, new UTF8Encoding(false));
            var data = await NewConsole(main);
            Set(data.Document, "WorksheetImportFolder", import);
            string reader = "worksheet_data <- utils::read.csv(file(\"" + csv.Replace('\\', '/') + "\", encoding = \"native.enc\"), check.names = FALSE)\n"
                + "cat('ROWS=', nrow(worksheet_data), '\\n', sep = '')\n";
            mark = data.Mark;
            Call(data.Document, "ShowR", reader, "Session data check", null, true);
            await data.Finished(mark); RememberWorker(data);
            await Wait(() => data.Output(mark).Contains("ROWS=3", StringComparison.Ordinal), "The script did not read its worksheet data.");
            string withData = FreshFile("with-data.sdrsession");
            Set(data.Document, "RSessionFileChooser", (Func<string, string>)(current => withData));
            Check(await (Task<bool>)Call(data.Document, "SaveSessionAsync", false)!, "a window StatsDirect opened on worksheet data saves its session");
            var held = SavedSession(withData);
            string dataEntry;
            using (var zip = ZipFile.OpenRead(withData))
            using (var text = new StreamReader(zip.GetEntry("script.worksheet-data.csv")!.Open())) dataEntry = text.ReadToEnd();
            Check(dataEntry == rows && Text(held.Manifest, "data") == "script.worksheet-data.csv"
                && held.Script.StartsWith("# StatsDirect worksheet data: script.worksheet-data.csv", StringComparison.Ordinal)
                && held.Script.Contains("utils::read.csv(file(\"script.worksheet-data.csv\", encoding = \"native.enc\")", StringComparison.Ordinal)
                && !held.Script.Contains("StatsDirect-worksheet-r-", StringComparison.Ordinal),
                "the session file holds the worksheet data, and its Script names them by the entry's bare name, not by a path on this computer");
            var closedData = await CloseAnswering(main, data, "Cancel");
            await Wait(() => data.Document.IsDisposed, "The worksheet data window did not close.");
            Check(!closedData.Asked, "the saved worksheet data session closes without a question");

            var again = await OpenSessionWindow(main, withData);
            string script = ((string)Get(again.Document, "LearningScript")!).Replace("\r", "");
            var match = System.Text.RegularExpressions.Regex.Match(script, "file\\(\"([^\"]+)\", encoding");
            string own = match.Groups[1].Value.Replace('/', '\\');
            Check(match.Success && File.Exists(own) && File.ReadAllText(own) == rows && !own.StartsWith(import, StringComparison.OrdinalIgnoreCase)
                && !script.Contains("# StatsDirect worksheet data:", StringComparison.Ordinal) && !(bool)Get(again.Document, "Dirty")!,
                "the opened Script reads a copy of the data that the new window keeps for itself");
            mark = again.Mark;
            Call(again.Document, "RunR");
            await again.Finished(mark);
            await Wait(() => again.Output(mark).Contains("ROWS=3", StringComparison.Ordinal), "The opened session's Script did not read its data.");
            Check(true, "running the opened Script reads the worksheet data again");
            var closedAgain = await CloseAnswering(main, again, "Cancel");
            await Wait(() => again.Document.IsDisposed, "The opened worksheet data session did not close.");
            Check(!closedAgain.Asked && !File.Exists(own), "running the saved Script unchanged is not work to ask about, and the window's copy of the data goes with it");
        }
        finally { launcher.GetMethod("DeleteImportFolder", Statics)!.Invoke(null, new object?[] { import }); }
    }
}

using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Text;
using System.Text.Json.Nodes;

internal static partial class Program
{
    // The Google sign-in stays from one session to the next until Disconnect. Made-up files only: no check reads the
    // real sign-in of Google's program.
    private static async Task TestGeminiSignIn()
    {
        string place = Path.Combine(root, "gemini-sign-in-" + Guid.NewGuid().ToString("N")), records = Path.Combine(place, "records");
        var store = new GeminiSignInStore(records);
        string Home(string profile) => Path.Combine(place, profile, ".gemini", "antigravity-cli");
        string first = Path.Combine(place, "first");
        Check(!store.Exists && !store.Save(first) && !store.Restore(first) && !Directory.Exists(records), "No sign-in files: nothing is kept or restored");
        Directory.CreateDirectory(Home("first"));
        File.WriteAllText(Path.Combine(Home("first"), "antigravity-oauth-token-unified"), "MADE-UP-SIGN-IN-PELICAN-58");
        File.WriteAllBytes(Path.Combine(Home("first"), "antigravity-oauth-token-unified-session"), []);
        File.WriteAllText(Path.Combine(Home("first"), "antigravity-oauth-token.copy of mine"), "MADE-UP-OTHER-NAME");
        File.WriteAllText(Path.Combine(Home("first"), "settings.json"), "MADE-UP-OTHER-FILE");
        Check(store.Save(first) && store.Exists, "The sign-in files of a connection are kept");
        string keptPath = Path.Combine(records, "gemini-sign-in.bin");
        var kept = File.ReadAllBytes(keptPath);
        Check(Directory.GetFileSystemEntries(records).Length == 1 && !Encoding.UTF8.GetString(kept).Contains("PELICAN")
            && !Encoding.Unicode.GetString(kept).Contains("PELICAN") && !Encoding.UTF8.GetString(kept).Contains("oauth"),
            "Only protected text is written, in one file");
        Check(store.Restore(Path.Combine(place, "second"))
            && File.ReadAllText(Path.Combine(Home("second"), "antigravity-oauth-token-unified")) == "MADE-UP-SIGN-IN-PELICAN-58"
            && new FileInfo(Path.Combine(Home("second"), "antigravity-oauth-token-unified-session")).Length == 0
            && Directory.GetFiles(Home("second")).Length == 2 && Directory.GetFileSystemEntries(Path.Combine(place, "second", ".gemini")).Length == 1,
            "The next connection's folder gets the sign-in files and nothing else");
        File.WriteAllText(Path.Combine(Home("second"), "antigravity-oauth-token-unified"), "MADE-UP-ALREADY-THERE");
        Check(!store.Restore(Path.Combine(place, "second")) && store.Exists
            && File.ReadAllText(Path.Combine(Home("second"), "antigravity-oauth-token-unified")) == "MADE-UP-ALREADY-THERE",
            "A file already in the folder is neither written over nor removed, and the kept sign-in stays");
        File.WriteAllText(Path.Combine(Home("first"), "antigravity-oauth-token-unified"), "MADE-UP-RENEWED-HERON-41");
        Check(store.Save(first) && store.Restore(Path.Combine(place, "third"))
            && File.ReadAllText(Path.Combine(Home("third"), "antigravity-oauth-token-unified")) == "MADE-UP-RENEWED-HERON-41",
            "A renewed sign-in replaces the kept one");
        File.WriteAllBytes(Path.Combine(Home("first"), "antigravity-oauth-token-unified"), new byte[70000]);
        Check(!store.Save(first) && store.Restore(Path.Combine(place, "fourth"))
            && File.ReadAllText(Path.Combine(Home("fourth"), "antigravity-oauth-token-unified")) == "MADE-UP-RENEWED-HERON-41",
            "An oversized file is not kept, and the kept sign-in stays as it was");
        var damaged = File.ReadAllBytes(keptPath);
        damaged[^1] ^= 0x55;
        File.WriteAllBytes(keptPath, damaged);
        Check(!store.Restore(Path.Combine(place, "fifth")) && !store.Exists && !Directory.Exists(Home("fifth")),
            "A kept sign-in that cannot be read is removed and nothing is written");
        Check(store.Remove() && !store.Exists, "Removing a sign-in that is not kept is no fault");

        // One session after another, with the stand-in for Google's program.
        var history = new JsonArray(new JsonObject { ["role"] = "user", ["text"] = "What is a median?" });
        Task<ChatGPTTutor.Reply> Ask(ChatGPTTutor tutor) => tutor.ConverseAsync("", history, new JsonArray(), false, null,
            (_, _) => throw new Exception("Tool invoked"), CancellationToken.None, guidanceOnly: true, recipient: tutor.Account?.Recipient);
        var f = new GeminiFixture { Folder = Path.Combine(place, "tutor") };
        using (var t = f.Start())
        {
            await t.RefreshAccountAsync();
            Check(!t.Connected && f.Starts == 0, "With no kept sign-in, looking does not start Google's program");
            await t.SignInAsync();
            Check(t.Connected && f.Starts == 1 && f.Kept == 1 && File.Exists(f.KeptFile), "The sign-in is kept once the connection is confirmed");
        }
        using (var t = f.Start())
        {
            Check(!t.Connected && t.State == AIConnectionState.SignedOut, "A new session starts unconnected");
            await t.RefreshAccountAsync();
            Check(t.Connected && t.IsGemini && f.Starts == 2 && t.Choice.Name == "Gemini Helium", "The first look connects from the kept sign-in, without a sign-in by the user");
            Check(f.Pages == 1, "Google's page opened once, for the user's own sign-in, and not for the kept one");
            Check((await Ask(t)).Text == "Synthetic answer.", "A question is answered on the restored connection");
            await t.RefreshAccountAsync();
            Check(f.Starts == 2, "A later look starts nothing more");
            f.Fault = "changed";
            try { await Ask(t); throw new Exception("Expected the connection to end"); }
            catch (GeminiConnectionException) { }
            f.Fault = null;
            await t.RefreshAccountAsync();
            Check(!t.Connected && f.Starts == 2 && File.Exists(f.KeptFile), "A connection that failed is not made again unasked, and its sign-in stays kept");
            await t.SignInAsync();
            Check(t.Connected && f.Starts == 3, "Continue with Google connects again from the kept sign-in");
            f.Fault = "expired";
            try { await Ask(t); throw new Exception("Expected the sign-in to end"); }
            catch (GeminiConnectionException) { }
            f.Fault = null;
            Check(!t.Connected && !File.Exists(f.KeptFile) && t.Status == GeminiAcp.SignInExpired, "A sign-in that Google ends during a session is forgotten");
            await t.SignInAsync();
            Check(t.Connected && File.Exists(f.KeptFile), "Signing in again keeps the new sign-in");
        }
        f.RefuseSignIns = 1;
        using (var t = f.Start())
        {
            int starts = f.Starts;
            await t.RefreshAccountAsync();
            Check(!t.Connected && f.Starts == starts + 1 && !File.Exists(f.KeptFile) && t.Status == GeminiAcp.SignInExpired,
                "A kept sign-in that Google no longer accepts is forgotten at the first look");
            await t.RefreshAccountAsync();
            Check(f.Starts == starts + 1, "It is not tried again");
            await t.SignInAsync();
            Check(t.Connected && File.Exists(f.KeptFile), "Continue with Google then signs in afresh");
        }
        f.RefuseSignIns = 1;
        using (var t = f.Start())
        {
            int starts = f.Starts, confirmed = f.Kept;
            string before = File.ReadAllText(f.KeptFile);
            await t.SignInAsync();
            Check(t.Connected && f.Starts == starts + 2 && f.Kept == confirmed + 1 && File.ReadAllText(f.KeptFile) != before,
                "Continue with Google with a kept sign-in that Google refuses forgets it and signs in afresh, in one step");
        }
        f.AgentVersion = "1.0.0";
        using (var t = f.Start())
        {
            int starts = f.Starts;
            await t.RefreshAccountAsync();
            Check(!t.Connected && f.Starts == starts + 1 && File.Exists(f.KeptFile) && t.Status == GeminiAcp.TooOld,
                "An Antigravity that is too old says so, and the kept sign-in stays");
            try { await t.SignInAsync(); throw new Exception("Expected the old Antigravity to be refused"); }
            catch (GeminiConnectionException) { }
            Check(!t.Connected && f.Starts == starts + 2 && File.Exists(f.KeptFile), "Continue with Google does not forget the sign-in for that either");
            f.AgentVersion = "1.6.1";
            await t.SignInAsync();
            Check(t.Connected && f.Starts == starts + 3, "With Antigravity updated the kept sign-in connects");
            await t.SignOutAsync();
            Check(!t.Connected && !File.Exists(f.KeptFile) && t.Status == "Disconnected from Google Gemini.", "Disconnect forgets the kept sign-in");
            await t.RefreshAccountAsync();
            Check(!t.Connected && f.Starts == starts + 3, "After Disconnect nothing connects by itself");
        }
        using (var t = f.Start())
        {
            int starts = f.Starts;
            await t.RefreshAccountAsync();
            Check(!t.Connected && f.Starts == starts, "The next session after Disconnect starts unconnected");
            await t.SignInAsync();
            await t.ChangeProviderAsync(AIProvider.Gemini, () => { });
            Check(t.Connected && File.Exists(f.KeptFile), "Kept again after a new sign-in");
        }
        // The look at a kept sign-in never opens Google's page, also when the kept sign-in cannot be put back.
        f.KeptUnreadable = true;
        using (var t = f.Start())
        {
            int starts = f.Starts, pages = f.Pages, closed = f.Closed;
            string signedOut = t.Status;
            await t.RefreshAccountAsync();
            Check(!t.Connected && t.State == AIConnectionState.SignedOut && t.Status == signedOut
                && f.Starts == starts + 1 && f.Pages == pages && f.Closed == closed + 1,
                "A kept sign-in that cannot be put back opens no Google page at the first look: the state stays signed out and the connection is closed");
            await t.RefreshAccountAsync();
            Check(f.Starts == starts + 1 && f.Pages == pages, "It is not tried again unasked");
            await t.SignInAsync();
            Check(t.Connected && f.Pages == pages + 1, "Continue with Google then opens Google's page");
        }
        f.KeptUnreadable = false;
        using (var t = f.Start())
        {
            await t.RefreshAccountAsync();
            int closed = f.Closed;
            Check(t.Connected && File.Exists(f.KeptFile), "Connected from the kept sign-in before StatsDirect closes");
            t.CloseGeminiAtExit();
            Check(f.Closed == closed + 1 && File.Exists(f.KeptFile), "Closing StatsDirect closes the connection, and the sign-in stays kept");
        }
        // Google's own program: with nothing kept, the check of a saved sign-in starts no sign-in and leaves no folder.
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(TestAntigravity)) || File.Exists(AntigravityProcess.InstalledProgram))
        {
            string folder;
            int opened = 0;
            bool refused = false;
            using (var process = GooglesProgram(new GeminiSignInStore(Path.Combine(place, "nothing-kept"))))
            {
                folder = Path.GetDirectoryName(process.Profile);
                process.OpenSignIn = _ => opened++;
                process.SavedSignInOnly();
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                try { await process.LoginAsync(() => { }, limit.Token); }
                catch (GeminiSavedSignInException) { refused = true; }
                catch (OperationCanceledException) { }
            }
            Check(refused && opened == 0 && !Directory.Exists(folder),
                "With nothing kept, the check of a saved sign-in starts no sign-in with Google's own program, and its folder goes");
        }
        // StatsDirect's own main window with its own closing handler, in a process of its own because that handler ends
        // the process: the connection closes before it does.
        string mark = Path.Combine(place, "closed-at-exit.txt");
        var closing = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false, CreateNoWindow = true };
        closing.Environment["STATSDIRECT_LEARNING_ONLY"] = "gemini-exit";
        closing.Environment["STATSDIRECT_TEST_EXIT_MARK"] = mark;
        foreach (string name in new[] { "TEMP", "TMP", "STATSDIRECT_USER_DATA_ROOT", "WEBVIEW2_USER_DATA_FOLDER" })
            closing.Environment[name] = Directory.CreateDirectory(Path.Combine(place, "closing-" + name.ToLowerInvariant())).FullName;
        using (var window = System.Diagnostics.Process.Start(closing))
        {
            bool ended = window.WaitForExit(90000);
            if (!ended) window.Kill(true);
            Check(ended && window.ExitCode == 0 && File.Exists(mark), "Closing the main window closes the Gemini connection before the process ends");
        }
        f.Policy = new("ChatGPT", null, null);
        using (var t = f.Start())
        {
            int starts = f.Starts;
            try { await t.RefreshAccountAsync(); } catch (Exception ex) when (ex is InvalidOperationException or IOException) { }
            Check(!t.IsGemini && f.Starts == starts, "A kept Google sign-in connects nothing while another provider is the administrator's choice");
        }
    }

    // Runs in a process of its own (see above). The main window closes when this returns, and StatsDirect's own handler
    // then ends the process. A stand-in connection only.
    private static async Task CloseMainWindowWithGemini(frmMain main)
    {
        var f = new GeminiFixture { Folder = Path.Combine(root, "closing-tutor"), ClosedMark = Environment.GetEnvironmentVariable("STATSDIRECT_TEST_EXIT_MARK") };
        var tutor = f.Start();
        typeof(frmMain).GetField("learning", Members)!.SetValue(main, new LearningService(main, Path.Combine(root, "closing-learning"), tutor));
        await tutor.SignInAsync();
        if (!tutor.Connected || f.Closed != 0 || f.ClosedMark == null || File.Exists(f.ClosedMark)) Environment.Exit(3);
    }
}

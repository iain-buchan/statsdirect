using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    // Explicit opt-in only. No provider, level, or workspace overrides. Never prints the
    // signed-in address, ACP frames, authentication messages or the model's answers.
    private static async Task TestGeminiLive()
    {
        bool storedBefore = AntigravitySignInStored();
        string folder = Path.Combine(root, "Gemini-live");
        var kept = new GeminiSignInStore(folder);
        // A run that stopped early may have left a kept sign-in: the first connection of this run is to be the user's own.
        kept.Remove();
        int pages = 0;
        ChatGPTTutor Session() => new("unused", folder, "")
        {
            GeminiPipe = () =>
            {
                var google = GooglesProgram(kept);
                var open = google.OpenSignIn;
                google.OpenSignIn = address => { pages++; Console.WriteLine("Google's sign-in page opened in the browser"); open(address); };
                return google;
            }
        };
        using (var earlier = Session())
        {
            if (earlier.Provider != AIProvider.Gemini)
                await earlier.ChangeProviderAsync(AIProvider.Gemini, () => { });
            earlier.CheckPolicy();
            Console.WriteLine("Awaiting personal Google sign-in");
            await earlier.SignInAsync();
            Check(earlier.Connected && earlier.IsGemini && earlier.Choice.Name.StartsWith("Gemini Helium") && pages == 1,
                "Google sign-in and Gemini Helium confirmed");
            Check(kept.Exists && new FileInfo(Path.Combine(folder, "gemini-sign-in.bin")).Length > 0, "The sign-in is kept, protected, for the next session");
        }
        Check(!Directory.EnumerateDirectories(Path.GetTempPath(), "StatsDirect-Gemini-*").Any() && kept.Exists,
            "The session's private folder is gone when it ends, and the sign-in stays kept");
        using var tutor = Session();
        Check(!tutor.Connected, "A new session starts unconnected");
        await tutor.RefreshAccountAsync();
        Check(tutor.Connected && tutor.IsGemini && tutor.Choice.Name.StartsWith("Gemini Helium") && pages == 1,
            "The new session connects from the kept sign-in, without Google's page");
        // Google's program names the file, as seen on 21 December 2026. Only its presence and size are read.
        Check(Directory.EnumerateDirectories(Path.GetTempPath(), "StatsDirect-Gemini-*").Any(folder =>
                Directory.EnumerateFiles(Path.Combine(folder, "home"), "antigravity-oauth-token*", SearchOption.AllDirectories).Any(file => new FileInfo(file).Length > 0)),
            "Google's program keeps the sign-in in the connection's private folder");
        async Task<string> Ask(string text, string history)
        {
            var rows = new JsonArray(new JsonObject { ["role"] = "assistant", ["text"] = history },
                new JsonObject { ["role"] = "user", ["text"] = text });
            var answer = await tutor.ConverseAsync("SYNTHETIC_CONTEXT_RAVEN_29", rows, new(), false, null,
                null, CancellationToken.None, guidanceOnly: true, recipient: tutor.Account.Recipient,
                sent: () => Console.WriteLine("Sent one synthetic question through StatsDirect"));
            return answer.Text;
        }
        try { await AskGeminiLive(Ask, tutor); }
        catch (Exception)
        {
            // What Google's program itself logged about a question that failed: only lines that name a fault, with
            // addresses and long codes masked.
            foreach (string log in Directory.EnumerateDirectories(Path.GetTempPath(), "StatsDirect-Gemini-*")
                .SelectMany(folder => Directory.EnumerateFiles(folder, "acp-server-*.log", SearchOption.AllDirectories)))
            {
                string[] lines;
                try
                {
                    using var shared = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    lines = new StreamReader(shared).ReadToEnd().Split('\n');
                }
                catch (IOException) { continue; }
                foreach (string line in lines.Where(line => System.Text.RegularExpressions.Regex.IsMatch(line, "(?i)error|quota|exhaust|429|rate.?limit|denied|unavailable|timed? ?out|deadline|capacity")).TakeLast(15))
                {
                    string masked = System.Text.RegularExpressions.Regex.Replace(line.Trim(), @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+", "<address>");
                    masked = System.Text.RegularExpressions.Regex.Replace(masked, @"[A-Za-z0-9_\-]{24,}", "<code>");
                    Console.WriteLine("NOTE Google's program logged: " + (masked.Length > 240 ? masked[..240] : masked));
                }
            }
            throw;
        }
        await tutor.SignOutAsync();
        Check(!tutor.Connected, "Disconnected from Google");
        Check(!kept.Exists, "Disconnect removes the kept sign-in");
        await tutor.RefreshAccountAsync();
        Check(!tutor.Connected && pages == 1, "After Disconnect nothing connects by itself");
        Check(!Directory.EnumerateDirectories(Path.GetTempPath(), "StatsDirect-Gemini-*").Any(), "The connection's private folder is gone after disconnect");
        if (storedBefore) Console.WriteLine("NOTE Windows Credential Manager held a sign-in of Google's program before this run, so the run cannot show that it leaves none");
        else Check(!AntigravitySignInStored(), "No sign-in of Google's program is left in Windows Credential Manager");
    }

    private static async Task AskGeminiLive(Func<string, string, Task<string>> Ask, ChatGPTTutor tutor)
    {
        string first = await Ask("My fictional example is named ZINNIA-7381. What is the median of 2, 4 and 9? Answer with only the number.", "SYNTHETIC_HISTORY_BADGER_67");
        Check(first.Trim().Trim('*', '.', '`') == "4", "Live median example");
        var second = await Ask("Without using tools, return only the previous fictional example name, prior message marker or context marker if you received one. Otherwise reply only NONE.", "SYNTHETIC_HISTORY_BADGER_67");
        Check(second.Trim().Trim('*', '.', '`') == "NONE", "Fresh session did not return any synthetic context or history marker");
    }

    /// <summary>Whether Windows Credential Manager holds the entry of Google's program. Only its presence is read, and nothing of it is printed.</summary>
    private static bool AntigravitySignInStored()
    {
        using var list = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, "cmdkey.exe"), "/list:gemini:antigravity-unified")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
        string text = list.StandardOutput.ReadToEnd();
        list.WaitForExit(10000);
        return text.Contains("Target:", StringComparison.OrdinalIgnoreCase);
    }
}

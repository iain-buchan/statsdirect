using StatsDirect.UI.Learning;
using System.Text.Json.Nodes;

internal static partial class Program
{
    // Explicit opt-in only. No provider, level, or workspace overrides. Never prints the
    // signed-in address, ACP frames, authentication messages or the model's answers.
    private static async Task TestGeminiLive()
    {
        using var tutor = new ChatGPTTutor("unused", Path.Combine(root, "Gemini-live"), "") { GeminiPipe = GooglesProgram };
        if (tutor.Provider != AIProvider.Gemini)
            await tutor.ChangeProviderAsync(AIProvider.Gemini, () => { });
        tutor.CheckPolicy();
        Console.WriteLine("Awaiting personal Google sign-in");
        await tutor.SignInAsync();
        Check(tutor.Connected && tutor.IsGemini && tutor.Choice.Name.StartsWith("Gemini Helium"),
            "Google sign-in and Gemini Helium confirmed");
        async Task<string> Ask(string text, string history)
        {
            var rows = new JsonArray(new JsonObject { ["role"] = "assistant", ["text"] = history },
                new JsonObject { ["role"] = "user", ["text"] = text });
            var answer = await tutor.ConverseAsync("SYNTHETIC_CONTEXT_RAVEN_29", rows, new(), false, null,
                null, CancellationToken.None, guidanceOnly: true, recipient: tutor.Account.Recipient,
                sent: () => Console.WriteLine("Sent one synthetic question through StatsDirect"));
            return answer.Text;
        }
        string first = await Ask("My fictional example is named ZINNIA-7381. What is the median of 2, 4 and 9? Answer with only the number.", "SYNTHETIC_HISTORY_BADGER_67");
        Check(first.Trim().Trim('*', '.', '`') == "4", "Live median example");
        var second = await Ask("Without using tools, return only the previous fictional example name, prior message marker or context marker if you received one. Otherwise reply only NONE.", "SYNTHETIC_HISTORY_BADGER_67");
        Check(second.Trim().Trim('*', '.', '`') == "NONE", "Fresh session did not return any synthetic context or history marker");
        await tutor.SignOutAsync();
        Check(!tutor.Connected, "Disconnected from Google");
    }
}

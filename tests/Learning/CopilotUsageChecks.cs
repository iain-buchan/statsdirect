using StatsDirect.UI.Learning;

internal static partial class Program
{
    // The real two-stage Copilot transport over an in-memory handler and a synthetic sign-in.
    // No machine policy is changed. The limit can change while the empty conversation opens.
    private static async Task TestCopilotUsage()
    {
        var wire = new CopilotWire();
        int Created() => (int)Field(wire, "created");
        object limit = null;
        bool unreadable = false, changeDuringCreate = false;
        var fixture = new CopilotFixture("copilot-request-limit")
        {
            RequestLimit = () => unreadable ? throw new UnauthorizedAccessException("PRIVATE_POLICY_DETAIL")
                : changeDuringCreate && Created() > 0 ? 0 : limit,
            Connection = (tenant, client, folder) => wire.Connect(tenant, client, folder)
        };
        using var tutor = fixture.Start();
        await tutor.ChangeProviderAsync(AIProvider.MicrosoftCopilot, () => { });
        await tutor.SignInAsync();
        int dispatched = 0;
        Task<ChatGPTTutor.Reply> Ask(CancellationToken token = default, bool restricted = false) =>
            tutor.ConverseAsync("", Message("SYNTHETIC_USAGE_CHECK"), new(), false, null, null, token,
                guidanceOnly: restricted, sent: () => dispatched++);

        async Task Blocked(string label)
        {
            int chats = wire.Prompts.Count;
            try { await Ask(); }
            catch (InvalidOperationException ex) when (ex.Message.Contains("Copilot") && ex.Message.Contains("limit", StringComparison.OrdinalIgnoreCase))
            {
                Check(!ex.Message.Contains("PRIVATE_") && wire.Prompts.Count == chats && dispatched == chats, label);
                return;
            }
            throw new Exception("Expected Copilot request limit refusal.");
        }

        string Usage(int count) => $"Copilot requests since launch · {count:N0}";
        Check(tutor.Connected && tutor.CopilotUsageText == Usage(0), "Connecting and viewing usage send no questions");
        foreach (object invalid in new object[] { "1", -1, 1L, true, new byte[] { 1 } })
        {
            limit = invalid;
            await Blocked($"A malformed Copilot limit ({invalid.GetType().Name}) blocks sending");
        }
        unreadable = true;
        await Blocked("A Copilot policy read error blocks sending without exposing the error");
        Check(tutor.CopilotUsageText == Usage(0) + " (limit unavailable)", "Usage does not leak an unreadable policy");
        unreadable = false;
        limit = 0;
        await Blocked("A zero limit blocks requests");
        Check(Created() == 0, "A blocked send cannot even open a Work IQ conversation");
        limit = 1;
        changeDuringCreate = true;
        await Blocked("A limit reduced after creation blocks the question");
        changeDuringCreate = false;
        Check(Created() == 1 && tutor.CopilotUsageText == Usage(0) + " of 1", "Empty conversations do not count");

        using (var stop = new CancellationTokenSource())
        {
            stop.Cancel();
            await Reject(() => Ask(stop.Token), "Stop before dispatch cancels the question");
            Check(dispatched == 0 && tutor.CopilotUsageText == Usage(0) + " of 1", "An unsent question costs no request");
        }
        Check((await Ask()).Text == "Synthetic Copilot reply." && tutor.CopilotUsageText == Usage(1) + " of 1",
            "The last permitted question streams and completes, counting only once");
        Check(!wire.Prompts.Single().Contains("Copilot requests since launch"),
            "Local usage information is not added to the prompt");
        await tutor.SignInAsync();
        await Blocked("Reconnecting in the same launch cannot reset the limit");
        Check(Created() == 2 && tutor.Connected, "Reaching the cap opens no new conversation and keeps sign-in");
        using (var restarted = fixture.Start())
            Check(restarted.CopilotUsageText == Usage(0) + " of 1", "A fresh launch restores no question count from disk");

        limit = 2;
        using (var stop = new CancellationTokenSource())
        {
            var held = wire.Next = new Streamed { Events = (id, prompt) => CopilotEvents(id, prompt, "Held answer") };
            var pending = Ask(stop.Token);
            await Wait(() => held.Served, "The simulated service received the second permitted question");
            await Reject(() => Ask(), "Two questions cannot race for the final allowance");
            stop.Cancel();
            await Reject(() => pending.WaitAsync(TimeSpan.FromSeconds(5)), "Stop interrupts a dispatched question");
            Check(pending.IsCanceled && wire.Prompts.Count == 2 && dispatched == 2 && tutor.CopilotUsageText == Usage(2) + " of 2",
                "Stopping after dispatch keeps one count and sends no retry");
        }
        await Blocked("Stop does not restore the consumed allowance");
        limit = null;
        fixture.Level = AISecurityLevel.DataSharingRestricted;
        await Reject(() => Ask(), "Removing a spending limit cannot override restricted data sharing");
        await Ask(restricted: true);
        Check(wire.Prompts.Count == 3 && dispatched == 3 && tutor.CopilotUsageText == Usage(3),
            "A permitted question-only turn counts once and usage contains only the total");
        fixture.Level = AISecurityLevel.AIRestricted;
        await Reject(() => Ask(restricted: true), "No request limit can override the administrator's AI restriction");
        Check(wire.Prompts.Count == 3 && tutor.CopilotUsageText == Usage(3), "A policy rejection does not count");
    }
}

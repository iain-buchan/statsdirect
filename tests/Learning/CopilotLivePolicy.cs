using System.Net.Http;
using System.Text;

internal static partial class Program
{
    // Authorize a bounded number of questions for this invocation only. A failed attempt still counts.
    // Share the counter across clients in case a connection is replaced during a check.
    private sealed class CopilotLivePolicy
    {
        private const string Flag = "--allow-paid-copilot";
        internal string Part { get; }
        internal int Limit { get; }
        internal int Starts { get; private set; }
        internal int Questions { get; private set; }
        private readonly object gate = new();

        private CopilotLivePolicy(string part, int limit) => (Part, Limit) = (part, limit);

        internal static CopilotLivePolicy Require(string[] arguments, string inheritedPart)
        {
            CopilotLivePolicy policy = arguments switch
            {
                [Flag] or [Flag, "stream"] => new("stream", 1),
                [Flag, "columns"] => new("columns", 1),
                [Flag, "panes"] => new("panes", 6),
                [Flag, "full"] => new("full", 12),
                [Flag, "followup"] => new("followup", 2),
                [Flag, "methods"] => new("methods", 15),
                _ => throw new InvalidOperationException(
                    "Live Copilot checks require explicit approval for this run. Use the offline copilot mode for routine checks. See CopilotLive.md.")
            };
            if (!string.IsNullOrEmpty(inheritedPart) && inheritedPart != policy.Part)
                throw new InvalidOperationException("STATSDIRECT_LIVE_PART conflicts with the approved Copilot test. No connection was opened.");
            return policy;
        }

        // A new chat can make one empty conversation POST before the question POST.
        // A continuation needs only a question. Neither kind of POST gets a retry allowance.
        internal void BeforeRequest(HttpMethod method, Uri uri)
        {
            const string endpoint = "https://workiq.svc.cloud.microsoft/rest/conversations";
            string url = uri.AbsoluteUri;
            lock (gate)
            {
                if (method == HttpMethod.Post && Questions < Limit)
                {
                    if (url == endpoint && Starts < Limit) { Starts++; return; }
                    if (url.StartsWith(endpoint + "/", StringComparison.Ordinal)
                        && url[endpoint.Length..].Split('/') is ["", { Length: > 0 }, "chatOverStream"])
                    {
                        Questions++;
                        return;
                    }
                }
                throw new InvalidOperationException("This Copilot request is outside the approved live test or exceeds its limit. It was not sent.");
            }
        }
    }

    // This check creates no clients and never opens a sign-in store or a network connection.
    private static void TestCopilotLivePolicy()
    {
        static bool Refused(Action action)
        {
            try { action(); return false; }
            catch (InvalidOperationException) { return true; }
        }

        const string allow = "--allow-paid-copilot";
        var create = new Uri("https://workiq.svc.cloud.microsoft/rest/conversations");
        var chat = new Uri(create + "/synthetic/chatOverStream");
        Check(Refused(() => CopilotLivePolicy.Require([], null)) && Refused(() => CopilotLivePolicy.Require([], "full"))
            && Refused(() => CopilotLivePolicy.Require([], "methods")),
            "No environment setting alone authorizes a live Copilot check");
        Check(Refused(() => CopilotLivePolicy.Require([allow, "ful"], null))
            && Refused(() => CopilotLivePolicy.Require([allow, "stream", "full"], null))
            && Refused(() => CopilotLivePolicy.Require([allow], "panes"))
            && Refused(() => CopilotLivePolicy.Require([allow, "full"], "methods")),
            "Unknown, extra or inherited options cannot expand the live Copilot run");
        foreach (var (part, limit) in new[] { (null, 1), ("stream", 1), ("columns", 1), ("panes", 6), ("full", 12), ("followup", 2), ("methods", 15) })
        {
            var policy = CopilotLivePolicy.Require(part == null ? [allow] : [allow, part], null);
            Check(policy.Part == (part ?? "stream") && policy.Limit == limit
                && CopilotLivePolicy.Require([allow, policy.Part], policy.Part).Limit == limit,
                $"The approved Copilot {part ?? "default"} check is limited to {limit} question attempts");
            void Start() => policy.BeforeRequest(HttpMethod.Post, create);
            void Ask() => policy.BeforeRequest(HttpMethod.Post, chat);
            for (int i = 0; i < limit; i++) { Start(); Ask(); }
            Check(Refused(Ask) && Refused(Ask) && Refused(Start) && policy.Questions == limit && policy.Starts == limit,
                $"Copilot {part ?? "default"} blocks every excess attempt even without any replies");
        }

        var cap = CopilotLivePolicy.Require([allow], null);
        cap.BeforeRequest(HttpMethod.Post, create);
        Check(Refused(() => cap.BeforeRequest(HttpMethod.Post, create))
            && Refused(() => cap.BeforeRequest(HttpMethod.Get, chat))
            && Refused(() => cap.BeforeRequest(HttpMethod.Post, new Uri(create + "/unrecognised"))) && cap.Questions == 0,
            "Copilot blocks a repeated conversation start and unrecognised requests before the question");
        var continued = CopilotLivePolicy.Require([allow, "panes"], null);
        continued.BeforeRequest(HttpMethod.Post, create);
        for (int i = 0; i < 6; i++) continued.BeforeRequest(HttpMethod.Post, chat);
        Check(continued.Starts == 1 && continued.Questions == 6 && Refused(() => continued.BeforeRequest(HttpMethod.Post, chat)),
            "A continued conversation still counts each question against the approved amount");

        static string Recorded(string data) => CopilotStreamText(new MemoryStream(Encoding.UTF8.GetBytes(data)));
        string previous = CopilotUpdate("synthetic", 1, "previous", ("q", "first"), ("a", "previous answer"));
        string final = CopilotUpdate("synthetic", 2, "current", ("q", "first"), ("a", "previous answer"),
            ("q2", "second"), ("a2", "latest answer"));
        Check(Recorded(previous + final) == "latest answer" && Recorded(CopilotUpdate("synthetic", 0, "draft", ("a", "partial"))) == null,
            "The live recorder reads the final Copilot answer without replacing the client or accepting an initial update");
    }
}

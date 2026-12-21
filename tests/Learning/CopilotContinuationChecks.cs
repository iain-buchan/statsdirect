using StatsDirect.UI.Learning;
using System.Net;
using System.Net.Http;
using System.Text.Json;

internal static partial class Program
{
    // Both sign-in and Work IQ are local fakes. Exercise the Windows transport and actual SSE parser.
    private static async Task TestCopilotContinuation()
    {
        string tenant = Guid.NewGuid().ToString(), account = "fictional-account";
        var scope = new CopilotScope(new string('A', 1), 1, 1);
        const string empty = """{"documents":[]}""";
        string context = empty, header = "Answer the last question.", pane = "Worksheet";
        var history = new List<string>();
        var remote = new List<(string Id, string Text)>();
        var shown = new List<string>();
        var wire = new List<string>();
        int created = 0, sent = 0, checkedBefore = 0;
        string fault = null, sameAnswer = null;
        bool real = false;
        const string quota = """{"error":"QuotaExhausted"}""";
        const string quotaNotice = "Microsoft Copilot reports that the Work IQ quota is exhausted. Ask your administrator to check the spending limit and when the quota resets.";
        HttpContent deniedCreation = null;
        TaskCompletionSource entered = null, resume = null;

        async Task<HttpResponseMessage> Respond(HttpRequestMessage request, CancellationToken token)
        {
            string body = await request.Content.ReadAsStringAsync(token);
            if (request.RequestUri.AbsolutePath == "/rest/conversations")
            {
                if (body != "{}") throw new Exception("Conversation creation received a question.");
                remote.Clear();
                string newId = "mock-" + ++created;
                if (deniedCreation != null) return new(HttpStatusCode.Forbidden) { Content = deniedCreation };
                return new(HttpStatusCode.Created)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { id = newId, turnCount = 0 }))
                };
            }
            string id = "mock-" + created;
            if (request.RequestUri.AbsolutePath != "/rest/conversations/" + id + "/chatOverStream")
                throw new Exception("Unexpected Copilot conversation.");
            using var json = JsonDocument.Parse(body);
            var data = json.RootElement;
            if (data.GetProperty("contextualResources").GetProperty("webContext").GetProperty("isWebEnabled").GetBoolean())
                throw new Exception("Web context enabled.");
            string prompt = data.GetProperty("message").GetProperty("text").GetString();
            wire.Add(prompt);
            if (entered != null)
            {
                entered.TrySetResult();
                await resume.Task.WaitAsync(token);
            }
            if (fault == "denied") return new(HttpStatusCode.Forbidden) { Content = new StringContent("PRIVATE") };
            if (fault == "quota") return new(HttpStatusCode.Forbidden) { Content = new StringContent(quota) };

            int prior = remote.Count / 2;
            if (real)
            {
                // As the service sent them on 21 December 2026: each update counts no turn and holds only the answer so
                // far, and the last event counts the turn and holds only this turn's question and answer.
                string reply = sameAnswer ?? "REAL_" + wire.Count;
                var question = ("q" + wire.Count, prompt);
                remote.Add(question);
                remote.Add(("a" + wire.Count, reply));
                return EventStream([
                    CopilotUpdate(id, 0, null, ("a" + wire.Count, reply[..2])),
                    CopilotUpdate(id, 0, null, ("a" + wire.Count, reply)),
                    CopilotUpdate(id, prior + 1, null, question, ("a" + wire.Count, reply))]);
            }
            var frames = new List<string>();
            if (prior > 0)
            {
                // Empty, cumulative and answer-only updates can all precede the next answer.
                frames.Add(CopilotUpdate(id, prior, null));
                frames.Add(CopilotUpdate(id, prior, null, remote.ToArray()));
                frames.Add(CopilotUpdate(id, prior, null, remote[^1]));
                if (fault == "history") remote[0] = ("q1", "Different history");
            }
            string answer = fault switch
            {
                "repeat" => remote[^1].Text,
                "long" => new string('X', 8001),
                _ => "ANSWER_" + wire.Count
            };
            remote.Add(("q" + wire.Count, fault == "echo" ? "Different question" : prompt));
            if (prior > 0 && fault == null)
                frames.Add(CopilotUpdate(id, prior, null, [.. remote, ("partial", "PARTIAL_" + wire.Count)]));
            remote.Add(("a" + wire.Count, answer));
            if (fault != "interrupted")
                frames.Add(CopilotUpdate(fault == "id" ? "wrong" : id, fault == "count" ? prior + 2 : prior + 1,
                    null, remote.ToArray()));
            return EventStream(frames);
        }

        using var connection = new CopilotClient(tenant, Guid.NewGuid().ToString(), Path.Combine(root, "Copilot continuation"),
            new CopilotHttp(Respond), (_, _, _) => Task.FromResult(new CopilotClient.Grant(
                tenant, account, "worker@example.invalid", [CopilotClient.Scope], "SYNTHETIC", "FAKE"u8.ToArray())));
        var none = CancellationToken.None;
        Check(await connection.SignInAsync(true, false, none), "offline continuation test signs in with a fake account");

        async Task Ask(string question, bool scoped = true, Action onCheck = null, CancellationToken token = default, Action onSent = null)
        {
            string prompt = header + "\n" + JsonSerializer.Serialize(new
            {
                pane, referenceContext = context,
                conversation = history.Append(question).Select((text, index) =>
                    new { role = index % 2 == 0 ? "user" : "assistant", text })
            });
            void Verify() { checkedBefore++; onCheck?.Invoke(); }
            void Receipt() { sent++; onSent?.Invoke(); }
            string answer = scoped
                ? await connection.AskContinuingAsync(prompt, scope, token, Verify, Receipt, shown.Add)
                : await connection.AskAsync(prompt, token, Verify, Receipt, shown.Add);
            history.Add(question);
            history.Add(answer);
        }

        async Task Fresh(string reason, bool scoped = true)
        {
            int before = created;
            await Ask("NEXT_" + wire.Count, scoped);
            Check(created == before + 1 && wire[^1].Contains("referenceContext"), "Copilot opens a fresh conversation after " + reason);
        }

        await Ask("QUESTION_ONE");
        await Ask("QUESTION_TWO");
        await Ask("QUESTION_THREE");
        Check(created == 1 && sent == 3 && checkedBefore == 4 && wire.Count == 3 &&
            wire[1].StartsWith(header) && wire[1].Contains("QUESTION_TWO") && wire[2].Contains("QUESTION_THREE") &&
            !wire[2].Contains("QUESTION_TWO") && wire.Skip(1).All(p => !p.Contains("QUESTION_ONE") &&
                !p.Contains("ANSWER_") && !p.Contains("referenceContext")),
            "three approved questions create one conversation and send only each follow-up, with instructions and a fresh check");
        Check(shown.SequenceEqual(["ANSWER_1", "PARTIAL_2", "ANSWER_2", "PARTIAL_3", "ANSWER_3"]),
            "cumulative Copilot updates never display an earlier answer or the question as progress");
        for (int i = 4; i <= 10; i++) await Ask("QUESTION_" + i);
        Check(created == 1 && wire.Count == 10 && sent == 10 && checkedBefore == 11,
            "ten eligible questions use one create request and ten chat requests, with ten receipts");

        history.Clear();
        fault = "echo";
        int shownBefore = shown.Count;
        try { await Ask("Unexpected echo"); throw new Exception("Accepted a mismatched first turn."); }
        catch (InvalidOperationException) { }
        Check(shown.Count == shownBefore, "a wrong first question cannot seed a continuation or display a reply");
        fault = null;
        await Fresh("a wrong first question");

        history[1] += " changed";
        await Fresh("editing a previous answer");
        history.RemoveRange(0, 2);
        await Fresh("trimming the approved history");
        header += " Keep it brief.";
        await Fresh("a change of instructions");
        context = """{"documents":[],"confirmedStudyDetails":["ordinal"]}""";
        await Fresh("a change of reference context");
        pane = "Script";
        await Fresh("a change of pane");
        scope = scope with { Chat = new string('A', 1) };
        await Fresh("a different chat, even with equal keys");
        scope = scope with { SharingRevision = 2 };
        await Fresh("a sharing change");
        scope = scope with { RecipientRevision = 2 };
        await Fresh("a recipient change");
        await Fresh("an unscoped turn", scoped: false);
        await Fresh("returning from an unscoped turn");
        context = """{"documents":[{"title":"Fictional"}]}""";
        await Fresh("adding a document");
        await Fresh("another turn with a document, even if mistakenly scoped");
        context = empty;
        history.Clear();
        fault = "long";
        await Ask("LONG");
        history[^1] = history[^1][..8000];
        fault = null;
        await Fresh("a reply exceeding the permitted per-message history");
        await connection.SignOutAsync();
        Check(await connection.SignInAsync(true, false, none), "the synthetic account reconnects");
        await Fresh("sign-out and sign-in to the same account");
        account = "new-fictional-account";
        Check(await connection.SignInAsync(true, true, none), "a different synthetic account connects");
        await Fresh("a different account");
        string recipient = connection.AccountId;

        foreach (string failure in new[] { "id", "count", "history", "interrupted", "denied", "quota" })
        {
            int before = created, requests = wire.Count, progress = shown.Count;
            fault = failure;
            try { await Ask("Failure test"); throw new Exception("Expected a failed Copilot continuation."); }
            catch (InvalidOperationException error)
            {
                Check(created == before && wire.Count == requests + 1 && shown.Count == progress,
                    "a failed continuation shows no stale answer and never replays the request for " + failure);
                if (failure == "denied")
                    Check(error.Message.Contains("denied access") && error.Message.Contains("spending limit") &&
                        error.Message.Contains("Work IQ access") && !error.ToString().Contains("PRIVATE"),
                        "403 suggests checking both possible restrictions without exposing diagnostics");
                if (failure == "quota")
                    Check(error.Message == quotaNotice && connection.AccountId == recipient && sent == wire.Count,
                        "a chat 403 with the exact Work IQ quota error keeps the sign-in and the dispatch receipt");
            }
            fault = null;
            await Fresh(failure);
        }

        int open = created, asked = wire.Count, showed = shown.Count;
        fault = "repeat";
        await Ask("Same answer again");
        fault = null;
        Check(created == open && wire.Count == asked + 1 && history[^1] == history[^3],
            "an answer the same as the one before is still the answer to the new question");
        real = true;
        showed = shown.Count;
        await Ask("REAL_TWO");
        await Ask("REAL_THREE");
        Check(created == open && wire.Count == asked + 3 && history[^3] == "REAL_" + (wire.Count - 1) && history[^1] == "REAL_" + wire.Count
            && !wire[^1].Contains("REAL_TWO") && !wire[^1].Contains("referenceContext")
            && shown.Skip(showed).SequenceEqual(["RE", history[^3], "RE", history[^1]]),
            "follow-ups as the service really streams them continue one conversation, and each answer shows as it arrives");
        sameAnswer = history[^1];
        showed = shown.Count;
        await Ask("REAL_SAME");
        Check(created == open && history[^1] == sameAnswer && shown.Skip(showed).SequenceEqual(["RE", sameAnswer]),
            "the service's own stream with an answer the same as the one before is taken, and the earlier answer is not shown while it arrives");
        real = false;
        sameAnswer = null;
        await Ask("After the real ones");
        Check(created == open, "the conversation continues after them");

        async Task CreationDenied(HttpContent content, bool exhausted, string reason)
        {
            int opens = created, chats = wire.Count, progress = shown.Count;
            deniedCreation = content;
            try { await Ask("Creation refused", scoped: false); throw new Exception("Accepted a failed creation."); }
            catch (InvalidOperationException error)
            {
                Check((exhausted ? error.Message == quotaNotice : error.Message.Contains("denied access"))
                    && !error.ToString().Contains("PRIVATE") && connection.AccountId == recipient
                    && created == opens + 1 && wire.Count == chats && sent == chats && shown.Count == progress,
                    "creation 403 gives a safe notice with no retry or question for " + reason);
            }
            finally { deniedCreation = null; }
        }

        await CreationDenied(new StreamContent(new PacedStream(["{\"error\":"u8.ToArray(), "\"QuotaExhausted\"}"u8.ToArray()])),
            true, "the exact quota response split across reads");
        // The refusal Microsoft sent on 21 December 2026, and the same code beside other fields: none of their text is shown.
        foreach (var body in new[]
        {
            """{"error":"QuotaExhausted","message":"The caller has exhausted the AI credit quota for WorkIQ."}""",
            """{"error":"QuotaExhausted","detail":"PRIVATE"}""", """{"message":"PRIVATE","error":"QuotaExhausted"}""",
            """{"error":"QuotaExhausted","details":{"reason":["PRIVATE"]}}"""
        })
            await CreationDenied(new StringContent(body), true, "the quota code beside other fields");
        foreach (var body in new[]
        {
            """{"error":"quotaexhausted"}""", """{"error":"QuotaExhausted","error":"QuotaExhausted"}""",
            """{"error":"PRIVATE","error":"QuotaExhausted"}""", """{"error":{"code":"QuotaExhausted"}}""",
            """{"message":"QuotaExhausted"}""", """{"error":42}""", quota + "PRIVATE", "", quota + new string(' ', 2000)
        })
            await CreationDenied(new StringContent(body), false, "a different, malformed or oversized response");
        var oversized = new PacedStream([new byte[2048], "PRIVATE"u8.ToArray()]);
        await CreationDenied(new StreamContent(oversized), false, "an oversized response with no Content-Length");
        Check(oversized.Delivered == 0, "the 403 reader stops before consuming a 2 KB chunk");
        await CreationDenied(new StreamContent(new PacedStream(["{"u8.ToArray()], failure: new IOException("PRIVATE"))),
            false, "a broken 403 response");
        using (var stop = new CancellationTokenSource())
        {
            int opens = created, chats = wire.Count;
            deniedCreation = new StreamContent(new PacedStream(["PRIVATE"u8.ToArray()], (_, token) =>
            {
                stop.Cancel();
                token.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            }));
            try { await Ask("Stop during denial", scoped: false, token: stop.Token); throw new Exception("Expected Stop."); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            finally { deniedCreation = null; }
            Check(created == opens + 1 && wire.Count == chats && sent == chats,
                "Stop cancels the 403 diagnostic read without a retry or dispatch receipt");
        }
        await Fresh("a cancelled 403 diagnostic read");

        int requestsBefore = wire.Count;
        try { await Ask("Refused", onCheck: () => throw new InvalidOperationException("Policy changed.")); }
        catch (InvalidOperationException e) when (e.Message == "Policy changed.") { }
        Check(wire.Count == requestsBefore, "revocation before a follow-up blocks dispatch");
        await Fresh("a revoked follow-up");
        using (var stop = new CancellationTokenSource())
        {
            try { await Ask("Stop", token: stop.Token, onSent: stop.Cancel); throw new Exception("Expected Stop."); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }
        await Fresh("Stop during a follow-up");

        entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = Ask("Turn in progress");
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        int dispatched = sent;
        try { await Ask("Concurrent turn"); throw new Exception("Concurrent Copilot request accepted."); }
        catch (InvalidOperationException) { }
        finally { resume.TrySetResult(); }
        await pending;
        Check(sent == dispatched && sent == wire.Count, "concurrent turns cannot share a conversation and each dispatch has one receipt");
    }
}

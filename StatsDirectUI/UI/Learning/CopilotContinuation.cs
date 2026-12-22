using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace StatsDirect.UI.Learning;

// Supplied only for unrestricted questions with no document grants, selections or report payload.
internal sealed record CopilotScope(object Chat, int SharingRevision, int RecipientRevision);

internal sealed partial class CopilotClient
{
    // This is the entire state held between questions. Neither the service ID nor the fingerprints
    // are saved to disk. A closed chat and its documents must be free to leave memory.
    private sealed class Continuation(CopilotScope scope, string id, byte[] expected, byte[][] messages, int windowRows)
    {
        private readonly WeakReference<object> chat = new(scope.Chat);
        private readonly int sharingRevision = scope.SharingRevision, recipientRevision = scope.RecipientRevision;
        internal readonly string Id = id;
        internal readonly byte[][] Messages = messages;
        // Nonzero only after restarting at a history limit. Includes the complete pairs
        // supplied as context on that restart, not just the subsequent service turns.
        internal readonly int WindowRows = windowRows;
        internal int Turns => Messages.Length / 2;

        internal bool Matches(CopilotScope current, byte[] prefix) =>
            chat.TryGetTarget(out var original) && ReferenceEquals(original, current.Chat) &&
            current.SharingRevision == sharingRevision && current.RecipientRevision == recipientRevision &&
            expected.AsSpan().SequenceEqual(prefix);
    }

    private static byte[] Fingerprint(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));
    private static byte[] WireFingerprint(string text) => Fingerprint(text.ReplaceLineEndings("\n"));

    // Parse only the already authorised, bounded snapshot. The transport cannot inspect the pane,
    // reconstruct hidden history, or decide whether the user has granted permission to share.
    private sealed class Projection(string header, JsonObject body, JsonArray turns, int remaining)
    {
        private readonly bool atLimit = turns.Count == 40 || remaining == 0;
        private int left = remaining;
        private static readonly Regex HistoryRequest = new(
            @"\b(earlier|previously|originally|recap|conversation|chat history|discussion|so far|" +
            @"(?:at|from) the (?:very )?(?:start|beginning)|(?:everything|all) (?:that )?(?:we|I|you) (?:have )?(?:discussed|asked|covered|said)|" +
            @"(?:first|second|original|prior|previous|past|all|oldest|last \d+) (?:turns?|messages?|questions?|replies|reply|answers?|responses?|examples?|steps?|results?)|" +
            @"(?:turn|message|question|answer|response) (?:number )?\d+)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

        internal static Projection Read(string prompt, CopilotScope scope)
        {
            if (scope?.Chat == null) return null;
            int start = prompt.LastIndexOf('\n') + 1;
            if (start <= 1) return null;
            try
            {
                if (JsonNode.Parse(prompt[start..]) is not JsonObject { Count: 3 } payload ||
                    payload["pane"]?.GetValue<string>() is not ("Worksheet" or "Report" or "Script" or "Learning") ||
                    payload["referenceContext"]?.GetValue<string>() is not string context ||
                    payload["conversation"] is not JsonArray { Count: > 0 and <= 40 } rows) return null;
                // For a lesson the empty workspace follows the bundled lesson text on its own line.
                if (JsonNode.Parse(context[(context.LastIndexOf('\n') + 1)..]) is not JsonObject workspace ||
                    workspace["documents"] is not JsonArray { Count: 0 }) return null;

                int left = 60_000;
                for (int i = 0; i < rows.Count; ++i)
                {
                    if (rows[i] is not JsonObject { Count: 2 } row ||
                        row["role"]?.GetValue<string>() != ((rows.Count - i) % 2 == 1 ? "user" : "assistant") ||
                        row["text"]?.GetValue<string>() is not { Length: > 0 and <= 8000 } text ||
                        (left -= text.Length) < 0) return null;
                }
                // Only the history limits can cut the first half of a complete pair.
                if (rows.Count % 2 == 0 && rows.Count < 40 && left > 0) return null;
                // An explicit request about older turns can need the entire approved
                // window. Give it a new conversation with that window exactly as supplied.
                if ((rows.Count == 40 || left == 0) && HistoryRequest.IsMatch(rows[^1].S("text"))) return null;
                return new Projection(prompt[..start], payload, rows, left);
            }
            catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException)
            {
                return null; // Any unfamiliar format uses the ordinary single-turn path.
            }
        }

        // At a history limit the oldest message will disappear on the next question.
        // Start afresh with the latest complete pairs, leaving room to continue without
        // ever using an earlier message that is no longer in the approved snapshot.
        internal string FirstPrompt(string prompt)
        {
            if (!atLimit) return prompt;
            int keep = 1, length = turns[^1].S("text").Length;
            while (keep < 21 && keep + 2 < turns.Count)
            {
                length += turns[^(keep + 1)].S("text").Length + turns[^(keep + 2)].S("text").Length;
                if (length > 30_000) break;
                keep += 2;
            }
            KeepLast(keep);
            return header + body.ToJsonString();
        }

        private void KeepLast(int count)
        {
            while (turns.Count > count)
            {
                left += turns[0].S("text").Length;
                turns.RemoveAt(0);
            }
        }

        // The next request must account for everything Copilot already knows, including
        // instructions, pane, reference context, roles and exact text.
        private byte[] Digest(string recipient, JsonObject snapshot) =>
            Fingerprint(recipient.Length + ":" + recipient + header + snapshot.ToJsonString());

        internal string FollowUp(CopilotScope scope, string recipient, Continuation previous)
        {
            if (previous == null || turns.Count == 1) return null;
            if (atLimit != (previous.WindowRows > 0)) return null;
            int keep = atLimit ? previous.WindowRows + 1 : turns.Count;
            // Do not continue if the history limit has cut into even one retained row.
            if (atLimit && keep >= turns.Count) return null;
            var expected = body.DeepClone().AsObject();
            var prefix = expected["conversation"].AsArray();
            while (prefix.Count > keep) prefix.RemoveAt(0);
            prefix.RemoveAt(prefix.Count - 1);
            if (!previous.Matches(scope, Digest(recipient, expected))) return null;
            KeepLast(keep);
            var latest = turns[^1];
            // An exact match includes the full catalogue already supplied to this service
            // conversation. Keep the instructions and safety rules on every follow-up.
            int list = header.IndexOf("\n" + ChatGPTTutor.MethodListHeading + "\n", StringComparison.Ordinal);
            string instructions = list < 0 ? header : header[..list] +
                "\nUse the unchanged StatsDirect menu list supplied at the start of this conversation.\n";
            return instructions + new JsonObject
            {
                ["pane"] = body["pane"].DeepClone(),
                ["conversation"] = new JsonArray(latest.DeepClone())
            }.ToJsonString();
        }

        internal Continuation Complete(CopilotScope scope, string recipient, string id, Continuation previous,
            string prompt, string answer)
        {
            if (answer.Length > 8000 || answer.Length >= left || turns.Count + 1 >= 40) return null;
            turns.Add(new JsonObject { ["role"] = "assistant", ["text"] = answer });
            return new Continuation(scope, id, Digest(recipient, body),
                [.. previous?.Messages ?? [], WireFingerprint(prompt), WireFingerprint(answer)], atLimit ? turns.Count : 0);
        }
    }
}

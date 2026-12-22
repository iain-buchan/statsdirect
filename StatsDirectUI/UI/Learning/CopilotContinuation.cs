using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StatsDirect.UI.Learning;

// Supplied only for unrestricted questions with no document grants, selections or report payload.
internal sealed record CopilotScope(object Chat, int SharingRevision, int RecipientRevision);

internal sealed partial class CopilotClient
{
    // This is the entire state held between questions. Neither the service ID nor the fingerprints
    // are saved to disk. A closed chat and its documents must be free to leave memory.
    private sealed class Continuation(CopilotScope scope, string id, byte[] expected, byte[][] messages)
    {
        private readonly WeakReference<object> chat = new(scope.Chat);
        private readonly int sharingRevision = scope.SharingRevision, recipientRevision = scope.RecipientRevision;
        internal readonly string Id = id;
        internal readonly byte[][] Messages = messages;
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
                    payload["conversation"] is not JsonArray { Count: > 0 and < 40 } rows ||
                    rows.Count % 2 == 0) return null;
                // For a lesson the empty workspace follows the bundled lesson text on its own line.
                if (JsonNode.Parse(context[(context.LastIndexOf('\n') + 1)..]) is not JsonObject workspace ||
                    workspace["documents"] is not JsonArray { Count: 0 }) return null;

                int left = 60_000;
                for (int i = 0; i < rows.Count; ++i)
                {
                    if (rows[i] is not JsonObject { Count: 2 } row ||
                        row["role"]?.GetValue<string>() != (i % 2 == 0 ? "user" : "assistant") ||
                        row["text"]?.GetValue<string>() is not { Length: > 0 and <= 8000 } text ||
                        (left -= text.Length) <= 0) return null;
                }
                return new Projection(prompt[..start], payload, rows, left);
            }
            catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException)
            {
                return null; // Any unfamiliar format uses the ordinary single-turn path.
            }
        }

        // The next request must account for everything Copilot already knows. Compare the whole
        // projected snapshot, including instructions, pane, reference context, roles and exact text.
        private byte[] Digest(string recipient) => Fingerprint(recipient.Length + ":" + recipient + header + body.ToJsonString());

        internal string FollowUp(CopilotScope scope, string recipient, Continuation previous)
        {
            if (previous == null || turns.Count == 1) return null;
            var latest = turns[^1];
            turns.RemoveAt(turns.Count - 1);
            bool match = previous.Matches(scope, Digest(recipient));
            turns.Add(latest);
            if (!match) return null;
            return header + new JsonObject
            {
                ["pane"] = body["pane"].DeepClone(),
                ["conversation"] = new JsonArray(latest.DeepClone())
            }.ToJsonString();
        }

        internal Continuation Complete(CopilotScope scope, string recipient, string id, Continuation previous,
            string prompt, string answer)
        {
            if (answer.Length > 8000 || answer.Length >= remaining || turns.Count + 1 >= 40) return null;
            turns.Add(new JsonObject { ["role"] = "assistant", ["text"] = answer });
            return new Continuation(scope, id, Digest(recipient),
                [.. previous?.Messages ?? [], WireFingerprint(prompt), WireFingerprint(answer)]);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using StatsDirect.UI.ToolWindows;

namespace StatsDirect.UI.Learning;

internal sealed partial class LearningService
{
    // Learning keeps the transcript on disk, but document permissions are session-only.
    // A reply can quote a document, so dropping that document retires the preceding
    // history for this lesson. Keep subsequent lesson-only follow-ups together.
    private sealed record TutorScope(HashSet<string> Documents, int Revision, string FirstMessage);
    private readonly Dictionary<string, TutorScope> tutorScopes = new();

    private JsonArray LessonHistory(JsonArray messages, string lessonId, string currentId, StatsDirectForm[] approved,
        out CopilotScope copilotScope)
    {
        copilotScope = null;
        if (messages.Count == 0) return messages;
        var ids = approved.Select(d => d.Id()).ToHashSet();
        var lessonRows = State.A("conversation").Where(row => row.S("lessonId") == lessonId ||
            (row.S("lessonId").Length == 0 && lessonId == "epidemiology")).ToArray();
        if (lessonRows.Length < messages.Count || currentId.Length == 0 || lessonRows[^1].S("id") != currentId)
            return new JsonArray(messages[^1].DeepClone());

        tutorScopes.TryGetValue(lessonId, out var previous);
        // A previous account's document use must not discard the current account's
        // own lesson-only questions on restart. The page already limits the request
        // to the current recipient's contiguous tail, including the bundled guide.
        bool retired;
        if (previous == null)
        {
            // Stop can leave an answer quoting the document without the completed reply's
            // workspaceSources. The saved sharing receipt uses the answer's ID even then.
            var shared = State.A("sharingConsents").Select(receipt => receipt.S("requestID")).ToHashSet();
            retired = lessonRows.TakeLast(messages.Count).Any(row => row.A("workspaceSources").Count > 0
                || row.S("role") == "assistant" && shared.Contains(row.S("id")));
        }
        else retired = previous.Documents.Count != 0 &&
            (previous.Revision != Sharing.Revision || !previous.Documents.IsSubsetOf(ids));
        string first = retired ? currentId : previous?.FirstMessage;
        // Keep the in-memory lesson identity only while the same document-free
        // scope is active. The transport also checks the whole lesson context
        // and previous turns before it can reuse a Microsoft conversation.
        var current = ids.Count == 0 && previous?.Documents.Count == 0 && previous.Revision == Sharing.Revision
            ? previous : new TutorScope(ids, Sharing.Revision, first);
        tutorScopes[lessonId] = current;
        if (Tutor.IsCopilot && ids.Count == 0 && lessonId.Length != 0)
            copilotScope = new CopilotScope(current, Sharing.Revision, RecipientRevision);
        int start = first == null ? 0 : Array.FindLastIndex(lessonRows, row => row.S("id") == first);
        if (start < 0) start = lessonRows.Length - 1;
        // The page saves each question before the user can cancel sharing. An earlier
        // unanswered question may never have left this PC. Keep it in the record only.
        int offset = lessonRows.Length - messages.Count;
        var outgoing = new JsonArray();
        for (int i = Math.Max(0, start - offset); i < messages.Count; i++)
        {
            if (i < messages.Count - 1 && messages[i].S("role") == "user"
                && (messages[i + 1].S("role") != "assistant" || lessonRows[offset + i + 1].B("lessonPrompt"))) continue;
            var message = messages[i].DeepClone();
            if (copilotScope != null)
            {
                // The page repeats the lesson title on each turn. The exact title and
                // opening challenge already travel in TeachingContext. Remove only
                // confirmed duplicates, leaving the saved transcript unchanged.
                var saved = lessonRows[offset + i];
                string text = saved.S("text"), title = saved.S("lessonTitle");
                if (title.Length > 0 && saved.S("role") == message.S("role") &&
                    message.S("text") == $"[Lesson context: {title}]\n{text}")
                    message["text"] = text;
                // The first lesson's rows begin with the page's welcome, before the opening challenge. It is the page's own
                // text, not a turn of this conversation. Left in, it keeps the roles from alternating, and every question of
                // that lesson then starts a new conversation with all the earlier turns again.
                if (outgoing.Count == 0 && i < messages.Count - 1 && message.S("role") == "assistant" &&
                    (saved.B("lessonPrompt") ? message.S("text") == Lesson(lessonId)?.S("challenge")
                        : saved.S("source") == "Study guide" && saved.S("lessonId").Length == 0 && message.S("text") == saved.S("text")))
                    continue;
            }
            outgoing.Add(message);
        }
        return outgoing;
    }

    internal enum SharingDecision { Share, LessonsOnly, Cancel }
    internal Func<StatsDirectForm[], SharingDecision> ConfirmSharing { get; set; }
    private sealed class SharingQuestion : Form, IKeepsToolsInPlace;
    internal static SharingDecision AskSharing(IWin32Window owner, StatsDirectForm[] documents, AIProvider provider = AIProvider.ChatGPT)
    {
        using var form = new SharingQuestion { Text = "Share document context for this session?", Font = new Font("Arial", 10), ClientSize = new Size(570, 380), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), RowCount = 4, ColumnCount = 1 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        string disclosure = provider != AIProvider.ChatGPT
            ? AIConnectionText.SnapshotDocuments(provider) + " " + AIConnectionText.SnapshotWorkbooks
                + (provider == AIProvider.MicrosoftCopilot ? " " + AIConnectionText.CopilotContext : "")
            : "OpenAI will receive these document names and headings and may read their values or text for this question. The learning assistant can run supported StatsDirect analyses on approved worksheet ranges and add results to your report.";
        layout.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(525, 0), Text = disclosure + (provider == AIProvider.Gemini
            ? " Google may review shared content. Leave out confidential information and anything that could identify someone. Each question starts a new chat."
            : " Remove names, dates of birth, patient IDs and identifying free text. Earlier shared content may remain in the conversation.") });
        layout.Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Text = string.Join(Environment.NewLine, documents.Select(d => "• " + d.Text + " (" + Kind(d) + ")")) });
        var acknowledge = new CheckBox { Name = "sharingAcknowledgement", AutoSize = true, MaximumSize = new Size(525, 0), Text = "I have checked these documents contain no person identifiers. Remember this confirmation for these documents during this session." }; layout.Controls.Add(acknowledge);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill }; var share = new Button { Name = "shareForQuestion", AutoSize = true, Text = "Confirm sharing", Enabled = false, DialogResult = DialogResult.Yes };
        var none = new Button { AutoSize = true, Text = provider == AIProvider.Gemini ? "Send question only" : "Use lessons only", DialogResult = DialogResult.No }; var cancel = new Button { AutoSize = true, Text = "Cancel", DialogResult = DialogResult.Cancel };
        buttons.Controls.AddRange([share, none, cancel]); layout.Controls.Add(buttons); form.Controls.Add(layout); form.CancelButton = cancel; form.AcceptButton = none;
        acknowledge.CheckedChanged += (_, _) => share.Enabled = acknowledge.Checked;
        return form.ShowDialog(owner) switch { DialogResult.Yes when acknowledge.Checked => SharingDecision.Share, DialogResult.No => SharingDecision.LessonsOnly, _ => SharingDecision.Cancel };
    }
    private async Task AskAsync(LearningView view, JsonObject body)
    {
        string id = body.S("id");
        if (id.Length == 0) return;
        if (question != null) { await view.CallAsync("tutorError", new JsonObject { ["id"] = id, ["message"] = "Wait for the current question or stop it first." }); return; }
        using var pending = new CancellationTokenSource(); question = pending; requestId = id;
        view.BeginReply(id, body.S("lesson"));
        // The page names the account it showed beside Send. The question goes to that one or stays here.
        string recipient = body.S("recipient");
        int revision = RecipientRevision;
        bool sent = false;
        QuestionContext workspace = null;
        string userMessageId = body.S("userMessageID");
        // While nothing comes from Google the page says so in place of its own words, until the first sign of an answer.
        bool quiet = false;
        void Say(string words)
        {
            if (question == pending && !view.IsDisposed) _ = view.CallAsync("toolActivity", new JsonObject { ["id"] = id, ["text"] = words });
        }
        void ShowQuiet() { quiet = true; Say(AIReplyActivity.GeminiQuiet); }
        void ShowThinking() { if (quiet) { quiet = false; Say("The tutor is thinking…"); } }
        Tutor.Quiet += ShowQuiet;
        Tutor.Thinking += ShowThinking;
        try
        {
            Tutor.CheckPolicy();
            if (State?["quiz"].S("mode") == "test" && State["quiz"]?["completedAt"] == null) throw new InvalidOperationException("Finish or end the independent practice before asking the tutor.");
            if (!Tutor.Connected || recipient != Tutor.Account.Recipient) throw new AIRecipientChangedException();
            var lesson = Lesson(body.S("lesson")) ?? throw new InvalidDataException("Choose a current lesson.");
            bool guidanceOnly = Tutor.DataSharingDisabled;
            var messages = body.A("messages");
            if (guidanceOnly || Tutor.IsGemini)
            {
                // The web view's history can include imported lesson titles and past data.
                // Use only the text of the current question saved by the composer.
                var current = State.A("conversation").LastOrDefault();
                if (userMessageId.Length == 0 || current.S("id") != userMessageId || current.S("role") != "user")
                    throw new InvalidOperationException("The question could not be read from your learning record. Please send it again.");
                messages = new JsonArray(new JsonObject { ["role"] = "user", ["text"] = current.S("text").Limit(4000) });
            }
            string choice = view.SourceId;
            var approved = guidanceOnly || choice == "__none__" ? Array.Empty<StatsDirectForm>() : Documents.Where(d => choice.Length == 0 || d.Id() == choice).ToArray();
            // Capture revisions before displaying consent; no snapshot is sent or read until it is granted.
            var revisions = approved.OfType<frmSpreadsheetGear>().ToDictionary(d => d.Id(), d => d.LearningVersion);
            if (approved.Length > 0)
            {
                var documentIds = approved.Select(d => d.Id()).ToArray();
                bool reused = Sharing.Accepts(documentIds);
                var decision = reused ? SharingDecision.Share : ConfirmSharing?.Invoke(approved) ?? AskSharing(main, approved, Tutor.Provider);
                pending.Token.ThrowIfCancellationRequested();
                Tutor.CheckPolicy(mayShareData: !guidanceOnly);
                if (decision == SharingDecision.Cancel) throw new OperationCanceledException("Document sharing cancelled. No question or document context was sent.");
                if (decision == SharingDecision.LessonsOnly) { approved = []; view.SourceId = "__none__"; }
                else
                {
                    if (approved.Any(d => d.IsDisposed || d.MdiParent == null || d is frmSpreadsheetGear g && g.LearningVersion != revisions[g.Id()])) throw new InvalidOperationException("A document changed while you reviewed sharing. Review it again for a new question.");
                    var consent = new JsonObject { ["id"] = Guid.NewGuid().ToString(), ["at"] = DateTimeOffset.UtcNow.ToString("O"), ["requestID"] = id, ["policyVersion"] = "document-sharing-v2", ["scope"] = "app-session", ["reusedAcceptance"] = reused, ["noPersonIdentifiers"] = true, ["statement"] = "This question can access only the listed documents. I have checked that they contain no person identifiers. Confirmation is remembered for the listed documents during this session.", ["documents"] = new JsonArray(approved.Select(d => (JsonNode)new JsonObject { ["id"] = d.Id(), ["title"] = d.Text, ["kind"] = Kind(d), ["version"] = d is frmSpreadsheetGear g ? g.LearningVersion : 0 }).ToArray()) };
                    var result = await view.CallAsync("recordSharingConsent", consent);
                    SaveState(result?["state"]); // Must persist before granting access.
                    pending.Token.ThrowIfCancellationRequested();
                    Sharing.Approve(documentIds);
                }
            }
            if (Tutor.IsGemini && approved.Length == 0) guidanceOnly = true;
            CopilotScope copilotScope = null;
            if (guidanceOnly || Tutor.IsGemini) tutorScopes.Clear();
            else messages = LessonHistory(messages, body.S("lesson"), userMessageId, approved, out copilotScope);
            workspace = new QuestionContext(approved, false, pending.Token, Sharing, Tutor, guidanceOnly);
            await workspace.CaptureReportsAsync();
            string context = Tutor.IsGemini ? "" : TeachingContext(lesson, body, guidanceOnly);
            if (!guidanceOnly && !Tutor.IsGemini)
            {
                string metadata = workspace.InitialContext(14000).ToJsonString();
                if (metadata.Length > 14000) throw new InvalidOperationException("The selected document context is too large. Choose fewer documents for this question.");
                context += "\nCURRENT APPROVED WORKSPACE (separate from teaching examples):\n" + metadata;
            }
            RememberRContext(id, userMessageId, workspace);
            void Dispatched()
            {
                sent = true;
                if (question == pending && !view.IsDisposed && workspace.SnapshotNotice is string omitted)
                    _ = view.CallAsync("notice", JsonValue.Create(omitted));
            }
            var reply = await Tutor.ConverseAsync(context, messages, workspace.Tools, false,
                text => { ShowThinking(); if (question == pending && !view.IsDisposed) _ = view.CallAsync("partial", new JsonObject { ["id"] = id, ["text"] = text }); },
                async (name, arguments) =>
                {
                    if (question == pending && !view.IsDisposed) _ = view.CallAsync("toolActivity", new JsonObject { ["id"] = id, ["text"] = "The tutor is reading " + name.Replace('_', ' ') + "…" });
                    var result = await workspace.CallAsync(name, arguments); if (!view.IsDisposed) RememberRContext(id, userMessageId, workspace); return result;
                }, pending.Token, guidanceOnly: guidanceOnly, recipient: recipient, sent: Dispatched,
                approvedContext: workspace, copilotScope: copilotScope);
            workspace.Check();
            if (view.IsDisposed) return;
            RememberRContext(id, userMessageId, workspace);
            // Rendering the reply re-enables Send in the shared web UI. Release this request
            // first, so an immediate next question cannot hit a stale busy flag.
            if (question == pending) { question = null; requestId = null; }
            var courseSources = new JsonArray();
            if (!Tutor.IsGemini && (!guidanceOnly || !lesson.B("providerCourse")))
                courseSources.Add(new JsonObject { ["id"] = "library:" + lesson.S("id"), ["title"] = lesson.S("title") + " · " + lesson.S("contentVersion") });
            // Keep the receipt even if the approved workbook contributed only its name.
            // History retirement relies on this marker when sharing later narrows.
            string omitted = workspace.SnapshotNotice;
            var sources = new JsonArray(approved.Select(d => (JsonNode)JsonValue.Create(
                omitted != null && d is frmSpreadsheetGear ? d.Text + " (no cells sent)" : d.Text)).ToArray());
            await view.CallAsync("reply", new JsonObject { ["id"] = id, ["text"] = reply.Text, ["model"] = reply.Model, ["responseID"] = reply.ResponseID, ["promptVersion"] = Tutor.PromptVersion, ["workspaceSources"] = sources, ["courseSources"] = courseSources, ["recipient"] = recipient });
            if (!view.IsDisposed)
            {
                string warning = Tutor.TakeAllowanceWarning(recipient);
                if (omitted != null) warning = warning == null ? omitted : omitted + " " + warning;
                if (warning != null) await view.CallAsync("notice", JsonValue.Create(warning));
            }
        }
        catch (Exception ex)
        {
            if (question == pending) { question = null; requestId = null; }
            if (view.IsDisposed) return;
            var error = new JsonObject { ["id"] = id, ["recipient"] = recipient, ["message"] = ex is OperationCanceledException ? "Reply stopped. No further document content will be shared. Your question is kept in the learning record." : ex.Message };
            // A question whose account no longer counts stopped for that reason, whatever it was waiting for at the time.
            if (ex is AIRecipientChangedException || revision != RecipientRevision)
            {
                error["reason"] = "recipientChanged";
                error["message"] = Tutor.IsGemini && !Tutor.Disabled && ex is GeminiConnectionException
                    ? ex.Message : RecipientChangedMessage(recipient, sent);
                error["sent"] = sent;
                if (!sent) rContexts.Remove(id);   // the page takes the question back, so there is nothing to replay
            }
            await view.CallAsync("tutorError", error);
        }
        finally
        {
            Tutor.Quiet -= ShowQuiet;
            Tutor.Thinking -= ShowThinking;
            if (question == pending) { question = null; requestId = null; }
            if (question == null) RefreshWorkspace();
        }
    }
    internal string TeachingContext(JsonNode lesson, JsonObject body, bool guidanceOnly = false)
    {
        if (guidanceOnly && lesson.B("providerCourse")) return "";
        var curated = new JsonObject();
        foreach (string field in new[] { "id", "title", "objective", "summary", "steps", "challenge", "r", "contentVersion", "review", "prerequisites", "learningObjectives", "keyConcepts", "misconceptions", "workedExample", "teachingPrompts", "rProgression", "sources", "assessmentIds", "practiceQuestions" })
            if (lesson[field] != null) curated[field] = lesson[field].DeepClone();
        string material = curated.ToJsonString();
        if (material.Length > 10000) { curated.Remove("r"); material = curated.ToJsonString(); }
        if (material.Length > 10000)
        {
            // Review metadata belongs in the authored records. It can be left out of a size-limited prompt.
            curated.Remove("review");
            if (curated["practiceQuestions"] is JsonArray questions)
                foreach (var question in questions.OfType<JsonObject>()) question.Remove("review");
            material = curated.ToJsonString();
        }
        if (material.Length > 10000) throw new InvalidOperationException("This lesson is too large for tutor context. Use its guide and ask a shorter question.");
        if (guidanceOnly) return "BUNDLED STATSDIRECT LESSON:\n" + material;
        var goals = new JsonObject();
        foreach (string key in new[] { "statisticalSkills", "needs", "qualifications", "priorKnowledge", "targetDate", "style" }) goals[key] = body["learningGoals"].S(key).Limit(1000);
        var training = new JsonObject();
        // Reviewer email and the learner's local identity are for export, not tutor context.
        foreach (string key in new[] { "providerName", "courseTitle", "courseVersion", "requirements", "cpdStatement", "assessmentType" }) training[key] = State?["training"].S(key).Limit(500);
        var intro = new JsonObject { ["profile"] = body.S("profile").Limit(100), ["stage"] = body.S("stage").Limit(100), ["learningGoals"] = goals, ["training"] = training, ["practiceContext"] = body.S("practiceContext").Limit(6000) };
        string prefix = intro.ToJsonString().Limit(8000);
        var excerpts = CoursePack.Excerpts(pack, body.A("messages").LastOrDefault().S("text") + " " + lesson.S("topic"));
        string sources = excerpts.ToJsonString();
        while (prefix.Length + material.Length + sources.Length > 17000 && excerpts.Count > 0) { excerpts.RemoveAt(excerpts.Count - 1); sources = excerpts.ToJsonString(); }
        return "CURRENT LEARNING OPTIONS (supersede older replies; respect skill level and R experience):\n" + prefix + "\nCURATED LESSON, separate from open worksheet data:\n" + material + "\nCOURSE EXCERPTS (only these excerpts have been read; cite their IDs/titles/URLs):\n" + sources;
    }
}

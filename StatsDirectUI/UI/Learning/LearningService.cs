using StatsDirect.Configuration;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StatsDirect.UI.Learning;

// The learning record changed in another window, so these changes were saved in a separate recovery copy instead (host contract 3:
// saveFailed with copy true).
internal sealed class LearningRecordConflictException(string message) : IOException(message);

internal sealed partial class LearningService : IDisposable
{
    private readonly frmMain main;
    internal string Storage { get; }
    internal ChatGPTTutor Tutor { get; }
    internal LearningView View { get; private set; }
    internal JsonObject State { get; private set; }
    private JsonObject pack;
    private readonly JsonArray lessons;
    private bool canSave, disposed;
    private CancellationTokenSource question;
    private string requestId;
    private ScriptAIPane ai;
    internal AISharingConsent Sharing { get; } = new();
    internal bool ShareAIDocument, ShareAIWorkbook;
    internal LearningService(frmMain main, string storage = null, ChatGPTTutor tutor = null)
    {
        this.main = main;
        // Keep the AI provider and Learning files inside the same isolated profile as the workbook settings.
        Storage = storage ?? (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STATSDIRECT_USER_DATA_ROOT"))
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StatsDirect", "Learning")
            : Path.Combine(SDConfiguration.MyStatsDirectFolder, "Learning"));
        Tutor = tutor ?? ChatGPTTutor.OnDemand(Storage);
        Tutor.Changed += UpdateConnection;
        lessons = LearningJson.Read(Path.Combine(SDConfiguration.InstallationDirectory, "Learn", "lessons.json"), 2_000_000) as JsonArray ?? new();
        string packPath = Path.Combine(Storage, "course-pack.json");
        if (File.Exists(packPath)) { try { pack = CoursePack.Validate(LearningJson.Read(packPath, 2_000_000)); } catch (Exception) { /* Preserve an unreadable pack; the learner can reimport a reviewed copy. */ } }
    }
    internal static string Kind(StatsDirectForm doc) => doc is frmSpreadsheetGear ? "grid" : doc is frmScript script ? (script.LearningLanguage == "R" ? "r" : "script") : doc is frmReportWebView ? "report" : "learn";
    internal StatsDirectForm[] Documents => main.MdiChildren.OfType<StatsDirectForm>().Where(d => d is frmSpreadsheetGear or frmScript or frmReportWebView).ToArray();
    internal void Show(bool options)
    {
        if (View == null || View.IsDisposed)
        { View = new LearningView(this, Storage) { OptionsOnReady = options }; main.AddLearningDocument(View); }
        else
        {
            View.Activate();
            if (View.NeedsRecovery) { View.OptionsOnReady = options; _ = View.RecoverAsync(); }
            else if (options) _ = View.CallAsync("showOptions");
        }
    }
    internal void ShowWorksheetAI(frmSpreadsheetGear worksheet) { ai ??= new ScriptAIPane(main, this); ai.Open(worksheet); }
    internal void ShowScriptAI(frmScript script) { ai ??= new ScriptAIPane(main, this); ai.Open(script); }
    internal void ShowReportAI(frmReportWebView report, string resultId = null) { ai ??= new ScriptAIPane(main, this); ai.Open(report, resultId); }
    internal void ActiveWorksheetChanged(frmSpreadsheetGear worksheet) => ai?.FollowWorksheet(worksheet);
    internal void ActiveScriptChanged(frmScript script) { if (ai is { IsOpen: true, WorksheetMode: false }) ai.Open(script); }
    // Keep the worksheet conversation bound when a local analysis activates its result.
    internal void ActiveReportChanged(frmReportWebView report) { if (ai is { IsOpen: true, WorksheetMode: false }) ai.Open(report); }
    internal void RevokeAISharing() { Sharing.Revoke(); CancelQuestion(); ai?.SessionSharingChanged(); RefreshWorkspace(); }
    private bool geminiRestricted;
    internal void RefreshWorkspace()
    {
        ai?.RefreshWorkbooks();
        if (View == null || View.IsDisposed || !View.Ready.Task.IsCompletedSuccessfully || question != null) return;
        var securityLevel = Tutor.SecurityLevel;
        bool sharingRestricted = securityLevel != AISecurityLevel.Unrestricted;
        if (Tutor.IsGemini && sharingRestricted && !geminiRestricted)
        {
            geminiRestricted = true;
            RevokeAISharing();
            return;
        }
        geminiRestricted = Tutor.IsGemini && sharingRestricted;
        if (sharingRestricted) View.SourceId = "__none__";
        var choices = new JsonArray(Documents.Select(d => (JsonNode)new JsonObject { ["id"] = d.Id(), ["title"] = d.Text, ["kind"] = Kind(d) }).ToArray());
        string label = securityLevel == AISecurityLevel.AIRestricted ? Tutor.ProviderRestriction ?? ChatGPTTutor.PolicyMessage
            : sharingRestricted ? AIConnectionText.SharingPolicy(Tutor.Provider)
            : View.SourceId == "__none__" ? Tutor.IsGemini ? "Question only · no documents" : "Lessons only · open documents are not shared"
            : View.SourceId == "" ? "All open documents · session acceptance required"
            : "Selected context: " + Documents.FirstOrDefault(d => d.Id() == View.SourceId)?.Text;
        _ = View.CallAsync("workspace", new JsonObject { ["choice"] = View.SourceId, ["choices"] = choices, ["label"] = label, ["guidanceOnly"] = sharingRestricted });
    }
    internal async Task HandleAsync(LearningView view, JsonObject body)
    {
        if (view != View || view.IsDisposed || view.NeedsRecovery || disposed) return;
        switch (body.S("action"))
        {
            case "ready":
                if (view.Ready.Task.IsCompleted) return;
                int pageContract = body["hostContract"] is JsonValue declaredContract && declaredContract.TryGetValue(out int declared) ? declared : -1;
                if (pageContract != LearningView.HostContract)
                {
                    // A page built against another contract must not be driven by this host; it stays unrestored and says why.
                    canSave = false;
                    await view.CallAsync("loadError", JsonValue.Create("This learning page declares host contract " + (pageContract < 0 ? "none" : pageContract.ToString()) + ", but this StatsDirect implements contract " + LearningView.HostContract + "."));
                    view.Ready.TrySetException(new InvalidOperationException("Learning host contract mismatch."));
                    return;
                }
                string readyGeneration = view.Generation;
                try
                {
                    var state = view.Restoring ? State?.DeepClone() : closedSnapshot?.DeepClone() ?? ReadPortfolio();
                    if (state != null && (state is not JsonObject || state.I("schemaVersion") != 2)) throw new InvalidDataException("The saved learning record has an unsupported format. It has not been overwritten.");
                    LoadRContexts(state); closedSnapshot = null;
                    if (state is JsonObject record) record.Remove("rContexts");
                    canSave = true;
                    await view.CallAsync("bridgeGeneration", JsonValue.Create(view.Generation));
                    await view.CallAsync("restore", state);
                    if (view.Generation != readyGeneration || view.NeedsRecovery || view.IsDisposed) return;
                    await view.CallAsync("settings", Settings());
                    await view.CallAsync("coursePack", PackInfo());
                    if (view.Generation != readyGeneration || view.NeedsRecovery || view.IsDisposed) return;
                    await view.CallAsync("diagnostics", Diagnostics());
                    if (view.NeedsRecovery || view.IsDisposed) return;
                    if (view.ReplyEvent != null) await view.CallAsync("resumeReply", view.ReplyEvent.DeepClone());
                    if (view.NeedsRecovery || view.IsDisposed) return;
                    view.Loaded(); RefreshWorkspace();
                    if (view.OptionsOnReady) { view.OptionsOnReady = false; await view.CallAsync("showOptions"); }
                    _ = CheckConnectionAsync();
                }
                catch (Exception ex)
                {
                    if (view.Generation != readyGeneration || view.NeedsRecovery || view.IsDisposed) return;
                    canSave = false; await view.CallAsync("loadError", JsonValue.Create(ex.Message)); view.Ready.TrySetException(ex);
                }
                break;
            case "save":
                try { SaveState(body["state"]); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    // The main record was not saved: both labels say so, and whether a separate copy was saved, and the page shows the
                    // reason sent with it (host contract 3). The reason travels with its revision and no separate notice follows, so a newer
                    // save's success is never followed by an older save's reason. Nothing is acknowledged and a recovery copy grants nothing.
                    await view.CallAsync("saveFailed", new JsonObject { ["revision"] = body["revision"]?.DeepClone(), ["copy"] = ex is LearningRecordConflictException, ["message"] = ex.Message });
                    break;
                }
                view.AcknowledgeReply(State);
                await view.CallAsync("saved", body["revision"]?.DeepClone()); break;
            case "aiOptions":
                // Retry checks the saved sign-in again before it opens a window. Neither sends the draft.
                if (body.B("retry")) await ConnectAsync(view);
                else { await Task.Yield(); if (!view.IsDisposed) ShowAIOptions(view); }   // a window cannot open inside the page's message
                break;
            case "workspace":
                if (question != null) break;
                string choice = body.S("choice", view.SourceId);
                if (choice != view.SourceId && view.SourceId != "__none__") tutorScopes.Clear();
                if (Tutor.DataSharingDisabled) view.SourceId = "__none__";
                else if (choice is "" or "__none__" || Documents.Any(d => d.Id() == choice)) view.SourceId = choice;
                RefreshWorkspace(); break;
            case "ask": await AskAsync(view, body); break;
            case "cancel": if (body.S("id") == requestId) CancelQuestion(); break;
            case "help":
                var helpLesson = Lesson(body.S("lesson")); if (helpLesson != null && CoursePack.HelpPath(helpLesson.S("help")) && helpLesson.S("help").Length > 0) SdApplication.SoleInstance.ShowHelp(main, helpLesson.S("help")); break;
            case "example": case "r": OpenExample(body.S("lesson"), body.S("action") == "r"); break;
            case "copyCode": if (body.S("code").Length is > 0 and <= 100_000) Clipboard.SetText(body.S("code")); break;
            case "openRCode":
                if (body.S("generation") == view.Generation && body.S("lessonID") == State.S("lesson") && body.I("blockIndex", -1) >= 0)
                {
                    // The page sends the code the clicked block shows (code) and, from learning-v1.1.13, the code it shows in the
                    // message's R blocks before it (before); anything else in either field matches no block. A message with no code
                    // goes by position alone (HOST-CONTRACT.md, Code blocks); an empty block's code is matched like any other.
                    var before = WebReports.CompletedCodeBlocks.Before(body, out bool beforeValid);
                    string shown = null;
                    if (!beforeValid || body.TryGetPropertyValue("code", out var sent) && (sent is not JsonValue value || !value.TryGetValue(out shown)))
                        throw new InvalidOperationException(WebReports.CompletedCodeBlocks.Unmatched);
                    OpenScript(LearningRScript(body.S("messageID"), body.S("lessonID"), body.I("blockIndex"), shown, before), "Tutor example", false)
                        .AIWrittenScript = true;   // an assistant's code: running it is work of the user's own (frmScript.Session.cs)
                }
                break;
            case "exampleCourse": ImportPack(Path.Combine(SDConfiguration.InstallationDirectory, "Learn", "provider-course-example.json")); await view.CallAsync("coursePack", PackInfo()); break;
            case "importCoursePack":
                if (question != null) throw new InvalidOperationException("Wait for the reply or stop it before changing course packs.");
                using (var dialog = new OpenFileDialog { Title = Tutor.DataSharingDisabled ? "Import course materials for local use" : "Import course materials — relevant extracts accompany questions sent to your AI provider", Filter = "Course materials|*.json;*.pdf;*.txt;*.md", Multiselect = true })
                    if (dialog.ShowDialog(main) == DialogResult.OK) { ImportPack(dialog.FileNames); await view.CallAsync("coursePack", PackInfo()); await view.CallAsync("notice", JsonValue.Create(Tutor.DataSharingDisabled ? "Course pack imported for local use." : "Course pack imported locally. Excerpts accompany your next tutor question; nothing was sent during import.")); }
                break;
            case "importProviderReview":
                using (var dialog = new OpenFileDialog { Title = "Import provider assessment response", Filter = "JSON response|*.json" })
                    if (dialog.ShowDialog(main) == DialogResult.OK) await view.CallAsync("providerReview", LearningJson.Read(dialog.FileName, 200_000));
                break;
            case "captureLearningEvidence": await CaptureEvidenceAsync(body.S("documentID")); break;
            case "export": await ExportAsync(body); break;
            case "email":
                string draft = PrepareEmail(body); Process.Start(new ProcessStartInfo(draft) { UseShellExecute = true });
                await view.CallAsync("notice", JsonValue.Create("Email draft prepared with TXT and JSON attachments. Review and send it in your mail application. If it cannot open .eml drafts, attach the files from " + Path.GetDirectoryName(draft) + ". No email has been sent by StatsDirect.")); break;
            default: await view.CallAsync("notice", JsonValue.Create("The learning page asked for an action this StatsDirect does not implement: " + body.S("action"))); break;
        }
    }
    private string PortfolioPath => Path.Combine(Storage, "portfolio.json");
    private string loadedRevision, conflictPath, conflictPortfolioId;

    private string ReadPortfolioText()
    {
        try
        {
            using var stream = new FileStream(PortfolioPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > 10_000_000) throw new IOException("The learning record is too large to open.");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static string Revision(string text) => text == null ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private JsonNode ReadPortfolio()
    {
        string text = ReadPortfolioText();
        loadedRevision = Revision(text);
        conflictPath = null;
        if (text == null) return null;
        return JsonNode.Parse(text) ?? throw new IOException("The saved learning record is empty.");
    }

    internal void SaveState(JsonNode state)
    {
        if (!canSave || state is not JsonObject || state.I("schemaVersion") != 2 || state.S("id").Length == 0) throw new InvalidDataException("The learning record is not ready to save. Export a copy before closing.");
        var saved = (JsonObject)state.DeepClone();
        // The browser never grants or edits local replay context. A new portfolio
        // cannot inherit the previous learner's approved document snapshots.
        if (replayPortfolioId != saved.S("id")) { rContexts = new(); replayPortfolioId = saved.S("id"); }
        saved["rContexts"] = rContexts.DeepClone();
        // The record is kept for this session before anything is written, so that a replacement browser, or the window opened again,
        // restores the latest edits even when the write fails (D4). The disk revision moves, the page hears "saved" and a sharing
        // consent is granted only once the write has succeeded (the callers act only when SaveState returns).
        State = saved; closedSnapshot = saved;
        using var gate = UserRecord.Lock(PortfolioPath);
        // Never merge histories or approved replay material across sessions.
        // Keep one recoverable local branch per conflicting session. Reporting a
        // conflict by throwing also prevents a "saved" acknowledgement to the page.
        string stored = ReadPortfolioText();
        if (Revision(stored) != loadedRevision)
        {
            if (conflictPath == null || conflictPortfolioId != saved.S("id"))
            {
                conflictPath = Path.Combine(Storage, "portfolio-conflict-" + Guid.NewGuid().ToString("N") + ".json");
                conflictPortfolioId = saved.S("id");
            }
            LearningJson.Save(conflictPath, saved);
            closedSnapshot = null;   // the separate copy holds these edits; the window opened again shows the main record
            throw new LearningRecordConflictException("The learning record changed in another window. Your changes were saved separately in " +
                Path.GetFileName(conflictPath) + " in the local Learning folder. Export your record before closing.");
        }
        // Opening or restoring a record changes nothing but its updatedAt: the same record is not written again, so that another
        // window's next save of it is not taken for a conflict (D4).
        if (!SameApartFromUpdatedAt(stored, saved))
        {
            LearningJson.Save(PortfolioPath, saved);
            loadedRevision = Revision(saved.ToJsonString());
        }
        closedSnapshot = null;
    }

    private static bool SameApartFromUpdatedAt(string stored, JsonObject saved)
    {
        if (stored == null) return false;
        try
        {
            if (JsonNode.Parse(stored) is not JsonObject before) return false;
            var after = (JsonObject)saved.DeepClone();
            before.Remove("updatedAt");
            after.Remove("updatedAt");
            return JsonNode.DeepEquals(before, after);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException) { return false; }
    }
    internal bool SaveCurrent() { if (State == null) return false; SaveState(State); return true; }
    internal void ImportPack(params string[] paths)
    {
        if (question != null) throw new InvalidOperationException("Wait for the reply or stop it before changing course packs.");
        var imported = CoursePack.Import(paths); string target = Path.Combine(Storage, "course-pack.json");
        Directory.CreateDirectory(Storage);
        if (File.Exists(target)) { string archive = Path.Combine(Storage, "Previous course packs"); Directory.CreateDirectory(archive); File.Copy(target, Path.Combine(archive, Guid.NewGuid() + ".json")); }
        LearningJson.Save(target, imported, 2_000_000); pack = imported;
    }
    private JsonNode PackInfo()
    {
        if (pack == null) return null;
        var info = (JsonObject)pack.DeepClone();
        info["documents"] = new JsonArray(pack.A("documents").Select(d => (JsonNode)new JsonObject { ["id"] = d.S("id"), ["title"] = d.S("title") }).ToArray());
        info["textBytes"] = pack.A("documents").Sum(d => Encoding.UTF8.GetByteCount(d.S("text"))); return info;
    }
    internal JsonNode Lesson(string id)
    {
        var lesson = lessons.FirstOrDefault(l => l.S("id") == id); if (lesson != null) return lesson;
        if (pack?.I("schemaVersion") == 2)
        {
            string prefix = "course:" + pack.S("id") + ":" + pack.S("version") + ":";
            if (id.StartsWith(prefix, StringComparison.Ordinal))
            { var found = pack.A("lessons").FirstOrDefault(l => l.S("id") == id[prefix.Length..])?.DeepClone(); if (found != null) { found["id"] = id; found["providerCourse"] = true; } return found; }
        }
        return null;
    }
    internal frmScript OpenScript(string script, string title, bool run, bool reportOutput = false)
    {
        var doc = (frmScript)main.CreateScriptWindow();
        doc.OfferROutputToReport = reportOutput;
        doc.ShowR(script, title, runImmediately: run);
        return doc;
    }
    internal void OpenExample(string id, bool r)
    {
        var lesson = Lesson(id) ?? throw new InvalidDataException("Choose a lesson in the current library.");
        if (r) { OpenScript(lesson.S("r"), lesson.S("title"), !lesson.B("providerCourse")); return; }
        StatsDirectForm source = null;
        if (lesson.A("columns").Count > 0) { var grid = (frmSpreadsheetGear)main.CreateGrid("Example · " + lesson.S("title")); grid.LoadLearningExample(lesson.A("columns")); source = grid; }
        main.OpenLearningAnalysis(lesson.S("operation"), source);
    }
    internal void CancelQuestion() { question?.Cancel(); }
    /// <summary>StatsDirect is closing: nothing of a Gemini connection stays in the temporary folder. The saved sign-in stays.</summary>
    internal void CloseAtExit() => Tutor.CloseGeminiAtExit();
    public void Dispose() { disposed = true; question?.Cancel(); ai?.Dispose(); Tutor.Changed -= UpdateConnection; Tutor.Dispose(); }
}

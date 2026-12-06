using StatsDirect.Configuration;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StatsDirect.UI.Learning;

internal sealed partial class LearningService : IDisposable
{
    private readonly frmMain main;
    internal string Storage { get; }
    internal ChatGPTTutor Tutor { get; }
    internal bool ConnectingTutor => configuringTutor || (Tutor.Email == null && Tutor.CheckingAccount);
    internal LearningView View { get; private set; }
    internal JsonObject State { get; private set; }
    private JsonObject pack;
    private readonly JsonArray lessons;
    private bool canSave, disposed, configuringTutor;
    private CancellationTokenSource question;
    private string requestId;
    private ScriptAIPane ai;
    internal AISharingConsent Sharing { get; } = new();
    internal bool ShareAIDocument, ShareAIWorkbook;
    internal LearningService(frmMain main, string storage = null, ChatGPTTutor tutor = null)
    {
        this.main = main;
        Storage = storage ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StatsDirect", "Learning");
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
    internal void RefreshWorkspace()
    {
        ai?.RefreshWorkbooks();
        if (View == null || View.IsDisposed || !View.Ready.Task.IsCompletedSuccessfully || question != null) return;
        var securityLevel = Tutor.SecurityLevel;
        bool sharingRestricted = securityLevel != AISecurityLevel.Unrestricted;
        if (sharingRestricted) View.SourceId = "__none__";
        var choices = new JsonArray(Documents.Select(d => (JsonNode)new JsonObject { ["id"] = d.Id(), ["title"] = d.Text, ["kind"] = Kind(d) }).ToArray());
        string label = securityLevel == AISecurityLevel.AIRestricted ? ChatGPTTutor.PolicyMessage
            : sharingRestricted ? ChatGPTTutor.DataSharingPolicyMessage
            : View.SourceId == "__none__" ? "Lessons only · open documents are not shared"
            : View.SourceId == "" ? "All open documents · session acceptance required"
            : "Selected context: " + Documents.FirstOrDefault(d => d.Id() == View.SourceId)?.Text;
        _ = View.CallAsync("workspace", new JsonObject { ["choice"] = View.SourceId, ["choices"] = choices, ["label"] = label, ["guidanceOnly"] = sharingRestricted });
    }
    private void UpdateConnection()
    {
        if (disposed) return;
        if (View?.IsDisposed == false) _ = View.CallAsync("settings", Settings());
        ai?.UpdateConnection();
    }
    internal JsonObject Settings()
    {
        bool disabled = Tutor.Disabled;
        return new() { ["configured"] = !disabled && Tutor.Email != null, ["disabled"] = disabled, ["service"] = "ChatGPT", ["label"] = disabled ? ChatGPTTutor.RestrictedLabel : Tutor.Status, ["signingIn"] = !disabled && Tutor.LoginUrl != null };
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
                    string path = Path.Combine(Storage, "portfolio.json");
                    var state = view.Restoring ? State?.DeepClone() : closedSnapshot?.DeepClone() ?? (File.Exists(path) ? LearningJson.Read(path, 10_000_000) : null);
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
                    await view.CallAsync("diagnostics", new JsonObject { ["appVersion"] = Application.ProductVersion, ["engineVersion"] = Application.ProductVersion, ["tutorRuntime"] = TutorRuntimeInstallation.Version, ["promptVersion"] = "statsdirect-chatgpt-tutor-v4", ["libraryVersion"] = lessons.FirstOrDefault().S("contentVersion") });
                    if (view.NeedsRecovery || view.IsDisposed) return;
                    if (view.ReplyEvent != null) await view.CallAsync("resumeReply", view.ReplyEvent.DeepClone());
                    if (view.NeedsRecovery || view.IsDisposed) return;
                    view.Loaded(); RefreshWorkspace();
                    if (view.OptionsOnReady) { view.OptionsOnReady = false; await view.CallAsync("showOptions"); }
                    if (!Tutor.Disabled) _ = RefreshAccountAsync();
                }
                catch (Exception ex)
                {
                    if (view.Generation != readyGeneration || view.NeedsRecovery || view.IsDisposed) return;
                    canSave = false; await view.CallAsync("loadError", JsonValue.Create(ex.Message)); view.Ready.TrySetException(ex);
                }
                break;
            case "save":
                SaveState(body["state"]);
                view.AcknowledgeReply(State);
                await view.CallAsync("saved", body["revision"]?.DeepClone()); break;
            case "settings": await ConfigureTutorAsync(view); break;
            case "workspace":
                if (question != null) break;
                string choice = body.S("choice", view.SourceId);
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
                    OpenScript(LearningRScript(body.S("messageID"), body.S("lessonID"), body.I("blockIndex"), shown, before), "Tutor example — review before running", false);
                }
                break;
            case "exampleCourse": ImportPack(Path.Combine(SDConfiguration.InstallationDirectory, "Learn", "provider-course-example.json")); await view.CallAsync("coursePack", PackInfo()); break;
            case "importCoursePack":
                if (question != null) throw new InvalidOperationException("Wait for the reply or stop it before changing course packs.");
                using (var dialog = new OpenFileDialog { Title = Tutor.DataSharingDisabled ? "Import course materials for local use" : "Import course materials — relevant extracts accompany questions sent to OpenAI", Filter = "Course materials|*.json;*.pdf;*.txt;*.md", Multiselect = true })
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
    internal void SaveState(JsonNode state)
    {
        if (!canSave || state is not JsonObject || state.I("schemaVersion") != 2 || state.S("id").Length == 0) throw new InvalidDataException("The learning record is not ready to save. Export a copy before closing.");
        var saved = (JsonObject)state.DeepClone();
        // The browser never grants or edits local replay context. A new portfolio
        // cannot inherit the previous learner's approved document snapshots.
        if (replayPortfolioId != saved.S("id")) { rContexts = new(); replayPortfolioId = saved.S("id"); }
        saved["rContexts"] = rContexts.DeepClone();
        LearningJson.Save(Path.Combine(Storage, "portfolio.json"), saved); State = saved;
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
    private async Task RefreshAccountAsync()
    {
        if (ConnectingTutor) return;
        try { await Tutor.RefreshAccountAsync(); }
        catch (Exception ex) { if (View?.IsDisposed == false) await View.CallAsync("notice", JsonValue.Create(ex.Message)); }
    }
    internal async Task ConfigureTutorAsync(IWin32Window owner)
    {
        if (ConnectingTutor || disposed) return;
        configuringTutor = true;
        try
        {
            UpdateConnection();
            await ConfigureTutorCoreAsync(owner);
        }
        finally
        {
            configuringTutor = false;
            UpdateConnection();
        }
    }
    private async Task ConfigureTutorCoreAsync(IWin32Window owner)
    {
        Tutor.CheckPolicy();
        if (Tutor.Runtime != null && !await Task.Run(() => Tutor.Runtime.IsValidAsync(CancellationToken.None)))
        {
            if (disposed || owner is Control { IsDisposed: true }) return;
            Tutor.CheckPolicy();
            using var setup = new frmInstallTutor(Tutor.Runtime);
            if (setup.ShowDialog(owner) != DialogResult.OK) return;
        }
        if (disposed) return;
        Tutor.CheckPolicy();
        await Tutor.RefreshAccountAsync();
        string sharingNotice = Tutor.DataSharingDisabled ? ChatGPTTutor.DataSharingPolicyMessage
            : "Send shares your question and recent conversation with OpenAI. Learning also includes relevant learning options and course excerpts. Share documents only by selecting their context and confirming. StatsDirect remembers confirmation for the listed documents during this session. Keep person-identifiable data out of questions, documents and course packs.";
        // The same sentences as the Mac sign-in dialog (Sources/LearnHost.swift), so both apps describe the account in one way.
        const string accountUse = "StatsDirect AI uses the Codex allowance on your ChatGPT plan, including Free. Usage limits and workspace settings still apply. Lessons and practice are available without signing in.";
        if (Tutor.Email != null)
        {
            if (MessageBox.Show(owner, "Connected as " + Tutor.Email + ".\n\n" + accountUse + "\n\n" + sharingNotice + (Tutor.DataSharingDisabled ? "" : " The Learning tutor can request StatsDirect calculations. Report and Script assistance can read selected context.") + "\n\nYour learning record stays on this PC when you sign out.\n\nSign out of StatsDirect's ChatGPT connection?", "Connected to ChatGPT", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes) await Tutor.SignOutAsync();
        }
        else if (Tutor.LoginUrl != null)
        {
            var result = MessageBox.Show(owner, "Complete sign-in in your browser, then return to StatsDirect. Your draft question is kept here. The connection will update automatically.\n\nYes: reopen the sign-in page. No: cancel sign-in.", "Finish signing in to ChatGPT", MessageBoxButtons.YesNoCancel);
            if (result == DialogResult.Yes) Process.Start(new ProcessStartInfo(Tutor.LoginUrl.AbsoluteUri) { UseShellExecute = true });
            if (result == DialogResult.No) await Tutor.CancelSignInAsync();
        }
        else if (MessageBox.Show(owner, "Sign in with your ChatGPT account in your browser. No API key is needed.\n\n" + accountUse + "\n\n" + sharingNotice + "\n\nOpen the sign-in page?", "Use my ChatGPT", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) == DialogResult.OK)
            Process.Start(new ProcessStartInfo((await Tutor.SignInAsync()).AbsoluteUri) { UseShellExecute = true });
    }
    internal void CancelQuestion() { question?.Cancel(); }
    public void Dispose() { disposed = true; question?.Cancel(); ai?.Dispose(); Tutor.Changed -= UpdateConnection; Tutor.Dispose(); }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI.Learning;

internal interface IAntigravityPipe : IDisposable
{
    string Workspace { get; }
    Task LoginAsync(Action check, CancellationToken token);
    /// <summary>The connection is confirmed. Only Google's own program has a sign-in to keep.</summary>
    void KeepSignIn() { }
    /// <summary>Only a sign-in kept from an earlier connection may be used. Without one LoginAsync fails, and Google's page stays closed.</summary>
    void SavedSignInOnly() { }
    void StopAgent();
    Task WriteAsync(string json, CancellationToken token);
    Task<string> ReadAsync(CancellationToken token);
}

// A failure of the confirmed connection must withdraw the recipient. An ordinary failed
// reply instead ends just that exchange. None of these messages contains raw provider text.
internal sealed class GeminiConnectionException(string message) : InvalidOperationException(message);
internal sealed class GeminiTurnException(string message) : InvalidOperationException(message);
// The check of a saved sign-in found none that it could use. It is not a failure of Google's or of Antigravity.
internal sealed class GeminiSavedSignInException() : Exception("The saved Google sign-in could not be used.");

// StatsDirect is the visible client of Google's unmodified agent. One foreground user turn,
// one fresh ACP session. No prior session IDs are loaded, forked, continued or shared.
internal sealed class GeminiAcp(IAntigravityPipe pipe, TimeSpan startTimeout, TimeSpan idleTimeout, TimeSpan quietAfter) : IDisposable
{
    private int sequence;
    private bool restart, waiting;
    private readonly HashSet<string> sessions = [];
    private string session;
    // The model's value as this chat reports it, and the option that holds the level of thinking.
    private string sessionModel, sessionModelName, levelOption, refusedLevel;
    internal string ModelId { get; private set; }
    internal string ModelName { get; private set; }
    /// <summary>The choice of following Google's own level, then the levels of thinking that its program offers for the model.
    /// Empty when it offers none.</summary>
    internal AIReasoningEffort[] Levels { get; private set; } = [];
    // The level of the chat in hand, and the one that Google gives a new chat.
    private string level, ownLevel;
    private bool levelAsked;
    /// <summary>The user's choice, or null for Google's own level.</summary>
    internal string WantedLevel { get; private set; }
    /// <summary>The user's choice while Google's program offers it and has not refused it. Null is Google's own level.</summary>
    internal string Level => WantedLevel != refusedLevel && Levels.Any(item => item.Id == WantedLevel) ? WantedLevel : null;
    internal void ChooseLevel(string id)
    {
        WantedLevel = id;
        refusedLevel = null;
    }
    internal const string ToolBlocked = "Gemini requested a tool or permission. StatsDirect blocked the request. Ask a self-contained question or approve a result for interpretation.";
    internal const string Limit = "Gemini’s free allowance may be exhausted. Check your Google account and try again later.";
    private const string Incomplete = "Gemini did not finish the reply. Review your question and try again.";
    internal const string NotBegun = "Gemini did not begin to answer. Google may be busy. Your question is ready to try again.";
    internal const string OtherLevel = " If it happens again, choose another Reasoning effort under Advanced in AI Options.";
    internal const string SignInExpired = "Google sign-in expired. Reconnect in AI Options.";
    /// <summary>The oldest Antigravity that StatsDirect was tried with. Any later one is accepted while it passes the checks at connection.</summary>
    internal static readonly Version OldestAntigravity = new(1, 6, 1);
    internal const string NotSupported = "StatsDirect cannot use this version of the Antigravity CLI: it does not offer the expected connection with Google sign-in. Check for a StatsDirect update.";
    internal const string TooOld = "The Antigravity CLI on this computer is older than version 1.6.1. Update it, then choose Continue with Google again.";
    public void Dispose() => pipe.Dispose();

    internal async Task ConnectAsync(Action check, CancellationToken token)
    {
        await pipe.LoginAsync(check, token);
        await InitializeAsync(check, token);
        await NewSessionAsync(check, token);
        pipe.KeepSignIn();
    }

    private async Task InitializeAsync(Action check, CancellationToken token)
    {
        var server = await Request("initialize", new()
        {
            ["protocolVersion"] = 1, ["clientCapabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "StatsDirect", ["version"] = System.Windows.Forms.Application.ProductVersion }
        }, check, token);
        if (server.I("protocolVersion") != 1 || !server.A("authMethods").Any(a => a.S("id") == "oauth-personal"))
            throw new GeminiConnectionException(NotSupported);
        // No one version is required, as Google updates its program often. One older than the oldest that was tried is refused.
        if (ReadVersion(server["agentInfo"].S("version")) is Version found && found < OldestAntigravity)
            throw new GeminiConnectionException(TooOld);
        restart = false;
    }

    /// <summary>The numbers at the start of a version text such as 1.7.0 or 2.0.0-beta.3; null when there are none.</summary>
    internal static Version ReadVersion(string text)
    {
        var match = System.Text.RegularExpressions.Regex.Match(text ?? "", @"^\s*v?(\d{1,9}(?:\.\d{1,9}){1,3})");
        return match.Success && Version.TryParse(match.Groups[1].Value, out var version) ? version : null;
    }

    private async Task NewSessionAsync(Action check, CancellationToken token)
    {
        var opened = await Request("session/new", new() { ["cwd"] = pipe.Workspace, ["mcpServers"] = new JsonArray() }, check, token);
        session = opened.S("sessionId");
        if (string.IsNullOrWhiteSpace(session) || !sessions.Add(session)) throw new GeminiConnectionException("Antigravity did not start a fresh chat. Reconnect before sending.");
        levelAsked = false;
        ReadOptions(opened);
        var model = opened.A("configOptions").FirstOrDefault(o => o.S("id") == "model");
        var candidates = model == null ? opened["models"].A("availableModels") : Choices(model);
        var offered = candidates.Select(item => (Id: item.S(model == null ? "modelId" : "value"), Name: item.S("name")))
            .Where(item => item.Id.Length > 0 && item.Id.Length < 180 && (ModelId == null || item.Id == ModelId) &&
                (item.Name == "Gemini Helium" || item.Name == "Gemini Helium (Medium)" || item.Name == "Gemini Helium (Low)"))
            .OrderBy(item => item.Name == "Gemini Helium (Low)").FirstOrDefault();
        if (offered.Id == null)
            throw new GeminiConnectionException("Gemini Helium is unavailable for this connection. No alternative model was used.");
        ModelId = offered.Id;
        ModelName = offered.Name;
        if (model == null)
        {
            await Request("session/set_model", new() { ["sessionId"] = session, ["modelId"] = ModelId }, check, token);
            sessionModel = ModelId;
            return;
        }
        await SetModelAsync(check, token);
        await SetLevelAsync(check, token);
    }

    private Task<JsonObject> SetOption(string option, string value, Action check, CancellationToken token) => Request("session/set_config_option",
        new() { ["sessionId"] = session, ["configId"] = option, ["value"] = value }, check, token);

    private async Task SetModelAsync(Action check, CancellationToken token)
    {
        sessionModel = null;
        ReadOptions(await SetOption("model", ModelId, check, token));
        if (sessionModel != ModelId) throw new GeminiConnectionException("Antigravity did not confirm Gemini Helium.");
    }

    // The level is an option of each chat, and a new chat has Google's own. Nothing is asked for unless the user chose another: each level
    // has a capacity of its own at Google, and on 25 December 2026 three of the first four questions at Medium were turned away while High
    // and Low answered.
    // A program that does not offer the choice, or refuses it, answers at its own level: the question is asked all the same.
    private async Task SetLevelAsync(Action check, CancellationToken token)
    {
        // The chat that is open already may have the level of an earlier choice.
        string wanted = Level ?? ownLevel;
        if (string.IsNullOrEmpty(wanted) || wanted == level) return;
        levelAsked = true;
        try { ReadOptions(await SetOption(levelOption, wanted, check, token)); }
        catch (GeminiTurnException) when (!waiting) { }
        if (level != wanted) refusedLevel = wanted;
        // A level may be a variant of the same model. It must not bring another model.
        if (sessionModel == ModelId || sessionModelName == "Gemini Helium"
            || sessionModelName.StartsWith("Gemini Helium (", StringComparison.Ordinal) && sessionModelName.EndsWith(')')) return;
        refusedLevel = wanted;
        await SetModelAsync(check, token);
    }

    // The complete list of options comes back with every change. The choices of an option can be in groups.
    private void ReadOptions(JsonNode reported)
    {
        var options = reported.A("configOptions");
        if (options.FirstOrDefault(o => o.S("id") == "model") is { } model)
        {
            sessionModel = model.S("currentValue");
            sessionModelName = Choices(model).FirstOrDefault(item => item.S("value") == sessionModel).S("name");
        }
        var levels = options.FirstOrDefault(o => o.S("category") == "thought_level") ?? options.FirstOrDefault(o => o.S("id") == "thought_level");
        levelOption = levels.S("id");
        level = levels.S("currentValue");
        if (!levelAsked) ownLevel = level;
        var offered = levels.S("type") is not ("" or "select") || levelOption.Length is 0 or > 100 ? [] : Choices(levels)
            .Where(item => item.S("value").Length is > 0 and < 100 && !item.S("value").Any(char.IsControl))
            .Select(item => new AIReasoningEffort(item.S("value"), AIAccount.Line(item.S("name")) ?? item.S("value"), AIAccount.Line(item.S("description"), 400)))
            .DistinctBy(item => item.Id).Take(12).ToArray();
        offered = AIReasoningEffort.ForGemini(offered, ownLevel);
        // The same list stays the same object, so that an open list of the levels stays usable.
        if (!offered.SequenceEqual(Levels)) Levels = offered;
    }

    private static IEnumerable<JsonNode> Choices(JsonNode option) =>
        option.A("options").SelectMany(item => item is JsonObject group && group["options"] is JsonArray inner ? inner.AsEnumerable() : [item]);

    internal async Task<string> AskAsync(string question, Action check, Action sent, Action<string> progress, CancellationToken token,
        Action thinking = null, Action quiet = null)
    {
        try
        {
            // A stopped worker is replaced only on the next explicit Send. No retries or replays.
            if (restart) await InitializeAsync(check, token);
            if (session == null) await NewSessionAsync(check, token);
            // The first chat was opened with the connection. The user may have chosen another level since.
            else await SetLevelAsync(check, token);
            return await PromptAsync(question, check, sent, progress, token, thinking, quiet);
        }
        finally
        {
            session = null;
            if (waiting)
            {
                // The pipe may still contain fragments or a permission request. Destroy the
                // worker immediately, without removing the private Google sign-in profile.
                waiting = false;
                restart = true;
                pipe.StopAgent();
            }
        }
    }

    private async Task<string> PromptAsync(string question, Action check, Action sent, Action<string> progress, CancellationToken token,
        Action thinking, Action quiet)
    {
        var answer = new StringBuilder();
        bool begun = false;
        // The overall deadline still applies. Reply text resets the inactivity limit, and so do Gemini's thoughts and
        // plan for this chat: a model that says it is still thinking has not stopped responding. A question that needs
        // more than the limit of thinking before its first word would otherwise fail every time it is asked.
        // Before the first of these signs the limit is longer. When Google's servers have no capacity for the level, its
        // program tries again by itself, after some 10 seconds and then after a minute more, and says nothing here.
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
        idle.CancelAfter(startTimeout);
        using var silence = CancellationTokenSource.CreateLinkedTokenSource(idle.Token);
        void Sign()
        {
            begun = true;
            silence.Cancel();
            idle.CancelAfter(idleTimeout);
        }
        _ = AfterAsync(quietAfter, quiet, silence.Token);
        JsonObject result;
        try
        {
            result = await Request("session/prompt", new()
            {
                ["sessionId"] = session,
                ["prompt"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = question })
            }, check, idle.Token, sent, chunk =>
            {
                if (answer.Length + chunk.Length > 100000) throw new InvalidOperationException(Incomplete);
                if (!string.IsNullOrWhiteSpace(chunk)) Sign();
                answer.Append(chunk);
                progress(answer.ToString());
            }, () => { Sign(); if (answer.Length == 0) thinking?.Invoke(); });
        }
        catch (OperationCanceledException) when (idle.IsCancellationRequested && !token.IsCancellationRequested)
        {
            throw new GeminiTurnException(begun || answer.Length > 0 ? "Gemini stopped responding. Your question is ready to try again."
                : Levels.Length == 0 ? NotBegun : NotBegun + OtherLevel);
        }
        finally { silence.Cancel(); }
        if (result.S("stopReason") != "end_turn" || string.IsNullOrWhiteSpace(answer.ToString()))
            throw new GeminiTurnException(Incomplete);
        return answer.ToString();
    }

    private static async Task AfterAsync(TimeSpan time, Action action, CancellationToken token)
    {
        try { await Task.Delay(time, token); }
        catch (OperationCanceledException) { return; }
        // The first sign can come between the end of the delay and this line.
        if (!token.IsCancellationRequested) action?.Invoke();
    }

    // A redirected Windows pipe can stay in a native read until the worker exits. Stop waiting
    // independently of the I/O operation so AskAsync can retire that worker and unblock the pipe.
    private static async Task WaitForPipeAsync(Task operation, CancellationToken token)
    {
        try { await operation.WaitAsync(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _ = operation.ContinueWith(t => { _ = t.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            throw;
        }
    }

    private async Task<JsonObject> Request(string method, JsonObject parameters, Action check, CancellationToken token,
        Action sent = null, Action<string> append = null, Action alive = null)
    {
        var id = ++sequence;
        var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters };
        string json = request.ToJsonString();
        check();
        waiting = true;
        await WaitForPipeAsync(pipe.WriteAsync(json, token), token);
        sent?.Invoke();
        for (int i = 0; i < 10000; i++)
        {
            token.ThrowIfCancellationRequested();
            var read = pipe.ReadAsync(token);
            await WaitForPipeAsync(read, token);
            string raw = await read;
            token.ThrowIfCancellationRequested();
            check();
            if (raw == null || JsonNode.Parse(raw) is not JsonObject frame || frame.S("jsonrpc") != "2.0")
                throw new IOException(Incomplete);
            if (frame.S("method").Length != 0)
            {
                // Deny every inbound RPC, including permission, filesystem and terminal requests.
                // Closing on tool activity also catches tools the agent did not ask us to approve.
                if (frame.ContainsKey("id")) throw new GeminiTurnException(ToolBlocked);
                if (frame.S("method") != "session/update")
                    throw new GeminiTurnException("Antigravity sent an unexpected notification. StatsDirect stopped this reply. You can try again.");
                var p = frame["params"];
                var update = p?["update"];
                string kind = update.S("sessionUpdate");
                // A plan is display-only ACP metadata. Never treat it as an instruction or a tool.
                if (kind is "tool_call" or "tool_call_update") throw new GeminiTurnException(ToolBlocked);
                if (kind == "agent_message_chunk")
                {
                    if (append == null || p.S("sessionId") != session)
                        throw new GeminiConnectionException("Gemini returned a reply for a different chat. Reconnect to continue.");
                    if (update["content"].S("type") != "text") throw new GeminiTurnException(Incomplete);
                    append(update["content"].S("text"));
                }
                else if (kind == "config_option_update" && append != null)
                {
                    // Late metadata from a completed session cannot change the current model.
                    // Never make this exception for messages, tool activity or permission requests.
                    string source = p.S("sessionId");
                    if (source != session && sessions.Contains(source)) continue;
                    if (update.A("configOptions").Any(o => o.S("id") == "model" && o.S("currentValue") != sessionModel))
                        throw new GeminiConnectionException("The Gemini model changed. Reconnect to continue.");
                }
                // Thoughts and a plan for the chat in hand say only that Gemini is still working.
                else if (kind is ("agent_thought_chunk" or "plan") && p.S("sessionId") == session) alive?.Invoke();
                // No other stream data is shown or sent back, including thoughts and metadata.
                continue;
            }
            if (frame.I("id") != id) throw new IOException(Incomplete);
            if (frame["error"] is JsonObject error)
            {
                waiting = false;
                string message = error.S("message");
                if (error.I("code") == 429 || message.Contains("quota", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("RESOURCE_EXHAUSTED", StringComparison.OrdinalIgnoreCase))
                    throw new GeminiTurnException(Limit);
                if (error.I("code") is -32000 or 401)
                    throw new GeminiConnectionException(SignInExpired);
                throw new GeminiTurnException(Incomplete);
            }
            if (frame["result"] is JsonObject response) { waiting = false; return response; }
            if (frame.ContainsKey("result") && method == "session/set_model") { waiting = false; return new(); }
            throw new IOException(Incomplete);
        }
        throw new InvalidOperationException(Incomplete);
    }
}

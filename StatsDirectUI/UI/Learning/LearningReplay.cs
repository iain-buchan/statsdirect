using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace StatsDirect.UI.Learning;

internal sealed partial class LearningService
{
    // Local-only, compatible with the Mac portfolio's replay metadata. Never sent
    // to the web page, tutor conversation or assessment export.
    private JsonObject rContexts = new();
    private string replayPortfolioId;
    private JsonObject closedSnapshot;

    private void LoadRContexts(JsonNode state)
    {
        var contexts = state?["rContexts"];
        if (contexts != null && (contexts is not JsonObject rows || rows.Any(p => p.Value is not JsonObject row ||
            new[] { "userMessageID", "rSource", "rData" }.Any(key => row[key] is not JsonValue v || !v.TryGetValue<string>(out _)))))
            throw new InvalidDataException("The saved R context is incompatible. The learning record has not been overwritten.");
        rContexts = contexts?.DeepClone() as JsonObject ?? new();
        replayPortfolioId = state.S("id");
    }

    private void RememberRContext(string id, string userMessageId, QuestionContext context)
    {
        if (State == null || !State.A("conversation").Any(c => c.S("id") == userMessageId && c.S("role") == "user")) return;
        rContexts[id] = new JsonObject { ["userMessageID"] = userMessageId, ["rSource"] = context.RSource, ["rData"] = context.RData };
        SaveCurrent();
    }

    internal const string ReplyStillArriving = "This reply is still arriving. Wait until it is complete, then open its code in R.";
    internal string LearningRScript(string messageId, string lessonId, int blockIndex, string shown = null, IReadOnlyList<string> before = null)
    {
        var lesson = State.A("conversation").Where(c => c.S("lessonId") == lessonId ||
            c["lessonId"] == null && lessonId == "epidemiology").ToArray();
        int end = Array.FindIndex(lesson, row => row.S("id") == messageId);
        // A reply that is still arriving is not in the record yet, and its code may be unfinished.
        if (end < 0) throw new InvalidOperationException(question != null ? ReplyStillArriving : WebReports.CompletedCodeBlocks.Unmatched);
        // Local review can open any older block. Only the immediately preceding turns for
        // that recipient can supply source, data or code, including after a portfolio reload.
        int start = end;
        while (start > 0 && lesson[start - 1].S("recipient") == lesson[end].S("recipient")) start--;
        var messages = new JsonArray();
        for (int i = Math.Max(0, start); i <= end; i++)
        {
            var row = lesson[i];
            string id = row.S("id");
            var source = rContexts.FirstOrDefault(p => p.Value.S("userMessageID") == id).Value;
            messages.Add(new JsonObject { ["id"] = id, ["role"] = row.S("role"), ["text"] = row.S("text"), ["rSource"] = source.S("rSource"), ["rData"] = rContexts[id].S("rData") });
        }
        int index = messages.Count - 1;
        // The page sends the clicked block's text as it shows it and, from learning-v1.1.13, the code it shows in the message's R
        // blocks before it.  The program opens its own block by the rule it shares with the Script AI conversation: the block at
        // the position, only when it shows that text and the R blocks before it show that code, so that the script holds the code
        // the page showed.  When there is none it says so instead of opening another block.  An empty block's text is matched like
        // any other; only a call with no text (a page older than learning-v1.1.6, or the program's own checks) goes by position.
        if (shown != null && index >= 0)
        {
            blockIndex = WebReports.CompletedCodeBlocks.Find(WebReports.CompletedCodeBlocks.ReadBlocks(messages[index].S("text")), blockIndex, shown, before: before);
            if (blockIndex < 0) throw new InvalidOperationException(WebReports.CompletedCodeBlocks.Unmatched);
        }
        return ConversationRScript.Build(messages, index, blockIndex);
    }

    internal void LearningClosed(LearningView view)
    {
        if (view != View) return;
        CancelQuestion();
        var pending = view.ReplyEvent;
        if (State == null || pending == null) return;
        var value = pending["value"];
        string id = value.S("id");
        bool complete = pending.S("action") == "reply";
        string text = complete ? value.S("text") : pending.S("partial");
        if (text.Length == 0 || State.A("conversation").Any(c => c.S("id") == id)) return;
        var saved = (JsonObject)State.DeepClone();
        var entry = new JsonObject { ["id"] = id, ["at"] = DateTimeOffset.UtcNow.ToString("O"), ["role"] = "assistant",
            ["text"] = text + (complete ? "" : WebReports.CompletedCodeBlocks.ClosingFence(text) + "\n\n[Reply stopped before completion.]"), ["source"] = "StatsDirect AI tutor", ["lessonId"] = pending.S("lessonId") };
        foreach (string key in new[] { "model", "responseID", "promptVersion", "courseSources", "workspaceSources", "recipient" })
            if (value?[key] != null) entry[key] = value[key].DeepClone();
        saved.A("conversation").Add(entry);
        try { SaveState(saved); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { State = saved; closedSnapshot = saved; } // Keep received text available for reopening even if disk writes fail.
    }
}

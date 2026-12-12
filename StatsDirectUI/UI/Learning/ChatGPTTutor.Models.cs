using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI.Learning;

/// <summary>A null id means follow ChatGPT's default, even when the model named by that default changes.</summary>
internal sealed record AIModelChoice(string Id, string Name, string Description = null, string Model = null)
{
    internal const string Default = "ChatGPT's default";
    internal static AIModelChoice FollowDefault(string label = Default) =>
        new(null, label, "The model ChatGPT uses for this account unless you choose another.");
    public override string ToString() => Name;
    internal static string Withdrawn(string name) =>
        $"ChatGPT no longer offers {name}. StatsDirect has gone back to ChatGPT's default.";
}

internal sealed partial class ChatGPTTutor
{
    // Replaced, never reused, when the recipient changes. Late responses from the old account are discarded.
    private sealed class AccountOptions(string recipient)
    {
        internal readonly string Recipient = recipient;
        internal readonly AIAllowance Allowance = new();
        internal readonly CancellationTokenSource Reads = new();
        internal AIModelChoice[] Catalog;
        internal Task Loading;
        internal bool Reading;
        internal int AllowanceRead;
    }
    private AccountOptions options;
    private AIAccount account;
    private readonly HashSet<(string Recipient, bool Primary, long? Reset)> shownWarnings = [];
    internal event Action OptionsChanged;
    internal AIModelChoice Choice { get; private set; }
    internal string ModelNotice { get; private set; }
    internal bool LoadingModels => options?.Reading == true;
    internal string AllowanceText => options?.Allowance.Display ?? "";

    internal IReadOnlyList<AIModelChoice> Models => options?.Catalog ??
        (Choice == null ? [AIModelChoice.FollowDefault()] : [AIModelChoice.FollowDefault(), Choice]);

    internal void ChooseModel(AIModelChoice item)
    {
        if (State != AIConnectionState.Connected || !Models.Contains(item)) return;
        SetChoice(item.Id == null ? null : item);
        ModelNotice = null;
        OptionsChanged?.Invoke();
    }

    private void SetChoice(AIModelChoice choice)
    {
        Choice = choice;
        store.SaveModel(AIConnectionText.ProviderId, choice);
    }

    internal string TakeAllowanceWarning(string recipient) =>
        options?.Recipient == recipient && State == AIConnectionState.Connected
            ? options.Allowance.TakeWarning(recipient, shownWarnings) : null;

    /// <summary>Called once when AI Options opens or its account changes. No timer, and no questions sent.</summary>
    internal async Task ReadOptionsAsync()
    {
        if (options is not { } current || State != AIConnectionState.Connected || signingOut || current.Reads.IsCancellationRequested) return;
        if (current.Loading is not { IsCompleted: false }) current.Loading = LoadModelsAsync(current);
        await Task.WhenAll(current.Loading, ReadAllowanceAsync(current));
    }

    private async Task LoadModelsAsync(AccountOptions current)
    {
        var items = new List<AIModelChoice>();
        var cursors = new HashSet<string>();
        var seen = new HashSet<string>();
        AIModelChoice standard = null;
        // Do not present the last successful list as a new one if a page fails.
        current.Catalog = null;
        if (Choice != null) Choice = new(Choice.Id, Choice.Name);
        current.Reading = true;
        OptionsChanged?.Invoke();
        try
        {
            string cursor = "";
            do
            {
                var args = new JsonObject();
                if (cursor.Length > 0) args["cursor"] = cursor;
                var page = await RequestAsync("model/list", args, timeout: 10, recipient: current.Recipient, cancellation: current.Reads.Token);
                if (current != options || current.Reads.IsCancellationRequested || Disabled) return;
                if (page is not JsonObject result || result["data"] is not JsonArray rows) return;
                foreach (var row in rows)
                {
                    if (row.B("hidden")) continue;
                    string id = row.S("id");
                    string model = row.S("model");
                    if (id == "gpt-reserve" || model == "gpt-reserve") continue;
                    if (string.IsNullOrWhiteSpace(id) || id.Length > 256 || id.Any(char.IsControl)
                        || model.Length > 256 || model.Any(char.IsControl)) return;
                    if (!seen.Add(id)) continue;
                    var item = new AIModelChoice(id, AIAccount.Line(row.S("displayName")) ?? id, AIAccount.Line(row.S("description"), 2048),
                        string.IsNullOrWhiteSpace(model) ? id : model);
                    items.Add(item);
                    if (row.B("isDefault")) standard ??= item;
                }
                cursor = result.S("nextCursor");
                if ((result["nextCursor"] != null && result["nextCursor"].GetValueKind() != System.Text.Json.JsonValueKind.String)
                    || !cursors.Add(cursor) || cursors.Count > 100) return;
            } while (cursor.Length != 0);

            string first = AIModelChoice.Default + (standard == null ? "" : " (" + standard.Name + ")");
            current.Catalog = [AIModelChoice.FollowDefault(first), .. items];
            if (Choice != null)
            {
                var match = items.FirstOrDefault(model => model.Id == Choice.Id);
                if (match == null) ModelNotice = AIModelChoice.Withdrawn(Choice.Name);
                if (match?.Name != Choice.Name) SetChoice(match);
                else Choice = match;
            }
        }
        catch (OperationCanceledException) when (current.Reads.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            // A failed or partial list proves nothing about the saved choice.
        }
        finally
        {
            current.Reading = false;
            if (options == current) OptionsChanged?.Invoke();
        }
    }

    private async Task<bool> ReadAllowanceAsync(AccountOptions current)
    {
        int read = ++current.AllowanceRead;
        try
        {
            bool valid = false;
            await RequestAsync("account/rateLimits/read", timeout: 8, recipient: current.Recipient, cancellation: current.Reads.Token, received: result =>
            {
                if (options != current || current.Reads.IsCancellationRequested || read != current.AllowanceRead ||
                    result is not JsonObject envelope || envelope["rateLimits"] is not JsonObject) return;
                current.Allowance.Read(result, update: false);
                valid = true;
            });
            if (!valid || options != current || current.Reads.IsCancellationRequested || Disabled || read != current.AllowanceRead) return false;
            OptionsChanged?.Invoke();
            return true;
        }
        catch (OperationCanceledException) when (current.Reads.IsCancellationRequested) { return false; }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { return false; }
    }

    private void UpdateAllowance(JsonNode parameters)
    {
        if (options == null || options.Reads.IsCancellationRequested || checking != null || Disabled) return;
        options.Allowance.Read(parameters, update: true);
        OptionsChanged?.Invoke();
    }

    internal sealed class ModelFailure(string message, bool mentionRestoredQuestion = true) : IOException(message)
    {
        internal bool MentionRestoredQuestion => mentionRestoredQuestion;
    }
    internal const string BusyMessage = "ChatGPT is busy. Try again in a moment.";

    // Run outside the component reader. In particular, the reader must be free to receive the new allowance.
    private async Task<ModelFailure> ExplainFailureAsync(string kind, AIModelChoice requested, AccountOptions current)
    {
        if (options != current || current == null) throw new AIRecipientChangedException();
        if (kind == "usageLimitExceeded")
        {
            bool refreshed = await ReadAllowanceAsync(current);
            if (options != current) throw new AIRecipientChangedException();
            return new(refreshed ? current.Allowance.ExhaustedMessage : AIAllowance.Exhausted);
        }
        if (kind == "modelNotFound")
        {
            string name = requested.Name;
            if (Choice?.Id != requested.Id) return new($"ChatGPT no longer offers {name}. Choose Send again.", mentionRestoredQuestion: false);
            ModelNotice = AIModelChoice.Withdrawn(name);
            SetChoice(null);
            current.Catalog = null;
            current.Loading = null;
            OptionsChanged?.Invoke();
            return new(ModelNotice + " Choose Send again.", mentionRestoredQuestion: false);
        }
        return new(BusyMessage);
    }
}

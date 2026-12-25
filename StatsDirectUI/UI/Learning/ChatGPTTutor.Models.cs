using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI.Learning;

/// <summary>The first option follows the model's recommendation. All explicit values come from model/list.</summary>
internal sealed record AIReasoningEffort(string Id, string Name, string Description)
{
    internal static IReadOnlyList<AIReasoningEffort> Read(JsonNode model)
    {
        var choices = new List<AIReasoningEffort>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in model.A("supportedReasoningEfforts"))
        {
            string id = entry.S("reasoningEffort");
            // The component maps Ultra to a model-dependent effort plus automatic delegation, which
            // StatsDirect disables. Persistent maps to disabled. Neither is a distinct reasoning level here.
            if (id.Equals("ultra", StringComparison.OrdinalIgnoreCase) || id.Equals("persistent", StringComparison.OrdinalIgnoreCase)) continue;
            if (id.Length is 0 or > 64 || !char.IsAsciiLetter(id[0]) ||
                id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')) || !seen.Add(id)) continue;
            string name = id == "xhigh" ? "Extra high" : char.ToUpperInvariant(id[0]) + id[1..].Replace('_', ' ').Replace('-', ' ');
            choices.Add(new(id, name, AIAccount.Line(entry.S("description"), 512)));
        }
        if (choices.Count < 2) return [];
        var recommended = choices.FirstOrDefault(item => item.Id == model.S("defaultReasoningEffort"));
        choices.Insert(0, new(null, recommended == null ? "Model default" : $"Model default ({recommended.Name})",
            "Use the level recommended by the model, even if it changes."));
        return choices;
    }

    // Claude's list says which levels a model accepts, not which is its default, so the first choice names none.
    private static readonly AIReasoningEffort[] ClaudeLevels =
    [
        new("low", "Low", "The quickest and least costly answers, with the least thinking."),
        new("medium", "Medium", "A balance of speed, cost and depth."),
        new("high", "High", "More thinking, for complex questions."),
        new("xhigh", "Extra high", "Longer thinking for the hardest questions. Slower, and uses more API credit."),
        new("max", "Max", "As much thinking as the response limit allows. The slowest, and uses the most API credit.")
    ];

    internal static IReadOnlyList<AIReasoningEffort> ForClaude(IReadOnlyList<string> levels)
    {
        // New items for every list, so that a menu kept from another model or key is recognised as stale.
        var choices = ClaudeLevels.Where(choice => levels?.Contains(choice.Id) == true).Select(choice => choice with { }).ToList();
        if (choices.Count < 2) return [];
        choices.Insert(0, new(null, "Model default", "Use the level Claude sets for this model, even if it changes."));
        return choices;
    }

    // Google's program says which level a new chat has.
    internal static AIReasoningEffort[] ForGemini(AIReasoningEffort[] levels, string own)
    {
        if (levels.Length < 2) return [];
        string name = levels.FirstOrDefault(level => level.Id == own)?.Name;
        return [new(null, name == null ? "Model default" : $"Model default ({name})", "Use the level Google sets for this model, even if it changes."), .. levels];
    }
}

internal sealed record AIEffortPreference(string Recipient, string ModelId, string Level);

/// <summary>A null id means follow ChatGPT's default, even when the model named by that default changes.</summary>
internal sealed record AIModelChoice(string Id, string Name, string Description = null, string Model = null)
{
    internal IReadOnlyList<AIReasoningEffort> Efforts { get; init; } = [];
    // Claude only: the model's own largest response limit, when its list gives one.
    internal int? MaxTokens { get; init; }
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
        internal AIModelChoice Standard;
        internal AIEffortPreference Preference;
        internal Task Loading, Refresh;
        internal bool Reading, ReadingAllowance, AllowanceAvailable;
        internal int AllowanceRead;
    }
    private AccountOptions options;
    private AIAccount account;
    private readonly HashSet<(string Recipient, bool Primary, long? Reset)> shownWarnings = [];
    internal event Action OptionsChanged;
    internal AIModelChoice Choice { get; private set; }
    internal string ModelNotice { get; private set; }
    internal bool LoadingModels => options?.Reading == true;
    internal bool LoadingAllowance => options?.ReadingAllowance == true;
    internal string AllowanceText => options is { AllowanceAvailable: true } current ? current.Allowance.Display : "";

    internal IReadOnlyList<AIModelChoice> Models => IsClaude ? claudeModels : options?.Catalog ??
        (Choice == null ? [AIModelChoice.FollowDefault()] : [AIModelChoice.FollowDefault(), Choice]);

    // Following the default model must never pin it. Resolve which row it represents only from a complete list.
    private AIModelChoice EffortModel => State == AIConnectionState.Connected && options?.Catalog != null
        ? Choice ?? options.Standard : null;
    // A Claude level belongs to the chosen model and its verified key. Every Claude model is a concrete choice.
    // Gemini's levels are those that Google's program offers for its one model.
    internal IReadOnlyList<AIReasoningEffort> Efforts => IsClaude
        ? (State == AIConnectionState.Connected ? Choice?.Efforts : null) ?? []
        : IsGemini ? (State == AIConnectionState.Connected ? gemini?.Levels : null) ?? []
        : EffortModel?.Efforts ?? [];
    internal AIReasoningEffort SelectedEffort => Efforts.FirstOrDefault(item => item.Id == (IsClaude ? claudeEffort : IsGemini ? gemini.Level : options.Preference?.Level));
    private const string EffortNotSaved = "This reasoning effort could not be saved. It applies to this session only.";

    internal void ChooseEffort(AIReasoningEffort item)
    {
        // A menu may still belong to a previous account or catalogue, even if the labels are identical.
        if (signingOut || !Efforts.Any(current => ReferenceEquals(current, item))) return;
        if (IsClaude)
        {
            ChooseClaudeEffort(item);
            return;
        }
        if (IsGemini)
        {
            ChooseGeminiLevel(item);
            return;
        }
        options.Preference = item.Id == null ? null : new(options.Recipient, EffortModel.Id, item.Id);
        store.SaveOptions(AIConnectionText.ProviderId, Choice, options.Preference);
        OptionsChanged?.Invoke();
    }

    internal void ChooseModel(AIModelChoice item)
    {
        if (IsGemini || IsCopilot || State != AIConnectionState.Connected || !Models.Contains(item)) return;
        if (IsClaude)
        {
            if (claudeModels.Any(model => ReferenceEquals(model, item))) ChooseClaudeModel(item);
            return;
        }
        SetChoice(item.Id == null ? null : item);
        ModelNotice = null;
        OptionsChanged?.Invoke();
    }

    private void SetChoice(AIModelChoice choice)
    {
        if (Choice?.Id != choice?.Id) options.Preference = null;
        Choice = choice;
        store.SaveOptions(AIConnectionText.ProviderId, choice, options.Preference);
    }

    internal string TakeAllowanceWarning(string recipient) =>
        options?.Recipient == recipient && State == AIConnectionState.Connected
            ? options.Allowance.TakeWarning(recipient, shownWarnings) : null;

    /// <summary>Called once when AI Options opens or its account changes. No timer, and no questions sent.</summary>
    internal Task ReadOptionsAsync()
    {
        if (options is not { } current || State != AIConnectionState.Connected || signingOut || current.Reads.IsCancellationRequested)
            return Task.CompletedTask;
        // Reopening the dialog while either read is pending joins that refresh for this account.
        if (current.Refresh is { IsCompleted: false }) return current.Refresh;
        // The model read raises OptionsChanged synchronously. Retire the previous percentage before it does.
        current.ReadingAllowance = true;
        if (current.Loading is not { IsCompleted: false }) current.Loading = LoadModelsAsync(current);
        return current.Refresh = Task.WhenAll(current.Loading, ReadAllowanceAsync(current));
    }

    private async Task LoadModelsAsync(AccountOptions current)
    {
        var items = new List<AIModelChoice>();
        var cursors = new HashSet<string>();
        var seen = new HashSet<string>();
        AIModelChoice standard = null;
        // Do not present the last successful list as a new one if a page fails.
        current.Catalog = null;
        current.Standard = null;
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
                        string.IsNullOrWhiteSpace(model) ? id : model) { Efforts = AIReasoningEffort.Read(row) };
                    items.Add(item);
                    if (row.B("isDefault")) standard ??= item;
                }
                cursor = result.S("nextCursor");
                if ((result["nextCursor"] != null && result["nextCursor"].GetValueKind() != System.Text.Json.JsonValueKind.String)
                    || !cursors.Add(cursor) || cursors.Count > 100) return;
            } while (cursor.Length != 0);

            string first = AIModelChoice.Default + (standard == null ? "" : " (" + standard.Name + ")");
            current.Standard = standard;
            current.Catalog = [AIModelChoice.FollowDefault(first), .. items];
            if (Choice != null)
            {
                var match = items.FirstOrDefault(model => model.Id == Choice.Id);
                if (match == null) ModelNotice = AIModelChoice.Withdrawn(Choice.Name);
                if (match?.Name != Choice.Name) SetChoice(match);
                else Choice = match;
            }
            // Failure to read the list suspends the preference. A complete list can retire it.
            if (current.Preference is { } saved && (saved.ModelId != EffortModel?.Id || SelectedEffort == null))
            {
                current.Preference = null;
                store.SaveOptions(AIConnectionText.ProviderId, Choice, null);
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
        current.ReadingAllowance = true;
        // Never present an old percentage as a fresh reading. Keep the snapshot for sparse notifications.
        current.AllowanceAvailable = false;
        OptionsChanged?.Invoke();
        try
        {
            bool valid = false;
            await RequestAsync("account/rateLimits/read", timeout: 8, recipient: current.Recipient, cancellation: current.Reads.Token, received: result =>
            {
                if (options != current || current.Reads.IsCancellationRequested || read != current.AllowanceRead) return;
                if (current.Allowance.Read(result, update: false)) valid = current.AllowanceAvailable = true;
            });
            return valid && options == current && !current.Reads.IsCancellationRequested && !Disabled && read == current.AllowanceRead;
        }
        catch (OperationCanceledException) when (current.Reads.IsCancellationRequested) { return false; }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { return false; }
        finally
        {
            if (options == current && read == current.AllowanceRead)
            {
                current.ReadingAllowance = false;
                OptionsChanged?.Invoke();
            }
        }
    }

    private void UpdateAllowance(JsonNode parameters)
    {
        if (options == null || options.Reads.IsCancellationRequested || checking != null || Disabled) return;
        if (!options.Allowance.Read(parameters, update: true)) return;
        options.AllowanceAvailable = true;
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

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StatsDirect.UI.Learning;

/// <summary>Only the main ChatGPT allowance. Neither a percentage nor a date grants permission to send.</summary>
internal sealed class AIAllowance
{
    private sealed record Window(decimal? Used, int? Minutes, long? Reset)
    {
        internal int Percent => (int)decimal.Floor(Used.Value);

        // A notification can change just one field. A full read starts with two empty windows.
        internal static Window Read(JsonObject snapshot, string key, Window previous)
        {
            if (!snapshot.TryGetPropertyValue(key, out var node)) return previous;
            if (node is not JsonObject values) return previous;

            decimal? Number(string field, decimal? prior)
            {
                if (!values.TryGetPropertyValue(field, out var value)) return prior;
                return value?.GetValueKind() == JsonValueKind.Number
                    && decimal.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                    ? number : null;
            }
            var used = Number("usedPercent", previous?.Used);
            var minutes = Number("windowDurationMins", previous?.Minutes);
            var reset = Number("resetsAt", previous?.Reset);
            return new(used.HasValue ? Math.Clamp(used.Value, 0, 100) : null,
                // The provider sends whole minutes. A fraction of one names no period.
                minutes is >= 1 and <= int.MaxValue ? (int)minutes : null,
                reset is > 0 and <= 253402300799L ? (long)reset : null);
        }

        private string Name => Minutes switch
        {
            null => "",
            < 1440 => Math.Max(1, Minutes.Value / 60) + "-hour: ",
            1440 => "Daily: ",
            10080 => "Weekly: ",
            >= 40320 and <= 44640 => "Monthly: ",
            _ => Math.Max(1, Math.Round(Minutes.Value / 1440d, MidpointRounding.AwayFromZero)) + "-day: "
        };
        private string When
        {
            get
            {
                if (Reset is not long seconds) return null;
                var time = DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime;
                var culture = CultureInfo.CurrentCulture;
                return time.ToString("dddd " + culture.DateTimeFormat.MonthDayPattern, culture) + " at " + time.ToString("t", culture);
            }
        }
        internal string Line => Name + Percent + "% used" + (When is string when ? ", resets on " + when : "");
        internal string ResetSentence => When is string when ? " ChatGPT reports that it resets on " + when + "." : "";
    }

    private Window primary, secondary;
    private string limitId = "codex";
    private IEnumerable<Window> Reported => new[] { primary, secondary }.Where(w => w?.Used != null);
    internal string Display => string.Join(Environment.NewLine, Reported.OrderBy(w => w.Minutes ?? int.MaxValue).Select(w => w.Line));

    internal bool Read(JsonNode result, bool update)
    {
        if (result is not JsonObject envelope || envelope["rateLimits"] is not JsonObject limits) return false;
        string id = limits.S("limitId");
        // Other buckets (for instance code review) also arrive on the notification stream.
        if (update && id.Length != 0 && id != limitId) return false;
        if (!update) limitId = id;
        primary = Window.Read(limits, "primary", update ? primary : null);
        secondary = Window.Read(limits, "secondary", update ? secondary : null);
        return true;
    }

    internal const string Exhausted = "You have used up your ChatGPT allowance.";
    internal string ExhaustedMessage => Exhausted + Reported.Where(w => w.Percent == 100)
        .OrderByDescending(w => w.Reset).FirstOrDefault()?.ResetSentence;

    // One ledger across all four assistants for this run. One account cannot consume another's warning.
    internal string TakeWarning(string recipient, HashSet<(string Recipient, bool Primary, long? Reset)> shown)
    {
        // If two windows become due together, describe one and retire both for this reset.
        Window window = null;
        foreach (var candidate in Reported)
        {
            if (candidate.Used is < 90 or >= 100) continue;
            if (!shown.Add((recipient, ReferenceEquals(candidate, primary), candidate.Reset))) continue;
            if (window == null || candidate.Used > window.Used ||
                candidate.Used == window.Used && Nullable.Compare(candidate.Reset, window.Reset) > 0)
                window = candidate;
        }
        if (window == null) return null;
        return $"You have used {window.Percent}% of your ChatGPT allowance." + window.ResetSentence
            + " A smaller model may use less of it: choose one in AI Options.";
    }
}

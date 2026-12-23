using RunRecord = StatsDirect.Templates.RunRecord;
using StatsDirect.UI;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace StatsDirect.R;

public static partial class RScriptWriter
{
    private static RScript WritePropensity(JsonElement record, string title, Func<FramePointer, FrameValues> read)
    {
        // Report content is untrusted. Only the installed recipe supplies code.
        // Recheck the schema and column hashes before using the saved row set.
        static RScript Refuse(string why) => new()
        {
            DataUnavailable = true, HasRecipe = true, Detail = why,
            Text = "# " + PropensityRecord.Title + "\n# " + why + "\nmessage(" + Quote(why) + ")\n"
        };
        try
        {
            var p = PropensityRecord.Parse(record.GetProperty("parameters"));
            var input = record.GetProperty("inputs").EnumerateArray().Single();
            var pointer = FramePointer.From(input);
            string[] letters = p.Inputs().ToArray();
            if (Text(input, "kind") != "frame" || pointer.Mode != PropensityRecord.Mode ||
                pointer.Columns.Count != letters.Length || (long)letters.Length * (p.rows[^1] - 1) > 500000 ||
                pointer.Columns.Where((c, i) => c.Column != PropensityRecord.Index(letters[i]) ||
                    c.FirstRow != 1 || c.LastRow != p.rows[^1] || !c.HasTitle ||
                    c.Sheet != pointer.Sheet || c.Hash?.Length != 16).Any())
                throw new InvalidDataException();

            FrameValues data = read?.Invoke(pointer);
            if (data == null || data.Unavailable != null || data.Columns.Count != letters.Length)
                return Refuse("Open the original workbook with its worksheet and rows visible, then choose Continue in R again.");
            for (int i = 0; i < letters.Length; ++i)
            {
                var col = data.Columns[i];
                if (col.Changed || col.Values == null || col.Values.Length != p.rows[^1] - 1 ||
                    RunRecord.Hash(col.Values) != pointer.Columns[i].Hash)
                    return Refuse("A worksheet column has changed since this analysis. Reload and review the design before continuing in R.");
            }

            // Use the same worksheet row indices in every vector, including
            // strata with missing values at different points in each column.
            object[] Select(int k, Func<object, object> convert) =>
                p.rows.Select(r => convert(data.Columns[k].Values[r - 2])).ToArray();
            static object Numeric(object v) => v is double x && double.IsFinite(x) ? x : throw new InvalidDataException();
            static string Category(object v)
            {
                string value = v switch
                {
                    string s => s.Trim().Trim('\uFEFF').Trim(),
                    double x when double.IsFinite(x) => NumericCategory(x),
                    _ => throw new InvalidDataException()
                };
                return value.Length > 0 && !value.Contains('\0') ? value : throw new InvalidDataException();
            }
            static string Logical(bool value) => value ? "TRUE" : "FALSE";
            // Keep long data vectors editable and below the console's line
            // buffer. Split only at literal boundaries, never inside a label.
            static string Wrapped(System.Collections.Generic.IEnumerable<string> literals)
            {
                var text = new StringBuilder("c(");
                int length = 0;
                foreach (string literal in literals)
                {
                    if (length > 0)
                    {
                        if (length + literal.Length > 85)
                        {
                            text.Append(",\n    ");
                            length = 0;
                        }
                        else { text.Append(", "); length += 2; }
                    }
                    text.Append(literal);
                    length += literal.Length;
                }
                return text.Append(')').ToString();
            }
            static string Values(object[] values) =>
                Wrapped(values.Select(v => v is string label ? Quote(label) : Number(v, true)));
            static string Indices(int[] indices, int offset) =>
                Wrapped(indices.Select(i => (i + offset).ToString(inv) + "L"));

            var s = new StringBuilder();
            s.Append("# ").Append(Plain(title)).Append(", from StatsDirect, ").Append(RunTime(record)).Append('\n');
            s.Append("# Workbook ").Append(Plain(pointer.File)).Append(", sheet ").Append(Plain(pointer.Sheet)).Append('\n');
            s.Append("# Worksheet rows retained after the complete-case review. The outcome is ");
            s.Append(p.includeEffect ? "included.\n" : "withheld for design review.\n");
            s.Append("# Treatment ").Append(Plain(pointer.Columns[0].Title)).Append(" coded 1 for ")
                .Append(Plain(p.treated)).Append(" and 0 for ").Append(Plain(p.control)).Append(".\n");
            if (p.includeEffect)
            {
                s.Append("# Outcome ").Append(Plain(pointer.Columns[^1].Title));
                if (p.binary) s.Append(" coded 1 for ").Append(Plain(p.@event)).Append(" and 0 otherwise");
                s.Append(".\n");
            }
            s.Append("target <- ").Append(Quote(p.target)).Append('\n');
            s.Append("includeEffect <- ").Append(Logical(p.includeEffect)).Append('\n');
            s.Append("binary <- ").Append(Logical(p.binary)).Append('\n');
            s.Append("interactionIndex <- ").Append(p.interaction == null ? "NULL" : Indices(p.interaction, 1)).Append('\n');
            static string MatchingOptions(PropensityRecord.Matching m) =>
                "list(order = " + Quote(m.order) + ", caliper = " +
                (m.caliper is double width ? Number(width, true) : "NULL") + ")";
            if (p.matching != null)
                s.Append("# Try order = \"data\" for worksheet order. A positive caliper is in SDs of logit scores.\n")
                    .Append("# Use caliper = NULL for no caliper and matching on probabilities.\n");
            s.Append("matching <- ").Append(p.matching == null ? "NULL" : MatchingOptions(p.matching)).Append('\n');
            s.Append("spec <- list(\n");
            for (int i = 0; i < p.vars.Length; ++i)
            {
                var t = p.vars[i];
                if (i > 0) s.Append(",\n");
                s.Append("  list(name = ").Append(Quote(t.name)).Append(", kind = ").Append(Quote(t.kind))
                    .Append(", levels = ").Append(t.levels == null ? "NULL" : Values(t.levels)).Append(')');
            }
            s.Append("\n)\n\nd <- data.frame(\n  row = ").Append(Indices(p.rows, 0));
            var treated = Select(0, v => Category(v) switch
            {
                string group when group == p.treated => 1d,
                string group when group == p.control => 0d,
                _ => throw new InvalidDataException()
            });
            if (p.matching != null && p.matching.pairs.Any(pair =>
                    (double)treated[pair[0]] != 1 || (double)treated[pair[1]] != 0))
                throw new InvalidDataException();
            s.Append(",\n  treated = ").Append(Values(treated));
            for (int i = 0; i < p.vars.Length; ++i)
            {
                var t = p.vars[i];
                object[] values = t.kind == "factor" ? Select(i + 1, v => Category(v)) : Select(i + 1, Numeric);
                if (t.kind == "factor" && !values.Cast<string>().Distinct().OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(t.levels))
                    throw new InvalidDataException();
                s.Append(",\n  x").Append((i + 1).ToString(inv)).Append(" = ").Append(Values(values));
            }
            if (p.includeEffect)
            {
                int k = letters.Length - 1;
                object[] outcome = p.binary ? Select(k, v => Category(v) == p.@event ? 1d : 0d) : Select(k, Numeric);
                s.Append(",\n  outcome = ").Append(Values(outcome));
            }
            s.Append(",\n  stringsAsFactors = FALSE\n)\n\n");
            if (p.matching is PropensityRecord.Matching match)
            {
                // Recompute matching in the script. Keep a reference to the
                // reviewed pairs, including decisions between tied scores.
                s.Append("# Reference pairs use row indices in d. The matched_pairs table gives worksheet rows.\n")
                    .Append("reportedMatch <- list(\n  options = ").Append(MatchingOptions(match))
                    .Append(",\n  kinds = ").Append(Values(p.vars.Select(t => t.kind).ToArray()))
                    .Append(",\n  interactionIndex = ").Append(p.interaction == null ? "NULL" : Indices(p.interaction, 1))
                    .Append(",\n  treated = ").Append(Indices(match.pairs.Select(z => z[0]).ToArray(), 1))
                    .Append(",\n  control = ").Append(Indices(match.pairs.Select(z => z[1]).ToArray(), 1))
                    .Append("\n)\n\n");
            }
            else s.Append("reportedMatch <- NULL\n");
            s.Append(RRecipes.Recipe("Propensity.analysis.R"));
            return new RScript { Text = s.ToString(), HasRecipe = true, Detail = p.matching == null ?
                "Propensity score weighting" : "Propensity score matching" };
        }
        catch (Exception)
        {
            return Refuse("The saved design could not be verified against the workbook. Rerun the analysis before continuing in R.");
        }
    }

    // Match the worksheet editor's String(number) convention for categories,
    // including the exponent threshold and the representation of signed zero.
    private static string NumericCategory(double x)
    {
        if (x == 0) return "0";
        if (x < 0) return "-" + NumericCategory(-x);
        string s = x.ToString("R", inv);
        int e = s.IndexOf('E');
        if (e < 0) return s;
        int power = int.Parse(s[(e + 1)..], NumberStyles.Integer, inv);
        if (power is < -6 or >= 21)
            return s[..e] + "e" + (power > 0 ? "+" : "") + power.ToString(inv);
        string digits = s[..e].Replace(".", "");
        int point = 1 + power;
        if (point <= 0) return "0." + new string('0', -point) + digits;
        return point >= digits.Length ? digits.PadRight(point, '0') : digits.Insert(point, ".");
    }
}

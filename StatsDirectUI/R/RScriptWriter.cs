using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using StatsDirect.Templates;

namespace StatsDirect.R
{
    /// <summary>A frame of a run as its record points to it: the workbook, the sheet and the columns the analysis read.</summary>
    public sealed class FramePointer
    {
        public string Name { get; set; }
        public string File { get; set; }
        public string Path { get; set; }
        public string Sheet { get; set; }
        public string Mode { get; set; }
        public bool SignedRanks { get; private set; }
        public bool OriginalMeasurements { get; private set; }
        internal bool IsSummary { get; private set; }
        public IList<ColumnPointer> Columns { get; } = new List<ColumnPointer>();

        public static FramePointer FromRun(JsonElement input, JsonElement record)
        {
            var pointer = From(input);
            string operation = RScriptWriter.Text(record, "operation");
            pointer.SignedRanks = operation == "Wilcoxon";
            pointer.IsSummary = !pointer.SignedRanks && RunRecord.UsesOriginalMeasurements(operation);
            pointer.OriginalMeasurements = record.TryGetProperty("originalMeasurements", out var original) &&
                original.ValueKind == JsonValueKind.True;
            return pointer;
        }

        public static FramePointer From(JsonElement input)
        {
            FramePointer pointer = new()
            {
                Name = RScriptWriter.Text(input, "name"),
                File = RScriptWriter.Text(input, "file") ?? "",
                Path = RScriptWriter.Text(input, "path") ?? "",
                Sheet = RScriptWriter.Text(input, "sheet") ?? "",
                Mode = RScriptWriter.Text(input, "mode") ?? "NumericReplaceMissing"
            };
            if (input.TryGetProperty("columns", out JsonElement columns) && columns.ValueKind == JsonValueKind.Array)
                foreach (JsonElement column in columns.EnumerateArray())
                {
                    ColumnPointer c = new()
                    {
                        Title = RScriptWriter.Text(column, "title") ?? "",
                        Sheet = RScriptWriter.Text(column, "sheet") ?? pointer.Sheet,
                        Column = column.TryGetProperty("column", out JsonElement n) && n.ValueKind == JsonValueKind.Number ? n.GetInt32() : 0,
                        HasTitle = column.TryGetProperty("hasTitle", out JsonElement h) && h.ValueKind == JsonValueKind.True,
                        SummaryDecimals = column.TryGetProperty("summaryDecimals", out var decimals) && decimals.ValueKind == JsonValueKind.True,
                        DecimalRows = column.TryGetProperty("decimalRows", out var rowsUsed)
                            ? rowsUsed.EnumerateArray().Select(row => row.GetInt32()).ToArray() : null,
                        Hash = RScriptWriter.Text(column, "hash")
                    };
                    if (column.TryGetProperty("rows", out JsonElement rows) && rows.ValueKind == JsonValueKind.Array && rows.GetArrayLength() == 2)
                    {
                        c.FirstRow = rows[0].GetInt32();
                        c.LastRow = rows[1].GetInt32();
                    }
                    pointer.Columns.Add(c);
                }
            return pointer;
        }
    }

    /// <summary>A column of a frame as the record points to it: 1-based column and rows of the selection as the user made it.</summary>
    public sealed class ColumnPointer
    {
        public string Title { get; set; }
        public string Sheet { get; set; }
        public int Column { get; set; }
        public int FirstRow { get; set; }
        public int LastRow { get; set; }
        public bool HasTitle { get; set; }
        public string Hash { get; set; }
        public bool SummaryDecimals { get; set; }
        internal int[] DecimalRows { get; set; }
    }

    /// <summary>The values read for a frame by its pointer, or why they could not be.</summary>
    public sealed class FrameValues
    {
        public IList<ColumnValues> Columns { get; } = new List<ColumnValues>();
        public string Unavailable { get; set; }

        /// <summary>
        /// Gives the columns that are not as the record has them as the analyses take them from the worksheet (RunRecord.Settled), and marks as
        /// changed only those that differ then too. A record of 5.4.34 or earlier has the worksheet's own values, which come first.
        /// </summary>
        /// <param name="earlier">The columns that the analysis had before these.</param>
        public void SettleAgain(FramePointer pointer, IEnumerable<object[]> earlier)
        {
            if (pointer.OriginalMeasurements || Columns.Count != pointer.Columns.Count || !Columns.Any(c => c.Changed && c.Values != null))
                return;
            object[][] settled = RunRecord.Settled(Columns.Select(c => c.Values ?? Array.Empty<object>()), earlier, pointer.SignedRanks);
            for (int i = 0; i < settled.Length; i++)
                // a reader that says so of the very values of the record has its own reason
                if (Columns[i].Changed && Columns[i].Values != null && RunRecord.Hash(Columns[i].Values) != pointer.Columns[i].Hash)
                {
                    Columns[i].Changed = RunRecord.Hash(settled[i]) != pointer.Columns[i].Hash;
                    // A legacy summary can identify its old values by their settled hash.
                    // If neither hash matches, show the actual changed readings in R.
                    if (!pointer.IsSummary || !Columns[i].Changed)
                        Columns[i].Values = settled[i];
                }
        }
    }

    public sealed class ColumnValues
    {
        public string Title { get; set; }
        /// <summary>Numbers, text, flags or dates, as RunRecord.Values gives them; null for a missing value.</summary>
        public object[] Values { get; set; }
        /// <summary>Whether the values differ from those the analysis used, by the hash kept with the result.</summary>
        public bool Changed { get; set; }
        public bool Moved { get; set; }     // found at another column than the record's: the data moved along the sheet since the run
    }

    /// <summary>The script written for a result.</summary>
    public sealed class RScript
    {
        public string Text { get; set; }
        public bool HasRecipe { get; set; }
        public string Detail { get; set; }
        public bool DataUnavailable { get; set; }
    }

    /// <summary>
    /// Writes the R script of a result from the record of its run: a short script of data, settings and analysis, as a user would
    /// write it to explore in R or RStudio.  The data are plain named vectors (the values kept with the result, or read again from
    /// the workbook by the record's pointers, with a note on any column that has changed since the analysis); a table of counts is a
    /// matrix; the settings are plain assignments; the analysis is the recipe of the operation, derived from the R code in the help,
    /// whose header names the variables it takes.  Without a recipe the script holds the data and settings for the user's own analysis.
    /// </summary>
    public static partial class RScriptWriter
    {
        private static readonly CultureInfo inv = CultureInfo.InvariantCulture;

        /// <summary>A column of the run's data with its provenance, as the script will write it.</summary>
        private sealed class Column
        {
            public string Title;
            public object[] Values;
            public string Where;        // "column 1, rows 2 to 21" when read from a sheet
            public bool Changed;
            public bool Unavailable;
            public bool Inherited;      // of a frame the run inherited from the run it continues
        }

        /// <summary>A recipe's header: the variables it takes.</summary>
        /// <summary>One item of a recipe's "# data:" line: "name" takes the next column, "name..." the remaining columns as a list,
        /// "name = input" the first column of the input of that name, "name... = input" all of that input's columns as a list.</summary>
        private sealed class DataItem
        {
            public string Variable;
            public string Input;        // null: positional
            public bool IsList;
        }

        private sealed class Binding
        {
            public List<DataItem> Data = new();         // the variables, positional ones in the order of the frames' columns
            public string List;                         // a variable that takes every column not named above, as a named list
            public string Table;                        // a variable that takes a table of counts as a matrix
            public string Matrix;                       // a variable that takes a frame of counts as a matrix
            public string Repeat;                       // run a one-column recipe for every column of this input
            public HashSet<string> Titles = new();      // list variables named by the worksheet titles the run recorded, repeated ones included
            public List<(string variable, string parameter)> Settings = new();
            public List<(string variable, string input)> Nested = new();   // variables that take a two-level input (a frame2d, the grouped covariance's data) as a list of lists
            public string Body = "";
        }

        public static RScript Write(JsonElement record, string title, Func<FramePointer, FrameValues> read)
        {
            string operation = Text(record, "operation") ?? "";
            bool measuredRanks = operation == "Wilcoxon" && record.TryGetProperty("originalMeasurements", out var original)
                && original.ValueKind == JsonValueKind.True;
            bool summary = operation == "Wilcoxon" ? measuredRanks : RunRecord.UsesOriginalMeasurements(operation);
            string analysisTitle = string.IsNullOrEmpty(title) ? Text(record, "title") ?? operation : title;
            if (operation == UI.PropensityRecord.Operation)
                return WritePropensity(record, analysisTitle, read);
            RRecipe recipe = RRecipes.Find(record);
            Binding binding = recipe != null ? Parse(RRecipes.Recipe(recipe.File)) : null;
            // a chart follow-on's plots, drawn after its parent's analysis; the section's header may bind settings of its own
            Binding plots = binding != null && !string.IsNullOrEmpty(recipe.After) ? Parse(RRecipes.Recipe(recipe.After)) : null;
            // A follow-on from Best sub-set carries the selection settings as
            // well as the full regression inputs. Replay the selection before
            // reporting its ANOVA or drawing any plots of its residuals.
            Binding subset = null;
            if (recipe?.File == "multiple-linear-regression.R" && operation != "MultipleLinearRegressionBestSubset"
                && operation != "MultipleLinearRegression" && record.TryGetProperty("parameters", out var settings)
                && settings.ValueKind == JsonValueKind.Object &&
                (settings.TryGetProperty("selector", out _) || settings.TryGetProperty("selectedPredictors", out _)
                    || settings.TryGetProperty("subsetCandidates", out _) || settings.TryGetProperty("subsetSelection", out _)))
            {
                subset = Parse(RRecipes.Recipe("multiple-linear-regression-best-subset.R"));
                binding.Settings.AddRange(subset.Settings);
            }
            if (plots != null) binding.Settings.AddRange(plots.Settings);
            string detail = recipe?.Detail ?? (RRecipes.Find(operation)?.ParentFiles?.Count > 0
                ? "The saved result does not identify its original analysis. Rerun that analysis to reproduce this follow-on in R."
                : null);
            List<string> notes = new();
            List<Column> columns = new();
            List<(JsonElement input, string[] rows, string[] cols, string rowsTitle, string colsTitle)> tables = new();
            bool unavailable = false;
            JsonElement kept = record.TryGetProperty("data", out JsonElement d) && d.ValueKind == JsonValueKind.Object ? d : default;
            string now = DateTime.Now.ToString("d MMM yyyy HH:mm", inv);
            List<(string name, int start, int count)> groups = new();   // the columns of each input, for the variables bound to an input by name
            Dictionary<string, (JsonElement value, bool inherited)> nested = new();   // the two-level inputs (a frame2d, the grouped covariance's data) by name
            if (record.TryGetProperty("inputs", out JsonElement inputs) && inputs.ValueKind == JsonValueKind.Array)
                foreach (JsonElement input in inputs.EnumerateArray())
                {
                    string name = Text(input, "name") ?? "input", kind = Text(input, "kind") ?? "other";
                    int start = columns.Count;
                    bool inherited = input.TryGetProperty("inherited", out JsonElement inheritedFlag) && inheritedFlag.ValueKind == JsonValueKind.True;
                    try
                    {
                    if (kind == "table")
                    {
                        tables.Add((input, Strings(input, "rowLabels"), Strings(input, "columnLabels"), Text(input, "rowsTitle"), Text(input, "columnsTitle")));
                        continue;
                    }
                    if ((kind == "frame2d" || kind == "covariance") && input.TryGetProperty("value", out JsonElement levels))
                    {
                        // a two-level input: its blocks or groups, each a list of columns, kept whole for a nested list
                        nested[name] = (levels, inherited);
                        continue;
                    }
                    if (kind != "frame" && kind != "entered")
                        continue;
                    if (kind == "entered")
                    {
                        foreach (ColumnValues c in Entered(input))
                            columns.Add(new Column { Title = c.Title, Values = c.Values });
                        continue;
                    }
                    FramePointer pointer = FramePointer.FromRun(input, record);
                    // Embedded and reopened columns both retain the exact source.
                    // Only after verification recover the decimals used in the run.
                    object[] AsUsed(object[] values, int index)
                    {
                        if (!pointer.OriginalMeasurements || values == null || index >= pointer.Columns.Count ||
                            !pointer.Columns[index].SummaryDecimals) return values;
                        object[] settled = RunRecord.Settled(new[] { values })[0];
                        if (pointer.Columns[index].DecimalRows is not { } rows) return settled;
                        var used = (object[])values.Clone();
                        int previous = -1;
                        foreach (int row in rows)
                        {
                            if (row <= previous || row >= used.Length)
                                throw new InvalidOperationException("Check the recorded decimal positions.");
                            used[row] = settled[row];
                            previous = row;
                        }
                        if (rows.Length > 0)
                            notes.Add("The analysis used verified decimal calculations for the affected worksheet rows. Other readings retain their original precision.");
                        return used;
                    }
                    string source = $"\"{pointer.File}\", sheet \"{pointer.Sheet}\"";
                    if (kept.ValueKind == JsonValueKind.Object && kept.TryGetProperty(Text(input, "held") ?? name, out JsonElement held) && held.ValueKind == JsonValueKind.Object)
                    {
                        IList<ColumnValues> snapshot = Kept(held);
                        // The record writes pointers and values in the same order. Repeated
                        // analyses display the original titles, even when held keys differ, as
                        // do the lists a recipe names by their worksheet titles ("# titles:").
                        JsonElement titles = default;
                        bool titled = binding != null && (binding.Repeat == name || binding.Data.Any(item => item.IsList && item.Input == name && binding.Titles.Contains(item.Variable)));
                        if (titled && pointer.Columns.Count == snapshot.Count &&
                            input.TryGetProperty("columns", out JsonElement selected) && selected.ValueKind == JsonValueKind.Array)
                            titles = selected;
                        int i = 0;
                        foreach (ColumnValues c in snapshot)
                        {
                            string columnTitle = titles.ValueKind == JsonValueKind.Array ? Text(titles[i], "title") ?? c.Title : c.Title;
                            columns.Add(new Column { Title = columnTitle, Values = AsUsed(c.Values, i), Where = Where(pointer, i++) });
                        }
                        notes.Add($"Data: {source}, the values the analysis used.");
                        continue;
                    }
                    FrameValues values;
                    try { values = read?.Invoke(pointer); }
                    catch (Exception ex) { values = new FrameValues { Unavailable = ex.Message }; }
                    if (values != null && values.Unavailable == null)
                    {
                        values.SettleAgain(pointer, columns.Where(c => c.Values != null).Select(c => c.Values));
                        int i = 0;
                        foreach (ColumnValues c in values.Columns)
                        {
                            object[] data = c.Changed ? c.Values : AsUsed(c.Values, i);
                            columns.Add(new Column { Title = c.Title, Values = data, Where = Where(pointer, i++), Changed = c.Changed });
                        }
                        notes.Add($"Data: {source}, read on {now}.");
                        foreach (ColumnValues c in values.Columns.Where(c => c.Changed))
                            notes.Add($"NOTE: \"{c.Title}\" has changed in the workbook since the analysis ran; these are its values now.");
                        foreach (ColumnValues c in values.Columns.Where(c => c.Moved))
                            notes.Add($"NOTE: \"{c.Title}\" has moved along the sheet since the analysis ran, by columns inserted or removed to its left; its values are as they were.");
                    }
                    else
                    {
                        unavailable = true;
                        foreach (ColumnPointer c in pointer.Columns)
                            columns.Add(new Column { Title = c.Title, Values = Array.Empty<object>(), Where = Where(pointer, pointer.Columns.IndexOf(c)), Unavailable = true });
                        notes.Add($"Data: {source} could not be read ({values?.Unavailable ?? "no workbook is available"}): put the values in by hand.");
                    }
                    }
                    finally
                    {
                        if (kind == "frame" || kind == "entered")
                            groups.Add((name, start, columns.Count - start));
                        for (int i = start; i < columns.Count; i++) columns[i].Inherited = inherited;
                    }
                }
            StringBuilder s = new();
            s.Append("# ").Append(Plain(analysisTitle)).Append(", from StatsDirect, ").Append(RunTime(record)).Append('\n');
            foreach (string note in notes.Distinct())
                s.Append("# ").Append(Plain(note)).Append('\n');
            if (detail != null)
                s.Append("# ").Append(Plain(detail)).Append('\n');
            s.Append('\n');
            // the data
            HashSet<string> names = new();
            HashSet<int> bound = new();   // the columns taken by a variable bound to an input by name
            // a recipe that names every input it takes (no positional column, no rest list, no table or matrix): the run's other inputs, such
            // as a grid of new values a prediction asks for, are not the analysis's and are left out of its script
            bool namedOnly = binding != null && binding.List == null && binding.Matrix == null && binding.Table == null && binding.Data.All(i => i.Input != null) && (binding.Data.Count > 0 || binding.Nested.Count > 0);
            bool ownFrames = columns.Any(c => !c.Inherited);   // the run asked for frames itself: the bag's inherited frames are not its data
            void ListOf(string variable, IEnumerable<int> indices, bool modelPredictors = false)
            {
                string[] titles = null;
                if (modelPredictors)
                {
                    // Held values already use these ordered keys. Apply the same rule to entered and reread predictors so
                    // different columns do not become the same term in the model formula.
                    HashSet<string> used = new(StringComparer.Ordinal);
                    titles = indices.Select(i => RunRecord.UniqueTitle(columns[i].Title, used)).ToArray();
                    for (int i = 0; i < titles.Length; i++)
                    {
                        // R cannot use an empty name and Quote represents a NUL as a space. Reserve all stored keys first.
                        if (titles[i].Length == 0) titles[i] = RunRecord.UniqueTitle("Column", used);
                        else if (titles[i].Contains('\0')) titles[i] = RunRecord.UniqueTitle(titles[i].Replace('\0', ' '), used);
                    }
                }
                // R rejects an empty quoted argument name. Leave that slot unnamed, preserving order.
                AppendDataAssignment(s, variable, exact => "list(" + string.Join(",\n  ", indices.Select((i, j) =>
                {
                    string title = titles == null ? columns[i].Title : titles[j];
                    return (string.IsNullOrEmpty(title) ? "" : Quote(title) + " = ") + Vector(columns[i].Values, exact, summary);
                })) + ")");
                names.Add(variable);
            }
            void Missing(string variable, string why)
            {
                // an optional column the run did not give (stratum labels, weights, a group identifier): the recipe can test for it
                names.Add(variable);
                s.Append(variable).Append(" <- NULL   # ").Append(why).Append('\n');
            }
            void NestedList(string variable, JsonElement value)
            {
                // a two-level input (blocks and treatments, groups and subgroups, the grouped covariance's groups with the predictor's
                // levels and then the outcome's replicates) as a list of lists, the inner vectors named by their titles when they have any
                names.Add(variable);
                if (!value.TryGetProperty("frames", out JsonElement frames) || frames.ValueKind != JsonValueKind.Array)
                {
                    s.Append(variable).Append(" <- NULL   # the run's data were too many to keep with the result\n");
                    return;
                }
                AppendDataAssignment(s, variable, exact => "list(\n  " + string.Join(",\n  ", frames.EnumerateArray().Select(level =>
                    "list(" + string.Join(", ", level.EnumerateArray().Select(c => (string.IsNullOrEmpty(Text(c, "title")) ? "" : Quote(Text(c, "title")) + " = ")
                        + Vector(c.TryGetProperty("values", out JsonElement v) ? Objects(v) : Array.Empty<object>(), exact))) + ")")) + ")");
            }
            // Keep the ordinary, short one-column script. Only a multi-column
            // selection needs a list and a loop around the same analysis.
            DataItem repeated = binding?.Repeat != null && binding.Data.Count == 1 && !binding.Data[0].IsList ? binding.Data[0] : null;
            List<int> repeatColumns = repeated == null ? new() : groups.Where(g => g.name == binding.Repeat)
                .SelectMany(g => Enumerable.Range(g.start, g.count)).ToList();
            bool repeat = repeatColumns.Count > 1;
            if (repeat)
            {
                if (repeatColumns.Any(i => string.IsNullOrEmpty(columns[i].Title)))
                {
                    // R does not accept list("" = ...). Assigning names afterwards
                    // preserves an untitled column as well as duplicate titles.
                    AppendDataAssignment(s, "samples", exact => "list(" + string.Join(",\n  ", repeatColumns.Select(i => Vector(columns[i].Values, exact, summary))) + ")");
                    s.Append("names(samples) <- c(").Append(string.Join(", ", repeatColumns.Select(i => Quote(columns[i].Title ?? "")))).Append(")\n");
                    names.Add("samples");
                }
                else ListOf("samples", repeatColumns);
                foreach (int i in repeatColumns) bound.Add(i);
            }
            if (binding != null)
                foreach (DataItem item in binding.Data.Where(i => i.Input != null))
                {
                    if (repeat && item == repeated) continue;
                    // a prompt repeated for each series, group or period gives several inputs of one name: a list takes every one of
                    // their columns, a vector the first not yet taken
                    List<int> indices = groups.Where(g => g.name == item.Input).SelectMany(g => Enumerable.Range(g.start, g.count)).Where(i => !bound.Contains(i)).ToList();
                    if (!groups.Any(g => g.name == item.Input)) { Missing(item.Variable, $"no \"{item.Input}\" in this run"); continue; }
                    if (item.IsList)
                    {
                        // These regression recipes build their formula from the predictor list. LOESS uses its saved formula.
                        ListOf(item.Variable, indices, modelPredictors: item.Input == "predictors" && item.Variable == "predictors");
                        foreach (int i in indices) bound.Add(i);
                    }
                    else if (indices.Count > 0) { int i = indices[0]; Assign(s, item.Variable, columns[i], names, summary); bound.Add(i); }
                    else Missing(item.Variable, $"no column of \"{item.Input}\" is left for it");
                }
            HashSet<string> nestedTaken = new();
            if (binding != null)
                foreach ((string variable, string input) in binding.Nested)
                {
                    if (!nested.TryGetValue(input, out (JsonElement value, bool inherited) two)) { Missing(variable, $"no \"{input}\" in this run"); continue; }
                    nestedTaken.Add(input);
                    NestedList(variable, two.value);
                }
            int next = 0;
            void Skip() { while (next < columns.Count && bound.Contains(next)) next++; }
            if (binding != null)
                foreach (DataItem item in binding.Data.Where(i => i.Input == null))
                {
                    if (repeat && item == repeated) continue;
                    Skip();
                    if (next >= columns.Count) { Missing(item.Variable, "no column for it in this run"); continue; }
                    Assign(s, item.Variable, columns[next], names, summary);
                    bound.Add(next++);
                }
            Skip();
            if (binding?.List != null)
            {
                ListOf(binding.List, Enumerable.Range(0, columns.Count).Where(i => !bound.Contains(i) && !(ownFrames && columns[i].Inherited)));   // the rest list: not the bag's grids
                next = columns.Count;
            }
            for (; next < columns.Count; next++)
                if (!bound.Contains(next) && !(binding != null && columns[next].Inherited) && !namedOnly)   // an inherited frame the recipe does not take is left out
                    Assign(s, SafeName(columns[next].Title, names), columns[next], names, summary);
            foreach (KeyValuePair<string, (JsonElement value, bool inherited)> pair in nested)
                if (!nestedTaken.Contains(pair.Key) && !(binding != null && pair.Value.inherited) && !namedOnly)   // as for the columns: without a recipe every input is written
                    NestedList(SafeName(pair.Key, names), pair.Value.value);
            foreach ((JsonElement input, string[] rows, string[] cols, string rowsTitle, string colsTitle) in tables)
            {
                string variable = binding?.Table ?? SafeName("counts", names);
                AppendDataAssignment(s, variable, exact =>
                {
                    string[][] counts = Rows(input, "counts", exact);
                    StringBuilder table = new("matrix(c(");
                    table.Append(string.Join(", ", counts.SelectMany(r => r))).Append("), ").Append(counts.Length).Append(", byrow = TRUE");
                    if (rows.Length == counts.Length && cols.Length == (counts.Length > 0 ? counts[0].Length : 0))
                        table.Append(",\n  dimnames = list(").Append(rowsTitle != null ? Quote(rowsTitle) + " = " : "").Append("c(").Append(string.Join(", ", rows.Select(Quote))).Append("), ")
                            .Append(colsTitle != null ? Quote(colsTitle) + " = " : "").Append("c(").Append(string.Join(", ", cols.Select(Quote))).Append("))");
                    return table.Append(')').ToString();
                });
                names.Add(variable);
            }
            if (binding?.Matrix != null && columns.Count > 0 && binding.Data.Count == 0 && binding.List == null)
            {
                // a frame of counts, its columns the columns of the matrix: written in place of the vectors above
                s.Clear();
                s.Append("# ").Append(Plain(analysisTitle)).Append(", from StatsDirect, ").Append(RunTime(record)).Append('\n');
                foreach (string note in notes.Distinct())
                    s.Append("# ").Append(Plain(note)).Append('\n');
                if (detail != null)
                    s.Append("# ").Append(Plain(detail)).Append('\n');
                s.Append('\n');
                AppendDataAssignment(s, binding.Matrix, exact => "cbind(" + string.Join(",\n  ", columns.Select(c => Quote(c.Title) + " = " + Vector(c.Values, exact, summary))) + ")");
                names.Add(binding.Matrix);
            }
            // the settings
            JsonElement parameters = record.TryGetProperty("parameters", out JsonElement p) && p.ValueKind == JsonValueKind.Object ? p : default;
            if (recipe?.File == "box-whisker-tukey-plot.R" && parameters.ValueKind == JsonValueKind.Object &&
                parameters.TryGetProperty("boxWhisker", out JsonElement tukey))
            {
                // The selected Tukey plot is an ordinary boxplot, not a general-purpose settings interpreter.
                // Resolve its few arguments here so the user receives only the choices this result actually used.
                AppendTukeyBoxPlot(s, tukey, groups.Where(g => g.name == "data")
                    .SelectMany(g => Enumerable.Range(g.start, g.count)).Select(i => columns[i]).ToList());
                return new RScript { Text = s.ToString(), HasRecipe = true, Detail = detail, DataUnavailable = unavailable };
            }
            if (binding != null)
            {
                HashSet<string> given = new(StringComparer.Ordinal);
                foreach ((string variable, string parameter) in binding.Settings)
                {
                    JsonElement value = default;
                    bool found = parameter == "statsdirectOperation" ? record.TryGetProperty("operation", out value)
                        : parameter == "statsdirectRootOperation" ? record.TryGetProperty("rootOperation", out value)
                        : parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty(parameter, out value);
                    if (found && (IsScalar(value) || value.ValueKind is JsonValueKind.Array or JsonValueKind.Object or JsonValueKind.Null))
                    {
                        AppendSetting(s, variable, value);
                        given.Add(variable);
                    }
                    else if (!given.Contains(variable))   // (a section after the recipe may name a setting as its own analysis does: the recipe's value stands)
                        s.Append(variable).Append(" <- NULL   # the run had no ").Append(Plain(parameter)).Append('\n');   // an option the run was not asked, or skipped
                }
            }
            else if (parameters.ValueKind == JsonValueKind.Object)
                foreach (JsonProperty property in parameters.EnumerateObject())
                    if (IsScalar(property.Value) && !property.Name.StartsWith("statsdirect", StringComparison.OrdinalIgnoreCase))
                        AppendSetting(s, SafeName(property.Name, names), property.Value, Plain(property.Name));
            s.Append('\n');
            // the analysis
            if (binding != null)
            {
                // These saved follow-ons carry the parent analysis, not a reproducible
                // comparison or simulation. State the scope in the output as well as the script.
                string scope = operation switch
                {
                    "Bonferroni" or "Dunnett" or "NewmanKeuls" or "Scheffe" or "Tukey" =>
                        "Parent analysis of variance only. See the StatsDirect report for the multiple comparisons.",
                    "ChiGFSimulateExactP" or "FriedmanSimulateExactP" or "KappaSimulateExactP" or
                    "KruskalSimulateExactP" or "UniversalAgreementSimulateExactP" =>
                        "Parent analysis only. See the StatsDirect report for the simulated exact P value.",
                    "EqualityOfVariance" =>
                        "Parent analysis of variance only. See the StatsDirect report for the equality of variance tests.",
                    "LogisticRegressionBootstrap" =>
                        "Parent logistic regression only. The intervals below are Wald intervals. See the StatsDirect report for bootstrap intervals.",
                    "LinearizedEstimateInterpolation" or "InterpolateXY" or "InterpolateYX" or "CiMeanY" or "SimpleLinearRegressionCI" =>
                        "Parent regression only. See the StatsDirect report for interpolated values and limits on fitted responses.",
                    "LogisticRegressionClassification" or "LogisticRegressionModelSelection" or
                    "LogisticRegressionPrediction" or "LogisticRegressionFitToReport" or "LogisticRegressionFitToWorksheet" or
                    "MultipleLinearRegressionParameterDetail" or "MultipleLinearRegressionPrediction" or
                    "MultipleLinearRegressionResiduals" or "CoxResiduals" or "TwoWayNestedMeans" or
                    "PCRScores" or "PCRMatrix" or "PCRCoefficients" or "Xxi" =>
                        "Parent analysis only. See the StatsDirect report for the selected follow-on results.",
                    _ => null
                };
                if (scope != null) s.Append("cat(").Append(Quote(scope)).Append(", '\\n')\n");
                if (record.TryGetProperty("values", out var nativeValues) && nativeValues.ValueKind == JsonValueKind.Object
                    && Text(nativeValues, "poissonFitWarning") is string warning && warning.Length > 0)
                    s.Append("cat(").Append(Quote("StatsDirect Poisson regression warning. " + warning)).Append(", '\\n')\n");
                if (recipe.File is "cox-regression.R" or "conditional-logistic.R" or "logistic-regression.R" or "logistic-regression-funnel-plot.R")
                {
                    if (Text(nativeValues, "regressionWarning") is string notice && notice.Length > 0)
                        s.Append("cat(").Append(Quote("StatsDirect regression warning. " + notice)).Append(", '\\n')\n");
                    s.Append("sd_unavailable <- ").Append(Quote(Text(nativeValues, "regressionUnavailable") ?? "")).Append('\n');
                    bool unstable = nativeValues.ValueKind == JsonValueKind.Object
                        && nativeValues.TryGetProperty("regressionUnstable", out var flag) && flag.ValueKind == JsonValueKind.True;
                    s.Append("sd_unstable <- ").Append(unstable ? "TRUE" : "FALSE").Append('\n');
                }
                if (recipe.File == "poisson-regression.R")
                {
                    string mask = Text(nativeValues, "poissonUnavailable");
                    bool unstable = nativeValues.ValueKind == JsonValueKind.Object
                        && nativeValues.TryGetProperty("poissonUnstable", out var flag) && flag.ValueKind == JsonValueKind.True;
                    s.Append("sd_unavailable <- ").Append(Quote(mask ?? "")).Append('\n');
                    s.Append("sd_unstable <- ").Append(unstable ? "TRUE" : "FALSE").Append('\n');
                }
                if (measuredRanks && recipe.File == "wilcoxon-signed-ranks.R")
                {
                    if (columns.Any(c => c.Changed || c.Unavailable))
                        s.AppendLine("stop('The differences have changed. Run signed ranks again in StatsDirect.')");
                    s.AppendLine("attr(first, 'sd.measured') <- TRUE");
                }
                if (recipe.File == "wilcoxon-signed-ranks.R" && nativeValues.ValueKind == JsonValueKind.Object
                    && nativeValues.TryGetProperty("wilcoxonZeroCount", out var zeroes))
                {
                    // An edit can move or remove a difference. Never carry the
                    // old row decisions forward onto a changed selection.
                    if (columns.Any(c => c.Changed || c.Unavailable) || zeroes.ValueKind != JsonValueKind.Number
                        || !zeroes.TryGetInt32(out int count) || count < 1
                        || columns.Count is < 1 or > 2 || columns.Any(c => c.Values == null || count > c.Values.Length))
                        s.AppendLine("stop('The differences have changed. Run signed ranks again in StatsDirect.')");
                    else
                    {
                        var rows = new List<string>();
                        for (int i = 0; i < count; i += 160)
                            rows.Add(Quote(Text(nativeValues, "wilcoxonRows" + i) ?? ""));
                        s.Append("attr(first, 'sd.zero') <- as.integer(unlist(strsplit(c(").Append(string.Join(", ", rows))
                            .Append("), ',', fixed=TRUE)))\nif (length(attr(first, 'sd.zero')) != ").Append(count.ToString(inv))
                            .Append(") stop('Incomplete record of formula remainders.')\n");
                    }
                }
                if (recipe.File == "universal-agreement.R")
                {
                    // The mark is indexed by the original locale's alphabetical order.
                    // Preserve the actual reference name when the R session sorts differently.
                    string label = record.TryGetProperty("values", out var results) ? Text(results, "ref") : null;
                    s.Append("reference_name <- ").Append(label?.StartsWith("Observer ", StringComparison.Ordinal) == true
                        ? Quote(label["Observer ".Length..]) : "NULL").Append('\n');
                }
                if (binding.Settings.Any(setting => setting.parameter == "chartSettings"))
                    s.Append(RRecipes.Recipe("chart-common.R").TrimEnd('\n')).Append('\n');
                if (binding.Settings.Any(setting => setting.parameter == "doseResponseModel"))
                    s.Append(RRecipes.Recipe("dose-response-common.R").TrimEnd('\n')).Append('\n');
                // Stratified cross-tabs may append one of the same meta-analyses.
                if (binding.Body.Contains("sd_begg(", StringComparison.Ordinal) || plots?.Body.Contains("sd_begg(", StringComparison.Ordinal) == true)
                    s.Append(RRecipes.Recipe("begg-common.R").TrimEnd('\n')).Append('\n');
                if (recipe.File is "kappa.R" or "kappa-screen.R" or "kappa-raters.R")
                    s.Append(RRecipes.Recipe("kappa-common.R").TrimEnd('\n')).Append('\n');
                if (binding.Body.Contains("sd_table", StringComparison.Ordinal) || plots?.Body.Contains("sd_table", StringComparison.Ordinal) == true)
                    s.Append(RRecipes.Recipe("report-table.R").TrimEnd('\n')).Append('\n');
                if (binding.Body.Contains("sd_summary(", StringComparison.Ordinal))
                    s.Append(RRecipes.Recipe("summary-common.R").TrimEnd('\n')).Append('\n');
                if (repeat)
                {
                    // Index rather than look up names: worksheet titles may repeat.
                    s.Append("for (sample_number in seq_along(samples)) {\n  ").Append(repeated.Variable).Append(" <- samples[[sample_number]]\n  ")
                        .Append(repeated.Variable).Append("_title <- names(samples)[sample_number]\n  cat(\"\\n\", ").Append(repeated.Variable).Append("_title, \"\\n\", sep = \"\")\n");
                    foreach (string line in binding.Body.TrimEnd('\n').Split('\n')) s.Append("  ").Append(line).Append('\n');
                    s.Append("}\n");
                }
                else s.Append(binding.Body.TrimEnd('\n')).Append('\n');
                if (subset != null)
                {
                    s.Append('\n').Append(subset.Body.TrimEnd('\n')).Append('\n');
                    s.Append("if (is.null(best)) stop(\"The selected regression could not be recreated.\")\nfit <- subset_fit\n");
                }
                if (plots != null) s.Append('\n').Append(plots.Body.TrimEnd('\n')).Append('\n');
            }
            else
                s.Append("# Add your analysis here.\n");
            return new RScript { Text = s.ToString(), HasRecipe = recipe != null, Detail = detail ?? "Data and settings only: no R recipe of this method yet.", DataUnavailable = unavailable };
        }

        private static void Assign(StringBuilder s, string variable, Column column, HashSet<string> names, bool summary)
        {
            names.Add(variable);
            string suffix = "   # " + Plain(column.Title);
            if (column.Where != null)
                suffix += ", " + column.Where;
            if (column.Unavailable)
                s.Append(variable).Append(" <- NULL").Append(suffix).Append(": not read, see above\n");
            else
                AppendDataAssignment(s, variable, exact => Vector(column.Values, exact, summary), suffix);
            // the column's title, for a recipe's labels: the help example's names must not label the user's data
            s.Append(variable).Append("_title <- ").Append(Quote(column.Title)).Append('\n');
            names.Add(variable + "_title");
        }

        private static void AppendDataAssignment(StringBuilder s, string variable, Func<bool, string> format, string suffix = "")
        {
            string literal = format(true), decimals = format(false);
            if (literal != decimals)
                s.Append("# ").Append(variable).Append(" <- ").Append(decimals.Replace("\n", "\n# ")).Append('\n');
            s.Append(variable).Append(" <- ").Append(literal).Append(suffix).Append('\n');
        }

        private static void AppendSetting(StringBuilder s, string variable, JsonElement value, string label = null)
        {
            if (value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
            {
                AppendDataAssignment(s, variable, exact => Literal(value, exact));
                return;
            }
            string literal = Literal(value), decimals = Literal(value, false);
            s.Append(variable).Append(" <- ").Append(literal);
            if (literal != decimals)
            {
                s.Append("   # ").Append(decimals);
                if (label != null) s.Append(" (").Append(label).Append(')');
            }
            else if (label != null)
                s.Append("   # ").Append(label);
            s.Append('\n');
        }

        private static string Where(FramePointer pointer, int index)
        {
            if (index < 0 || index >= pointer.Columns.Count)
                return null;
            ColumnPointer c = pointer.Columns[index];
            return "column " + c.Column + ", rows " + c.FirstRow + " to " + c.LastRow;
        }

        /// <summary>The recipe's header and body.  The header lines at the top of the file: "# data: a, b", "# data: a, b, rest...",
        /// "# table: counts", "# matrix: counts", "# settings: confidence = gamma, mu = population-mean", "# titles: q" (a list
        /// named by the worksheet titles that the run recorded, repeated titles included).</summary>
        private static Binding Parse(string recipe)
        {
            Binding b = new();
            string[] lines = recipe.Replace("\r\n", "\n").Split('\n');
            // the header is the comment block at the top: its keyword lines bind the variables; the body starts after the last line of
            // the header that is a keyword line or a line about the recipe itself, so that the analysis keeps its own opening comment
            int last = -1;
            for (int i = 0; i < lines.Length && (lines[i].Trim().Length == 0 || lines[i].StartsWith("#", StringComparison.Ordinal)); i++)
            {
                Match m = Regex.Match(lines[i], "^#\\s*(data|table|matrix|nested|settings|recipe|repeat|titles):\\s*(.*)$", RegexOptions.IgnoreCase);
                if (!m.Success)
                {
                    if (Regex.IsMatch(lines[i], "^# (StatsDirect recipe|From the help|hand-edited)", RegexOptions.IgnoreCase))
                        last = i;
                    continue;
                }
                last = i;
                string what = m.Groups[1].Value.ToLowerInvariant(), rest = m.Groups[2].Value.Trim();
                switch (what)
                {
                    case "data":
                        foreach (string item in rest.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0))
                        {
                            int eq = item.IndexOf('=');
                            string variable = (eq > 0 ? item[..eq] : item).Trim(), input = eq > 0 ? item[(eq + 1)..].Trim() : null;
                            bool list = variable.EndsWith("...", StringComparison.Ordinal);
                            if (list) variable = variable[..^3].Trim();
                            if (list && input == null) b.List = variable;
                            else b.Data.Add(new DataItem { Variable = variable, Input = input, IsList = list });
                        }
                        break;
                    case "table": b.Table = rest; break;
                    case "matrix": b.Matrix = rest; break;
                    case "repeat": b.Repeat = rest; break;
                    case "titles": b.Titles.UnionWith(rest.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0)); break;
                    case "nested":
                        foreach (string item in rest.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0))
                        {
                            int eq = item.IndexOf('=');
                            if (eq > 0) b.Nested.Add((item[..eq].Trim(), item[(eq + 1)..].Trim()));
                        }
                        break;
                    case "settings":
                        foreach (string item in rest.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0))
                        {
                            int eq = item.IndexOf('=');
                            if (eq > 0) b.Settings.Add((item[..eq].Trim(), item[(eq + 1)..].Trim()));
                        }
                        break;
                }
            }
            b.Body = string.Join("\n", lines.Skip(last + 1)).TrimStart('\n');
            return b;
        }

        internal static string Text(JsonElement element, string property) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        private static string RunTime(JsonElement record)
        {
            string run = Text(record, "run");
            return run != null && DateTime.TryParse(run, inv, DateTimeStyles.RoundtripKind, out DateTime time) ? time.ToLocalTime().ToString("d MMM yyyy HH:mm", inv) : Plain(run ?? "");   // not a date, as a notebook's record may carry: kept to the comment line
        }

        private static string[][] Rows(JsonElement input, string property, bool exact)
        {
            if (!input.TryGetProperty(property, out JsonElement rows) || rows.ValueKind != JsonValueKind.Array)
                return Array.Empty<string[]>();
            return rows.EnumerateArray().Select(r => r.ValueKind == JsonValueKind.Array
                ? r.EnumerateArray().Select(cell => Literal(cell, exact)).ToArray() : new[] { Literal(r, exact) }).ToArray();
        }

        private static string[] Strings(JsonElement input, string property) =>
            input.TryGetProperty(property, out JsonElement a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()).ToArray() : Array.Empty<string>();

        private static IList<ColumnValues> Entered(JsonElement input)
        {
            List<ColumnValues> columns = new();
            if (input.TryGetProperty("columns", out JsonElement array) && array.ValueKind == JsonValueKind.Array)
                foreach (JsonElement column in array.EnumerateArray())
                    columns.Add(new ColumnValues { Title = Text(column, "title") ?? "", Values = column.TryGetProperty("values", out JsonElement values) ? Objects(values) : Array.Empty<object>() });
            return columns;
        }

        private static IList<ColumnValues> Kept(JsonElement held)
        {
            List<ColumnValues> columns = new();
            foreach (JsonProperty property in held.EnumerateObject())
                columns.Add(new ColumnValues { Title = property.Name, Values = Objects(property.Value) });
            return columns;
        }

        private static object[] Objects(JsonElement array)
        {
            if (array.ValueKind != JsonValueKind.Array)
                return Array.Empty<object>();
            return array.EnumerateArray().Select(v => v.ValueKind switch
            {
                JsonValueKind.Number => (object)v.GetDouble(),
                JsonValueKind.String => v.GetString(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null
            }).ToArray();
        }

        /// <summary>A name R accepts, made from a column title or a parameter name, unique among those given.</summary>
        public static string SafeName(string title, HashSet<string> names)
        {
            string s = Regex.Replace((title ?? "").Trim().ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
            if (s.Length == 0 || char.IsDigit(s[0]))
                s = "x" + s;
            string candidate = s;
            for (int n = 2; names.Contains(candidate); n++)
                candidate = s + n.ToString(inv);
            names.Add(candidate);
            return candidate;
        }

        /// <summary>An R string literal.</summary>
        /// <summary>Text for a comment line: a control character (a line break in a column title, say) would end the comment and leave
        /// what follows to run as R, so each becomes a space.</summary>
        private static string Plain(string value) => string.Concat((value ?? "").Select(ch => ch < ' ' || ch == '\x7f' ? ' ' : ch));

        public static string Quote(string value)
        {
            StringBuilder s = new("\"");
            foreach (char ch in value ?? "")
                switch (ch)
                {
                    case '"': s.Append("\\\""); break;
                    case '\\': s.Append("\\\\"); break;
                    case '\n': s.Append("\\n"); break;
                    case '\r': s.Append("\\r"); break;
                    case '\t': s.Append("\\t"); break;
                    default:
                        if (ch == '\0') s.Append(' ');   // R cannot hold a NUL in a string, and its parser refuses the escape outright: a space, as in a comment
                        else if (ch < ' ' || ch == '\x7f') s.Append("\\u").Append(((int)ch).ToString("x4", inv));
                        else s.Append(ch);
                        break;
                }
            return s.Append('"').ToString();
        }

        /// <summary>A vector of a column's values: numeric when every value is a number or missing, else text.</summary>
        public static string Vector(object[] values) => Vector(values, true);

        private static string Vector(object[] values, bool exact, bool summary = false)
        {
            bool numeric = values.All(v => v == null || v is double);
            if (values.Length == 0)
                return numeric ? "numeric(0)" : "character(0)";
            return "c(" + string.Join(", ", values.Select(v => numeric ? Number(v, exact, summary) : v == null ? "NA" : Quote(v is double x ? x.ToString("R", inv) : v is bool b ? (b ? "TRUE" : "FALSE") : v is DateTime t ? t.ToString("yyyy-MM-dd", inv) : v.ToString()))) + ")";
        }

        private static string Number(object value, bool exact, bool summary = false)
        {
            if (value is not double x)
                return "NA";
            if (double.IsNaN(x)) return "NaN";
            if (double.IsPositiveInfinity(x)) return "Inf";
            if (double.IsNegativeInfinity(x)) return "-Inf";
            string decimalText = x.ToString("R", inv);
            if (!exact) return decimalText;

            int digits = 0, significant = 0;
            foreach (char ch in decimalText)
            {
                if (ch == 'E') break;
                if (ch is < '0' or > '9' || (ch == '0' && digits == 0)) continue;
                digits++;
                if (ch != '0') significant = digits;
            }
            // Even a 15-digit constant can move by one binary step when read
            // back. Keep summary measurements and weights exact, with their
            // ordinary decimal spellings in the accompanying comment.
            if (significant <= 15 && (!summary || (Math.Truncate(x) == x && Math.Abs(x) <= 9007199254740992d))) return decimalText;

            // Some R builds parse long decimal constants a bit away from the recorded double.
            // Emit the binary significand and exponent directly, including subnormals.
            ulong bits = BitConverter.DoubleToUInt64Bits(x);
            int exponent = (int)((bits >> 52) & 0x7ff);
            string fraction = (bits & 0x000f_ffff_ffff_ffff).ToString("x13", inv).TrimEnd('0');
            string significand = exponent == 0 ? "0" : "1";
            if (fraction.Length != 0) significand += "." + fraction;
            return (bits >> 63 == 0 ? "0x" : "-0x") + significand + "p"
                + (exponent == 0 ? -1022 : exponent - 1023).ToString(inv);
        }

        private static bool IsScalar(JsonElement value) => value.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.String;

        /// <summary>The R literal of a JSON value: numbers, TRUE/FALSE, strings, lists and named lists, NULL.</summary>
        public static string Literal(JsonElement value) => Literal(value, true);

        private static string Literal(JsonElement value, bool exact) => value.ValueKind switch
        {
            JsonValueKind.Number => Number(value.GetDouble(), exact),
            JsonValueKind.True => "TRUE",
            JsonValueKind.False => "FALSE",
            JsonValueKind.String => Quote(value.GetString()),
            JsonValueKind.Array => "list(" + string.Join(", ", value.EnumerateArray().Select(item => Literal(item, exact))) + ")",
            JsonValueKind.Object => "list(" + string.Join(", ", value.EnumerateObject().Select(p => Quote(p.Name) + " = " + Literal(p.Value, exact))) + ")",
            _ => "NULL"
        };
    }
}

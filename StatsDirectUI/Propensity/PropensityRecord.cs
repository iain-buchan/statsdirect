using SpreadsheetGear;
using StatsDirect.R;
using RunRecord = StatsDirect.Templates.RunRecord;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StatsDirect.UI;

// The report stores the design choices and physical worksheet row numbers.
// No analysis values, ID vector, generated script or executable formula are
// saved. A design-only report has no pointer to the outcome data.
internal static class PropensityRecord
{
    internal const string Title = "Propensity Scores and Regression";
    // Keep the stored operation key so earlier reports can still open in R.
    internal const string Operation = "PropensityMatchedAnalysis";
    internal const string Mode = "PropensityRows";
    internal sealed record Term(string letter, string name, string kind, string[] levels);
    // Each pair comprises two zero-based indices into the complete-case rows,
    // in treated, control order. Older weighting records have no matching field.
    internal sealed record Matching(string order, double? caliper, int[][] pairs);
    internal sealed record Plan(string exposure, string treated, string control, string outcome,
        bool binary, string @event, string id, Term[] vars, string target, int[] interaction,
        bool includeEffect, int[] rows, Matching matching = null)
    {
        internal IEnumerable<string> Inputs()
        {
            yield return exposure;
            foreach (Term v in vars) yield return v.letter;
            if (includeEffect) yield return outcome;
        }
    }

    internal static int Index(string letter)
    {
        if (letter == null || letter.Length is < 1 or > 3 || letter.Any(c => c < 'A' || c > 'Z'))
            throw new InvalidDataException("Invalid worksheet column.");
        int column = 0;
        foreach (char c in letter) column = column * 26 + c - 'A' + 1;
        if (column > 16384) throw new InvalidDataException("Invalid worksheet column.");
        return column;
    }

    internal static Plan Parse(JsonElement settings)
    {
        var p = settings.Deserialize<Plan>();
        static bool Valid(string s) => !string.IsNullOrWhiteSpace(s) && !s.Contains('\0');
        if (p == null || p.target is not ("ATT" or "ATE" or "ATO") ||
            !Valid(p.treated) || !Valid(p.control) || p.treated == p.control ||
            (p.includeEffect && p.binary && !Valid(p.@event)) ||
            p.vars == null || p.vars.Length is < 1 or > 59 ||
            p.vars.Any(v => v == null || !Valid(v.name) || v.kind is not ("linear" or "quadratic" or "spline" or "factor") ||
                (v.kind == "factor" && (v.levels == null || v.levels.Length is < 2 or > 25 ||
                    !v.levels.All(Valid) || !v.levels.SequenceEqual(v.levels.Distinct().OrderBy(s => s, StringComparer.Ordinal))))) ||
            (p.interaction != null && (p.interaction.Length != 2 || p.interaction[0] == p.interaction[1] ||
                p.interaction.Any(k => k < 0 || k >= p.vars.Length))))
            throw new InvalidDataException("Check the treatment, terms and population before reporting this design.");
        if (p.rows == null || p.rows.Length is < 4 or > 50000 || p.rows[0] < 2 || p.rows[^1] > 50001 ||
            p.rows.Skip(1).Where((r, i) => r <= p.rows[i]).Any())
            throw new InvalidDataException("The analysis needs a single ordered set of worksheet rows.");
        if (p.matching is Matching match)
        {
            if (p.target != "ATT" || match.order is not ("largest" or "data") ||
                (match.caliper is double c && (!double.IsFinite(c) || c <= 0)) ||
                match.pairs == null || match.pairs.Length < (p.includeEffect ? 2 : 1) ||
                match.pairs.Length > p.rows.Length / 2)
                throw new InvalidDataException("Check the matching order, caliper and number of matched pairs.");
            int previous = -1;
            var used = new HashSet<int>();
            foreach (var pair in match.pairs)
            {
                if (pair == null || pair.Length != 2 || pair[0] <= previous ||
                    pair.Any(i => i < 0 || i >= p.rows.Length || !used.Add(i)))
                    throw new InvalidDataException("Each matched person must appear exactly once in the matched pairs.");
                previous = pair[0];
            }
        }
        var letters = p.vars.Select(v => v.letter).Append(p.exposure).Append(p.outcome);
        if (!string.IsNullOrEmpty(p.id)) letters = letters.Append(p.id);
        if (letters.Select(Index).Distinct().Count() != letters.Count())
            throw new InvalidDataException("Select a different column for each role.");
        return p with
        {
            @event = p.includeEffect && p.binary ? p.@event : "",
            vars = p.vars.Select(v => v.kind == "factor" ? v : v with { levels = null }).ToArray()
        };
    }

    internal static string Create(frmSpreadsheetGear grid, JsonElement spec, PropensitySheet.Snapshot reviewed = null)
    {
        Plan p = Parse(spec);
        var sheet = reviewed ?? PropensitySheet.Read(grid);
        string path = string.IsNullOrEmpty(grid.Path) ? grid.Text : grid.Path;
        string file = Path.GetFileName(path);
        object source = Path.IsPathFullyQualified(path) && File.Exists(path)
            ? new { file, path, modified = File.GetLastWriteTime(path).ToString("o", CultureInfo.InvariantCulture) }
            : new { file, unsaved = true };
        var columns = p.Inputs().Select(letter =>
        {
            var c = sheet.columns.SingleOrDefault(c => c.letter == letter);
            if (c == null || c.values.Length < p.rows[^1] - 1)
                throw new InvalidDataException("The worksheet has changed. Reload the data before reporting.");
            int end = p.rows[^1];
            return new
            {
                title = c.name, column = Index(letter), rows = new[] { 1, end }, hasTitle = true,
                contiguousSource = p.rows.Length == end - 1,
                hash = RunRecord.Hash(c.values.Take(end - 1))
            };
        }).ToArray();
        var frame = new { name = "study", kind = "frame", mode = Mode, file, path, sheet = sheet.sheet, columns };
        return JsonSerializer.Serialize(new
        {
            version = RunRecord.Version, operation = Operation, rootOperation = Operation,
            title = Title, run = DateTime.Now.ToString("o", CultureInfo.InvariantCulture),
            source, inputs = new[] { frame }, parameters = p, values = new { }
        });
    }

    // Mixed frames must keep their leading blanks and literal text. A missing
    // entry in one column must never shift the remaining values up a row.
    internal static FrameValues Read(frmSpreadsheetGear grid, FramePointer pointer)
    {
        if (grid == null || grid.IsDisposed || grid.Disposing)
            return new FrameValues { Unavailable = "Open the original worksheet first." };
        try
        {
            return grid.workbookView.WithLock(() =>
            {
                var sheet = grid.workbookView.ActiveWorkbook.Worksheets[pointer.Sheet];
                int end = pointer.Columns[0].LastRow;
                if (sheet == null || sheet.Visible != SheetVisibility.Visible ||
                    pointer.Columns.Count > 61 || end is < 5 or > 50001 ||
                    (long)(end - 1) * pointer.Columns.Count > 500000)
                    throw new InvalidDataException();
                var cells = sheet.Cells;
                for (int i = 0; i < end; ++i)
                    if (cells[i, 0].EntireRow.Hidden || cells[i, 0].EntireRow.RowHeight <= 0)
                        throw new InvalidDataException();
                bool manual = sheet.Workbook.WorkbookSet.Calculation != Calculation.Automatic;
                var result = new FrameValues();
                foreach (ColumnPointer col in pointer.Columns)
                {
                    if (!col.HasTitle || col.FirstRow != 1 || col.LastRow != end ||
                        col.Sheet != pointer.Sheet || col.Column is < 1 or > 16384)
                        throw new InvalidDataException();
                    int c = col.Column - 1;
                    var heading = cells[0, c];
                    if (heading.EntireColumn.Hidden || heading.EntireColumn.ColumnWidth <= 0 ||
                        (manual && heading.HasFormula)) throw new InvalidDataException();
                    string name = Convert.ToString(heading.Value, CultureInfo.InvariantCulture)?.Trim();
                    object[] values = new object[end - 1];
                    for (int row = 1; row < end; ++row)
                    {
                        var cell = cells[row, c];
                        if (manual && cell.HasFormula) throw new InvalidDataException();
                        values[row - 1] = cell.Value switch
                        {
                            null => null,
                            bool flag => flag ? "TRUE" : "FALSE",
                            double x when double.IsFinite(x) => x,
                            string text => text,
                            _ => throw new InvalidDataException()
                        };
                    }
                    // a record of 5.4.34 or earlier has the worksheet's own numbers, a later one those without the rounding of its arithmetic
                    if (col.Hash != RunRecord.Hash(values)) values = RunRecord.Settled(new[] { values })[0];
                    result.Columns.Add(new ColumnValues
                    {
                        Title = col.Title, Values = values,
                        Changed = name != col.Title || col.Hash != RunRecord.Hash(values)
                    });
                }
                return result;
            });
        }
        catch (Exception)
        {
            return new FrameValues { Unavailable = "Open the original worksheet with the analysis range visible." };
        }
    }
}

using StatsDirect.Data;
using StatsDirect.R;
using StatsDirect.Templates;
using StatsDirect.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StatsDirect.UI
{
    /// <summary>
    /// Reads the columns a record points to, for the R script of a result: from the workbook open in the program, or from the file the
    /// record names, opened in the program if it is still there.  Each column's values come back with whether they differ from those the
    /// analysis used, by the hash kept with the result.
    /// </summary>
    internal static class FrameReader
    {
        internal static FrameValues Read(FramePointer pointer)
        {
            if (pointer == null || pointer.Columns.Count == 0)
                return new FrameValues { Unavailable = "the record names no columns" };
            string file = string.IsNullOrEmpty(pointer.Path) ? pointer.File : pointer.Path;
            StatsDirectForm form;
            try { form = SdApplication.SoleInstance.FindOrOpenGrid(file); }
            catch (Exception ex) { return new FrameValues { Unavailable = ex.Message }; }
            if (form is not IGrid grid)
                return new FrameValues { Unavailable = $"the workbook {pointer.File} is not open and was not found at {file}" };
            // Propensity Scores and Regression keeps whole worksheet columns by row number, text and blanks included.
            if (pointer.Mode == PropensityRecord.Mode)
                return PropensityRecord.Read(form as frmSpreadsheetGear, pointer);
            if (!Enum.TryParse(pointer.Mode, out DataAcquisitionMode mode) || mode == DataAcquisitionMode.NotSet)
                mode = DataAcquisitionMode.NumericReplaceMissing;
            List<WorksheetOrigin> origins = new();
            foreach (ColumnPointer column in pointer.Columns)
                origins.Add(new WorksheetOrigin(file, column.Sheet ?? pointer.Sheet, column.Column - 1, column.FirstRow - 1, column.LastRow - column.FirstRow + 1, mode, column.HasTitle, false, 0));
            DataFrame frame;
            try { frame = grid.ReadColumns(origins); }
            catch (Exception ex) { return new FrameValues { Unavailable = ex.Message }; }
            if (frame == null || frame.VariableCount != pointer.Columns.Count)
                return new FrameValues { Unavailable = $"sheet {pointer.Sheet} of {pointer.File} no longer gives {pointer.Columns.Count} columns at the recorded place" };
            FrameValues values = new();
            object[][] settled = null;
            for (int i = 0; i < frame.VariableCount; i++)
            {
                int place = i;
                IVariable variable = frame.Variables[i];
                ColumnPointer column = pointer.Columns[i];
                object[] read = RunRecord.Values(variable);
                bool moved = false, changed = column.Hash != null && RunRecord.Hash(read) != column.Hash;
                // the analysis had the column without the rounding of the worksheet's arithmetic
                if (changed && !pointer.OriginalMeasurements && RunRecord.Hash((settled ??= RunRecord.Settled(frame.Variables.Select(RunRecord.Values), null, pointer.SignedRanks))[i]) == column.Hash)
                {
                    read = settled[i];
                    changed = false;
                }
                // the analysis had the blank last cells of a further group column as missing groups
                object[] ToTheEnd(object[] own) => mode == DataAcquisitionMode.CategoryReplaceMissing
                    ? RunRecord.WithMissingAtEnd(own, column.Hash, column.LastRow - column.FirstRow + (column.HasTitle ? 0 : 1)) : null;
                if (changed && ToTheEnd(read) is { } whole)
                {
                    read = whole;
                    changed = false;
                }
                if (changed)
                {
                    // not the values the analysis used: the column may have moved along the sheet since the record was written, by result
                    // columns the analysis wrote to its left or a column inserted or removed by hand; it is looked for by its hash and title
                    IVariable ReadAt(int index)
                    {
                        try
                        {
                            DataFrame one = grid.ReadColumns(new List<WorksheetOrigin> { new WorksheetOrigin(file, column.Sheet ?? pointer.Sheet, index - 1, column.FirstRow - 1, column.LastRow - column.FirstRow + 1, mode, column.HasTitle, false, 0) });
                            return one != null && one.VariableCount > 0 ? one.Variables[0] : null;
                        }
                        catch (Exception) { return null; }
                    }
                    object[] AsUsed(IVariable v)
                    {
                        object[] own = RunRecord.Values(v);
                        if (pointer.OriginalMeasurements || RunRecord.Hash(own) == column.Hash) return own;
                        if (v.Title == column.Title && ToTheEnd(own) is { } ended) return ended;
                        object[] taken = RunRecord.Settled(new[] { own }, null, pointer.SignedRanks)[0];
                        if (RunRecord.Hash(taken) == column.Hash) return taken;
                        // or beside the columns that it was selected with, as the analysis had it
                        taken = RunRecord.Settled(frame.Variables.Select((beside, k) => k == place ? own : RunRecord.Values(beside)), null, pointer.SignedRanks)[place];
                        return RunRecord.Hash(taken) == column.Hash ? taken : own;
                    }
                    // A named source still in place may now contain a genuine
                    // one-step change. An unchanged copy elsewhere is not a move.
                    bool namedSource = pointer.OriginalMeasurements && (column.HasTitle ||
                        form is IGetCells cells && column.Title != cells.GetColumnTitle(column.Column - 1));
                    int? found = ColumnLocator.Find(column, index =>
                    {
                        IVariable v = index == column.Column ? variable : ReadAt(index);
                        if (v == null) return null;
                        return (v.Title, RunRecord.Hash(AsUsed(v)));
                    }, keepNamedSource: namedSource);
                    if (found != null && found != column.Column)
                    {
                        variable = ReadAt(found.Value) ?? variable;
                        read = AsUsed(variable);
                        changed = RunRecord.Hash(read) != column.Hash;
                        column.Column = found.Value;   // the pointer now names the column's new place, which the script's comment gives
                        moved = true;
                    }
                }
                values.Columns.Add(new ColumnValues
                {
                    Title = string.IsNullOrEmpty(column.Title) ? variable.Title : column.Title,
                    Values = read,
                    Changed = changed,
                    Moved = moved
                });
            }
            // A record saved before 5.3.7 kept the padding of unequal columns, accepted at the selection, as pointers: the hash of each
            // shorter column takes in the missing values that padded it to the longest. Such columns are padded so again, and are the
            // values the analysis used only if every one of them then has its recorded hash.
            int longest = values.Columns.Max(c => c.Values.Length);
            List<int> shorter = Enumerable.Range(0, values.Columns.Count).Where(i => values.Columns[i].Changed && values.Columns[i].Values.Length < longest).ToList();
            List<object[]> padded = shorter.Select(i => values.Columns[i].Values.Concat(new object[longest - values.Columns[i].Values.Length]).ToArray()).ToList();
            if (shorter.Count > 0 && shorter.Select((i, j) => RunRecord.Hash(padded[j]) == pointer.Columns[i].Hash).All(same => same))
                for (int j = 0; j < shorter.Count; j++)
                {
                    values.Columns[shorter[j]].Values = padded[j];
                    values.Columns[shorter[j]].Changed = false;
                }
            return values;
        }
    }
}

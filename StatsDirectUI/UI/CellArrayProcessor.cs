using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace StatsDirect.UI
{
    static class CellArrayProcessor
    {
        /// <summary>
        /// Turn the raw cell selection into a data frame with variables of the requested type selected in the requested way.
        /// </summary>
        /// <param name="cellSelection">A raw cell selection, which may very well be rectangular and with the bottom of it filled with cells that are in the sheet's used range but have never contained data.</param>
        /// <param name="mode"></param>
        /// <param name="rowLengthHint"></param>
        /// <param name="isRefill"></param>
        /// <param name="titleWasInData"></param>
        /// <param name="originGroup"></param>
        /// <param name="frameName"></param>
        /// <returns></returns>
        public static DataFrame ProcessCellArray(CellSelection cellSelection, DataAcquisitionMode mode, int rowLengthHint, bool isRefill, bool titleWasInData, int originGroup, string frameName)
            => ProcessCellArrayWithReference(cellSelection, mode, rowLengthHint, isRefill, titleWasInData, originGroup, frameName, null);

        internal static DataFrame ProcessCellArrayWithReference(CellSelection cellSelection, DataAcquisitionMode mode, int rowLengthHint, bool isRefill, bool titleWasInData, int originGroup, string frameName, WorksheetOrigin rowReference, IReadOnlyList<bool> codingRows = null)
        {
            // If we get here, the user selected some data.
            try
            {
                int rowsToMatch = rowLengthHint;
                if (!isRefill)
                    (cellSelection, rowLengthHint, rowReference) = EndTogether(cellSelection, rowLengthHint, rowReference);
                DataFrame frame;
                switch (mode)
                {
                    case DataAcquisitionMode.NumericSkipMissing:
                        frame = ProcessCellArrayNumericSkipMissing(cellSelection, mode, originGroup);
                        break;
                    case DataAcquisitionMode.NumericReplaceMissing:
                        frame = ProcessCellArrayNumericReplaceMissing(cellSelection, mode, originGroup);
                        break;
                    case DataAcquisitionMode.NumericPreserveRows:
                        frame = ProcessCellArrayNumericPreserveRows(cellSelection, rowLengthHint, isRefill, titleWasInData, originGroup);
                        if (rowLengthHint < rowsToMatch)
                            GridSelectionProcessor.NormalizeSelectedGroupHeaders(frame, rowLengthHint, rowReference, cellSelection.ColumnSelections[0].CellGetter);
                        break;
                    case DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows:
                        frame = ProcessCellArrayNumericCodingPreserveRows(cellSelection, rowLengthHint, isRefill, titleWasInData, originGroup, null, rowReference, codingRows);
                        break;
                    case DataAcquisitionMode.GroupIdentifiers:
                    case DataAcquisitionMode.CategoryReplaceMissing:
                    case DataAcquisitionMode.CategoryCombineAllColumns:
                    case DataAcquisitionMode.Text:
                        {
                            bool noVisibleRows = mode == DataAcquisitionMode.CategoryCombineAllColumns && cellSelection.TotalColumns > 0
                                && cellSelection.ColumnSelections.TrueForAll(column => { column.GetTexts(); return column.NonHiddenRowCount == 0; });
                            if (noVisibleRows)
                            {
                                frame = ProcessCellArrayCategoryCombineAllColumns(cellSelection, mode, 0, new string[0, cellSelection.TotalColumns], originGroup);
                                break;
                            }
                            bool export = mode == DataAcquisitionMode.Text && SdApplication.SoleInstance.Operation?.Name == "ExportWorksheet";
                            bool headed = mode == DataAcquisitionMode.Text && StartsAboveData(cellSelection, rowReference, rowLengthHint);
                            if (!PreprocessCellArrayGroupsOrText(cellSelection, rowLengthHint, isRefill, titleWasInData, headed, out int topRow, out string[,] hold, export))
                                return null;

                            if (DataAcquisitionMode.CategoryReplaceMissing == mode)
                                // a blank cell at the end is a missing category, as one above it is, where the columns selected so far have data beside it
                                PreprocessCellArrayCategoryReplaceMissing(topRow, hold, rowReference?.SameRows is { Length: > 0 } selected
                                    ? Math.Min(rowLengthHint, ParameterBag.RowsWithData(selected)) : 0);
                            if (DataAcquisitionMode.Text == mode)
                                frame = ProcessCellArrayText(cellSelection, mode, topRow, hold, originGroup, export, rowLengthHint);
                            else if (mode == DataAcquisitionMode.CategoryCombineAllColumns)
                                frame = ProcessCellArrayCategoryCombineAllColumns(cellSelection, mode, topRow, hold, originGroup);
                            else
                                frame = ProcessCellArrayCategoriesPerColumn(cellSelection, mode, topRow, hold, originGroup);
                        }
                        break;
                    case DataAcquisitionMode.DateReplaceMissing:
                        frame = ProcessCellArrayDateReplaceMissing(cellSelection, mode, originGroup);
                        break;
                    case DataAcquisitionMode.TextWithFormulae:
                        frame = ProcessCellArrayTextWithFormulae(cellSelection, mode, originGroup);
                        break;
                    case DataAcquisitionMode.Variant:
                        frame = ProcessCellArrayVariant(cellSelection, mode, originGroup);
                        break;
                    case DataAcquisitionMode.TextNoTitles:
                        frame = ProcessCellArrayTextNoTitles(cellSelection, mode, originGroup);
                        break;
                    case DataAcquisitionMode.NumericCodingTextToCategories:
                    case DataAcquisitionMode.NumericCodingTextToDummies:
                        frame = ProcessCellArrayNumericCodingTextToSomething(cellSelection, mode, originGroup);
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(mode), mode.ToString(), "Unknown mode");
                }
                if (null != frame)
                    frame.Name = frameName;

                // #1131: If the frame contains multiple variables, remove any that have no data.  Single variables are retained.
                // The frame says how many, so that the selection can be refused when too few columns are left.
                if (null != frame && frame.VariableCount > 1)
                {
                    List<IVariable> toRemove = new();
                    foreach (IVariable v in frame.Variables)
                        if (v.Length == 0)
                            toRemove.Add(v);
                    foreach (IVariable v in toRemove)
                        frame.Variables.Remove(v);
                    frame.ColumnsLeftOut = toRemove.Count;
                }

                return frame;
            }
            catch (ArithmeticException ex)
            {
                SdApplication.SoleInstance.FriendlyError("Internal error reading data from worksheet", ex, false);
                throw; // TODO: What is the correct behaviour here?  Merely returning null causes a infinite loop
            }
        }

        private static DataFrame ProcessCellArrayNumericCodingTextToSomething(CellSelection cellSelection, DataAcquisitionMode mode, int originGroup)
        {
            DataFrame frame = new();
            for (int c = 0; c < cellSelection.TotalColumns; c++)
            {
                CellColumnSelection ccs = cellSelection.ColumnSelections[c];
                var read = ccs.ReadDataValues();
                double[] numericValues = read.Values;

                // If there's no data in the row (for example if it's hidden), ignore the row
                if (null == numericValues)
                    continue;

                // Find the last row
                int lastNumericRow;
                for (lastNumericRow = numericValues.GetUpperBound(0); lastNumericRow >= 0; --lastNumericRow)
                    if (numericValues[lastNumericRow] != Constant.MISSING)
                        break;
                // We obtained the DataValues of the numeric values in the row, which sets the title.  Obtain the texts (remembering that the first text might be a title) and compare.
                string[] textValues = ccs.GetTextValues();
                int lastTextRow;
                for (lastTextRow = textValues.GetUpperBound(0); lastTextRow >= 0; --lastTextRow)
                    if (!string.IsNullOrWhiteSpace(textValues[lastTextRow]))
                        break;
                int lastRow = Math.Max(lastNumericRow, lastTextRow);
                bool isTextual = false, hasNumber = false, hasSeparatorLabel = false;
                for (int row = 0; row <= lastRow; row++)
                {
                    if (row < numericValues.Length && numericValues[row] != Constant.MISSING)
                    {
                        hasNumber |= numericValues[row] != Constant.MISSING * 10D && !RunRecord.Missing(numericValues[row]);
                        continue;
                    }
                    if (string.IsNullOrWhiteSpace(textValues[row]))
                        continue;
                    var issue = read.IssueAt(row);
                    if (issue == WorksheetNumberIssue.None)
                    {
                        isTextual = true;
                        break;
                    }
                    // A badly grouped number is still evidence this is a numeric column.
                    hasNumber |= issue is WorksheetNumberIssue.InvalidGrouping or WorksheetNumberIssue.OutOfRange;
                    hasSeparatorLabel |= issue == WorksheetNumberIssue.SeparatorText;
                }
                if (isTextual || !hasNumber && hasSeparatorLabel)
                {
                    ClassifierVariable variable = new();
                    variable.EnsureLength(lastRow + 1, Constant.MISSING);

                    // Code text categories as numbers
                    Dictionary<string, Group> groupsByLabel = new();
                    int nextGroupNumber = 0;

                    for (int row = 0; row <= lastRow; row++)
                    {
                        string pattern = textValues[row];
                        // Ignore missing values
                        if (string.IsNullOrEmpty(pattern) || "*".Equals(pattern))
                            continue;

                        // Enumerate categories and put results in variable
                        if (!groupsByLabel.TryGetValue(pattern, out Group probe))
                        {
                            // New group
                            probe = new Group(pattern, nextGroupNumber++);
                            groupsByLabel.Add(probe.Label, probe);
                        }
                        // By now, we have always found or created the group for this row
                        probe.NBin++;
                        variable.Data[row] = probe.Id;
                    }

                    // Fill in groups
                    variable.EnsureGroups(groupsByLabel.Count);
                    foreach (Group group in groupsByLabel.Values)
                        variable.Groups[(int)group.Id] = group;

                    // Fill in column title
                    variable.Title = ccs.ColumnTitle;
                    variable.Origin = ccs.GetWorksheetOrigin(mode, ccs.TitleIsInData, originGroup);
                    if (mode == DataAcquisitionMode.NumericCodingTextToCategories)
                    {
                        frame.Variables.Add(variable);
                    }
                    else
                    {
                        // Dummies
                        DataFrame dummyFrame = Sheet.ToDummyVariables(SdApplication.SoleInstance, variable, true);
                        if (null != dummyFrame)
                        {
                            foreach (IVariable v in dummyFrame.Variables)
                                frame.Variables.Add(v);
                        }
                        else
                            frame.Variables.Add(variable);
                    }
                }
                else
                {
                    read.RequireValidNumbers(ccs.ColumnIndex);
                    DoubleVariable variable = new(lastRow + 1, ccs.ColumnTitle);
                    for (int row = 0; row <= lastRow; row++)
                    {
                        double v = numericValues[row];
                        if (Constant.MISSING * 10D == v)
                            v = Constant.MISSING;
                        variable.Data[row] = v;
                    }
                    variable.Origin = ccs.GetWorksheetOrigin(mode, ccs.TitleIsInData, originGroup);
                    if (mode == DataAcquisitionMode.NumericCodingTextToCategories)
                    {
                        frame.Variables.Add(variable);
                    }
                    else
                    {
                        // Dummies?
                        // Look for 2-12 non-unique integer values: if so, ask if categorical and dummy them
                        Dictionary<int, Group> groupsByLabel = new();
                        bool allInteger = true;
                        int nextGroupNumber = 0;
                        double[] classifierData = new double[variable.Length];
                        for (int row = 0; row <= lastRow; row++)
                        {
                            double v = variable.Data[row];
                            if (v < int.MinValue || v > int.MaxValue || v != Math.Floor(v))
                            {
                                allInteger = false;
                                break;
                            }
                            int pattern = (int)v;
                            if (!groupsByLabel.TryGetValue(pattern, out Group probe))
                            {
                                // New group
                                probe = new Group(pattern.ToString(), nextGroupNumber++);
                                groupsByLabel.Add(pattern, probe);
                            }
                            // By now, we have always found or created the group for this row
                            probe.NBin++;
                            classifierData[row] = probe.Id;
                        }
                        if (!allInteger)
                        {
                            // Some non-integer values.  Can't be categorical.  Treat as a single variable.
                            frame.Variables.Add(variable);
                        }
                        else if (groupsByLabel.Count <= 2 || groupsByLabel.Count >= Math.Min(variable.Length, 12))
                        {
                            // All distinct, too many groups, or already binary.  Treat as a single variable.
                            frame.Variables.Add(variable);
                        }
                        else
                        {
                            ClassifierVariable cv = new() { Title = variable.Title, Data = classifierData };
                            cv.EnsureLength(variable.Data.Length);
                            cv.EnsureGroups(groupsByLabel.Count);
                            foreach (Group group in groupsByLabel.Values)
                                cv.Groups[(int)group.Id] = group;
                            DataFrame dummyFrame;
                            try
                            {
                                dummyFrame = Sheet.ToDummyVariables(SdApplication.SoleInstance, cv, true);
                            }
                            catch (TemplateOperationCancelledException ex)
                            {
                                if (ex.ShouldShowError)
                                    SdApplication.SoleInstance.Error(ex.Message, ex.Caption);
                                dummyFrame = null;
                            }
                            if (null != dummyFrame)
                            {
                                foreach (IVariable v in dummyFrame.Variables)
                                    frame.Variables.Add(v);
                            }
                            else
                            {
                                frame.Variables.Add(variable);
                            }
                        }
                    }
                }
            }
            return frame;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="cellSelection"></param>
        /// <param name="rowLengthHint"></param>
        /// <param name="isRefill"></param>
        /// <param name="titleWasInData"></param>
        /// <param name="headed">The first row is known to be a heading, from where the selection begins</param>
        /// <param name="topRow"></param>
        /// <param name="hold"></param>
        /// <returns>False if the user cancelled in response to a question (implying selection should not proceed), true otherwise.</returns>
        private static bool PreprocessCellArrayGroupsOrText(CellSelection cellSelection, int rowLengthHint, bool isRefill, bool titleWasInData, bool headed, out int topRow, out string[,] hold, bool export)
        {
            // code text categories as numbers

            // is the top row unique (i.e. not duplicated in the column data) and long?  Works out min and max lengths as a side-effect
            bool isUnique = true;
            bool isUniqueLength = true;
            bool isShort = false;
            int minRowCount = int.MaxValue;
            int maxRowCount = int.MinValue;
            for (int c = 0; c < cellSelection.TotalColumns; c++)
            {
                CellColumnSelection ccs = cellSelection.ColumnSelections[c];
                int rc = ccs.RowCount;
                if (rc < minRowCount)
                    minRowCount = rc;
                if (rc > maxRowCount)
                    maxRowCount = rc;

                string[] columnArray = ccs.GetTexts();
                string qtitle = columnArray[0];
                int qtitleLength = qtitle.Length;
                if (qtitleLength < 3)
                    isShort = true;
                for (int i = 1; i < ccs.NonHiddenRowCount; i++)
                {
                    string candidate = columnArray[i];
                    if (!string.IsNullOrWhiteSpace(candidate))
                    {
                        candidate = candidate.Trim();
                        if (candidate.Equals(qtitle))
                        {
                            isUnique = false;
                            isUniqueLength = false;
                        }
                        else if (candidate.Length == qtitleLength)
                            isUniqueLength = false;
                        if (!(isUnique || isUniqueLength))
                            break;
                    }
                }
                // If we have duplicate names, there's no point looking further
                if (!isUnique)
                    break;
            }
            if (isRefill)
                topRow = titleWasInData ? 1 : 0;
            else if (headed)
                topRow = 1;
            else if (minRowCount == maxRowCount && minRowCount == rowLengthHint)
                topRow = 0;
            else if (minRowCount == maxRowCount && minRowCount == rowLengthHint + 1)
                topRow = 1;
            else if (TopRowIsFormattedLikeTitles(cellSelection))
                topRow = 1;
            else if (TopRowReadsAsData(cellSelection))
                // Ten dates selected without their title used to be read as nine, labelled by the first: a first value that is
                // not repeated below it was taken for a title whatever it was.
                topRow = 0;
            else if (isUnique)
            {
                if (isShort && !isUniqueLength)
                {
                    using (new DefaultCursor())
                    {
                        switch (
                            SdApplication.SoleInstance.MsgboxX(
                                "Does the top row of your selection contain titles?",
                                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question,
                                "Worksheet Categorical Data Selection", true))
                        {
                            case DialogResult.Yes:
                                topRow = 1;
                                break;
                            case DialogResult.Cancel:
                                topRow = 0;
                                hold = null;
                                return false;
                            default:
                                topRow = 0;
                                break;
                        }
                    }
                }
                else
                {
                    topRow = 1;
                }
            }
            else
            {
                topRow = 0;
            }

            // At this point, we know whether we have titles or not.  Now obtain our data strings.
            hold = new string[cellSelection.LongestRowCount, cellSelection.TotalColumns];
            for (int c = 0; c < cellSelection.TotalColumns; c++)
            {
                CellColumnSelection ccs = cellSelection.ColumnSelections[c];
                // get text not entry because we want formulae translated
                string[] columnArray = ccs.GetTexts();
                int rx = 0;
                for (int i = 0; i < ccs.NonHiddenRowCount; i++)
                {
                    string t = columnArray[i];
                    string bufr = null == t ? string.Empty : export ? t : t.Trim();
                    hold[rx++, c] = bufr;
                }
                // Fill in blanks for any rows that have been filtered out
                while (rx < cellSelection.LongestRowCount)
                    hold[rx++, c] = string.Empty;
            }
            return true;
        }

        /// <param name="rows">The rows that have a category or a missing one in any case.</param>
        private static void PreprocessCellArrayCategoryReplaceMissing(int topRow, string[,] hold, int rows)
        {

            // Include missing values
            // Updated to match DeJagger by PJC July 2008, from code by IEB Sep 2007
            int lrow = Math.Max(0, Math.Min(topRow + rows - 1, hold.GetUpperBound(0)));
            for (int c = 0; c <= hold.GetUpperBound(1); c++)
            {
                int r;
                for (r = hold.GetUpperBound(0); r >= topRow; --r)
                {
                    if (hold[r, c].Length > 0 && !Formatting.ASTERISK.Equals(hold[r, c]))
                        break;
                }
                if (r > lrow)
                    lrow = r;
            }
            // At this point, lrow is the index of the last row that contains data.
            for (int c = 0; c <= hold.GetUpperBound(1); c++)
            {
                for (int r = lrow; r >= topRow; --r)
                {
                    if (hold[r, c].Length > 0)
                    {
                        if (Formatting.ASTERISK.Equals(hold[r, c]))
                            hold[r, c] = Formatting.MISSINGLABEL;
                    }
                    else
                    {
                        hold[r, c] = Formatting.MISSINGLABEL;
                    }
                }
            }
        }

        private static DataFrame ProcessCellArrayNumericSkipMissing(CellSelection cellSelection, DataAcquisitionMode mode, int originGroup)
        {
            DataFrame frame = new();

            // read in the cells, skipping any missing data
            for (int c = 0; c < cellSelection.TotalColumns; c++)
            {
                CellColumnSelection ccs = cellSelection.ColumnSelections[c];
                double[] values = ccs.GetDataValues();

                // If there's no data in the row (for example if it's hidden), ignore the row
                if (null == values)
                    continue;

                DoubleVariable variable = new(values.Length, ccs.ColumnTitle);

                // Eliminate MISSING values by copying, then truncating the array
                int size = 0;
                foreach (double v in values)
                    if (!RunRecord.Missing(v))
                        variable.Data[size++] = v;

                if (size < 1)
                {
                    if (cellSelection.ReadAgain)
                        return null;
                    using (new DefaultCursor())
                    {
                        SdApplication.SoleInstance.MsgboxX("You must select numerical data for this function", MessageBoxButtons.OK, MessageBoxIcon.Exclamation, "Worksheet Data Selection", true);
                    }
                    return null;
                }
                variable.Origin = ccs.GetWorksheetOrigin(mode, ccs.TitleIsInData, originGroup);
                variable.TruncateDataToLength(size);
                frame.Variables.Add(variable);
            }
            return frame;
        }

        /// <summary>Selections that are matched by row need not end at the same row where the cells below are empty: one of them can be a whole
        /// column, or can have been dragged past its last value. Where they start together, and every cell below the first of their ends is
        /// empty in all of them, this gives the new selection down to that end, and the rows that it then has to match. Otherwise nothing changes.</summary>
        private static (CellSelection Selection, int Rows, WorksheetOrigin Reference) EndTogether(CellSelection selection, int rows, WorksheetOrigin reference)
        {
            if (rows < 1 || reference == null || selection.TotalColumns == 0)
                return (selection, rows, reference);
            CellColumnSelection any = selection.ColumnSelections[0];
            var here = new WorksheetOrigin(any.WorkbookPath, any.WorksheetName, any.ColumnIndex, any.RowIndex, any.RowCount, reference.Mode, false, false, 0);
            if (WorksheetDataRows(reference, rows, any.CellGetter, here) is not int[] required
                || selection.ColumnSelections.TrueForAll(column => column.RowCount > 0 && column.RowIndex + column.RowCount - 1 == required[^1]))
                return (selection, rows, reference);
            // The values of each column start in the first of those rows, or one row further down the selection where that begins with a heading.
            var columns = new List<(CellColumnSelection Column, int[] Visible, int First)>();
            foreach (CellColumnSelection column in selection.ColumnSelections)
            {
                int[] visible = columns.Count > 0 && column.RowIndex == columns[0].Column.RowIndex && column.RowCount == columns[0].Column.RowCount ? columns[0].Visible
                    : column.CellGetter.GetVisibleRowIndices(column.ColumnIndex, column.RowIndex, column.RowIndex + column.RowCount - 1);
                int first = Array.IndexOf(visible, required[0], 0, Math.Min(2, visible.Length));
                if (first < 0)
                    return (selection, rows, reference);
                columns.Add((column, visible, first));
            }
            int end = Math.Min(rows, columns.Min(column => column.Visible.Length - column.First));
            foreach (var (column, visible, first) in columns)
                if (!visible.AsSpan(first, end).SequenceEqual(required.AsSpan(0, end))
                    || visible.Length > first + end && !AreEmpty(column.CellGetter, column.ColumnIndex, visible[first + end], visible[^1]))
                    return (selection, rows, reference);
            if (end < rows && !CanEndAfter(end, required, reference, any.CellGetter, here))
                return (selection, rows, reference);
            var ended = new CellSelection { ColumnSelections = columns.ConvertAll(c => c.Column.FirstRows(c.Visible[c.First + end - 1] - c.Column.RowIndex + 1)) };
            ended.LongestRowCount = ended.ColumnSelections.Max(column => column.RowCount);
            if (end < rows)
                (reference = reference.Copy()).EndAfter(end, required);
            return (ended, end, reference);
        }

        /// <summary>Whether the columns selected so far for the rows of this reference can end after so many of them: they are on the sheet that
        /// <paramref name="cells"/> reads, that of <paramref name="onSheet"/>, and their cells in the rows below are empty.</summary>
        internal static bool CanEndAfter(int count, int[] rows, WorksheetOrigin reference, IGetCells cells, WorksheetOrigin onSheet) =>
            reference.SameRows is { Length: > 0 } selected && !string.IsNullOrWhiteSpace(onSheet.WorkbookPath) && !string.IsNullOrWhiteSpace(onSheet.WorksheetName)
            && Array.TrueForAll(selected, variable => variable.Origin is WorksheetOrigin origin
                && string.Equals(origin.WorkbookPath, onSheet.WorkbookPath, StringComparison.OrdinalIgnoreCase)
                && string.Equals(origin.WorksheetName, onSheet.WorksheetName, StringComparison.OrdinalIgnoreCase)
                && AreEmpty(cells, origin.Column, rows[count], rows[^1]));

        internal static bool AreEmpty(IGetCells cells, int column, int firstRow, int lastRow)
        {
            (object[,] values, int count) = cells.GetCellObjects(column, firstRow, lastRow);
            for (int row = 0; row < count; row++)
                if (values[row, 0] != null)
                    return false;
            return true;
        }

        /// <summary>Whether every column begins in the worksheet row above the first row of the data that it belongs to, where a heading stands.
        /// Labels can be fewer than the rows selected for the numbers, so that their count does not show it.</summary>
        private static bool StartsAboveData(CellSelection selection, WorksheetOrigin reference, int requiredRows)
        {
            if (reference == null || selection.ColumnSelections.Count == 0)
                return false;
            int[] required = WorksheetDataRows(reference, requiredRows, selection.ColumnSelections[0].CellGetter, reference);
            return required != null && selection.ColumnSelections.TrueForAll(column => column.RowIndex == required[0] - 1
                && string.Equals(column.WorkbookPath, reference.WorkbookPath, StringComparison.OrdinalIgnoreCase)
                && string.Equals(column.WorksheetName, reference.WorksheetName, StringComparison.OrdinalIgnoreCase));
        }

        private static DataFrame ProcessCellArrayText(CellSelection cellSelection, DataAcquisitionMode mode, int topRow, string[,] hold, int originGroup, bool export, int requiredRows)
        {
            DataFrame frame = new();
            for (int c = 0; c < cellSelection.TotalColumns; c++)
            {
                CellColumnSelection ccs = cellSelection.ColumnSelections[c];
                int totRows = ccs.RowCount;
                // Remove any trailing blanks from the selection, as far as the rows that it has to match
                while (totRows > topRow + requiredRows && hold[totRows - 1, c].Length == 0)
                    totRows--;

                string title = 0 == topRow
                                   ? ccs.GetColumnTitle()
                                   : export ? ccs.GetFirstCellText() : ccs.GetFirstCellText().Trim();
                if (totRows > topRow || !string.IsNullOrEmpty(title))
                {
                    StringVariable variable = new(totRows - topRow, title);
                    int size = 0;
                    for (int r = topRow; r < totRows; r++)
                        variable.Data[size++] = hold[r, c];

                    variable.Origin = ccs.GetWorksheetOrigin(mode, topRow > 0, originGroup);
                    frame.Variables.Add(variable);
                }
            }
            return frame;
        }

        private static DataFrame ProcessCellArrayCategoryCombineAllColumns(CellSelection cellSelection, DataAcquisitionMode mode, int topRow, string[,] hold, int originGroup)
        {
            // The strings are packed to visible rows. Do not turn hidden rows into extra missing identifiers.
            int totRows = 0;
            foreach (CellColumnSelection column in cellSelection.ColumnSelections)
                totRows = Math.Max(totRows, column.NonHiddenRowCount);
            int totCols = cellSelection.TotalColumns;
            string[] foundwhat = new string[totRows];
            int[] nbin = new int[totRows];
            int found = 0;
            int size = 0;
            ClassifierVariable variable = new();
            for (int r = topRow; r < totRows; r++)
            {
                // Build the pattern for row r
                StringBuilder patternBuilder = new();
                for (int c = 0; c < totCols; c++)
                {
                    if (null == hold[r, c] || hold[r, c].Length == 0 || "*".Equals(hold[r, c]) || Formatting.MISSINGLABEL.Equals(hold[r, c]))
                    {
                        // Make the row pattern empty if any data are missing (the label of a missing value is missing too)
                        patternBuilder.Length = 0;
                        break;
                    }
                    // Allow neat string pattern for later bin naming purposes
                    if (c > 0)
                        patternBuilder.Append(", ");
                    patternBuilder.Append(hold[r, c]);
                }
                string pattern = patternBuilder.ToString();

                // A row without an identifier keeps its place as a missing identifier, so that the variable is as long as the range
                // and the data selected beside it stay beside their rows (such rows used to be left out, so that the identifiers
                // were fewer than the rows, and a data selection cut to their number was paired with the wrong rows)
                if (pattern.Length == 0)
                {
                    size++;
                    variable.EnsureLength(size);
                    variable.Data[size - 1] = Constant.MISSING;
                }
                // Enumerate categories and put results in variable
                else
                {
                    bool wasFound = false;
                    for (int i = 0; i < found; i++)
                    {
                        if (pattern.Equals(foundwhat[i]))
                        {
                            wasFound = true;
                            size++;
                            variable.EnsureLength(size);
                            variable.Data[size - 1] = i;
                            nbin[i]++;
                            break;
                        }
                    }
                    if (!wasFound)
                    {
                        nbin[found] = 1;
                        foundwhat[found] = pattern;
                        size++;
                        variable.EnsureLength(size);
                        variable.Data[size - 1] = found;
                        found++;
                    }
                }
            }

            // fill in column details
            variable.EnsureGroups(found);
            for (int i = 0; i < found; i++)
            {
                Group group = new(foundwhat[i], i);
                group.NBin = nbin[i];
                variable.Groups[i] = group;
            }

            // column title is a hybrid of all columns
            StringBuilder titleBuilder = new();
            for (int c = 0; c < totCols; c++)
            {
                CellColumnSelection ccs = cellSelection.ColumnSelections[c];
                if (c > 0)
                    titleBuilder.Append(", ");
                titleBuilder.Append(0 == topRow
                                        ? ccs.GetColumnTitle()
                                        : ccs.GetFirstCellText().Trim());
            }
            variable.Title = titleBuilder.ToString();
            // TODO: This origin is incorrect; it should include all the columns that were combined, and it doesn't.
            variable.Origin = cellSelection.ColumnSelections[0].GetWorksheetOrigin(mode, topRow > 0, originGroup);
            return new DataFrame(variable);
        }

        private static DataFrame ProcessCellArrayCategoriesPerColumn(CellSelection cellSelection, DataAcquisitionMode mode, int topRow, string[,] hold, int originGroup)
        {
            DataFrame frame = new();

            // Modes 3, 4 or 6: categories per column
            for (int c = 0; c < cellSelection.TotalColumns; c++)
            {
                CellColumnSelection ccs = cellSelection.ColumnSelections[c];
                int totRows = ccs.RowCount;
                string[] foundwhat = new string[totRows];
                int[] nbin = new int[totRows];
                int found = 0;
                int size = 0;
                ClassifierVariable variable = new();
                frame.Variables.Add(variable);
                for (int r = topRow; r < totRows; r++)
                {
                    string pattern = hold[r, c];
                    // Ignore missing values
                    if (string.IsNullOrEmpty(pattern) || "*".Equals(pattern))
                        continue;

                    // Enumerate categories and put results in variable
                    bool wasFound = false;
                    for (int i = 0; i < found; i++)
                    {
                        if (pattern.Equals(foundwhat[i]))
                        {
                            wasFound = true;
                            size++;
                            variable.EnsureLength(size);
                            if (pattern.Contains(Formatting.MISSINGLABEL))
                                variable.Data[size - 1] = Constant.MISSING;
                            else
                                variable.Data[size - 1] = i;
                            nbin[i]++;
                            break;
                        }
                    }
                    if (!wasFound)
                    {
                        foundwhat[found] = pattern;
                        size++;
                        variable.EnsureLength(size);
                        if (pattern.Contains(Formatting.MISSINGLABEL))
                            variable.Data[size - 1] = Constant.MISSING;
                        else
                            variable.Data[size - 1] = found;
                        nbin[found] = 1;
                        found++;
                    }
                }

                // Fill in column details
                variable.EnsureGroups(found);
                for (int i = 0; i < found; i++)
                {
                    Group group = new(foundwhat[i], i);
                    group.NBin = nbin[i];
                    variable.Groups[i] = group;
                }

                // Fill in column title
                variable.Title = 0 == topRow
                                     ? ccs.GetColumnTitle()
                                     : ccs.GetFirstCellText().Trim();
                variable.Origin = ccs.GetWorksheetOrigin(mode, topRow > 0, originGroup);
                // Each row down to the last category has a value, a blank cell that of a missing one: with no row hidden the first row places them all.
                if (mode == DataAcquisitionMode.CategoryReplaceMissing && variable.Origin is WorksheetOrigin { WasFiltered: false } origin)
                    origin.FirstDataRow = ccs.RowIndex + topRow;
            }
            return frame;
        }

        private static DataFrame ProcessCellArrayNumericPreserveRows(CellSelection cellSelection, int rowLengthHint, bool isRefill, bool titleWasInData, int originGroup)
        {
            DataFrame frame = new();
            foreach (CellColumnSelection column in cellSelection.ColumnSelections)
            {
                var (variable, _, read, offset) = ReadSelectedNumericColumn(column, rowLengthHint, isRefill, titleWasInData, originGroup, false);
                read.RequireValidNumbers(column.ColumnIndex, offset);
                if (variable != null)
                    frame.Variables.Add(variable);
            }
            return frame;
        }

        private static (DoubleVariable Variable, string[] Texts, WorksheetNumericValues Read, int Offset) ReadSelectedNumericColumn(
            CellColumnSelection column, int rowLengthHint, bool isRefill, bool titleWasInData, int originGroup, bool includeTexts = true)
        {
            var read = column.ReadSelectedDataValues();
            double[] selected = read.Values;
            if (selected == null)
                return (null, null, read, 0);
            string[] texts = column.GetTexts();
            string first = selected.Length > 0 && texts.Length > 0 ? (texts[0] ?? string.Empty).Trim() : string.Empty;
            // A count hint, when supplied, must agree with an optional selected title.
            // Matched columns have no count hint yet; only genuine text can be their selected header.
            bool hasTitle = isRefill ? titleWasInData : (rowLengthHint == 0 || selected.Length == rowLengthHint + 1)
                && first.Length > 0 && selected[0] == Constant.MISSING
                && read.IssueAt(0) is not (WorksheetNumberIssue.InvalidGrouping or WorksheetNumberIssue.OutOfRange) && !IsMissingRowText(first);
            int offset = hasTitle && selected.Length > 0 && column.FirstSelectedRowIsVisible() ? 1 : 0;
            double[] values = new double[selected.Length - offset];
            string[] dataTexts = includeTexts ? new string[values.Length] : null;
            for (int row = 0; row < values.Length; row++)
            {
                double value = selected[row + offset];
                values[row] = value == Constant.MISSING * 10D || double.IsNaN(value) ? Constant.MISSING : value;
                if (dataTexts != null)
                    dataTexts[row] = row + offset < texts.Length ? texts[row + offset] ?? string.Empty : string.Empty;
            }
            var variable = new DoubleVariable(values, column.ColumnTitle)
            {
                // Numeric columns have already made their continuous/header decisions; replay must not ask again.
                Origin = column.GetWorksheetOrigin(DataAcquisitionMode.NumericPreserveRows, hasTitle, originGroup)
            };
            if (read.PossibleCancellations != null)
                variable.PossibleCancellations = read.PossibleCancellations.Where(p => p.Key >= offset).ToDictionary(p => p.Key - offset, p => p.Value);
            if (read.DecimalCalculations != null)
                variable.DecimalCalculations = read.DecimalCalculations.Where(p => p.Key >= offset).ToDictionary(p => p.Key - offset, p => p.Value);
            return (variable, dataTexts, read, offset);
        }

        /// <summary>The zero-based worksheet rows of an acquired column's data values, in order, or null when its origin cannot say:
        /// no worksheet range, padded values, or hidden rows that were not mapped when the values were read. Categories combined
        /// across columns, such as matched sets or strata, keep their visible rows in order, so those rows can be found again with
        /// <paramref name="cells"/> when the origin is on the sheet of <paramref name="onSheet"/>, an origin on the sheet that
        /// <paramref name="cells"/> reads. A column read without keeping its rows aligned is placed by the first data row that its
        /// reader recorded; without one its rows are not known, since its origin then marks only a heading found above the
        /// selection.</summary>
        internal static int[] WorksheetDataRows(WorksheetOrigin origin, int length, IGetCells cells = null, WorksheetOrigin onSheet = null)
        {
            if (origin == null || origin.WasPadded || origin.TopRow < 0 || origin.Rows < 1 || length < 1)
                return null;
            if (origin.DataRowIndices != null)
                return origin.DataRowIndices.Length == length ? origin.DataRowIndices : null;
            if (origin.FirstDataRow >= 0)
            {
                if (origin.WasFiltered || origin.FirstDataRow < origin.TopRow || (long)origin.FirstDataRow + length > (long)origin.TopRow + origin.Rows)
                    return null;
                int[] placed = new int[length];
                for (int i = 0; i < length; i++)
                    placed[i] = origin.FirstDataRow + i;
                return placed;
            }
            if (!HeadingIsFirstSelectedRow(origin.Mode))
                return null;
            if (origin.WasFiltered)
            {
                if (origin.Mode != DataAcquisitionMode.CategoryCombineAllColumns || cells == null || onSheet == null
                    || string.IsNullOrWhiteSpace(origin.WorkbookPath) || string.IsNullOrWhiteSpace(origin.WorksheetName)
                    || !string.Equals(origin.WorkbookPath, onSheet.WorkbookPath, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(origin.WorksheetName, onSheet.WorksheetName, StringComparison.OrdinalIgnoreCase))
                    return null;
                // The first visible row is the heading when one was read, as when the values were packed to the visible rows.
                int[] visible = cells.GetVisibleRowIndices(origin.Column, origin.TopRow, origin.TopRow + origin.Rows - 1);
                int skip = origin.HasTitle ? 1 : 0;
                return visible.Length - skip == length ? visible[skip..] : null;
            }
            int first = origin.TopRow + (origin.HasTitle ? 1 : 0);
            if ((long)origin.TopRow + origin.Rows - first != length)
                return null;
            int[] rows = new int[length];
            for (int i = 0; i < length; i++)
                rows[i] = first + i;
            return rows;
        }

        /// <summary>True for the readers whose origin marks a heading only when it is the first selected row: the row-aligned
        /// numeric readers and the category and text readers.</summary>
        private static bool HeadingIsFirstSelectedRow(DataAcquisitionMode mode) => mode is DataAcquisitionMode.NumericPreserveRows
            or DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows or DataAcquisitionMode.GroupIdentifiers
            or DataAcquisitionMode.CategoryReplaceMissing or DataAcquisitionMode.CategoryCombineAllColumns or DataAcquisitionMode.Text;

        /// <summary>The zero-based worksheet row read as the heading of an acquired column whose data rows are known, or -1: the
        /// nearest visible selected row above its first data row, when a heading was read.</summary>
        internal static int WorksheetHeadingRow(WorksheetOrigin origin, int[] dataRows, IGetCells cells)
        {
            if (origin == null || !origin.HasTitle || dataRows == null || dataRows.Length == 0)
                return -1;
            for (int row = dataRows[0] - 1; row >= origin.TopRow; row--)
                if (cells == null || cells.GetCellObjects(origin.Column, row, row).Item2 > 0)
                    return row;
            return -1;
        }

        /// <summary>Read aligned predictors before asking how any categorical values should be coded.</summary>
        internal static DataFrame ProcessCellArrayNumericCodingPreserveRows(CellSelection cellSelection, int rowLengthHint, bool isRefill, bool titleWasInData, int originGroup, ITemplateHost host = null, WorksheetOrigin rowReference = null, IReadOnlyList<bool> codingRows = null)
        {
            var predictors = new List<(int Column, DoubleVariable Numeric, string[] Texts, WorksheetNumericValues Read, int Offset)>(cellSelection.TotalColumns);
            foreach (CellColumnSelection column in cellSelection.ColumnSelections)
            {
                var (numeric, texts, read, offset) = ReadSelectedNumericColumn(column, rowLengthHint, isRefill, titleWasInData, originGroup);
                if (numeric == null)
                    continue;
                int beforeNormalization = numeric.Length;
                GridSelectionProcessor.NormalizeSelectedGroupHeaders(new DataFrame(numeric), rowLengthHint, rowReference, column.CellGetter);
                if (numeric.Length != beforeNormalization)
                {
                    // The shared positive-origin guard proved that this was an empty selected header.
                    string[] dataTexts = new string[numeric.Length];
                    int removedHeaderRows = beforeNormalization - numeric.Length;
                    Array.Copy(texts, removedHeaderRows, dataTexts, 0, dataTexts.Length);
                    texts = dataTexts;
                    offset += removedHeaderRows;
                }

                if (rowLengthHint > 0 && numeric.Length != rowLengthHint)
                    throw new WorksheetPredictorRowCountException(column.ColumnIndex, numeric.Length, rowLengthHint);
                // A count cannot show a range one row out, such as one that reads the heading as data and stops a row short.
                // Where the worksheet rows of both are known, the predictor must cover the rows of the selection it is matched to.
                if (rowLengthHint > 0 && WorksheetDataRows(rowReference, rowLengthHint, column.CellGetter, numeric.Origin as WorksheetOrigin) is int[] requiredRows
                    && WorksheetDataRows(numeric.Origin as WorksheetOrigin, numeric.Length) is int[] dataRows
                    && !dataRows.AsSpan().SequenceEqual(requiredRows))
                    throw new WorksheetPredictorRowsException(column.ColumnIndex, offset > 0 ? column.RowIndex : -1, dataRows, requiredRows);
                predictors.Add((column.ColumnIndex, numeric, texts, read, offset));
            }

            // Validate every input before opening any of the categorical coding dialogs.
            DataFrame frame = new();
            bool CanCode(int row) => codingRows == null || row < codingRows.Count && codingRows[row];
            foreach (var (column, numeric, texts, read, offset) in predictors)
            {
                bool textual = false, hasNumber = false, hasSeparatorLabel = false;
                for (int row = 0; row < numeric.Length; row++)
                {
                    if (!CanCode(row))
                        continue;
                    if (numeric.Data[row] != Constant.MISSING)
                    {
                        hasNumber |= !RunRecord.Missing(numeric.Data[row]);
                        continue;
                    }
                    if (string.IsNullOrWhiteSpace(texts[row]) || IsMissingRowText(texts[row].Trim()))
                        continue;
                    var issue = read.IssueAt(row + offset);
                    if (issue == WorksheetNumberIssue.None)
                    {
                        textual = true;
                        break;
                    }
                    hasNumber |= issue is WorksheetNumberIssue.InvalidGrouping or WorksheetNumberIssue.OutOfRange;
                    hasSeparatorLabel |= issue == WorksheetNumberIssue.SeparatorText;
                }
                textual |= !hasNumber && hasSeparatorLabel;
                if (!textual)
                    read.RequireValidNumbers(column, offset, codingRows);

                ClassifierVariable classifier = new() { Title = numeric.Title };
                classifier.EnsureLength(numeric.Length, Constant.MISSING);
                Dictionary<string, Group> groupsByLabel = new();
                bool allInteger = true;
                int observed = 0;
                for (int row = 0; row < numeric.Length; row++)
                {
                    if (!CanCode(row)) continue;
                    double value = numeric.Data[row];
                    string pattern;
                    if (textual)
                    {
                        pattern = texts[row];
                        if (string.IsNullOrWhiteSpace(pattern) || IsMissingRowText(pattern.Trim()))
                            continue;
                    }
                    else
                    {
                        if (value == Constant.MISSING)
                            continue;
                        if (value < int.MinValue || value > int.MaxValue || value != Math.Floor(value))
                        {
                            allInteger = false;
                            break;
                        }
                        pattern = ((int)value).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    }
                    observed++;
                    if (!groupsByLabel.TryGetValue(pattern, out Group group))
                    {
                        group = new Group(pattern, groupsByLabel.Count);
                        groupsByLabel.Add(pattern, group);
                    }
                    group.NBin++;
                    classifier.Data[row] = group.Id;
                }
                // Missing tails do not turn a set of distinct numeric values into repeated categories.
                bool askForCoding = textual || allInteger && groupsByLabel.Count > 2 && groupsByLabel.Count < Math.Min(observed, 12);
                if (!askForCoding)
                {
                    frame.Variables.Add(numeric);
                    continue;
                }
                classifier.EnsureGroups(groupsByLabel.Count);
                foreach (Group group in groupsByLabel.Values)
                    classifier.Groups[(int)group.Id] = group;
                DataFrame dummies = Sheet.ToDummyVariables(host ?? SdApplication.SoleInstance, classifier, !textual);
                if (dummies == null)
                {
                    read.RequireValidNumbers(column, offset, codingRows);
                    frame.Variables.Add(numeric);
                }
                else
                    foreach (IVariable variable in dummies.Variables)
                        frame.Variables.Add(variable); // Expanded columns retain the existing entered-data snapshot contract.
            }
            return frame;
        }

        internal static bool IsMissingRowText(string text) => text == "*" || text == "."
            || text.Equals("MISSING", StringComparison.OrdinalIgnoreCase)
            || text.Equals(Formatting.MISSINGLABEL, StringComparison.OrdinalIgnoreCase)
            || text.Equals("NA", StringComparison.OrdinalIgnoreCase)
            || text.Equals("N/A", StringComparison.OrdinalIgnoreCase)
            || text.Equals("NaN", StringComparison.OrdinalIgnoreCase)
            || text.Equals("NULL", StringComparison.OrdinalIgnoreCase);

        private static DataFrame ProcessCellArrayNumericReplaceMissing(CellSelection cellSelection, DataAcquisitionMode mode, int originGroup)
        {
            DataFrame frame = new();

            // Read in the cells replacing missing data with Constant.MISSING
            for (int c = 0; c < cellSelection.TotalColumns; c++)
            {
                CellColumnSelection ccs = cellSelection.ColumnSelections[c];
                double[] values = ccs.GetDataValues();

                // If there's no data in the row (for example if it's hidden), ignore the row
                if (null == values)
                    continue;

                // Find the last row
                int lrow;
                for (lrow = values.GetUpperBound(0); lrow >= 0; lrow--)
                    if (values[lrow] != Constant.MISSING)
                        break;

                DoubleVariable variable = new(lrow + 1, ccs.ColumnTitle);
                frame.Variables.Add(variable);

                var read = ccs.ReadDataValues();
                variable.PossibleCancellations = read.PossibleCancellations;
                variable.DecimalCalculations = read.DecimalCalculations;
                variable.Data = new double[lrow + 1];
                for (int row = 0; row <= lrow; row++)
                {
                    double v = values[row];
                    if (Constant.MISSING * 10D == v)
                        v = Constant.MISSING;
                    variable.Data[row] = v;
                }
                variable.Origin = ccs.GetWorksheetOrigin(mode, ccs.TitleIsInData, originGroup);
            }
            return frame;
        }

        private static DataFrame ProcessCellArrayDateReplaceMissing(CellSelection cellSelection, DataAcquisitionMode mode, int originGroup)
        {
            DataFrame frame = new();
            // Read in the cells replacing missing data with Constant.MISSING
            for (int c = 0; c < cellSelection.TotalColumns; c++)
            {
                CellColumnSelection ccs = cellSelection.ColumnSelections[c];
                ccs.ReadDatesTypedAsTextAsData();

                DateTime[] values = ccs.GetDateValues();

                // Find the last row
                int lrow;
                for (lrow = values.GetUpperBound(0); lrow >= 0; lrow--)
                    if (values[lrow] != DateTime.MinValue)
                        break;

                int r = 0;
                GenericVariable<DateTime> variable = new DateVariable(lrow + 1, ccs.ColumnTitle);
                for (int row = 0; row <= lrow; row++)
                    variable.Data[r++] = values[row];
                variable.Origin = ccs.GetWorksheetOrigin(mode, ccs.TitleIsInData, originGroup);
                frame.Variables.Add(variable);
            }
            return frame;
        }

        private static DataFrame ProcessCellArrayTextWithFormulae(CellSelection cellSelection, DataAcquisitionMode mode, int originGroup)
        {
            DataFrame frame = new();
            int longestColumnLengthSoFar = 0;
            for (int c = 0; c < cellSelection.TotalColumns; c++)
            {
                CellColumnSelection ccs = cellSelection.ColumnSelections[c];
                string[] formulae = ccs.GetFormulae();
                // Trim any hidden rows before returning the variable - optimised for the very common case that there aren't any
                if (ccs.NonHiddenRowCount != formulae.Length)
                {
                    string[] temp = new string[ccs.NonHiddenRowCount];
                    Array.Copy(formulae, temp, ccs.NonHiddenRowCount);
                    formulae = temp;
                }
                int lastNonBlank = formulae.Length;
                while (lastNonBlank > 0 && string.IsNullOrWhiteSpace(formulae[lastNonBlank - 1]))
                    --lastNonBlank;
                longestColumnLengthSoFar = Math.Max(longestColumnLengthSoFar, lastNonBlank);
                StringVariable variable = new(formulae, null);
                IOrigin origin = ccs.GetWorksheetOrigin(mode, false, originGroup);
                variable.Origin = origin;
                frame.Variables.Add(variable);
            }
            foreach (IVariable variable in frame.Variables)
                variable.TruncateDataToLength(longestColumnLengthSoFar);
            return frame;
        }

        private static DataFrame ProcessCellArrayVariant(CellSelection cellSelection, DataAcquisitionMode mode, int originGroup)
        {
            DataFrame frame = new();
            for (int c = 0; c < cellSelection.TotalColumns; c++)
            {
                CellColumnSelection ccs = cellSelection.ColumnSelections[c];

                object[,] raw = ccs.GetObjects();
                int nonHiddenDataRowCount = ccs.NonHiddenDataRowCount;
                // Avoid copying titles if they've been identified as titles.
                int offset = ccs.NonHiddenRowCount - ccs.NonHiddenDataRowCount;
                while (nonHiddenDataRowCount > 0 && null == raw[nonHiddenDataRowCount - 1 + offset, 0])
                    --nonHiddenDataRowCount;
                bool allNumeric = true;
                for (int i = 0; i < nonHiddenDataRowCount; i++)
                {
                    object victim = raw[i + offset, 0];
                    if (!(null == victim || victim is double))
                        allNumeric = false;
                }
                IVariable variable;
                if (allNumeric)
                {
                    double[] cooked = new double[nonHiddenDataRowCount];
                    Array.Copy(ccs.GetDataValues(), cooked, cooked.Length);
                    variable = new DoubleVariable(cooked, ccs.ColumnTitle);
                }
                else
                {
                    object[] cooked = new object[nonHiddenDataRowCount];
                    for (int i = 0; i < nonHiddenDataRowCount; i++)
                        cooked[i] = raw[i + offset, 0];
                    variable = new VariantVariable(cooked, ccs.ColumnTitle);
                }
                IOrigin origin = ccs.GetWorksheetOrigin(mode, false, originGroup);
                variable.Origin = origin;
                frame.Variables.Add(variable);
            }
            return frame;
        }

        private static DataFrame ProcessCellArrayTextNoTitles(CellSelection cellSelection, DataAcquisitionMode mode, int originGroup)
        {
            DataFrame frame = new();
            int longestColumnLengthSoFar = 0;
            for (int c = 0; c < cellSelection.TotalColumns; c++)
            {
                CellColumnSelection ccs = cellSelection.ColumnSelections[c];
                string[] texts = ccs.GetTexts();
                // Trim any hidden rows before returning the variable - optimised for the very common case that there aren't any
                if (ccs.NonHiddenRowCount != texts.Length)
                {
                    string[] temp = new string[ccs.NonHiddenRowCount];
                    Array.Copy(texts, temp, ccs.NonHiddenRowCount);
                    texts = temp;
                }
                int lastNonBlank = texts.Length;
                while (lastNonBlank > 0 && string.IsNullOrWhiteSpace(texts[lastNonBlank - 1]))
                    --lastNonBlank;
                longestColumnLengthSoFar = Math.Max(longestColumnLengthSoFar, lastNonBlank);
                StringVariable variable = new(texts, null)
                {
                    Origin = ccs.GetWorksheetOrigin(mode, false, originGroup)
                };
                frame.Variables.Add(variable);
            }
            foreach (IVariable variable in frame.Variables)
                variable.TruncateDataToLength(longestColumnLengthSoFar);
            return frame;
        }

        private static bool TopRowIsFormattedLikeTitles(CellSelection cellSelection)
        {
            foreach (CellColumnSelection probe in cellSelection.ColumnSelections)
                if (!probe.TopIsFormattedLikeATitle())
                    return false;
            return true;
        }

        /// <summary>Whether the first visible cell of every selected column is a value of the kind found below it: a number (a
        /// date in a worksheet cell is one) above another number, or text that reads as a date above other such text. A title
        /// is text that is neither, as it is for a numeric selection, so such a selection was made without its titles and keeps
        /// its first row. A number or a date above values of another kind (a year above category names) may still be a title,
        /// and is left to the rules that follow; so is a selection in which only some of the columns start so.</summary>
        private static bool TopRowReadsAsData(CellSelection cellSelection)
        {
            if (cellSelection.TotalColumns == 0)
                return false;
            foreach (CellColumnSelection column in cellSelection.ColumnSelections)
            {
                object[,] cells = column.GetObjects();
                int rows = Math.Min(column.NonHiddenRowCount, cells.GetLength(0));
                CellValueKind kind = rows > 1 ? KindOfValue(cells[0, 0]) : CellValueKind.Other;
                if (kind == CellValueKind.Other)
                    return false;
                bool again = false;
                for (int row = 1; row < rows && !again; row++)
                    again = KindOfValue(cells[row, 0]) == kind;
                if (!again)
                    return false;
            }
            return true;
        }

        private enum CellValueKind { Other, Number, DateText }

        private static CellValueKind KindOfValue(object cell)
        {
            double number = WorksheetNumber.Parse(cell, out var issue);
            // A badly grouped number is still a number here, as it is for the title of a numeric selection.
            if (cell is DateTime || issue is WorksheetNumberIssue.InvalidGrouping or WorksheetNumberIssue.OutOfRange
                || number != Constant.MISSING && number != Constant.MISSING * 10D && !double.IsNaN(number))
                return CellValueKind.Number;
            // Text is a date where the date selections read it as one (frmSpreadsheetGear.ToCellDateValue).
            return cell is string text && DateTime.TryParse(text, out _) ? CellValueKind.DateText : CellValueKind.Other;
        }
    }

    internal sealed class WorksheetPredictorRowCountException(int column, int actual, int required) : InvalidOperationException(
        Formatting.PredictorRowCountMessage(column, actual, required))
    {
    }

    internal sealed class WorksheetPredictorRowsException(int column, int headingRow, int[] dataRows, int[] requiredRows) : InvalidOperationException(
        Formatting.PredictorRowsMessage(column, headingRow, dataRows[0], dataRows[^1], requiredRows[0], requiredRows[^1]))
    {
    }
}

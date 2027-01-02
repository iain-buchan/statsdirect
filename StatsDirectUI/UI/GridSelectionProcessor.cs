using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using StatsDirect.TemplateProcessing;

namespace StatsDirect.UI
{
    /// <summary>
    /// Handles higher-level data selection functions than the grid's GetCellArray.
    /// </summary>
    class GridSelectionProcessor
    {
        private IGrid grid;

        public GridSelectionProcessor(IGrid g)
        {
            grid = g;
        }

        /// <summary>True for a selection that an analysis matches row by row to an earlier one: its template names the selection
        /// whose length it must have. Such a selection must come from the worksheet rows of the one it is matched to: x for y,
        /// weights, exposure, events or deaths for times, totals, strata, groups, case-control indicators, the counts of each
        /// study of a meta-analysis, the labels of plotted values. Predictors that may be coded are not checked here: they
        /// are checked as they are read, before any question about coding them.</summary>
        internal static bool MatchesWorksheetRows(FrameParameter parameter) =>
            parameter?.SameLengthAsParameter is { Count: > 0 }
            && parameter.SelectionMode != DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows;

        /// <summary>The refusal message when a column of the frame provides the required number of data rows, but not from the
        /// worksheet rows of the selection it is matched to, or null. As for predictors, rows are compared only where both are known.
        /// <paramref name="cells"/> reads the sheet of the frame.</summary>
        internal static string MismatchedRowsMessage(DataFrame frame, int requiredRows, WorksheetOrigin reference, IGetCells cells)
        {
            if (frame == null || requiredRows < 1 || reference == null)
                return null;
            foreach (IVariable variable in frame.Variables)
            {
                if (variable.Origin is not WorksheetOrigin origin || variable.Length != requiredRows)
                    continue;
                if (CellArrayProcessor.WorksheetDataRows(reference, requiredRows, cells, origin) is int[] required
                    && CellArrayProcessor.WorksheetDataRows(origin, variable.Length, cells, origin) is int[] rows
                    && !rows.AsSpan().SequenceEqual(required))
                    return Formatting.SelectedRowsMessage(origin.Column, CellArrayProcessor.WorksheetHeadingRow(origin, rows, cells),
                        rows[0], rows[^1], required[0], required[^1]);
            }
            return null;
        }

        /// <summary>The zero-based worksheet row that was read as the heading of the column that this selection is matched to, where every column
        /// of the selection has it as its first row of data; otherwise -1. The first cell of a column of names is always read as its heading,
        /// so names selected without one lose their first row.</summary>
        internal static int HeadingReadFromData(DataFrame frame, int requiredRows, WorksheetOrigin reference, IGetCells cells)
        {
            if (frame == null || frame.VariableCount == 0 || requiredRows < 1 || reference is not { HasTitle: true })
                return -1;
            int heading = -1;
            foreach (IVariable variable in frame.Variables)
            {
                if (variable.Origin is not WorksheetOrigin origin
                    || CellArrayProcessor.WorksheetDataRows(reference, requiredRows, cells, origin) is not int[] required
                    || CellArrayProcessor.WorksheetDataRows(origin, variable.Length, cells, origin) is not int[] rows)
                    return -1;
                heading = CellArrayProcessor.WorksheetHeadingRow(reference, required, cells);
                if (heading < 0 || rows[0] != heading)
                    return -1;
            }
            return heading;
        }

        /// <summary>How many rows the frame has down to the last one with a number in it, or 0 if a column does not hold numbers.</summary>
        internal static int RowsWithNumbers(DataFrame frame)
        {
            int rows = 0;
            foreach (IVariable variable in frame.Variables)
            {
                if (variable is not DoubleVariable numbers)
                    return 0;
                for (int row = numbers.Length; row > rows; row--)
                    if (numbers.Data[row - 1] != Constant.MISSING)
                        rows = row;
            }
            return rows;
        }

        /// <summary>Whether these labels fit numbers that were selected past their last row: they go at least as far as the last
        /// number and, where the worksheet rows of both are known, start with the first. The rows after them have no number to label.</summary>
        internal static bool LabelsEveryNumber(DataFrame labels, int requiredRows, int rowsWithNumbers, WorksheetOrigin reference, IGetCells cells) =>
            rowsWithNumbers > 0 && labels.Variables.All(variable => variable.Length >= rowsWithNumbers && variable.Length < requiredRows
                && !(variable.Origin is WorksheetOrigin origin && reference != null
                    && CellArrayProcessor.WorksheetDataRows(reference, requiredRows, cells, origin) is int[] required
                    && CellArrayProcessor.WorksheetDataRows(origin, variable.Length, cells, origin) is int[] rows && rows[0] != required[0]));

        /// <summary>A whole column reaches down to the last used row of its sheet, which another column may have set. Where a selection keeps
        /// its blank cells, those below the data were refused, as missing values or as more rows than the selection it is matched to.
        /// This ends the frame after so many rows if the worksheet cells below them are empty, and otherwise leaves it as it is.</summary>
        internal static void EndAfter(DataFrame frame, int rows, IGetCells cells)
        {
            var longer = new List<(IVariable variable, WorksheetOrigin origin, int[] places)>();
            foreach (IVariable variable in frame.Variables)
            {
                if (variable.Length <= rows)
                    continue;
                if (rows < 1 || cells == null || variable.Origin is not WorksheetOrigin origin
                    || CellArrayProcessor.WorksheetDataRows(origin, variable.Length, cells, origin) is not int[] places
                    || !CellArrayProcessor.AreEmpty(cells, origin.Column, places[rows], places[^1]))
                    return;
                longer.Add((variable, origin, places));
            }
            foreach (var (variable, origin, places) in longer)
            {
                variable.TruncateDataToLength(rows);
                origin.EndAfter(rows, places);
            }
        }

        /// <summary>The origin that a further selection is matched to, with the columns selected so far for the same rows: they end with the
        /// further selection where it ends before them and their cells below are empty. A column of that length without cells of its own was
        /// worked out from them and could not end with them.</summary>
        private static WorksheetOrigin MatchedTo(WorksheetOrigin reference, params IVariable[] selected)
        {
            if (reference != null)
                reference.SameRows = Array.TrueForAll(selected, variable => variable.Origin is WorksheetOrigin) ? selected : null;
            return reference;
        }

        /// <summary>Ends the columns selected so far where the further selection ends that was read for their first rows, if their cells below are empty.</summary>
        /// <returns>Whether they end together</returns>
        private static bool EndWith(DataFrame frame, int requiredRows, WorksheetOrigin reference, IGetCells cells)
        {
            int rows = frame.MaxRows;
            if (reference?.SameRows == null || cells == null || rows < 1 || rows >= requiredRows || frame.MinRows != rows
                || frame.Variables[0].Origin is not WorksheetOrigin here
                || CellArrayProcessor.WorksheetDataRows(reference, requiredRows, cells, here) is not int[] required
                || !frame.Variables.All(variable => variable.Origin is WorksheetOrigin origin
                    && CellArrayProcessor.WorksheetDataRows(origin, rows, cells, origin) is int[] places && places.AsSpan().SequenceEqual(required.AsSpan(0, rows)))
                || !CellArrayProcessor.CanEndAfter(rows, required, reference, cells, here))
                return false;
            foreach (IVariable variable in reference.SameRows)
            {
                variable.TruncateDataToLength(rows);
                ((WorksheetOrigin)variable.Origin).EndAfter(rows, required);
            }
            return true;
        }

        internal ParameterBag FillFrameParameter(Parameter parameter, ITemplateProcessor processor, ParameterBag parameters)
        {
            FrameParameter frameParameter = (FrameParameter)parameter;
            if (frameParameter.ShouldClearSelectionFirst)
                ClearSelection();

            while (true)
            {
                bool userCancelled;
                bool wasPivoted;
                DataFrame frame;
                bool matched = false;
                if (frameParameter.ColumnsAreSameLength || frameParameter.HasLength || null != frameParameter.SameLengthAsParameter && frameParameter.SameLengthAsParameter.Count > 0)
                {
                    int requiredLength = 0;
                    int rowsWithNumbers = 0;
                    WorksheetOrigin rowReference = null;
                    if (frameParameter.HasLength)
                        requiredLength = frameParameter.Length(processor, parameters);
                    else if (null != frameParameter.SameLengthAsParameter && frameParameter.SameLengthAsParameter.Count > 0)
                    {
                        foreach (string candidateName in frameParameter.SameLengthAsParameter)
                        {
                            if (parameters.ContainsKey(candidateName) && null != parameters[candidateName])
                            {
                                FilledParameter fp = parameters[candidateName];
                                if (fp.HasData && fp.IsDataFrame)
                                {
                                    DataFrame f = fp.AsDataFrame;
                                    requiredLength = f.MaxRows;
                                    rowsWithNumbers = RowsWithNumbers(f);
                                    rowReference = MatchedTo(f.Variables.Where(variable => variable.Length == requiredLength).Select(variable => variable.Origin).OfType<WorksheetOrigin>().FirstOrDefault(),
                                        parameters.Pairs.Select(pair => pair.Value).Where(value => value is { IsDataFrame: true }).SelectMany(value => value.AsDataFrame.Variables)
                                            .Where(variable => variable.Length == requiredLength).Distinct().ToArray());
                                }
                                break;
                            }
                        }
                    }
                    matched = requiredLength > 0;
                    frame = GetCellEqual(requiredLength,
                        frameParameter.SelectionMode,
                        frameParameter.GroupIdentifierMode,
                        frameParameter.MinimumColumns(processor, parameters),
                        frameParameter.MaximumColumns(processor, parameters),
                        frameParameter.Prompt(processor, parameters),
                        frameParameter.CancelSkipsParameter,
                        frameParameter.ShouldAskForGroupId,
                        DataAcquisitionWidth.RespectPivotSetting,
                        false,
                        out userCancelled,
                        out wasPivoted,
                        processor.NextOriginGroup(), rowReference, CoxCodingRows(frameParameter, parameters), rowsWithNumbers);
                    // A count cannot show a column one row out. Where the worksheet rows of both are known, a row-matched column
                    // must cover the rows of the selection it is matched to; otherwise it is asked for again.
                    if (frame != null && MatchesWorksheetRows(frameParameter)
                        && MismatchedRowsMessage(frame, requiredLength, rowReference, grid as IGetCells) is string rowsMessage)
                    {
                        SdApplication.SoleInstance.MsgboxX(rowsMessage, MessageBoxButtons.OK, MessageBoxIcon.Exclamation, "Worksheet Data Selection", true);
                        ClearSelection();
                        continue;
                    }
                }
                else
                {
                    int minimumColumns = frameParameter.MinimumColumns(processor, parameters);
                    int maximumColumns = frameParameter.MaximumColumns(processor, parameters);
                    string selectionMessage = frameParameter.Prompt(processor, parameters);
                    while (true)
                    {
                        if (frameParameter.ShouldAskForGroupId && SdApplication.SoleInstance.Preferences.SelectGroupsByIdentifier)
                        {
                            switch (frameParameter.GroupIdentifierMode)
                            {
                                case GroupIdentifierMode.GroupIdentifier:
                                    frame = Gidx1(frameParameter.SelectionMode, minimumColumns, maximumColumns, out userCancelled, out wasPivoted, processor.NextOriginGroup());
                                    break;
                                case GroupIdentifierMode.TreatmentAndBlock:
                                    frame = Gidx2(minimumColumns, maximumColumns, out userCancelled, out wasPivoted, processor.NextOriginGroup());
                                    break;
                                default:
                                    throw new Exception("Unknown mode when asking for group identifiers");
                            }
                        }
                        else
                        {
                            frame = AskForCells(0, frameParameter.SelectionMode, minimumColumns, maximumColumns, selectionMessage, frameParameter.CancelSkipsParameter, frameParameter.ShouldAskForGroupId, false, out userCancelled, out wasPivoted, processor.NextOriginGroup());
                        }
                        if (!wasPivoted)
                            break;
                    }
                }
                // The rows that were selected tell an empty heading beside the others, so this comes before a column is ended.
                if (null != frame && frameParameter.SelectionMode is DataAcquisitionMode.NumericPreserveRows or DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows)
                    NormalizePeerSelectedHeaders(frame, grid as IGetCells);
                if (null != frame && !matched && frameParameter.PreserveRowAlignment)
                {
                    // Where a blank cell is refused, the empty cells below the last value are not part of the data.
                    bool refused = frameParameter.Validators?.Any(validator => validator.ValidatorName == "NoMissingData") == true;
                    if (refused || frameParameter.EndsWithData)
                        foreach (DataFrame together in refused || frameParameter.ColumnsAreSameLength ? new[] { frame } : frame.Variables.Select(variable => new DataFrame(variable)))
                            EndAfter(together, ParameterBag.RowsWithData(together.Variables.ToArray()), grid as IGetCells);
                }
                if (null != frame)
                {
                    ParameterBag outputParameters = new();
                    if (!string.IsNullOrEmpty(frameParameter.AppendToFrame))
                    {
                        DataFrame targetFrame;
                        if (parameters.ContainsKey(frameParameter.AppendToFrame))
                        {
                            targetFrame = parameters[frameParameter.AppendToFrame].AsDataFrame;
                        }
                        else
                        {
                            targetFrame = new DataFrame();
                            outputParameters.AddInput(frameParameter.AppendToFrame, targetFrame);
                        }
                        foreach (IVariable v in frame.Variables)
                            targetFrame.Variables.Add(v);
                        // frame.Variables.Clear(); Removed as this prevents validation - the original frame's variables have to stay intact until after the validation phase.
                        // HACK: As an unpleasant side effect, this means that *both* frames share a pointer to the variable.
                    }
                    outputParameters.AddInput(parameter.Name, frame);
                    return outputParameters;
                }

                // No frame was returned, either because the user cancelled or because of an error.  Distinguish the two cases!
                if (userCancelled)
                {
                    if (null != frameParameter.CancelSkipsParameter)
                        return null;
                    throw new TemplateOperationCancelledException();
                }


                // User error - go round again, but clear the selection to avoid unbreakable loops!
                ClearSelection();
            }
        }

        // Incomplete time/event rows cannot introduce categories into the Cox predictor prompt.
        internal static IReadOnlyList<bool> CoxCodingRows(FrameParameter parameter, ParameterBag parameters)
        {
            if (parameter.Name != "predictors" || parameter.SelectionMode != DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows ||
                !parameters.TryGetValue("times", out FilledParameter time) || !parameters.TryGetValue("events", out FilledParameter events) ||
                time?.AsDataFrame?.Variables[0] is not DoubleVariable t || events?.AsDataFrame?.Variables[0] is not DoubleVariable e)
                return null;
            bool[] usable = new bool[Math.Min(t.Length, e.Length)];
            for (int row = 0; row < usable.Length; row++)
                usable[row] = t.Data[row] != Constant.MISSING && e.Data[row] != Constant.MISSING;
            return usable;
        }

        internal DataFrame2D FillFrameParameter2D(Parameter parameter, ITemplateProcessor processor, ParameterBag parameters)
        {
            Frame2DParameter frame2dParameter = (Frame2DParameter)parameter;
            if (frame2dParameter.ShouldClearSelectionFirst)
                ClearSelection();
            while (true)
            {
                int originGroup = processor.NextOriginGroup();
                if (SdApplication.SoleInstance.Preferences.SelectGroupsByIdentifier)
                {
                    try
                    {
                        DataFrame2D frame = Gidx3(frame2dParameter.MinimumColumns(processor, parameters),
                            frame2dParameter.MaximumColumns(processor, parameters),
                            0,
                            frame2dParameter.SubPrompt(processor, parameters),
                            frame2dParameter.DataAcquisitionMode,
                            out bool userCancelled,
                            out bool wasPivoted,
                            originGroup);
                        if (userCancelled)
                            throw new TemplateOperationCancelledException();
                        if (wasPivoted || frame == null)
                            continue;
                        return frame;
                    }
                    catch (TemplateOperationCancelledException ex) when (ex.ShouldShowError)
                    {
                        SdApplication.SoleInstance.MsgboxX(ex.Message, MessageBoxButtons.OK, MessageBoxIcon.Exclamation, ex.Caption, true);
                        ClearSelection();
                        continue;
                    }
                }
                switch (frame2dParameter.DataAcquisitionMode)
                {
                    case DataAcquisitionMode2D.GroupThenBlock:
                        {
                            DataFrame2D frame = new();
                            int groups = SdApplication.SoleInstance.GetInteger("Number of groups", frame2dParameter.Operation.ToString(), 1, out bool userCancelled);
                            if (userCancelled || groups < 1 || groups > 10)
                            {
                                // Cancelling the number of groups probably implies that the user wants to select by group
                                SdApplication.SoleInstance.Preferences.SelectGroupsByIdentifier = true;
                                continue;
                            }

                            // If we get here, we have some groups
                            bool ok = true;
                            for (int g = 0; g < groups; g++)
                            {
                                ClearSelection();
                                DataFrame subFrame = AskForCells(0, DataAcquisitionMode.NumericReplaceMissing, 1, 90, "Select subgroups for group " + (g + 1), parameter.CancelSkipsParameter, true, false, out userCancelled, out bool wasPivoted, originGroup);
                                if (userCancelled)
                                    throw new TemplateOperationCancelledException();
                                if (wasPivoted)
                                {
                                    // Go round again
                                    ok = false;
                                    break;
                                }

                                frame.EnsureVariablesJagged(g + 1, subFrame.VariableCount);
                                for (int s = 0; s < subFrame.VariableCount; s++)
                                {
                                    frame.Variables[g][s] = subFrame.Variables[s];
                                    subFrame.Variables[s] = null; // Paranoia, to ensure any future destructors don't operate on the copied variable.
                                }
                            }
                            if (ok)
                            {
                                if (frame2dParameter.ShouldSquare)
                                {
                                    // Good to return.  Square up the data before we do.
                                    int maxRows = frame.MaxRows;
                                    for (int g = 0; g < frame.VariableCount; g++)
                                        for (int s = 0; s < frame.VariableCountTheOtherWay; s++)
                                            if (null != frame.Variables[g][s])
                                                frame.Variables[g][s].EnsureLength(maxRows);
                                }
                                return frame;
                            }
                        }
                        break;
                    case DataAcquisitionMode2D.BlockThenGroup:
                        {
                            int repeats = SdApplication.SoleInstance.GetInteger("Number of repeats", frame2dParameter.Operation.ToString(), 2, out bool userCancelled);
                            if (userCancelled || repeats <= 1)
                            {
                                // Cancelling the number of groups probably implies that the user wants to select by group
                                SdApplication.SoleInstance.Preferences.SelectGroupsByIdentifier = true;
                                continue;
                            }

                            DataFrame2D frame = ReadRepeats(frame2dParameter, repeats, originGroup, out bool startAgain);
                            if (!startAgain)
                                return frame;
                        }
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(parameter), frame2dParameter.DataAcquisitionMode, "Only GroupThenBlock and BlockThenGroup are known");
                }
            }
        }

        /// <summary>The observations of each repeat, selected in turn as the same subjects (rows) by treatments (columns): a variable of the repeats
        /// for each subject and treatment.</summary>
        /// <param name="startAgain">true when the user changed to groups by identifier</param>
        private DataFrame2D ReadRepeats(Frame2DParameter parameter, int repeats, int originGroup, out bool startAgain)
        {
            DataFrame2D frame = new() { Name = string.Empty };
            var selected = new List<IVariable>();
            int rows = 0, cols = 0;
            startAgain = false;
            for (int rpt = 1; rpt <= repeats;)
            {
                ClearSelection();
                DataFrame repeatFrame = ReadRepeatedObservations(rows, rpt, parameter.CancelSkipsParameter, originGroup,
                    MatchedTo(selected.FirstOrDefault()?.Origin as WorksheetOrigin, selected.ToArray()), out bool userCancelled, out startAgain);
                if (userCancelled)
                {
                    if (null != parameter.CancelSkipsParameter)
                        return null;
                    throw new TemplateOperationCancelledException();
                }
                if (startAgain)
                    return null;
                if (null == repeatFrame)
                    continue;   // The user was told what is wrong with this selection
                if (1 == rpt)
                {
                    rows = repeatFrame.MinRows;
                    cols = repeatFrame.VariableCount;
                    frame.EnsureVariablesSquare(rows, cols);
                    foreach (IList<IVariable> vl in frame.Variables)
                        for (int i = 0; i < vl.Count; i++)
                        {
                            DoubleVariable v = new();
                            v.EnsureLength(repeats);
                            vl[i] = v;
                        }
                }
                else
                {
                    // The repeats before this one end with it, where only empty cells followed in all of them
                    rows = selected[0].Length;
                    while (frame.Variables.Count > rows)
                        frame.Variables.RemoveAt(rows);
                    if (repeatFrame.MinRows != rows || repeatFrame.VariableCount != cols)
                    {
                        SdApplication.SoleInstance.MsgboxX("You must have the same number of subjects and treatments for each repeat, mark missing data with an asterisk if they are at the end of a column", MessageBoxButtons.OK, MessageBoxIcon.Exclamation, parameter.Operation.ToString(), true);
                        continue;
                    }
                }
                for (int c = 0; c < cols; c++)
                    for (int r = 0; r < rows; r++)
                        ((DoubleVariable)frame.Variables[r][c]).Data[rpt - 1] = ((DoubleVariable)repeatFrame.Variables[c]).Data[r];
                frame.Name += " (" + string.Join(", ", repeatFrame.Variables.Select(variable => variable.Title)) + ")";
                selected.AddRange(repeatFrame.Variables);
                rpt++;
            }
            return frame;
        }

        private DataFrame ReadRepeatedObservations(int requiredRows, int repeat, string cancelLabel, int originGroup,
            WorksheetOrigin rowReference, out bool userCancelled, out bool wasPivoted)
        {
            return GetCellEqual(requiredRows, DataAcquisitionMode.NumericPreserveRows, GroupIdentifierMode.GroupIdentifier, 2, 200,
                "Select subject (row) by treatment (column) data for repeat " + repeat, cancelLabel, true,
                DataAcquisitionWidth.Wide, false, out userCancelled, out wasPivoted, originGroup, rowReference);
        }

        /// <summary>The data of a grouped covariance, selected by group identifier or as separate columns for each group.</summary>
        public GroupedCovarianceData FillGroupedCovarianceParameter(ITemplateProcessor processor)
        {
            ClearSelection();
            while (true)
            {
                bool wasPivoted;
                GroupedCovarianceData data = SdApplication.SoleInstance.Preferences.SelectGroupsByIdentifier
                    ? Gidxyr(out wasPivoted)
                    : CovarianceFromColumns(AskForYReplicates, out wasPivoted);
                if (data != null)
                {
                    ITemplateHost host = SdApplication.SoleInstance;
                    ConfidenceIntervalParameter confidence = new() { CanDefault = true, Name = "ci" };
                    data.GAMMA = host.FillParameter(processor, confidence, new ParameterBag(), false)["ci"].AsDouble;
                    return data;
                }
                // After a change between groups by column and by identifier the data are selected in the other layout
                if (!wasPivoted)
                    throw new TemplateOperationCancelledException();
            }
        }

        /// <summary>Whether Y has replicates, or null when the user cancelled.</summary>
        private static bool? AskForYReplicates()
        {
            bool replicates = SdApplication.SoleInstance.GetBoolean("Use Y replicates", "Grouped linear covariance", false, out bool cancelled);
            return cancelled ? null : replicates;
        }

        /// <summary>
        /// The data of a grouped covariance from separate columns: a column of X for each group and then, for each group, either one column
        /// of Y from the same worksheet rows or a column of Y replicates for each value of its X. Null when the user cancelled or changed the
        /// layout.
        /// </summary>
        /// <param name="useReplicates">whether Y has replicates, or null when the user cancelled</param>
        /// <param name="wasPivoted">true when the user changed to groups by identifier</param>
        internal GroupedCovarianceData CovarianceFromColumns(Func<bool?> useReplicates, out bool wasPivoted)
        {
            DataFrame predictors;
            while (true)
            {
                // The blank cells of X are kept, so that Y can be matched to it row by row
                predictors = AskForCells(0, DataAcquisitionMode.NumericPreserveRows, 2, 200, "Select data for PREDICTOR (x axis) SERIES", null, true, false, out bool cancelled, out wasPivoted, 0);
                if (cancelled || wasPivoted || predictors == null)
                    return null;
                NormalizePeerSelectedHeaders(predictors, grid as IGetCells);
                IVariable empty = predictors.Variables.FirstOrDefault(variable => ((DoubleVariable)variable).Data.All(value => value == Constant.MISSING));
                if (empty == null)
                    break;
                SdApplication.SoleInstance.MsgboxX(Formatting.ERRCOLON + "group " + empty.Title + " has no numeric observations.", MessageBoxButtons.OK, MessageBoxIcon.Exclamation, "Worksheet Data Selection", true);
                ClearSelection();
            }
            if (useReplicates() is not bool replicates)
                return null;

            int k = predictors.VariableCount;
            double[][] x = new double[k][];
            double[][][] y = new double[k][][];   // for each group and each of its X values, the values of Y
            for (int g = 0; g < k; g++)
            {
                DoubleVariable predictor = (DoubleVariable)predictors.Variables[g];
                bool selected = replicates
                    ? SelectCovarianceReplicates(predictor, g + 1, out x[g], out y[g])
                    : SelectCovarianceOutcome(predictor, g + 1, out x[g], out y[g]);
                if (!selected)
                    return null;
            }

            int levels = x.Max(values => values.Length), mostReplicates = y.Max(group => group.Max(values => values.Length));
            double[,] xByGroup = new double[k + 1, levels + 1];
            double[,,] yByGroup = new double[k + 1, levels + 1, mostReplicates + 1];
            int[,] replicatesByLevel = new int[k + 1, levels + 1];
            ColumnData[] groups = new ColumnData[k + 1];
            MinMax minMax = new() { MinX = double.MaxValue, MaxX = double.MinValue, MinY = double.MaxValue, MaxY = double.MinValue };
            for (int g = 1; g <= k; g++)
            {
                groups[g] = new ColumnData { Title = predictors.Variables[g - 1].Title, Rows = x[g - 1].Length, Sum = x[g - 1].Sum() };
                for (int j = 1; j <= groups[g].Rows; j++)
                {
                    double level = xByGroup[g, j] = x[g - 1][j - 1];
                    minMax.MinX = Math.Min(minMax.MinX, level);
                    minMax.MaxX = Math.Max(minMax.MaxX, level);
                    double[] values = y[g - 1][j - 1];
                    replicatesByLevel[g, j] = values.Length;
                    for (int r = 1; r <= values.Length; r++)
                    {
                        double value = yByGroup[g, j, r] = values[r - 1];
                        minMax.MinY = Math.Min(minMax.MinY, value);
                        minMax.MaxY = Math.Max(minMax.MaxY, value);
                    }
                }
            }
            string label = string.Concat(predictors.Variables.Select(variable => variable.Title + " "));
            return CovarianceData(xByGroup, yByGroup, replicatesByLevel, groups, levels, mostReplicates, label.Length > 70 ? label.Substring(0, 70) : label, minMax);
        }

        /// <summary>
        /// The Y column of one group, from the worksheet rows of its X, and the rows in which both have a value. The blanks were once dropped
        /// from X and from Y separately, which paired values from different rows when both columns had as many blanks.
        /// </summary>
        /// <returns>false when the user cancelled</returns>
        private bool SelectCovarianceOutcome(DoubleVariable predictor, int group, out double[] x, out double[][] y)
        {
            string prompt = "Select Data for OUTCOME (Y) for PREDICTOR " + group + " {" + predictor.Title.Substring(0, Math.Min(20, predictor.Title.Length)) + "}";
            while (true)
            {
                ClearSelection();
                DataFrame outcomeFrame = GetCellEqual(predictor.Length, DataAcquisitionMode.NumericPreserveRows, GroupIdentifierMode.GroupIdentifier, 1, 1, prompt, null, false, DataAcquisitionWidth.Wide, false, out _, out _, 0, MatchedTo(predictor.Origin as WorksheetOrigin, predictor));
                if (outcomeFrame == null)
                {
                    x = null;
                    y = null;
                    return false;
                }
                double[] outcome = ((DoubleVariable)outcomeFrame.Variables[0]).Data;
                string refusal = MismatchedRowsMessage(outcomeFrame, predictor.Length, predictor.Origin as WorksheetOrigin, grid as IGetCells);
                if (refusal == null)
                {
                    int[] complete = Enumerable.Range(0, predictor.Length).Where(row => predictor.Data[row] != Constant.MISSING && outcome[row] != Constant.MISSING).ToArray();
                    if (complete.Length > 0)
                    {
                        x = Array.ConvertAll(complete, row => predictor.Data[row]);
                        y = Array.ConvertAll(complete, row => new[] { outcome[row] });
                        return true;
                    }
                    refusal = Formatting.ERRCOLON + "group " + predictor.Title + " has no rows with both X and Y observations.";
                }
                SdApplication.SoleInstance.MsgboxX(refusal, MessageBoxButtons.OK, MessageBoxIcon.Exclamation, "Worksheet Data Selection", true);
            }
        }

        /// <summary>
        /// The Y replicates of one group: a column for each value of its X. A blank X has no column, and a blank replicate is left out.
        /// </summary>
        /// <returns>false when the user cancelled</returns>
        private bool SelectCovarianceReplicates(DoubleVariable predictor, int group, out double[] x, out double[][] y)
        {
            x = Array.FindAll(predictor.Data, value => value != Constant.MISSING);
            while (true)
            {
                ClearSelection();
                DataFrame replicates = AskForCells(0, DataAcquisitionMode.NumericSkipMissing, x.Length, x.Length, "Select Data for OUTCOME (Y axis) REPLICATES for x SERIES " + group + " LEVELS", null, false, false, out bool cancelled, out _, 0);
                if (cancelled)
                {
                    y = null;
                    return false;
                }
                if (replicates?.VariableCount == x.Length)
                {
                    y = replicates.Variables.Select(variable => ((DoubleVariable)variable).Data).ToArray();
                    return true;
                }
                // The reader refuses a column of text itself; an empty column it leaves out without a word
                if (replicates != null)
                    SdApplication.SoleInstance.MsgboxX("You must select numerical data for this function", MessageBoxButtons.OK, MessageBoxIcon.Exclamation, "Worksheet Data Selection", true);
            }
        }

        /// <summary>The data of a grouped covariance as its analysis takes them, 1-based, with room for the results of each group.</summary>
        private static GroupedCovarianceData CovarianceData(double[,] x, double[,,] y, int[,] replicates, ColumnData[] groups, int levels, int mostReplicates, string xLabel, MinMax minMax)
        {
            int size = groups.Length;
            return new GroupedCovarianceData
            {
                a = new double[size],
                b = new double[size],
                bnam = new string[size],
                cx = groups,
                k = size - 1,
                maxr = levels,
                maxreps = mostReplicates,
                minMax = minMax,
                nxi = Array.ConvertAll(groups, group => group?.Rows ?? 0),   // the levels of each group
                ny = replicates,
                rssx = new double[size],
                xlab = xLabel,
                xmean = new double[size],
                xt = x,
                y = y,
                ymean = new double[size]
            };
        }

        /// <summary>
        /// Return TRUE if all columns are equal length
        /// else returns FALSE (also if user cancels)
        /// </summary>
        /// <param name="requiredRows">If 0, no further requirement.  If non-zero, all rows must be requiredRows in length.</param>
        /// <param name="mode">The way in which the acquired data will be placed into the data structure</param>
        /// <param name="groupIdentifierMode"></param>
        /// <param name="minimumColumns">The smallest acceptable number of columns</param>
        /// <param name="maximumColumns">The largest acceptable number of columns</param>
        /// <param name="selectionMessage">The prompt for the user</param>
        /// <param name="cancelButtonLabel">If non-null, the cancel button will take this label</param>
        /// <param name="allowUserToPivot">If true, the user is asked about grouping by identifier</param>
        /// <param name="width">If wide, always select columns.  If long, always select group IDs and values.  If RespectPivotSetting, use the user's current setting.</param>
        /// <param name="mightBeBatching">If true, we might be selecting data in a batch.  If batching, GetCellEqual should remember where its data came from and should re-select if such memory is present.  If not batching, GetCellEqual should clear memory and not pre-select.</param>
        /// <param name="userCancelled">Output. If true, the user explicitly cancelled the operation; if false, the data is valid or the user selected no data but did not explicitly cancel.</param>
        /// <param name="wasPivoted">If true, the user switched from selecting groups by column to by identifier or vice versa.</param>
        /// <param name="originGroup"></param>
        /// <returns></returns>
        private DataFrame GetCellEqual(int requiredRows, DataAcquisitionMode mode, GroupIdentifierMode groupIdentifierMode, int minimumColumns, int maximumColumns, string selectionMessage, string cancelButtonLabel, bool allowUserToPivot, DataAcquisitionWidth width, bool mightBeBatching, out bool userCancelled, out bool wasPivoted, int originGroup, WorksheetOrigin groupHeaderReference = null, IReadOnlyList<bool> codingRows = null, int rowsWithNumbers = 0)
        {
            while (true)
            {
                bool isLong;
                switch (width)
                {
                    case DataAcquisitionWidth.RespectPivotSetting:
                        isLong = allowUserToPivot && SdApplication.SoleInstance.Preferences.SelectGroupsByIdentifier;
                        break;
                    case DataAcquisitionWidth.Wide:
                        isLong = false;
                        break;
                    case DataAcquisitionWidth.Long:
                        isLong = true;
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(width));
                }
                DataFrame frame;
                if (isLong)
                {
                    switch (groupIdentifierMode)
                    {
                        case GroupIdentifierMode.GroupIdentifier:
                            frame = Gidx1(mode, minimumColumns, maximumColumns, out userCancelled, out wasPivoted, originGroup);
                            break;
                        case GroupIdentifierMode.TreatmentAndBlock:
                            frame = Gidx2(minimumColumns, maximumColumns, out userCancelled, out wasPivoted, originGroup);
                            break;
                        default:
                            throw new Exception("Unknown group identifier mode");
                    }
                }
                else
                {
                    try
                    {
                        frame = AskForCells(requiredRows, mode, minimumColumns, maximumColumns, selectionMessage, cancelButtonLabel, allowUserToPivot, mightBeBatching, out userCancelled, out wasPivoted, originGroup, groupHeaderReference, codingRows);
                    }
                    catch (InvalidOperationException ex) when (ex is WorksheetPredictorRowCountException or WorksheetPredictorRowsException)
                    {
                        SdApplication.SoleInstance.MsgboxX(ex.Message, MessageBoxButtons.OK, MessageBoxIcon.Exclamation, "Worksheet Data Selection", true);
                        ClearSelection();
                        continue;
                    }
                }
                if (wasPivoted)
                    return null;

                if (null == frame)
                {
                    // User cancelled selection or other issue - either way, userCancelled is already set correctly
                    return null;
                }
                if (mode == DataAcquisitionMode.NumericPreserveRows || mode == DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows)
                {
                    NormalizeSelectedGroupHeaders(frame, requiredRows, groupHeaderReference, grid as IGetCells);
                    // A selected peer title supplies positive row context for an empty header.
                    // Never infer a title just from a leading missing measurement.
                    if (requiredRows == 0)
                        NormalizePeerSelectedHeaders(frame, grid as IGetCells);
                }
                // One selected range may end at the last observation while another extends into blank rows.
                if (requiredRows > 0 && frame.MinRows >= requiredRows && frame.MaxRows > requiredRows)
                    EndAfter(frame, requiredRows, grid as IGetCells);
                else if (EndWith(frame, requiredRows, groupHeaderReference, grid as IGetCells))
                    return frame;
                // Find the index of the first non-matching column - if everything matches, c will equal frame.Variables
                int maxRows = frame.MaxRows;
                int c;
                for (c = 0; c < frame.VariableCount; c++)
                    if (frame.Variables[c].Length != maxRows)
                        break;
                bool allEqualLength = c == frame.VariableCount;

                if (0 == requiredRows)
                {
                    if (allEqualLength)
                    {
                        // They're all equal and we have no minimum - safe to return
                        return frame;
                    }
                    // Unequal - ask the user, if they accept then force all the data to maximum length, missing-padded
                    if (SdApplication.SoleInstance.MsgboxX("Warning: unequal length columns. If you select OK then the jagged ends of columns will be padded with missing data.", MessageBoxButtons.OKCancel, MessageBoxIcon.Exclamation, "Worksheet Data Selection", true) == DialogResult.OK)
                    {
                        PadAcquiredFrame(frame, maxRows);
                        return frame;
                    }
                }
                else if (requiredRows == frame.MinRows && allEqualLength)
                {
                    return frame;
                }
                else if (mode == DataAcquisitionMode.Text && LabelsEveryNumber(frame, requiredRows, rowsWithNumbers, groupHeaderReference, grid as IGetCells))
                {
                    PadAcquiredFrame(frame, requiredRows);
                    foreach (StringVariable labels in frame.Variables.OfType<StringVariable>())
                        Array.Fill(labels.Data, string.Empty, maxRows, requiredRows - maxRows);   // as a blank cell is read
                    return frame;
                }
                else
                {
                    // Defined minimum length, and we didn't hit it.
                    string providedRows = allEqualLength ? frame.MinRows.ToString() + " rows"
                        : frame.MinRows.ToString() + " to " + frame.MaxRows.ToString() + " rows per column";
                    SdApplication.SoleInstance.MsgboxX(Formatting.ERRCOLON + "each selected column must provide " + requiredRows.ToString()
                        + " data rows. This selection provides " + providedRows + ".\r\n\r\nSelect matching row ranges, checking their first and last rows and any blank or hidden rows."
                        + (HeadingReadFromData(frame, requiredRows, groupHeaderReference, grid as IGetCells) is int headingRow and >= 0 ? Formatting.HeadingRowHint(headingRow) : string.Empty),
                        MessageBoxButtons.OK, MessageBoxIcon.Exclamation, "Worksheet Data Selection", true);
                }
                ClearSelection();
            }
        }

        internal static void PadAcquiredFrame(DataFrame frame, int rows)
        {
            foreach (IVariable variable in frame.Variables)
            {
                if (variable.Length < rows && variable.Origin is WorksheetOrigin origin) origin.WasPadded = true;
                variable.EnsureLengthAndPadWithMissing(rows);
            }
        }

        /// <summary>
        /// Normalize selected headers before a frame becomes the row-count reference for later parameters.
        /// </summary>
        internal static void NormalizePeerSelectedHeaders(DataFrame frame, IGetCells cells)
        {
            foreach (IVariable variable in frame.Variables)
                if (variable.Origin is WorksheetOrigin origin && origin.HasTitle)
                    NormalizeSelectedGroupHeaders(frame, variable.Length, origin, cells);
        }

        /// <summary>
        /// Recognize an unmatched empty title row only when known worksheet coordinates positively align it with the identifiers.
        /// Other selections remain positional: this does not reject different sheets or offsets, or trim their missing observations.
        /// </summary>
        internal static void NormalizeSelectedGroupHeaders(DataFrame frame, int requiredRows, WorksheetOrigin identifiers, IGetCells cells)
        {
            if (frame == null || cells == null || identifiers == null || requiredRows < 1 || identifiers.TopRow < 0 || identifiers.Rows < 1
                || string.IsNullOrWhiteSpace(identifiers.WorkbookPath) || string.IsNullOrWhiteSpace(identifiers.WorksheetName))
                return;
            long identifierFirst = (long)identifiers.TopRow + (identifiers.HasTitle ? 1 : 0);
            long identifierEnd = (long)identifiers.TopRow + identifiers.Rows;
            foreach (IVariable candidate in frame.Variables)
            {
                if (candidate is not DoubleVariable variable || (long)variable.Length != (long)requiredRows + 1 || variable.Data[0] != Constant.MISSING
                    || variable.Origin is not WorksheetOrigin origin || origin.Mode != DataAcquisitionMode.NumericPreserveRows || origin.HasTitle
                    || origin.TopRow < 0 || origin.Rows < 1
                    || !string.Equals(identifiers.WorkbookPath, origin.WorkbookPath, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(identifiers.WorksheetName, origin.WorksheetName, StringComparison.OrdinalIgnoreCase)
                    || (long)origin.TopRow != identifierFirst - 1 || (long)origin.TopRow + origin.Rows != identifierEnd)
                    continue;
                // Packed values omit hidden rows. Never remove a visible observation for a header that was already hidden.
                if (cells.GetCellObjects(origin.Column, origin.TopRow, origin.TopRow).Item2 < 1)
                    continue;
                double[] values = new double[requiredRows];
                Array.Copy(variable.Data, 1, values, 0, requiredRows);
                variable.Data = values;
                if (variable.PossibleCancellations != null)
                    variable.PossibleCancellations = variable.PossibleCancellations.Where(p => p.Key > 0).ToDictionary(p => p.Key - 1, p => p.Value);
                if (variable.DecimalCalculations != null)
                    variable.DecimalCalculations = variable.DecimalCalculations.Where(p => p.Key > 0).ToDictionary(p => p.Key - 1, p => p.Value);
                variable.Origin = new WorksheetOrigin(origin.WorkbookPath, origin.WorksheetName, origin.Column, origin.TopRow, origin.Rows,
                    origin.Mode, true, origin.WasFiltered, origin.OriginGroup)
                {
                    // The proved empty header was part of the acquired visible values; keep the new data and their physical rows aligned.
                    DataRowIndices = origin.DataRowIndices?.Length == requiredRows + 1 ? origin.DataRowIndices[1..] : null,
                    WasPadded = origin.WasPadded,
                    Source = origin.Source
                };
            }
        }

        /// <summary>
        /// Acquire a wide dataframe from long data with a single group selector.
        /// </summary>
        /// <param name="mode">NumericSkipMissing: Skip missing.  Anything else: include missing (but don't sum)</param>
        /// <param name="minimumColumns">Minimum number of variables</param>
        /// <param name="maximumColumns">Maximum number of variables</param>
        /// <param name="userCancelled"></param>
        /// <param name="wasPivoted"></param>
        /// <param name="originGroup"></param>
        /// <returns></returns>
        private DataFrame Gidx1(DataAcquisitionMode mode, int minimumColumns, int maximumColumns, out bool userCancelled, out bool wasPivoted, int originGroup)
        {
            string labd = "Select DATA";
            string labg = "Select GROUP IDENTIFIERS";

            while (true)
            {
                // call for group ID
                ClearSelection();
                DataFrame groupIdFrame = AskForCells(0, DataAcquisitionMode.CategoryCombineAllColumns, 1, 20, labg, null, true, false, out userCancelled, out wasPivoted, originGroup);
                if (userCancelled || wasPivoted)
                    return null;

                ClassifierVariable groupIdVariable = (ClassifierVariable)groupIdFrame.Variables[0];

                if (groupIdVariable.GroupCount < minimumColumns || groupIdVariable.GroupCount > maximumColumns)
                {
                    SelNumWarn(minimumColumns, maximumColumns, groupIdVariable.GroupCount, "StatsDirect Data Selection");
                    continue;
                }

                // call for data
                ClearSelection();
                DataFrame dataFrame = GetCellEqual(groupIdVariable.Length, DataAcquisitionMode.NumericPreserveRows, GroupIdentifierMode.GroupIdentifier, 1, 1, labd, null, true, DataAcquisitionWidth.Wide, true, out userCancelled, out wasPivoted, originGroup, MatchedTo(groupIdVariable.Origin as WorksheetOrigin, groupIdVariable));
                if (userCancelled || wasPivoted)
                    return null;

                DoubleVariable dataVariable = (DoubleVariable)dataFrame.Variables[0];

                // a row that has a value but no identifier cannot be placed in a group: the selection is refused by the row, rather
                // than the value being left out in silence
                int unplaced = RowWithoutIdentifier(groupIdVariable.Data, dataVariable.Data, groupIdVariable.Length);
                if (unplaced > 0)
                {
                    SdApplication.SoleInstance.MsgboxX(Formatting.ERRCOLON + "row " + unplaced.ToString() + " of the data selected has a value but no group identifier.", MessageBoxButtons.OK, MessageBoxIcon.Exclamation, "Worksheet Data Selection", true);
                    ClearSelection();
                    continue;
                }

                DataFrame outputFrame = BuildGroupsByIdentifier(groupIdVariable, dataVariable, mode, out string emptyGroup);
                if (null != emptyGroup)
                {
                    // a variable of no values stopped the analysis with an error of the program
                    SdApplication.SoleInstance.MsgboxX(Formatting.ERRCOLON + "group " + emptyGroup + " has no numeric observations.", MessageBoxButtons.OK, MessageBoxIcon.Exclamation, "Worksheet Data Selection", true);
                    ClearSelection();
                    continue;
                }
                return outputFrame;
            }
        }

        /// <summary>Place aligned observations in their groups, retaining or omitting missing values as the operation requests.</summary>
        internal static DataFrame BuildGroupsByIdentifier(ClassifierVariable groupIdVariable, DoubleVariable dataVariable, DataAcquisitionMode mode, out string emptyGroup)
        {
            ArgumentNullException.ThrowIfNull(groupIdVariable);
            ArgumentNullException.ThrowIfNull(dataVariable);
            if (groupIdVariable.Length != dataVariable.Length)
                throw new ArgumentException("The group identifiers and observations must have matching rows.");
            int maxgn = 0;
            foreach (Group group in groupIdVariable.Groups)
                maxgn = Math.Max(maxgn, group.NBin);
            DataFrame outputFrame = new();
            emptyGroup = null;
            for (int i = 0; i < groupIdVariable.GroupCount; i++)
            {
                double thisGroupId = groupIdVariable.Groups[i].Id;
                DoubleVariable variable = new();
                outputFrame.Variables.Add(variable);
                variable.EnsureLength(maxgn);
                int retained = 0, observed = 0;
                for (int row = 0; row < groupIdVariable.Length; row++)
                {
                    if (groupIdVariable.Data[row] != thisGroupId)
                        continue;
                    double value = dataVariable.Data[row];
                    if (value != Constant.MISSING)
                        observed++;
                    if (mode != DataAcquisitionMode.NumericSkipMissing || value != Constant.MISSING)
                    {
                        if (dataVariable.PossibleCancellations?.TryGetValue(row, out bool difference) == true)
                            (variable.PossibleCancellations ??= new()).Add(retained, difference);
                        if (dataVariable.DecimalCalculations?.TryGetValue(row, out double target) == true)
                            (variable.DecimalCalculations ??= new()).Add(retained, target);
                        variable.Data[retained++] = value;
                    }
                }
                variable.TruncateDataToLength(retained);
                if (observed == 0 && emptyGroup == null)
                    emptyGroup = groupIdVariable.Groups[i].Label;
                variable.Title = groupIdVariable.GroupCount > 1
                    ? dataVariable.Title + "_" + groupIdVariable.Title + "_" + groupIdVariable.Groups[i].Label
                    : dataVariable.Title;
            }
            return outputFrame;
        }

        /// <summary>The first group with no row having both an X value and at least one Y replicate, or null.</summary>
        internal static string GroupWithoutUsableCovarianceRows(ClassifierVariable identifiers, DoubleVariable x, DataFrame replicates)
        {
            ArgumentNullException.ThrowIfNull(identifiers);
            ArgumentNullException.ThrowIfNull(x);
            ArgumentNullException.ThrowIfNull(replicates);
            if (x.Length != identifiers.Length)
                throw new ArgumentException("The group identifiers and X values must have matching rows.");
            List<double[]> outcomes = new();
            foreach (IVariable variable in replicates.Variables)
            {
                if (variable is not DoubleVariable outcome || outcome.Length != identifiers.Length)
                    throw new ArgumentException("The group identifiers and Y replicates must have matching numeric rows.");
                outcomes.Add(outcome.Data);
            }
            HashSet<double> observed = new();
            for (int row = 0; row < identifiers.Length; row++)
            {
                double group = identifiers.Data[row];
                if (group == Constant.MISSING || x.Data[row] == Constant.MISSING)
                    continue;
                foreach (double[] outcome in outcomes)
                    if (outcome[row] != Constant.MISSING)
                    {
                        observed.Add(group);
                        break;
                    }
            }
            foreach (Group group in identifiers.Groups)
                if (!observed.Contains(group.Id))
                    return group.Label;
            return null;
        }

        /// <summary>
        /// The first row, counted from 1, at which the data has a value but the identifiers have none, or 0 when every value has
        /// an identifier.  Such a value cannot be placed in a group: the selections by identifier refuse it by its row, rather than
        /// leaving it out in silence.
        /// </summary>
        internal static int RowWithoutIdentifier(double[] identifiers, double[] values, int rows)
        {
            for (int j = 0; j < rows; j++)
                if (identifiers[j] == Constant.MISSING && values[j] != Constant.MISSING)
                    return j + 1;
            return 0;
        }

        /// <summary>
        /// The rows of a long layout placed in their groups for the analysis of covariance, as the selection by separate columns has them
        /// once the missing values are left out of each series: for each group, in the order of the rows, each row whose identifier is the
        /// group's and whose x is present is a level, with the replicates of y that are present; a row whose x is missing is left out of its
        /// group, and a replicate of y that is missing is left out of its level (a level whose replicates are all missing has none).  The
        /// arrays are 1-based, as the analysis takes them.
        /// </summary>
        /// <param name="identifiers">the identifier of each row (Constant.MISSING for none)</param>
        /// <param name="groups">the identifiers of the groups, groups[1] to groups[groupCount]</param>
        /// <param name="groupCount">the groups</param>
        /// <param name="rows">the rows</param>
        /// <param name="maxRows">the most rows that any group has</param>
        /// <param name="x">x of each row</param>
        /// <param name="y">the replicates of y, each a value for every row</param>
        /// <param name="xByGroup">x of each level of each group</param>
        /// <param name="yByGroup">the replicates of y present at each level of each group</param>
        /// <param name="replicates">how many replicates are present at each level of each group</param>
        /// <param name="levels">how many levels each group has</param>
        /// <param name="sums">the sum of x over the levels of each group</param>
        internal static void PlaceByGroup(double[] identifiers, double[] groups, int groupCount, int rows, int maxRows, double[] x, double[][] y,
                                          out double[,] xByGroup, out double[,,] yByGroup, out int[,] replicates, out int[] levels, out double[] sums)
        {
            int nrep = y.Length;
            xByGroup = new double[groupCount + 1, maxRows + 1];
            yByGroup = new double[groupCount + 1, maxRows + 1, nrep + 1];
            replicates = new int[groupCount + 1, maxRows + 1];
            levels = new int[groupCount + 1];
            sums = new double[groupCount + 1];
            for (int i = 1; i <= groupCount; i++)
            {
                int cnt = 0;
                for (int j = 0; j < rows; j++)
                {
                    if (identifiers[j] != groups[i] || x[j] == Constant.MISSING)
                        continue;
                    cnt++;
                    xByGroup[i, cnt] = x[j];
                    sums[i] += x[j];
                    int present = 0;
                    for (int r = 0; r < nrep; r++)
                        if (y[r][j] != Constant.MISSING)
                            yByGroup[i, cnt, ++present] = y[r][j];
                    replicates[i, cnt] = present;
                }
                levels[i] = cnt;
            }
        }

        /// <summary>
        /// Acquire a wide dataframe from long data with two group selectors.
        /// </summary>
        /// <param name="min"></param>
        /// <param name="max"></param>
        /// <param name="userCancelled"></param>
        /// <param name="wasPivoted"></param>
        /// <param name="originGroup"></param>
        /// <returns></returns>
        private DataFrame Gidx2(int min, int max, out bool userCancelled, out bool wasPivoted, int originGroup)
        {
            string msg_ti = "StatsDirect Data Selection";
            string labd = "Select data";
            string labt = "Select treatment group/column identifier";
            string labb = "Select block/row identifier";

            while (true)
            {
                // BEWARE: Are group ID numbers being 0-based going to trip us up?
                // call for treatment ID
                ClearSelection();
                DataFrame treatmentFrame = AskForCells(0, DataAcquisitionMode.CategoryCombineAllColumns, 1, 1, labt, null, true, false, out userCancelled, out wasPivoted, originGroup);
                if (userCancelled || wasPivoted)
                    return null;
                ClassifierVariable treatmentVariable = (ClassifierVariable)treatmentFrame.Variables[0];
                int treatment_cats = treatmentVariable.GroupCount;
                double[] treatment_gid = treatmentVariable.Data;
                string[] treatment_gcat = new string[treatment_cats];
                int[] treatment_gin = new int[treatment_cats];
                double[] treatment_g = new double[treatment_cats];
                int treatment_maxgn = 0;
                for (int i = 0; i < treatment_cats; i++)
                {
                    treatment_gcat[i] = treatmentVariable.Groups[i].Label;
                    treatment_gin[i] = treatmentVariable.Groups[i].NBin;
                    if (treatment_maxgn < treatment_gin[i])
                        treatment_maxgn = treatment_gin[i];
                    treatment_g[i] = i;
                }

                if (treatment_cats < min || treatment_cats > max)
                {
                    SelNumWarn(min, max, treatment_cats, msg_ti);
                    continue;
                }

                if (!EqGpWarn(-1, treatment_gin, 0, treatment_cats, msg_ti))
                    continue;

                // call for block ID
                ClearSelection();
                DataFrame blockFrame = GetCellEqual(treatmentVariable.Length, DataAcquisitionMode.CategoryCombineAllColumns, GroupIdentifierMode.GroupIdentifier, 1, 1, labb, null, true, DataAcquisitionWidth.Wide, false, out userCancelled, out wasPivoted, originGroup, MatchedTo(treatmentVariable.Origin as WorksheetOrigin, treatmentVariable));
                if (userCancelled || wasPivoted)
                    return null;
                ClassifierVariable blockVariable = (ClassifierVariable)blockFrame.Variables[0];
                double[] block_gid = blockVariable.Data;
                int block_maxgn = 0;
                for (int i = 0; i < blockVariable.GroupCount; i++)
                    if (block_maxgn < blockVariable.Groups[i].NBin)
                        block_maxgn = blockVariable.Groups[i].NBin;

                if (block_maxgn > treatment_cats)
                {
                    SdApplication.SoleInstance.Error("Two way ANOVA requires only one observation per block - you entered " + block_maxgn / (double)treatment_cats + ".\r\n\r\nPlease use a repeated/replicate measures method or a regression model instead.", msg_ti);
                    continue;
                }

                int rows = treatmentVariable.Length;

                // call for data
                ClearSelection();
                DataFrame dataFrame = GetCellEqual(rows, DataAcquisitionMode.NumericPreserveRows, GroupIdentifierMode.TreatmentAndBlock, 1, 1, labd, null, true, DataAcquisitionWidth.Wide, false, out userCancelled, out wasPivoted, originGroup, MatchedTo(treatmentVariable.Origin as WorksheetOrigin, treatmentVariable, blockVariable));
                if (userCancelled || wasPivoted)
                    return null;

                rows = treatmentVariable.Length;
                DoubleVariable dataVariable = (DoubleVariable)dataFrame.Variables[0];
                double[] dt = dataVariable.Data;

                int unplaced = RowWithoutIdentifier(treatment_gid, dt, rows);
                if (unplaced == 0)
                    unplaced = RowWithoutIdentifier(block_gid, dt, rows);
                if (unplaced > 0)
                {
                    SdApplication.SoleInstance.MsgboxX(Formatting.ERRCOLON + "row " + unplaced.ToString() + " of the data selected has a value but no treatment or block identifier.", MessageBoxButtons.OK, MessageBoxIcon.Exclamation, "Worksheet Data Selection", true);
                    continue;
                }

                DataFrame outputFrame = new();
                // fill the transport matrix with data arranged in treatments (columns) and blocks (rows)
                // Block codes share a global index, even when a treatment has no entry for one block.
                int blockRows = Math.Max(treatment_maxgn, blockVariable.GroupCount);
                for (int i = 0; i < treatment_cats; i++)
                {
                    double[] data = new double[blockRows];
                    for (int j = 0; j < blockRows; j++)
                        data[j] = Constant.MISSING;
                    for (int j = 0; j < rows; j++)
                        if (treatment_gid[j] == treatment_g[i] && block_gid[j] != Constant.MISSING)
                            data[(int)block_gid[j]] = dt[j];
                    string title = dataVariable.Title + (treatment_cats > 1 ? "_" + treatmentVariable.Title + "_" + treatment_gcat[i] : string.Empty);
                    outputFrame.Variables.Add(new DoubleVariable(data, title));
                }
                return outputFrame;
            }
        }

        /// <summary>
        /// Acquire a "wide" 2D frame from long data with two explicit group selectors and an implicit third one for repeated observations.
        /// </summary>
        /// <param name="min"></param>
        /// <param name="max"></param>
        /// <param name="neq"></param>
        /// <param name="subGroupSelectionLabel"></param>
        /// <param name="mode"></param>
        /// <param name="userCancelled"></param>
        /// <param name="wasPivoted"></param>
        /// <param name="originGroup"></param>
        /// <returns></returns>
        private DataFrame2D Gidx3(int min, int max, int neq, string subGroupSelectionLabel, DataAcquisitionMode2D mode, out bool userCancelled, out bool wasPivoted, int originGroup)
        {
            ClearSelection();
            string groupSelectionLabel = mode == DataAcquisitionMode2D.BlockThenGroup ? "Select treatment group/column identifier" : "Select GROUP identifier"; // Only BlockThenGroup uses medical terminology.
            DataFrame groupFrame = AskForCells(0, DataAcquisitionMode.CategoryCombineAllColumns, 1, 1, groupSelectionLabel, null, true, false, out userCancelled, out wasPivoted, originGroup);
            if (userCancelled)
                throw new TemplateOperationCancelledException();
            if (wasPivoted || groupFrame == null)
                return null;

            ClassifierVariable groupVariable = (ClassifierVariable)groupFrame.Variables[0];
            int rows = groupVariable.Length;
            int cats = groupVariable.GroupCount;
            double[] gid = groupVariable.Data;
            string[] gcat = new string[cats];
            double[] g = new double[cats];
            int[] gin = new int[cats];

            for (int i = 0; i < cats; i++)
            {
                gcat[i] = groupVariable.Groups[i].Label;
                gin[i] = groupVariable.Groups[i].NBin;
                g[i] = i;
            }
            int numberOfGroups = cats;
            if (numberOfGroups < min || numberOfGroups > max)
            {
                SelNumWarn(min, max, numberOfGroups, "StatsDirect Data Selection");
                return null;
            }
            int mingn = int.MaxValue;
            int maxgn = int.MinValue;
            for (int i = 0; i < numberOfGroups; i++)
            {
                if (gin[i] > maxgn)
                    maxgn = gin[i];
                if (gin[i] < mingn)
                    mingn = gin[i];
            }

            if (!EqGpWarn(neq, gin, 0, numberOfGroups, "StatsDirect Data Selection"))
                return null;

            ClearSelection();
            if (null == subGroupSelectionLabel)
                subGroupSelectionLabel = "Select SUB-GROUP identifier";
            DataFrame subGroupFrame = GetCellEqual(rows, DataAcquisitionMode.CategoryCombineAllColumns, GroupIdentifierMode.GroupIdentifier, 1, 1, subGroupSelectionLabel, null, true, DataAcquisitionWidth.Wide, false, out userCancelled, out wasPivoted, originGroup, MatchedTo(groupVariable.Origin as WorksheetOrigin, groupVariable));
            if (userCancelled)
                throw new TemplateOperationCancelledException();
            if (wasPivoted || subGroupFrame == null)
                return null;
            ClassifierVariable subGroupVariable = (ClassifierVariable)subGroupFrame.Variables[0];
            rows = groupVariable.Length;

            int scats = subGroupVariable.GroupCount;
            double[] sgid = subGroupVariable.Data;
            string[] sgcat = new string[scats];
            double[] sg = new double[scats];

            int numberOfSubGroups = scats;
            int minsgn = int.MaxValue;
            int maxsgn = int.MinValue;
            for (int i = 0; i < scats; i++)
            {
                sgcat[i] = subGroupVariable.Groups[i].Label;
                sg[i] = i;
                int sgin = subGroupVariable.Groups[i].NBin;
                if (sgin > maxsgn)
                    maxsgn = sgin;
                if (sgin < minsgn)
                    minsgn = sgin;
            }

            ClearSelection();
            DataFrame dataFrame = GetCellEqual(rows, DataAcquisitionMode.NumericPreserveRows, GroupIdentifierMode.GroupIdentifier, 1, 1, "Select DATA column", null, true, DataAcquisitionWidth.Wide, false, out userCancelled, out wasPivoted, originGroup, MatchedTo(groupVariable.Origin as WorksheetOrigin, groupVariable, subGroupVariable));
            if (userCancelled)
                throw new TemplateOperationCancelledException();
            if (wasPivoted || dataFrame == null)
                return null;
            DoubleVariable dataVariable = (DoubleVariable)dataFrame.Variables[0];
            rows = groupVariable.Length;

            string dlab = dataVariable.Title;
            double[] dt = dataVariable.Data;
            int unplaced = RowWithoutIdentifier(gid, dt, rows);
            if (unplaced == 0)
                unplaced = RowWithoutIdentifier(sgid, dt, rows);
            if (unplaced > 0)
                throw new TemplateOperationCancelledException("Row " + unplaced.ToString() + " of the data selected has a value but no group or sub-group identifier.", "Worksheet Data Selection");

            switch (mode)
            {
                case DataAcquisitionMode2D.GroupThenBlock:
                    {
                        // Major axis: group.  Minor axis: subgroup.  Variable contents: Repeated data values, may be jagged.
                        DataFrame2D resultFrame = new();
                        for (int groupNumber = 0; groupNumber < numberOfGroups; groupNumber++)
                        {
                            for (int subGroupNumber = 0; subGroupNumber < numberOfSubGroups; subGroupNumber++)
                            {
                                int cnt = 0;
                                double[] data = new double[maxgn];
                                for (int j = 0; j < rows; j++)
                                    if (gid[j] == g[groupNumber] && sgid[j] == sg[subGroupNumber])
                                        data[cnt++] = dt[j];
                                // Skip entering variables with no members - typically found at the end of jagged sources
                                if (cnt > 0)
                                {
                                    string title = groupVariable.Title + "_" + gcat[groupNumber] + " (" + subGroupVariable.Title + "_" + sgcat[subGroupNumber] + ")";
                                    IVariable variable = new DoubleVariable(data, title); // TODO: Origin
                                    variable.TruncateDataToLength(cnt);
                                    resultFrame.EnsureVariablesJagged(groupNumber + 1, subGroupNumber + 1); // Results may not be rectangular, hence this is done in the inner loop.
                                    resultFrame.Variables[groupNumber][subGroupNumber] = variable;
                                }
                            }
                        }
                        return resultFrame;
                    }
                case DataAcquisitionMode2D.BlockThenGroup:
                    {
                        // Major axis: Block/subject.  Minor axis: group.  Variable contents: data values ordered by repeat, padded with MISSING.
                        DataFrame2D resultFrame = new();
                        resultFrame.EnsureVariablesSquare(numberOfSubGroups, numberOfGroups);

                        int highestCnt = 0;
                        for (int group = 0; group < numberOfGroups; group++)
                        {
                            for (int subGroup = 0; subGroup < numberOfSubGroups; subGroup++)
                            {
                                int cnt = 0;
                                for (int row = 0; row < rows; row++)
                                {
                                    if (gid[row] == g[group] && sgid[row] == sg[subGroup])
                                    {
                                        if (null == resultFrame.Variables[subGroup][group])
                                        {
                                            DoubleVariable v = new() { Title = groupVariable.Title + "_" + gcat[(int)g[group]] + " (" + subGroupVariable.Title + "_" + sgcat[(int)sg[subGroup]] + ")" }; // TODO: Origin
                                            v.EnsureLength(maxsgn, Constant.MISSING);
                                            resultFrame.Variables[subGroup][group] = v;
                                        }
                                        ((DoubleVariable)resultFrame.Variables[subGroup][group]).Data[cnt++] = dt[row];
                                    }
                                }
                                highestCnt = Math.Max(highestCnt, cnt);
                            }
                        }
                        for (int group = 0; group < numberOfGroups; group++)
                            for (int subGroup = 0; subGroup < numberOfSubGroups; subGroup++)
                                resultFrame.Variables[subGroup][group]?.TruncateDataToLength(highestCnt);   //  a combination with no rows stays null, for the analysis to refuse
                        resultFrame.Name = " " + dlab + " (data), " + groupVariable.Title + " (group), " + subGroupVariable.Title + " (sub-group)";
                        return resultFrame;
                    }
                default:
                    throw new Exception("Unknown 2D data acquisition mode");
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="neq">If 0, this routine does nothing.  If -1, all elements in gin must be equal.  Otherwise, all elements in gin must equal neq.</param>
        /// <param name="gin"></param>
        /// <param name="lowerBound"></param>
        /// <param name="ng"></param>
        /// <param name="msg_ti"></param>
        /// <returns></returns>
        private static bool EqGpWarn(int neq, int[] gin, int lowerBound, int ng, string msg_ti)
        {
            if (0 == neq)
                return true;

            if (-1 == neq)
                neq = gin[lowerBound];

            for (int i = lowerBound; i < lowerBound + ng; i++)
            {
                if (gin[i] != neq)
                {
                    SdApplication.SoleInstance.MsgboxX(Formatting.ERRCOLON + "all groups must be the same size.", MessageBoxButtons.OK, MessageBoxIcon.Exclamation, msg_ti, true);
                    return false;
                }
            }
            return true;
        }

        /*
                private DataFrame GIDXW(DataAcquisitionMode mode, int min, int max, int neq, string lab, out double[,] wt, ref string wtlab, ref double sumwt, out bool userCancelled)
                {
                    const string msg_ti = "StatsDirect Data Selection";
                    string labd = "Select DATA";
                    string labw = "Select WEIGHTS";
                    string labg = "Select GROUP IDENTIFIERS";
                    if (!string.IsNullOrEmpty(lab))
                    {
                        labd += " for " + lab;
                        labw += " for " + lab;
                        labg += " for " + lab;
                    }

                    do
                    {
                        bool proceed = true;

                        // call for group ID
                        ClearSelection();
                        DataFrame groupFrame = GetCellArray(0, DataAcquisitionMode.CategoryCombineAllColumns, 1, 10, labg, null, true, false, out userCancelled);
                        if (userCancelled || null == groupFrame)
                        {
                            // User cancelled
                            wt = null;
                            return null;
                        }
                        int rows = groupFrame.MinRows;
                        ClassifierVariable groupVariable = groupFrame.Variables[0] as ClassifierVariable;
                        int cats = groupVariable.GroupCount;
                        string catlab = groupVariable.Title;
                        double[] gid = groupVariable.Data;
                        string[] gcat = new string[cats];
                        int[] gin = new int[cats];
                        double[] g = new double[cats];
                        int mingn = int.MaxValue;
                        int maxgn = int.MinValue;
                        for (int i = 0; i < cats; i++)
                        {
                            gcat[i] = groupVariable.get_Group(i).Label;
                            gin[i] = groupVariable.get_Group(i).NBin;
                            if (gin[i] > mingn)
                                mingn = gin[i];
                            if (gin[i] < maxgn)
                                maxgn = gin[i];
                            g[i] = i;
                        }
                        int ng = cats;

                        if (ng < min || ng > max)
                        {
                            SelNumWarn(min, max, ng, msg_ti);
                            proceed = false;
                        }

                        EqGpWarn(neq, gin, ng, msg_ti);

                        if (proceed)
                        {
                            // call for data
                            ClearSelection();
                            DataFrame dataFrame = GetCellEqual(rows, DataAcquisitionMode.NumericReplaceMissing, 1, 1, labd, null, true, true, out userCancelled);
                            if (userCancelled || null == dataFrame)
                            {
                                // User cancelled
                                wt = null;
                                return null;
                            }
                            DoubleVariable dataVariable = dataFrame.Variables[0]as DoubleVariable;
                            string datlab = dataVariable.Title;
                            double[] dt = dataVariable.Data;

                            // call for weights
                            ClearSelection();
                            DataFrame weightFrame = GetCellEqual(rows, DataAcquisitionMode.NumericReplaceMissing, 1, 1, labw, null, true, false, out userCancelled);
                            if (userCancelled || null == weightFrame)
                            {
                                // User cancelled
                                wt = null;
                                return null;
                            }
                            DoubleVariable weightVariable = weightFrame.Variables[0]as DoubleVariable;
                            wtlab = weightVariable.Title;
                            double[] w = weightVariable.Data;

                            double[,] ARR2 = new double[ng, maxgn];
                            ColumnData[] CDAT1 = new ColumnData[ng];
                            wt = new double[ng, maxgn];
                            for (int i = 0; i < ng; i++)
                            {
                                for (int j = 0; j < maxgn; j++)
                                {
                                    ARR2[i, j] = Constant.MISSING;
                                    wt[i, j] = Constant.MISSING;
                                }
                            }
                            sumwt = 0;
                            for (int i = 0; i < ng; i++)
                            {
                                int cnt = 0;
                                CDAT1[i].Sum = 0;
                                if (DataAcquisitionMode.NumericSkipMissing == mode)
                                {
                                    // skip missing data
                                    for (int j = 0; j < rows; j++)
                                    {
                                        if (gid[j] == g[i] && dt[j] != Constant.MISSING && w[j] != Constant.MISSING)
                                        {
                                            ARR2[i, cnt] = dt[j];
                                            wt[i, cnt] = w[j];
                                            CDAT1[i].Sum += dt[j];
                                            sumwt += w[j];
                                            cnt++;
                                        }
                                    }
                                }
                                else
                                {
                                    // include missing data but do not sum them
                                    for (int j = 0; j < rows; j++)
                                    {
                                        if (gid[j] == g[i])
                                        {
                                            ARR2[i, cnt] = dt[j];
                                            wt[i, cnt] = w[j];
                                            if (dt[j] != Constant.MISSING)
                                                CDAT1[i].Sum += dt[j];
                                            if (w[j] != Constant.MISSING)
                                                sumwt += w[j];
                                            cnt++;
                                        }
                                    }
                                }
                                CDAT1[i].Rows = cnt;
                                if (ng > 1)
                                {
                                    CDAT1[i].Title = datlab + "_" + catlab + "_" + gcat[i];
                                }
                                else
                                {
                                    CDAT1[i].Title = datlab;
                                }
                            }
                            if (sumwt != 0)
                                sumwt = rows / sumwt;
                            DataFrame outputFrame = null;
                            // Complete me
                            return outputFrame;
                        }
                    } while (true);
                }
        */

        /// <summary>
        /// The data of a grouped covariance from rows that each have a group identifier, one X and one or more replicates of Y. Null when the
        /// user cancelled or changed the layout.
        /// </summary>
        /// <param name="wasPivoted">true when the user changed to groups by column</param>
        private GroupedCovarianceData Gidxyr(out bool wasPivoted)
        {
            const string msgTi = "StatsDirect Data Selection";
            const string labd = "Select DATA";

            const int min = 2;
            const int max = 200;

            // asked again after a refusal (too few or too many groups, a value without an identifier), as the one way selection is
            while (true)
            {
                // call for group ID
                ClearSelection();
                DataFrame groupIdentifiers = AskForCells(0, DataAcquisitionMode.CategoryCombineAllColumns, 1, 10, "Select GROUP/SERIES IDENTIFIERS", null, true, false, out bool cancelled, out wasPivoted, 0);
                if (cancelled || wasPivoted)
                    return null;

                MinMax minMax = new();
                ClassifierVariable groupIdentifierVariable = (ClassifierVariable)groupIdentifiers.Variables[0];
                int rows = groupIdentifierVariable.Length;
                int cats = groupIdentifierVariable.GroupCount;
                string catlab = groupIdentifierVariable.Title;
                double[] gid = new double[rows + 1];
                string[] gcat = new string[cats + 1];
                for (int i = 1; i <= rows; i++)
                {
                    gid[i] = groupIdentifierVariable.Data[i - 1];
                }
                for (int i = 1; i <= cats; i++)
                {
                    gcat[i] = groupIdentifierVariable.Groups[i - 1].Label;
                }

                // find number of categories
                int ng = 1;
                double[] g = new double[rows + 1];
                int[] gin = new int[rows + 1];
                for (int j = 1; j <= rows; j++)
                {
                    if (gid[j] != Constant.MISSING)
                    {
                        g[1] = gid[j];
                        gin[1] = 1;
                        break;
                    }
                }
                for (int j = 2; j <= rows; j++)
                {
                    bool newa = true;
                    if (gid[j] == Constant.MISSING)
                    {
                        newa = false;
                    }
                    else
                    {
                        for (int i = 1; i <= ng; i++)
                        {
                            if (gid[j] == g[i])
                            {
                                newa = false;
                                gin[i]++;
                                break;
                            }
                        }
                    }
                    if (newa)
                    {
                        ng++;
                        g[ng] = gid[j];
                        gin[ng] = 1;
                    }
                }

                if (ng < min || ng > max)
                {
                    SelNumWarn(min, max, ng, msgTi);
                    continue;
                }

                int maxgn = int.MinValue;
                for (int i = 1; i <= ng; i++)
                {
                    if (gin[i] > maxgn)
                        maxgn = gin[i];
                }

                // Call for y data
                minMax.MinY = double.MaxValue;
                minMax.MaxY = double.MinValue;
                ClearSelection();
                DataFrame replicatesFrame = GetCellEqual(rows, DataAcquisitionMode.NumericPreserveRows, GroupIdentifierMode.GroupIdentifier, 1, 200, labd + " for Y (VERTICAL AXIS) REPLICATES", null, true, DataAcquisitionWidth.Wide, false, out cancelled, out wasPivoted, 0, MatchedTo(groupIdentifierVariable.Origin as WorksheetOrigin, groupIdentifierVariable));
                if (cancelled || wasPivoted)
                    return null;
                rows = groupIdentifierVariable.Length;

                int nrep = replicatesFrame.VariableCount;

                // a row that has a value but no identifier cannot be placed in a group: the selection is refused by the row, rather
                // than the value being left out in silence (each replicate column in turn here, and the x column below)
                int unplaced = 0;
                for (int k = 1; k <= nrep && unplaced == 0; k++)
                    unplaced = RowWithoutIdentifier(groupIdentifierVariable.Data, ((DoubleVariable)replicatesFrame.Variables[k - 1]).Data, rows);
                if (unplaced > 0)
                {
                    SdApplication.SoleInstance.MsgboxX(Formatting.ERRCOLON + "row " + unplaced.ToString() + " of the Y data selected has a value but no group identifier.", MessageBoxButtons.OK, MessageBoxIcon.Exclamation, "Worksheet Data Selection", true);
                    ClearSelection();
                    continue;
                }

                // Call for x data
                minMax.MinX = double.MaxValue;
                minMax.MaxX = double.MinValue;
                ClearSelection();
                DataFrame xFrame = GetCellEqual(rows, DataAcquisitionMode.NumericPreserveRows, GroupIdentifierMode.GroupIdentifier, 1, 1, labd + " for X (HORIZONTAL AXIS)", null, true, DataAcquisitionWidth.Wide, false, out cancelled, out wasPivoted, 0,
                    MatchedTo(groupIdentifierVariable.Origin as WorksheetOrigin, replicatesFrame.Variables.Append(groupIdentifierVariable).ToArray()));
                if (cancelled || wasPivoted)
                    return null;
                rows = groupIdentifierVariable.Length;
                DoubleVariable xVariable = (DoubleVariable)xFrame.Variables[0];
                unplaced = RowWithoutIdentifier(groupIdentifierVariable.Data, xVariable.Data, rows);
                if (unplaced > 0)
                {
                    SdApplication.SoleInstance.MsgboxX(Formatting.ERRCOLON + "row " + unplaced.ToString() + " of the X data selected has a value but no group identifier.", MessageBoxButtons.OK, MessageBoxIcon.Exclamation, "Worksheet Data Selection", true);
                    ClearSelection();
                    continue;
                }
                string unusableGroup = GroupWithoutUsableCovarianceRows(groupIdentifierVariable, xVariable, replicatesFrame);
                if (unusableGroup != null)
                {
                    SdApplication.SoleInstance.MsgboxX(Formatting.ERRCOLON + "group " + unusableGroup + " has no rows with both X and Y observations.", MessageBoxButtons.OK, MessageBoxIcon.Exclamation, "Worksheet Data Selection", true);
                    ClearSelection();
                    continue;
                }

                // The rows placed in their groups with the missing values left out, as the selection by separate columns leaves them out of
                // each series: a row whose x is missing is left out of its group, and a replicate of y that is missing is left out of its
                // level (such values were taken into the sums of the analysis as numbers)
                double[][] replicates = new double[nrep][];
                for (int k = 1; k <= nrep; k++)
                    replicates[k - 1] = ((DoubleVariable)replicatesFrame.Variables[k - 1]).Data;
                PlaceByGroup(groupIdentifierVariable.Data, g, ng, rows, maxgn, xVariable.Data, replicates, out double[,] x, out double[,,] y, out int[,] ny, out int[] levels, out double[] sums);
                ColumnData[] cd = new ColumnData[ng + 1];
                for (int i = 1; i <= ng; i++)
                {
                    cd[i] = new ColumnData { Sum = sums[i], Rows = levels[i] };
                    if (ng > 1)
                        cd[i].Title = catlab + "_" + gcat[i];
                    else
                        cd[i].Title = catlab;
                    for (int j = 1; j <= levels[i]; j++)
                    {
                        if (x[i, j] > minMax.MaxX)
                            minMax.MaxX = x[i, j];
                        if (x[i, j] < minMax.MinX)
                            minMax.MinX = x[i, j];
                        for (int r = 1; r <= ny[i, j]; r++)
                        {
                            if (y[i, j, r] > minMax.MaxY)
                                minMax.MaxY = y[i, j, r];
                            if (y[i, j, r] < minMax.MinY)
                                minMax.MinY = y[i, j, r];
                        }
                    }
                }
                return CovarianceData(x, y, ny, cd, maxgn, nrep, xVariable.Title, minMax);
            }
        }

        /// <summary>Says how many columns have to be selected.</summary>
        /// <param name="hidden">The number of hidden columns in the selection, which are not among <paramref name="totcols"/></param>
        public static void SelNumWarn(int min, int max, int totcols, string msg_ti, int hidden = 0)
        {
            if (min != max && totcols >= min && totcols <= max)
                return;
            int wanted = totcols < min ? min : max;
            string leftOut = hidden == 0 ? string.Empty : hidden == 1 ? " A hidden column in your selection was left out." : " " + hidden.ToString() + " hidden columns in your selection were left out.";
            SdApplication.SoleInstance.MsgboxX(Formatting.ERRCOLON + "you must select " + wanted.ToString() + " column" + (wanted > 1 ? "s" : string.Empty)
                + (min == max ? string.Empty : totcols < min ? " or more" : " or fewer") + " but you selected " + totcols.ToString() + "." + leftOut, MessageBoxButtons.OK, MessageBoxIcon.Exclamation, msg_ti, true);
        }

        private void ClearSelection()
        {
            grid.ClearSelection();
        }

        /// <summary>The cells that the user selects.  When they are selected in another worksheet window, reached by its tab, the steps that follow go on there.</summary>
        private DataFrame AskForCells(int rowLengthHint, DataAcquisitionMode mode, int minimumColumns, int maximumColumns, string selectionMessage, string cancelButtonLabel, bool allowUserToPivot,
            bool mightBeBatching, out bool userCancelled, out bool wasPivoted, int originGroup, WorksheetOrigin rowReference = null, IReadOnlyList<bool> codingRows = null)
        {
            DataFrame frame = grid.GetCellArray(rowLengthHint, mode, minimumColumns, maximumColumns, selectionMessage, cancelButtonLabel, allowUserToPivot, mightBeBatching,
                out userCancelled, out wasPivoted, originGroup, rowReference, codingRows);
            if (grid is frmSpreadsheetGear window) grid = window.SelectedIn;
            return frame;
        }
    }
}

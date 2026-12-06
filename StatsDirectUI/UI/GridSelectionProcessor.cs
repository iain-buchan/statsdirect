using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.Utilities;
using System;
using System.Collections.Generic;
using System.Windows.Forms;
using StatsDirect.TemplateProcessing;

namespace StatsDirect.UI
{
    /// <summary>
    /// Handles higher-level data selection functions than the grid's GetCellArray.
    /// </summary>
    class GridSelectionProcessor
    {
        private readonly IGrid grid;

        public GridSelectionProcessor(IGrid g)
        {
            grid = g;
        }

        // The analyses whose predictors must come from the worksheet rows of the selection they are matched to. Their other
        // row-matched columns, such as weights, exposure, events, totals, strata and case-control indicators, must too.
        private static readonly HashSet<string> RowMatchedOperations = new(StringComparer.Ordinal)
            { "MultipleLinearRegression", "LogisticRegression", "PoissonRegression", "CoxRegression", "ConditionalLogisticRegression" };

        /// <summary>True for a row-matched column of those analyses other than the predictors, which are checked as they are read,
        /// before any question about coding them.</summary>
        internal static bool MatchesWorksheetRows(string operationName, FrameParameter parameter) =>
            parameter != null && parameter.PreserveRowAlignment && operationName != null && RowMatchedOperations.Contains(operationName)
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
                if (frameParameter.ColumnsAreSameLength || frameParameter.HasLength || null != frameParameter.SameLengthAsParameter && frameParameter.SameLengthAsParameter.Count > 0)
                {
                    int requiredLength = 0;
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
                                    foreach (IVariable variable in f.Variables)
                                        if (variable.Length == requiredLength && variable.Origin is WorksheetOrigin origin)
                                        {
                                            rowReference = origin;
                                            break;
                                        }
                                }
                                break;
                            }
                        }
                    }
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
                        processor.NextOriginGroup(), rowReference, CoxCodingRows(frameParameter, parameters));
                    // A count cannot show a column one row out. Where the worksheet rows of both are known, a row-matched column
                    // of these analyses must cover the rows of the selection it is matched to; otherwise it is asked for again.
                    if (frame != null && MatchesWorksheetRows(parameter.Operation?.Name, frameParameter)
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
                            frame = grid.GetCellArray(0, frameParameter.SelectionMode, minimumColumns, maximumColumns, selectionMessage, frameParameter.CancelSkipsParameter, frameParameter.ShouldAskForGroupId, false, out userCancelled, out wasPivoted, processor.NextOriginGroup());
                        }
                        if (!wasPivoted)
                            break;
                    }
                }
                if (null != frame)
                {
                    if (frameParameter.SelectionMode == DataAcquisitionMode.NumericPreserveRows || frameParameter.SelectionMode == DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows)
                        NormalizePeerSelectedHeaders(frame, grid as IGetCells);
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
                                DataFrame subFrame = grid.GetCellArray(0, DataAcquisitionMode.NumericReplaceMissing, 1, 90, "Select subgroups for group " + (g + 1), parameter.CancelSkipsParameter, true, false, out userCancelled, out bool wasPivoted, originGroup);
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
                            DataFrame2D frame = new();
                            int repeats = SdApplication.SoleInstance.GetInteger("Number of repeats", frame2dParameter.Operation.ToString(), 2, out bool userCancelled);
                            if (userCancelled || repeats <= 1)
                            {
                                // Cancelling the number of groups probably implies that the user wants to select by group
                                SdApplication.SoleInstance.Preferences.SelectGroupsByIdentifier = true;
                                continue;
                            }

                            // If we get here, we have some repeats
                            int cols = 0;
                            int rows = 0;
                            WorksheetOrigin repeatRowReference = null;
                            bool startAgain = false;
                            frame.Name = string.Empty;
                            for (int rpt = 1; rpt <= repeats; rpt++)
                            {
                                frame.Name += " (";
                                ClearSelection();
                                DataFrame repeatFrame = ReadRepeatedObservations(rows, rpt, parameter.CancelSkipsParameter, originGroup, repeatRowReference, out userCancelled, out bool wasPivoted);
                                // No frame was returned, either because the user cancelled or because of an error.  Distinguish the two cases!
                                if (userCancelled)
                                {
                                    if (null != frame2dParameter.CancelSkipsParameter)
                                        return null;
                                    throw new TemplateOperationCancelledException();
                                }
                                if (null == repeatFrame)
                                {
                                    if (wasPivoted)
                                        startAgain = true;
                                    break;
                                }

                                bool ok = true;
                                if (1 == rpt)
                                {
                                    // Wait for a selection then dim the array
                                    rows = repeatFrame.MinRows;
                                    cols = repeatFrame.VariableCount;
                                    repeatRowReference = repeatFrame.Variables[0].Origin as WorksheetOrigin;
                                    frame.EnsureVariablesSquare(rows, cols);
                                    foreach (IList<IVariable> vl in frame.Variables)
                                    {
                                        for (int i = 0; i < vl.Count; i++)
                                        {
                                            DoubleVariable v = new();
                                            v.EnsureLength(repeats);
                                            vl[i] = v;
                                        }
                                    }
                                }
                                else
                                {
                                    if (repeatFrame.MinRows != rows || repeatFrame.VariableCount != cols)
                                    {
                                        SdApplication.SoleInstance.MsgboxX("You must have the same number of subjects and treatments for each repeat, mark missing data with an asterisk if they are at the end of a column", MessageBoxButtons.OK, MessageBoxIcon.Exclamation, frame2dParameter.Operation.ToString(), true);
                                        rpt--; // Try again
                                        ok = false;
                                    }
                                }
                                if (ok)
                                {
                                    for (int c = 0; c < cols; c++)
                                    {
                                        DoubleVariable v = (DoubleVariable)repeatFrame.Variables[c];
                                        // 'CDAT2(rpt, c) = CDAT1(c)
                                        for (int r = 0; r < rows; r++)
                                            ((DoubleVariable)frame.Variables[r][c]).Data[rpt - 1] = v.Data[r];
                                        if (0 == c)
                                            frame.Name += repeatFrame.Variables[c].Title;
                                        else
                                            frame.Name += ", " + repeatFrame.Variables[c].Title;
                                    }
                                }
                                frame.Name += ")";
                            }
                            if (!startAgain)
                                return frame;
                        }
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(parameter), frame2dParameter.DataAcquisitionMode, "Only GroupThenBlock and BlockThenGroup are known");
                }
            }
        }

        private DataFrame ReadRepeatedObservations(int requiredRows, int repeat, string cancelLabel, int originGroup,
            WorksheetOrigin rowReference, out bool userCancelled, out bool wasPivoted)
        {
            return GetCellEqual(requiredRows, DataAcquisitionMode.NumericPreserveRows, GroupIdentifierMode.GroupIdentifier, 2, 200,
                "Select subject (row) by treatment (column) data for repeat " + repeat, cancelLabel, true,
                DataAcquisitionWidth.Wide, false, out userCancelled, out wasPivoted, originGroup, rowReference);
        }

        public GroupedCovarianceData FillGroupedCovarianceParameter(ITemplateProcessor processor)
        {
            double[,,] y = null;
            int k = 0;
            int maxr = 0;
            int maxreps = 0;
            ColumnData[] cx = null;
            string xlab = string.Empty;
            MinMax minMax = null;

            ClearSelection();
            while (true)
            {
                double[,] xt;
                if (SdApplication.SoleInstance.Preferences.SelectGroupsByIdentifier)
                {
                    bool ok = Gidxyr(out xt, ref y, ref k, ref maxr, ref maxreps, ref cx, ref xlab, ref minMax, out int[,] ny);
                    if (ok)
                    {
                        double[] b = new double[k + 1];
                        double[] a = new double[k + 1];
                        string[] bnam = new string[k + 1];
                        double[] rssx = new double[k + 1];
                        double[] xmean = new double[k + 1];
                        double[] ymean = new double[k + 1];
                        int[] nxi = new int[k + 1];
                        for (int g = 1; g <= k; g++)
                            nxi[g] = cx[g].Rows;   // the levels of each group; the replicates present at each level are counted by the placing
                        ITemplateHost host = SdApplication.SoleInstance;
                        ConfidenceIntervalParameter ciParam = new() { CanDefault = true, Name = "ci" };
                        ParameterBag filledCi = host.FillParameter(processor, ciParam, new ParameterBag(), false);

                        // If we get here, the operation acquired all its parameters successfully
                        GroupedCovarianceData gcd = new()
                        {
                            a = a,
                            b = b,
                            bnam = bnam,
                            cx = cx,
                            GAMMA = filledCi["ci"].AsDouble,
                            k = k,
                            maxr = maxr,
                            maxreps = maxreps,
                            minMax = minMax,
                            nxi = nxi,
                            ny = ny,
                            rssx = rssx,
                            xlab = xlab,
                            xmean = xmean,
                            xt = xt,
                            y = y,
                            ymean = ymean
                        };
                        return gcd;
                    }
                }
                else
                {
                    minMax = new MinMax
                    {
                        MinX = double.MaxValue,
                        MaxX = double.MinValue,
                        MinY = double.MaxValue,
                        MaxY = double.MinValue
                    };
                    DataFrame predictorsFrame = grid.GetCellArray(0, DataAcquisitionMode.NumericSkipMissing, 2, 200, "Select data for PREDICTOR (x axis) SERIES", null, true, false, out bool cancelled, out bool wasPivoted, 0);
                    if (cancelled)
                        break;
                    if (wasPivoted)
                        continue;

                    k = predictorsFrame.VariableCount;
                    // Store the X Data temporarily
                    maxr = predictorsFrame.MaxRows;
                    xt = new double[k + 1, maxr + 1];
                    cx = new ColumnData[k + 1];
                    for (int c = 1; c <= k; c++)
                    {
                        DoubleVariable v = (DoubleVariable)predictorsFrame.Variables[c - 1];
                        cx[c] = new ColumnData { Title = v.Title, Rows = v.Length, Sum = v.Sum };
                        xlab += v.Title + " ";
                        for (int r = 1; r <= cx[c].Rows; r++)
                        {
                            xt[c, r] = v.Data[r - 1];
                            if (xt[c, r] != Constant.MISSING)
                            {
                                if (xt[c, r] > minMax.MaxX)
                                    minMax.MaxX = xt[c, r];
                                if (xt[c, r] < minMax.MinX)
                                    minMax.MinX = xt[c, r];
                            }
                        }
                    }
                    if (xlab.Length > 70)
                        xlab = xlab.Substring(0, 70);

                    bool yrep = SdApplication.SoleInstance.GetBoolean("Use Y replicates", "Grouped linear covariance", false, out cancelled);
                    if (cancelled)
                        break;
                    double[] b = new double[k + 1];
                    double[] a = new double[k + 1];
                    string[] bnam = new string[k + 1];
                    double[] rssx = new double[k + 1];
                    double[] xmean = new double[k + 1];
                    double[] ymean = new double[k + 1];
                    int[] nxi = new int[k + 1];
                    int[,] ny = new int[k + 1, maxr + 1];
                    y = new double[k + 1, maxr + 1, 2];
                    for (int g = 1; g <= k; g++)
                    {
                        int nx = cx[g].Rows;
                        nxi[g] = nx;
                        if (yrep)
                        {
                            // Get Y replicates
                            ClearSelection();
                            DataFrame replicatesFrame = grid.GetCellArray(0, DataAcquisitionMode.NumericSkipMissing, nx, nx, "Select Data for OUTCOME (Y axis) REPLICATES for x SERIES " + g.ToString() + " LEVELS", null, false, false, out cancelled, out wasPivoted, 0);
                            if (cancelled || wasPivoted)
                                break; // This data selection cancelled, try again!

                            if (replicatesFrame.MaxRows > maxreps)
                            {
                                maxreps = replicatesFrame.MaxRows;
                                double[,,] yNew = new double[k + 1, maxr + 1, maxreps + 1];
                                for (int i0 = 0; i0 <= y.GetUpperBound(0); i0++)
                                    for (int i1 = 0; i1 <= y.GetUpperBound(1); i1++)
                                        for (int i2 = 0; i2 <= y.GetUpperBound(2); i2++)
                                            yNew[i0, i1, i2] = y[i0, i1, i2];
                                y = yNew;
                            }
                            for (int j = 1; j <= nx; j++)
                            {
                                DoubleVariable v = (DoubleVariable)replicatesFrame.Variables[j - 1];
                                ny[g, j] = v.Length;
                                for (int j2 = 1; j2 <= ny[g, j]; j2++)
                                {
                                    y[g, j, j2] = v.Data[j2 - 1];
                                    if (y[g, j, j2] != Constant.MISSING)
                                    {
                                        if (y[g, j, j2] > minMax.MaxY)
                                            minMax.MaxY = y[g, j, j2];
                                        if (y[g, j, j2] < minMax.MinY)
                                            minMax.MinY = y[g, j, j2];
                                    }
                                }
                            }
                        }
                        else
                        {
                            // Get single column values for y
                            double[,,] yNew = new double[k + 1, maxr + 1, 2];
                            for (int i0 = 0; i0 <= y.GetUpperBound(0); i0++)
                                for (int i1 = 0; i1 <= y.GetUpperBound(1); i1++)
                                    for (int i2 = 0; i2 <= y.GetUpperBound(2); i2++)
                                        yNew[i0, i1, i2] = y[i0, i1, i2];
                            y = yNew;
                            ClearSelection();
                            DataFrame outcomeFrame = GetCellEqual(nx, DataAcquisitionMode.NumericSkipMissing, GroupIdentifierMode.GroupIdentifier, 1, 1, "Select Data for OUTCOME (Y) for PREDICTOR " + g + " {" + cx[g].Title.Substring(0, Math.Min(20, cx[g].Title.Length)) + "}", null, false, DataAcquisitionWidth.Wide, false, out cancelled, out wasPivoted, 0);
                            if (cancelled || wasPivoted)
                                break; // Failed selection, go round again
                            DoubleVariable outcomeVariable = (DoubleVariable)outcomeFrame.Variables[0];
                            for (int j = 1; j <= nx; j++)
                            {
                                ny[g, j] = 1;
                                y[g, j, 1] = outcomeVariable.Data[j - 1];
                                if (y[g, j, 1] != Constant.MISSING)
                                {
                                    if (y[g, j, 1] > minMax.MaxY)
                                        minMax.MaxY = y[g, j, 1];
                                    if (y[g, j, 1] < minMax.MinY)
                                        minMax.MinY = y[g, j, 1];
                                }
                            }
                        }
                    }

                    ConfidenceIntervalParameter ciParam = new() { CanDefault = true, Name = "ci" };
                    ParameterBag filledCi = SdApplication.TemplateHost.FillParameter(new TemplateProcessor(SdApplication.TemplateHost), ciParam, new ParameterBag(), false);

                    // If we get here, the operation acquired all its parameters successfully
                    GroupedCovarianceData gcd = new()
                    {
                        a = a,
                        b = b,
                        bnam = bnam,
                        cx = cx,
                        GAMMA = filledCi["ci"].AsDouble,
                        k = k,
                        maxr = maxr,
                        maxreps = maxreps,
                        minMax = minMax,
                        nxi = nxi,
                        ny = ny,
                        rssx = rssx,
                        xlab = xlab,
                        xmean = xmean,
                        xt = xt,
                        y = y,
                        ymean = ymean
                    };
                    return gcd;
                }
            }
            // If we get here, the user cancelled the operation
            throw new TemplateOperationCancelledException();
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
        private DataFrame GetCellEqual(int requiredRows, DataAcquisitionMode mode, GroupIdentifierMode groupIdentifierMode, int minimumColumns, int maximumColumns, string selectionMessage, string cancelButtonLabel, bool allowUserToPivot, DataAcquisitionWidth width, bool mightBeBatching, out bool userCancelled, out bool wasPivoted, int originGroup, WorksheetOrigin groupHeaderReference = null, IReadOnlyList<bool> codingRows = null)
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
                        frame = grid.GetCellArray(requiredRows, mode, minimumColumns, maximumColumns, selectionMessage, cancelButtonLabel, allowUserToPivot, mightBeBatching, out userCancelled, out wasPivoted, originGroup, groupHeaderReference, codingRows);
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
                else
                {
                    // Defined minimum length, and we didn't hit it.
                    string providedRows = allEqualLength ? frame.MinRows.ToString() + " rows"
                        : frame.MinRows.ToString() + " to " + frame.MaxRows.ToString() + " rows per column";
                    SdApplication.SoleInstance.MsgboxX(Formatting.ERRCOLON + "each selected column must provide " + requiredRows.ToString()
                        + " data rows. This selection provides " + providedRows + ".\r\n\r\nSelect matching row ranges, checking their first and last rows and any blank or hidden rows.",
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
                variable.Origin = new WorksheetOrigin(origin.WorkbookPath, origin.WorksheetName, origin.Column, origin.TopRow, origin.Rows,
                    origin.Mode, true, origin.WasFiltered, origin.OriginGroup)
                {
                    // The proved empty header was part of the acquired visible values; keep the new data and their physical rows aligned.
                    DataRowIndices = origin.DataRowIndices?.Length == requiredRows + 1 ? origin.DataRowIndices[1..] : null,
                    WasPadded = origin.WasPadded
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
                DataFrame groupIdFrame = grid.GetCellArray(0, DataAcquisitionMode.CategoryCombineAllColumns, 1, 20, labg, null, true, false, out userCancelled, out wasPivoted, originGroup);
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
                DataFrame dataFrame = GetCellEqual(groupIdVariable.Length, DataAcquisitionMode.NumericPreserveRows, GroupIdentifierMode.GroupIdentifier, 1, 1, labd, null, true, DataAcquisitionWidth.Wide, true, out userCancelled, out wasPivoted, originGroup, groupIdVariable.Origin as WorksheetOrigin);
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
                        variable.Data[retained++] = value;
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
                DataFrame treatmentFrame = grid.GetCellArray(0, DataAcquisitionMode.CategoryCombineAllColumns, 1, 1, labt, null, true, false, out userCancelled, out wasPivoted, originGroup);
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
                DataFrame blockFrame = GetCellEqual(treatmentVariable.Length, DataAcquisitionMode.CategoryCombineAllColumns, GroupIdentifierMode.GroupIdentifier, 1, 1, labb, null, true, DataAcquisitionWidth.Wide, false, out userCancelled, out wasPivoted, originGroup);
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
                DataFrame dataFrame = GetCellEqual(rows, DataAcquisitionMode.NumericPreserveRows, GroupIdentifierMode.TreatmentAndBlock, 1, 1, labd, null, true, DataAcquisitionWidth.Wide, false, out userCancelled, out wasPivoted, originGroup, treatmentVariable.Origin as WorksheetOrigin);
                if (userCancelled || wasPivoted)
                    return null;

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
            DataFrame groupFrame = grid.GetCellArray(0, DataAcquisitionMode.CategoryCombineAllColumns, 1, 1, groupSelectionLabel, null, true, false, out userCancelled, out wasPivoted, originGroup);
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
            DataFrame subGroupFrame = GetCellEqual(rows, DataAcquisitionMode.CategoryCombineAllColumns, GroupIdentifierMode.GroupIdentifier, 1, 1, subGroupSelectionLabel, null, true, DataAcquisitionWidth.Wide, false, out userCancelled, out wasPivoted, originGroup);
            if (userCancelled)
                throw new TemplateOperationCancelledException();
            if (wasPivoted || subGroupFrame == null)
                return null;
            ClassifierVariable subGroupVariable = (ClassifierVariable)subGroupFrame.Variables[0];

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
            DataFrame dataFrame = GetCellEqual(rows, DataAcquisitionMode.NumericPreserveRows, GroupIdentifierMode.GroupIdentifier, 1, 1, "Select DATA column", null, true, DataAcquisitionWidth.Wide, false, out userCancelled, out wasPivoted, originGroup, groupVariable.Origin as WorksheetOrigin);
            if (userCancelled)
                throw new TemplateOperationCancelledException();
            if (wasPivoted || dataFrame == null)
                return null;
            DoubleVariable dataVariable = (DoubleVariable)dataFrame.Variables[0];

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

        private bool Gidxyr(out double[,] x, ref double[,,] y, ref int ng, ref int maxgn, ref int nrep, ref ColumnData[] cd, ref string xlab, ref MinMax minMax, out int[,] ny)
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
                DataFrame groupIdentifiers = grid.GetCellArray(0, DataAcquisitionMode.CategoryCombineAllColumns, 1, 10, "Select GROUP/SERIES IDENTIFIERS", null, true, false, out bool cancelled, out bool wasPivoted, 0);
                if (cancelled)
                    break;
                if (wasPivoted)
                    continue;

                minMax = new MinMax();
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
                ng = 1;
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

                maxgn = int.MinValue;
                for (int i = 1; i <= ng; i++)
                {
                    if (gin[i] > maxgn)
                        maxgn = gin[i];
                }

                // Call for y data
                minMax.MinY = double.MaxValue;
                minMax.MaxY = double.MinValue;
                ClearSelection();
                DataFrame replicatesFrame = GetCellEqual(rows, DataAcquisitionMode.NumericPreserveRows, GroupIdentifierMode.GroupIdentifier, 1, 200, labd + " for Y (VERTICAL AXIS) REPLICATES", null, true, DataAcquisitionWidth.Wide, false, out cancelled, out wasPivoted, 0, groupIdentifierVariable.Origin as WorksheetOrigin);
                if (cancelled || wasPivoted)
                    break;

                nrep = replicatesFrame.VariableCount;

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
                DataFrame xFrame = GetCellEqual(rows, DataAcquisitionMode.NumericPreserveRows, GroupIdentifierMode.GroupIdentifier, 1, 1, labd + " for X (HORIZONTAL AXIS)", null, true, DataAcquisitionWidth.Wide, false, out cancelled, out wasPivoted, 0, groupIdentifierVariable.Origin as WorksheetOrigin);
                if (cancelled || wasPivoted)
                    break;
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
                xlab = xVariable.Title;

                // The rows placed in their groups with the missing values left out, as the selection by separate columns leaves them out of
                // each series: a row whose x is missing is left out of its group, and a replicate of y that is missing is left out of its
                // level (such values were taken into the sums of the analysis as numbers)
                double[][] replicates = new double[nrep][];
                for (int k = 1; k <= nrep; k++)
                    replicates[k - 1] = ((DoubleVariable)replicatesFrame.Variables[k - 1]).Data;
                PlaceByGroup(groupIdentifierVariable.Data, g, ng, rows, maxgn, xVariable.Data, replicates, out x, out y, out ny, out int[] levels, out double[] sums);
                cd = new ColumnData[ng + 1];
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
                return true;
            }

            // If we get here, the user cancelled
            x = null;
            ny = null;
            return false;
        }

        public static void SelNumWarn(int min, int max, int totcols, string msg_ti)
        {
            if (min == max)
                SdApplication.SoleInstance.MsgboxX(Formatting.ERRCOLON + "you must select " + min.ToString() + " column" + (min > 1 ? "s" : string.Empty) + " but you selected " + totcols.ToString() + ".", MessageBoxButtons.OK, MessageBoxIcon.Exclamation, msg_ti, true);
            else
            {
                if (totcols < min)
                    SdApplication.SoleInstance.MsgboxX(Formatting.ERRCOLON + "you must select " + min.ToString() + " column" + (min > 1 ? "s" : string.Empty) + " or more but you selected " + totcols.ToString() + ".", MessageBoxButtons.OK, MessageBoxIcon.Exclamation, msg_ti, true);
                else if (totcols > max)
                    SdApplication.SoleInstance.MsgboxX(Formatting.ERRCOLON + "you must select " + max.ToString() + " column" + (max > 1 ? "s" : string.Empty) + " or fewer but you selected " + totcols.ToString() + ".", MessageBoxButtons.OK, MessageBoxIcon.Exclamation, msg_ti, true);
            }
        }

        private void ClearSelection()
        {
            grid.ClearSelection();
        }
    }
}

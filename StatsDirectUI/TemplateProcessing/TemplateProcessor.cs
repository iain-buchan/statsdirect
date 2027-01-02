using System;
using System.Collections.Generic;
using StatsDirect.Charting;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.UI;
using StatsDirect.Utilities;
using System.Globalization;
using System.Linq;
using StatsDirect.Templates;

namespace StatsDirect.TemplateProcessing
{
    /// <summary>
    /// An interface-agnostic template operation processor.
    /// </summary>
    public sealed class TemplateProcessor : ITemplateProcessor
    {
        private readonly ITemplateHost host;
        private readonly TakeANumber takeAnOriginGroup;
        private const string STATSDIRECT_CHART_OPTIONS = "statsdirect-chart-options";
        private const string STATSDIRECT_CHART_SCALE_PARAMETERS = "statsdirect-chart-scale-parameters";
        private const string STATSDIRECT_FRAME_PANE = "statsdirect-frame-pane";
        private const string STATSDIRECT_REPORT_PANE = "statsdirect-report-pane";

        // The run of an operation under way: its outputs to the report (the text of an analysis, then its chart) make one item there
        private OperationRun currentRun;   // the run of the operation: the report keeps its record with each item the run puts there
        private bool wroteResults;   // once the operation has put out a result, its own output may have moved the cells it read
        private bool wroteFrame;     // once it has written a frame, the frames after it follow that one

        public TemplateProcessor(ITemplateHost host)
        {
            this.host = host;
            takeAnOriginGroup = new TakeANumber();
        }

        /// <summary>
        /// Run the operation to completion or error.
        /// </summary>
        /// <param name="operation"></param>
        /// <param name="startingParameters">If non-null, some parameters to be used as defaults.</param>
        StepOutput ITemplateProcessor.Execute(Operation operation, ParameterBag startingParameters)
        {
            host.Operation = operation;
            currentRun = new OperationRun(operation, startingParameters);
            wroteResults = wroteFrame = false;
            ParameterBag filledParameters = startingParameters ?? new ParameterBag();

            // Check preconditions; fail if any fail.
            foreach (Precondition precondition in operation.Preconditions)
            {
                if (!precondition.Check(this, filledParameters))
                {
                    host.Error(precondition.FailureMessage, "Cannot run operation");
                    return null;
                }
            }

            // Prepare the steps, to give an opportunity for some parts of the system to set themselves up
            foreach (Step step in operation.Steps)
            {
                Prepare(step, filledParameters);
            }

            // Run each step in turn
            foreach (Step step in operation.Steps)
            {
                try
                {
                    StepOutput stepOutput = Execute(step, filledParameters);
                    filledParameters = stepOutput.ParameterBag;
                }
                catch (TemplateOperationCancelledException ex)
                {
                    if (ex.ShouldShowError)
                        host.Error(ex.Message, ex.Caption);
                    // The user cancelled the operation
                    return null;
                }
            }
            host.Operation = null;
#if RENDER_TESTS
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            using (System.IO.TextWriter sw = new System.IO.StringWriter(sb))
                new System.Xml.Serialization.XmlSerializer(typeof(OperationTest), new System.Xml.Serialization.XmlRootAttribute("test")).Serialize(sw, OperationTestRenderer.Render(filledParameters));
            Debug.Print(sb.ToString());
#endif
            return new StepOutput(filledParameters);
        }

        /// <summary>
        /// Prepare the operation with the passed-in parameters.
        /// </summary>
        /// <param name="step"></param>
        /// <param name="parameters"></param>
        private void Prepare(Step step, ParameterBag parameters)
        {
            step.PrepareInternal(this, parameters);
        }

        public void PrepareInternal(ParametersStep step, ParameterBag parameters)
        {
            foreach (Parameter parameter in step.Parameters)
            {
                host.PrepareParameter(this, parameter, parameters);
            }
        }

        /// <summary>
        /// Execute the operation with the passed-in parameters, returning some results that can be used for the next operation.
        /// Implementers <strong>must</strong> ensure that a new dictionary is used for the output.
        /// </summary>
        /// <param name="step"></param>
        /// <param name="parameters"></param>
        /// <returns></returns>
        private StepOutput Execute(Step step, ParameterBag parameters)
        {
            if (null == parameters)
                return StepOutput.Empty();
            
            if (step is not (ParametersStep or TestStep or IterationStep))
                host.QuestionsAnswered();
            StepOutput result = step.ExecuteInternal(this, parameters);
            // If required, transfer input parameters where the same name is not already present in the results.
            if (null != result.ParameterBag)
            {
                if (step.ShouldCopyInputParameters)
                {
                    foreach (KeyValuePair<string, FilledParameter> inputParameter in parameters.Pairs)
                        if (!result.ParameterBag.ContainsKey(inputParameter.Key))
                            result.ParameterBag.Add(inputParameter.Key, inputParameter.Value);
                }
                // Remove explicit blanks now that they have prevented copying.
                List<string> keysToRemove = new();
                foreach (KeyValuePair<string, FilledParameter> pair in result.ParameterBag.Pairs)
                    if (null == pair.Value)
                        keysToRemove.Add(pair.Key);
                foreach (string keyToRemove in keysToRemove)
                    result.ParameterBag.Remove(keyToRemove);
            }
            return result;
        }

        public StepOutput ExecuteInternal(BuiltinStep step, ParameterBag parameters)
        {
            if (null == parameters)
                throw new ArgumentOutOfRangeException(nameof(parameters), "parameters must be a dictionary and cannot be null. Did a previous script step return null?");
            CheckSources(parameters);
            IBuiltin builtin = BuiltinRegistry.SoleInstance.Builtin(step.FunctionName);
            if (null == builtin)
                throw new Exception("No function '" + step.FunctionName + "' is supplied by the host.");
            return builtin.Invoke(host, parameters);
        }

        void FillChartDefinition(ChartStep step, ParameterBag parameters, ChartDefinition definition, string dataName)
        {
            definition.ChartOptions = ChartOptionProcessor.PreprocessChartOptions(step, parameters, definition, dataName, host, currentRun?.Inputs);
            definition.IsAscii = step.IsAscii;

            // TODO: Gross hack (see #993): Forest lin/log depends on the chart options for the data.
            if (step.ChartType == ChartType.Forest)
            {
                // #987: If the summary statistic variable ("odds") contains the word "ratio" then select log plot by default, else linear plot
                if (definition.ChartOptions.XAxisTitle.Contains("ratio") || definition.ChartOptions.XAxisTitle.Contains("Ratio"))
                    definition.ScaleParameters.X.ScaleType = ScaleType.Log10;
                else
                    definition.ScaleParameters.X.ScaleType = ScaleType.Linear;
            }

            if (step.RequestUserInput)
            {
                if (null == host.Amend(definition, parameters))
                    throw new TemplateOperationCancelledException();
            }
            ChartOptionProcessor.PostProcessFilledChartOptions(definition);
        }

        public StepOutput ExecuteInternal(ChartStep step, ParameterBag parameters)
        {
            CheckSources(parameters);
            wroteResults = true;
            ChartDefinition definition = new() { ChartType = step.ChartType };
            // Series: First X...
            string dataName = null;
            if (null != step.XSeriesDataName)
            {
                if (!parameters.ContainsKey(step.XSeriesDataName))
                    throw new Exception("Chart expected parameter \"" + step.XSeriesDataName + "\", which was not supplied");
                DataFrame frame = parameters[step.XSeriesDataName].AsDataFrame;
                for (int v = 0; v < frame.VariableCount; v++)
                {
                    DoubleVariable variable = frame.Variables[v]as DoubleVariable;
                    definition.AddXSeriesAt(ChartOptionProcessor.VariableToSeries(variable), v);
                }
                dataName = frame.Name;
            }
            // ... then Y
            if (null != step.YSeriesDataName)
            {
                if (!parameters.ContainsKey(step.YSeriesDataName))
                    throw new Exception("Chart expected parameter \"" + step.YSeriesDataName + "\", which was not supplied");
                DataFrame frame = parameters[step.YSeriesDataName].AsDataFrame;
                for (int v = 0; v < frame.VariableCount; v++)
                {
                    DoubleVariable variable = frame.Variables[v]as DoubleVariable;
                    definition.AddYSeriesAt(ChartOptionProcessor.VariableToSeries(variable), v);
                }
                dataName = frame.Name;
            }

            FillChartDefinition(step, parameters, definition, dataName);
            string xAxisTitle = step.XAxisTitle(this, parameters);
            string yAxisTitle = step.YAxisTitle(this, parameters);
            if (!string.IsNullOrEmpty(xAxisTitle))
                definition.ChartOptions.XAxisTitle = xAxisTitle;
            if (!string.IsNullOrEmpty(yAxisTitle))
                definition.ChartOptions.YAxisTitle = yAxisTitle;

            // Run a plot in case it needs to return some results - TODO: This requires plotting twice, which feels like a potential mess.
            ParameterBag results = ChartRendererFactory.PlotForResultsOnly(host, definition);
            results.AddOutput(step.ChartName, definition);
            SaveChartDefinition(step, results, definition);
            if (host.Operation?.Name == "BarPlotFrequency" && parameters.TryGetValue("labels", out FilledParameter labels)
                && labels?.IsDataFrame == true && labels.AsDataFrame.Variables.FirstOrDefault() is StringVariable categories)
                ((ParameterBag)results["chartSettings"].AsObject).AddInput("frequencyCategories", categories.Data.ToArray());
            return new StepOutput(results);
        }

        private static void SaveChartDefinition(ChartStep step, ParameterBag results, ChartDefinition definition)
        {
            results.AddInput(STATSDIRECT_CHART_OPTIONS + (step.ChartName ?? string.Empty), definition.ChartOptions);
            results.AddInput(STATSDIRECT_CHART_SCALE_PARAMETERS + (step.ChartName ?? string.Empty), definition.ScaleParameters);
            results.AddInput("chartSettings", StatsDirect.R.ChartRunSettings.Capture(definition));
            if (definition.ChartOptions is BoxWhiskerOptions box)
            {
                // Keep the final dialog choices as ordinary portable values. RunRecord deliberately omits the internal chart
                // objects above; these settings travel with the selected data through saved reports and Continue in R on either host.
                ParameterBag settings = new();
                settings.AddInput("method", (int)box.Method);
                settings.AddInput("innerFence", box.UseInnerFence);
                settings.AddInput("outerFence", box.UseOuterFence);
                settings.AddInput("markMeanAndMedian", box.MarkMeanAndMedian);
                settings.AddInput("confidence", box.Cco);
                settings.AddInput("horizontal", box.Orientation == ChartOrientation.Horizontal);
                settings.AddInput("title", box.Title ?? string.Empty);
                settings.AddInput("axisTitle", box.XAxisTitle ?? string.Empty);
                settings.AddInput("seriesTitles", Array.ConvertAll(box.SeriesTitles ?? Array.Empty<string>(), title => title ?? string.Empty));
                settings.AddInput("boxAxes", box.ShouldBoxAxes);
                settings.AddInput("lineWidth", (double)box.AxisLineThickness);
                void Font(string prefix, FontDescriptor font)
                {
                    if (font == null) return;
                    settings.AddInput(prefix + "Family", font.FontFamily ?? "Arial");
                    settings.AddInput(prefix + "Size", (double)font.SizeInPoints);
                    settings.AddInput(prefix + "Style", font.Style);
                }
                Font("titleFont", box.TitleFontDescriptor);
                Font("axisTitleFont", box.AxisTitleFontDescriptor);
                Font("axisLabelFont", box.AxisLabelFontDescriptor);

                // The value scale is X even for a vertical box plot; the renderer swaps a clone for drawing that orientation.
                AxisScaleParameters axis = definition.ScaleParameters.X;
                settings.AddInput("valueScale", (int)axis.ScaleType);
                settings.AddInput("valueGrid", axis.HasGridLines);
                settings.AddInput("valueGridStyle", (int)axis.GridLineDashStyle);
                if (axis.MarkerLineValue is double marker && double.IsFinite(marker)) settings.AddInput("valueMarker", marker);
                if (axis.AxisScale is IAxisScale scale && double.IsFinite(scale.MinimumScaleValue) && double.IsFinite(scale.MaximumScaleValue)
                    && scale.MinimumScaleValue < scale.MaximumScaleValue)
                {
                    settings.AddInput("valueMinimum", scale.MinimumScaleValue);
                    settings.AddInput("valueMaximum", scale.MaximumScaleValue);
                    if (scale is ILinearAxisScale linear && double.IsFinite(linear.Interval) && linear.Interval > 0)
                    {
                        settings.AddInput("valueInterval", linear.Interval);
                        settings.AddInput("valueFirstTick", linear.FirstMajorTicValue);
                    }
                }
                results.AddInput("boxWhisker", settings);
            }
        }

        public StepOutput ExecuteInternal(IterationStep step, ParameterBag parms)
        {
            // Detect bounds: default 0 to 0 inclusive (1 iteration), then add any fixed values, then any variables if found.
            int lower = 0;
            int upper = 0;
            if (step.LowerBound.HasValue)
                lower = step.LowerBound.Value;
            if (step.UpperBound.HasValue)
                upper = step.UpperBound.Value;
            if (null != step.LowerBoundParameterName)
                if (parms.ContainsKey(step.LowerBoundParameterName))
                    lower = parms[step.LowerBoundParameterName].AsInt32;
            if (null != step.UpperBoundParameterName)
                if (parms.ContainsKey(step.UpperBoundParameterName))
                    upper = parms[step.UpperBoundParameterName].AsInt32;
            ParameterBag filledParameters = new();
            for (int i = lower; i <= upper; i++)
            {
                if (null != step.LoopVariableName)
                    filledParameters[step.LoopVariableName] = FilledParameterFactory.Output(i);
                loopPasses.Add(i);   // a parameter asked in this pass is noted for this pass
                try
                {
                    foreach (Step s in step.Steps)
                    {
                        // TODO: How to handle execution failures?
                        StepOutput result = s.ExecuteInternal(this, filledParameters);
                        // Add in any required parameters, combining everything into one big mass of outputs.
                        // Overwrite earlier loop results with later ones.
                        foreach (string k in result.ParameterBag.Keys)
                            filledParameters[k] = result.ParameterBag[k];
                    }
                }
                finally { loopPasses.RemoveAt(loopPasses.Count - 1); }
            }
            return new StepOutput(filledParameters);
        }

        public StepOutput ExecuteInternal(OutputFrameStep step, ParameterBag parameters)
        {
            DataFrame frame = parameters[step.ParameterName].AsDataFrame;
            if (null != frame)
            {
                CheckSources(parameters);
                PaneAndPosition preferredPaneAndPosition = null;
                if (parameters.ContainsKey(STATSDIRECT_FRAME_PANE)
                    && null != parameters[STATSDIRECT_FRAME_PANE])
                    preferredPaneAndPosition = parameters[STATSDIRECT_FRAME_PANE].AsPaneAndPosition;
                // The first frame of results goes beside the cells it was worked out from, on their own sheet, whichever sheet is in front
                host.SourcePane = wroteFrame ? null : SourceCells.FirstSheet(parameters);
                try { host.OutputFrame(frame, step.KeepSelection, step.IsFormulae, step.MissingIndicator, preferredPaneAndPosition, step.DefaultPlacement); }
                finally { host.SourcePane = null; wroteResults = wroteFrame = true; }
            }
            return StepOutput.Empty();
        }

        // Work on a separate array whenever a decimal calculation is recovered.
        // The source remains available to the record and its workbook checks.
        private static bool PrepareMeasurements(DataFrame frame, bool signedRanks)
        {
            bool constant = false;
            foreach (var variable in frame.Variables.OfType<DoubleVariable>())
            {
                if (variable.GetType() != typeof(DoubleVariable) || variable.Data == null) continue;
                double[] recovered = Rounding.SummaryReadings(variable.Data, variable.DecimalCalculations);
                if (recovered == variable.Data) continue;
                variable.SummarySource = variable.Data;
                variable.Data = recovered;
                if (!signedRanks && !constant)
                {
                    static bool Varies(double[] values) =>
                        values.Where(x => x != Constant.MISSING).Distinct().Skip(1).Any();
                    constant = !Varies(recovered) && Varies(variable.SummarySource);
                }
            }
            if (signedRanks && frame.VariableCount == 2 && frame.Variables.Any(v => v?.Origin is WorksheetOrigin) &&
                frame.Variables[0] is DoubleVariable a && frame.Variables[1] is DoubleVariable b)
                for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
                    if (Rounding.ReviewPair(a.Data[i], b.Data[i]))
                        throw new TemplateOperationCancelledException(
                            $"Rounding could change the sign of pair {i + 1}. Check the precision of the original pair. Use ROUND at the intended precision.",
                            "Wilcoxon");
            return constant;
        }

        /// <summary>
        /// Takes the rounding of the worksheet's arithmetic out of the columns of numbers that were just selected (Rounding.SettleReadings), so
        /// that every method, and the R code of the analysis, has the same readings whether they were typed or worked out.
        /// </summary>
        /// <param name="parameters">The parameters that were asked for.</param>
        /// <param name="filled">What the host gave for them.</param>
        /// <param name="context">What the operation had before.</param>
        private void SettleReadings(IEnumerable<Parameter> parameters, ParameterBag filled, ParameterBag context)
        {
            static IEnumerable<double[]> Columns(ParameterBag bag, string name) =>
                ((name != null && bag != null && bag.ContainsKey(name) && bag[name] is { HasData: true } given ? given.AsObject : null) switch
                {
                    DataFrame frame => frame.Variables,
                    DataFrame2D frame => frame.Variables.Where(level => level is not null).SelectMany(level => level),
                    _ => Enumerable.Empty<IVariable>()
                }).Where(v => v is not null && v.GetType() == typeof(DoubleVariable)).Select(v => ((DoubleVariable)v).Data).Where(data => data != null);
            // A summary describes the observations themselves. Merging neighbouring readings
            // or treating a small weight as a zero can change both the mean and the spread.
            foreach (var parameter in parameters.OfType<FrameParameter>())
            {
                if (!RunRecord.UsesOriginalMeasurements(parameter.Operation?.Name) ||
                    filled == null || !filled.ContainsKey(parameter.Name) || filled[parameter.Name]?.AsObject is not DataFrame summary) continue;
                if (PrepareMeasurements(summary, parameter.Operation.Name == "Wilcoxon"))
                    host.Warning("The worksheet results differed only through rounding. The decimal calculations give a constant column. Check the source precision before interpreting zero spread.", "Calculated readings");
            }
            List<double[]> columns = parameters.Where(p => p is FrameParameter or Frame2DParameter)
                .Where(p => !RunRecord.UsesOriginalMeasurements(p.Operation?.Name))
                .SelectMany(p => Columns(filled, p.Name)).ToList();
            if (columns.Count > 0)
                Rounding.SettleReadings(columns, context.Pairs.SelectMany(p => Columns(context, p.Key)).ToList());
            foreach (Parameter parameter in parameters.OfType<GroupedCovarianceParameter>())
                if (filled != null && parameter.Name != null && filled.ContainsKey(parameter.Name) && filled[parameter.Name]?.AsObject is Builtins.GroupedCovarianceData grouped)
                    grouped.SettleReadings();
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="step"></param>
        /// <param name="parms"></param>
        /// <returns></returns>
        /// <remarks>Note that this may return parameters with null values; it is up to the caller to remove these.</remarks>
        public StepOutput ExecuteInternal(ParametersStep step, ParameterBag parms)
        {
            try
            {
                ParameterBag filledParameters = new();
                List<Parameter> outstandingParameters = new();
                foreach (Parameter parameter in step.Parameters)
                {
                    // If the parameter is already present in the input bag, and we're copying the input, skip acquiring it again.
                    // This is typically due to this being a follow-on from another operation, and some parameters already being set.
                    if (step.ShouldCopyInputParameters && !parameter.MustRequest && null != parameter.Name && parms.ContainsKey(parameter.Name))
                        continue;

                    // Check prerequisites and skip this parameter if they're not met.
                    if (null != parameter.RequiresParameter)
                    {
                        // The required parameter must be present...
                        if (!filledParameters.ContainsKey(parameter.RequiresParameter))
                            continue;
                        // ... and non-blank.
                        if (null == filledParameters[parameter.RequiresParameter])
                            continue;
                    }

                    // Fill and validate the parameter
                    // Union parms with filledParameters before we pass in, so that this has access to earlier parameters in the same series
                    ParameterBag parmsAndFilledParameters = CombinePreferringLater(parms, filledParameters);

                    // If we don't already have the parameter and its lifetime is something other than just this operation, see whether it's already in the session
                    if (parameter.Lifetime == ParameterLifetime.SessionForThisOperation && null != parameter.Name)
                        TryToRecallParameterForThisOperation(filledParameters, parameter);
                    else if (parameter.Lifetime == ParameterLifetime.SessionForAllOperations && null != parameter.Name)
                        TryToRecallParameterForAllOperations(filledParameters, parameter);

                    // Try to combine requests for parameters where possible.  The host can always refuse a request.
                    bool shouldCombine = host.CanCombine(parameter);
                    if (!shouldCombine)
                    {
                        // We've hit a parameter we should not or cannot combine.  Ensure any grouped parameters are handled at this point.
                        // We also know that we definitely cannot request an output window at this point - so don't!
                        if (outstandingParameters.Count > 0)
                        {
                            // Fill in and validate previous parameters
                            ParameterBag outstandingFilledParameters = host.FillAndValidateCombinedParameters(this, parmsAndFilledParameters);
                            if (null == outstandingFilledParameters)
                                throw new TemplateOperationCancelledException();
                            SettleReadings(outstandingParameters, outstandingFilledParameters, parmsAndFilledParameters);
                            foreach (Parameter outstandingParameter in outstandingParameters)
                                { MaybeRemember(outstandingParameter, outstandingFilledParameters); NoteInput(outstandingParameter, parmsAndFilledParameters, outstandingFilledParameters); }
                            foreach (KeyValuePair<string, FilledParameter> pair in outstandingFilledParameters.Pairs)
                            {
                                // Handle removal of explicit blanks
                                if (null == pair.Value)
                                {
                                    // Don't copy this parameter over; but remove it from filledParameters if present.
                                    if (filledParameters.ContainsKey(pair.Key))
                                        filledParameters.Remove(pair.Key);
                                }
                                else
                                    filledParameters[pair.Key] = pair.Value;
                            }
                            outstandingParameters.Clear();
                        }
                        // Ensure recently-acquired parameters are added to the context for the next parameter acquisition
                        parmsAndFilledParameters = CombinePreferringLater(parms, filledParameters);
                    }
                    ParameterBag newFilledParameters = host.FillParameter(this, parameter, parmsAndFilledParameters, shouldCombine);
                    if (shouldCombine)
                    {
                        outstandingParameters.Add(parameter);

                        // If the parameter has (a) default value(s), add any that aren't already known (and hence overridden) to the context.
                        // This is critical when first displaying e.g. a set of controls where one isn't displayed initially due to a default value in another.
                        // Bug #1244
                        ParameterBag oldAndNewFilledParameters = CombinePreferringLater(parmsAndFilledParameters, newFilledParameters);
                        ParameterBag defaults = parameter.AllDefaults(this, oldAndNewFilledParameters);
                        foreach (KeyValuePair<string, FilledParameter> fp in defaults.Pairs)
                        {
                            if (null != fp.Value && fp.Value.HasData)
                            {
                                if (null == filledParameters)
                                    filledParameters = defaults;
                                else if (!filledParameters.ContainsKey(fp.Key))
                                    filledParameters.Add(fp);
                            }
                        }
                    }
                    else
                    {
                        SettleReadings(new[] { parameter }, newFilledParameters, parmsAndFilledParameters);
                        MaybeRemember(parameter, newFilledParameters);
                        NoteInput(parameter, parmsAndFilledParameters, newFilledParameters);
                        if (null != newFilledParameters)
                            foreach (KeyValuePair<string, FilledParameter> pair in newFilledParameters.Pairs)
                                filledParameters.Add(pair.Key, pair.Value);
                    }
                }

                // We've reached the end of the list.  Ensure any grouped parameters are handled at this point.
                // We might also be able to request output frame or report parameters now, if the operation doesn't do anything else.
                if (outstandingParameters.Count > 0)
                {
                    // Union parms with filledParameters before we pass in, so that this has access to earlier parameters in the same series
                    ParameterBag parmsAndFilledParameters = CombinePreferringLater(parms, filledParameters);

                    if (step.Operation.ShouldRequestTargetAfter(step, typeof(OutputFrameStep), out Step frameStep) == HasInput.NoAndTypeFound)
                    {
                        RelativePosition rp = null == frameStep ? RelativePosition.AfterSelection : ((OutputFrameStep)frameStep).DefaultPlacement;
                        string missingIndicator = null == frameStep ? Formatting.ASTERISK : ((OutputFrameStep)frameStep).MissingIndicator;
                        SpecialParameter frameParameter = new() { Name = STATSDIRECT_FRAME_PANE, SpecialType = "frame", ExtraData = new object[] { rp, missingIndicator } };
                        host.FillParameter(this, frameParameter, parmsAndFilledParameters, true);
                    }

                    // Handle previous parameter fill-in, validation and combination
                    ParameterBag outstandingFilledParameters = host.FillAndValidateCombinedParameters(this, parmsAndFilledParameters);
                    if (null == outstandingFilledParameters)
                        throw new TemplateOperationCancelledException();
                    SettleReadings(outstandingParameters, outstandingFilledParameters, parmsAndFilledParameters);
                    foreach (Parameter outstandingParameter in outstandingParameters)
                        { MaybeRemember(outstandingParameter, outstandingFilledParameters); NoteInput(outstandingParameter, parmsAndFilledParameters, outstandingFilledParameters); }
                    foreach (KeyValuePair<string, FilledParameter> pair in outstandingFilledParameters.Pairs)
                        filledParameters[pair.Key] = pair.Value;
                    outstandingParameters.Clear();
                }
                return new StepOutput(filledParameters);
            }
            catch (TemplateExecutionHandlesMeSpeciallyException)
            {
                // We don't ever want this caught by the general exception catcher below, so we make a special case.
                throw;
            }
#if !WATCH_EXCEPTIONS
            catch (Exception ex)
            {
                // Fail the operation
                host.Error("Internal error: " + ex.Message, "Operation terminated");
                throw new Utilities.TemplateOperationCancelledException();
            }
#endif
        }

        /// <summary>
        /// Combine bag1 and bag2 into a new bag (returned).  Where bag1 and bag2 contain the same parameter, prefer the one from bag2 unless it is a default parameter (in which case prefer bag1).
        /// </summary>
        /// <param name="bag1"></param>
        /// <param name="bag2"></param>
        /// <returns></returns>
        /// <summary>
        /// The run's note of a parameter as it was asked, with the prompt the user saw: the record of the run lists the inputs in this order.
        /// </summary>
        private void NoteInput(Parameter parameter, ParameterBag context, ParameterBag filled)
        {
            if (null == currentRun || null == parameter)
                return;
            string prompt;
            try { prompt = parameter.Prompt(this, context, parameter.Title ?? parameter.Name); }
            catch (Exception) { prompt = parameter.Title ?? parameter.Name; }
            FilledParameter value = filled != null && !string.IsNullOrEmpty(parameter.Name) && filled.ContainsKey(parameter.Name) ? filled[parameter.Name] : null;
            currentRun.Note(parameter, prompt, string.Join(".", loopPasses), value, filled);
        }

        /// <summary>The passes of the loops being run, outermost first: a parameter asked in each pass is noted once per pass.</summary>
        private readonly List<int> loopPasses = new();

        private static ParameterBag CombinePreferringLater(ParameterBag bag1, ParameterBag bag2)
        {
            ParameterBag combinedParameters = new();
            if (null != bag2)
                foreach (KeyValuePair<string, FilledParameter> pair in bag2.Pairs)
                    combinedParameters.Add(pair);

            // Add/overwrite with older parameters if (a) there is no matching newer parameter or (b) the newer parameter is a default, in which case we want the real value.
            if (null != bag1)
            {
                foreach (KeyValuePair<string, FilledParameter> pair in bag1.Pairs)
                    if (!combinedParameters.ContainsKey(pair.Key) || combinedParameters[pair.Key].Direction == FilledParameterDirection.Default)
                        combinedParameters[pair.Key] = pair.Value;
            }

            return combinedParameters;
        }

        private void TryToRecallParameterForAllOperations(ParameterBag filledParameters, Parameter parameter)
        {
            // Check the parameter isn't already known to us.  Only known input parameters should be checked here; if it's a default parameter we still choose to recall and overwrite it.
            if (filledParameters.ContainsKey(parameter.Name) && filledParameters[parameter.Name].IsInputParameter)
                return;

            TryToRecallSavedParameterFromBag(host.SessionParametersAcrossOperations, filledParameters, parameter.Name);
        }

        private void TryToRecallParameterForThisOperation(ParameterBag filledParameters, Parameter parameter)
        {
            // Check the parameter isn't already known to us.  Only known input parameters should be checked here; if it's a default parameter we still choose to recall and overwrite it.
            if (filledParameters.ContainsKey(parameter.Name) && filledParameters[parameter.Name].IsInputParameter)
                return;

            IDictionary<string, ParameterBag> savedParametersPerOperation = host.SessionParametersPerOperation;
            if (parameter is OptionsParameter)
            {
                if (savedParametersPerOperation.ContainsKey(parameter.Operation.Name))
                {
                    ParameterBag savedParameters = savedParametersPerOperation[parameter.Operation.Name];
                    foreach (OptionsOption opt in ((OptionsParameter)parameter).Options)
                        TryToRecallSavedParameterFromBag(savedParameters, filledParameters, opt.Name);
                }
            }
            else
            {
                if (savedParametersPerOperation.ContainsKey(parameter.Operation.Name))
                {
                    ParameterBag savedParameters = savedParametersPerOperation[parameter.Operation.Name];
                    TryToRecallSavedParameterFromBag(savedParameters, filledParameters, parameter.Name);
                }
            }
        }

        private static void TryToRecallSavedParameterFromBag(ParameterBag savedParameters, ParameterBag filledParameters, string name)
        {
            if (savedParameters.TryGetValue(name, out FilledParameter savedParameter))
            {
                // #1289: In rare cases, operations overwrite input parameters with outputs and the outputs get saved to session.ser. To allow us to use old (arguably corrupt) session files rather than insist everyone deletes them, filter out problematic values.
                if (savedParameter.IsInputParameter)
                    filledParameters.Add(name, savedParameter);
            }
        }

        /// <summary>
        /// A parameter has just been acquired.  If it should be remembered for the session, remember it.
        /// </summary>
        /// <param name="parameter"></param>
        /// <param name="parameterBag"></param>
        private void MaybeRemember(Parameter parameter, ParameterBag parameterBag)
        {
            // Null parameter bags come from cancelling optional parameters.
            if (null == parameterBag)
                return;

            // Multiple option parameters have null names; don't fill these at present.
            // TODO: Fill multiple-option parameters specially
            if (null == parameter || null == parameter.Name)
                return;

            switch (parameter.Lifetime)
            {
                case ParameterLifetime.SessionForThisOperation:
                    {
                        IDictionary<string, ParameterBag> savedParametersPerOperation = host.SessionParametersPerOperation;
                        ParameterBag savedParameterBag;
                        if (parameter is OptionsParameter)
                        {
                            foreach (OptionsOption opt in ((OptionsParameter)parameter).Options)
                            {
                                // Find the parameter to remember.  If it's not present in the bag, do nothing.
                                if (!parameterBag.TryGetValue(opt.Name, out FilledParameter filledParameterToSave))
                                    continue;

                                if (!savedParametersPerOperation.TryGetValue(parameter.Operation.Name, out savedParameterBag))
                                {
                                    savedParameterBag = new ParameterBag();
                                    savedParametersPerOperation.Add(parameter.Operation.Name, savedParameterBag);
                                }
                                savedParameterBag[opt.Name] = filledParameterToSave;
                            }
                        }
                        else
                        {
                            // Find the parameter to remember.  If it's not present in the bag, do nothing.
                            if (!parameterBag.TryGetValue(parameter.Name, out FilledParameter filledParameterToSave))
                                return;

                            if (!savedParametersPerOperation.TryGetValue(parameter.Operation.Name, out savedParameterBag))
                            {
                                savedParameterBag = new ParameterBag();
                                savedParametersPerOperation.Add(parameter.Operation.Name, savedParameterBag);
                            }
                            savedParameterBag[parameter.Name] = filledParameterToSave;
                        }
                    }
                    break;
                case ParameterLifetime.SessionForAllOperations:
                    {
                        // Find the parameter to remember.  If it's not present in the bag, do nothing.
                        if (!parameterBag.TryGetValue(parameter.Name, out FilledParameter filledParameterToSave))
                            return;

                        ParameterBag savedParameterBag = host.SessionParametersAcrossOperations;
                        savedParameterBag[parameter.Name] = filledParameterToSave;
                    }
                    break;
            }
        }

        /// <summary>
        /// Refuses to work out or write results from worksheet cells that have changed since the operation read them: a value edited while
        /// its prompts were open stays as the user left it, and nothing worked out from the old value is written beside it. The cells are
        /// those of the sheet that was read, by identity, whichever sheet is in front. Once the operation has put out a result, its own
        /// output may have moved those cells, so the check stops there.
        /// </summary>
        private void CheckSources(ParameterBag parameters)
        {
            if (wroteResults)
                return;
            foreach (SourceCells source in SourceCells.In(parameters))
                if (!source.Unchanged())
                    throw new TemplateOperationCancelledException(
                        "The data in " + source.Where + " changed after StatsDirect read it, so the results would not match the worksheet. "
                        + "Nothing was written, and your change is kept. Run the command again to use the current values.",
                        "Data changed");
        }
        public StepOutput ExecuteInternal(ReportStep reportStep, ParameterBag parameters)
        {
            CheckSources(parameters);
            wroteResults = true;
            ReportTemplateAndParameters filledTemplate = new(new ReportTemplate(reportStep.GetContent(), reportStep.MimeType), parameters);

            object /* Pane */ preferredPane = null;
            if (parameters.ContainsKey(STATSDIRECT_REPORT_PANE)
                && null != parameters[STATSDIRECT_REPORT_PANE])
                preferredPane = parameters[STATSDIRECT_REPORT_PANE].AsPane;
            // the record of the run as it stands, kept by the report with the item this report makes or joins; a fault in it must not stop the analysis
            if (null != currentRun)
                try { currentRun.Record = RunRecord.Write(currentRun, parameters); }
                catch (Exception) { }
            preferredPane = host.OutputReport(filledTemplate, reportStep.Operation, preferredPane, currentRun);

            // Log the ID of the report that was actually used
            ParameterBag outputParameters = new();
            // outputParameters.Add(REPORT_ID_NAME, FilledParameterFactory.Input(reportId));
            if (!parameters.ContainsKey(STATSDIRECT_REPORT_PANE))
                outputParameters.AddInput(STATSDIRECT_REPORT_PANE, preferredPane);
            return new StepOutput(outputParameters);
        }

        public StepOutput ExecuteInternal(ScriptStep step, ParameterBag parameters)
        {
            if (0 == loopPasses.Count)
                CheckSources(parameters);   // within a loop, the check before the loop stands
            IScriptEngine scriptEngine = host.GetScriptEngine(step.Language);
            string entryPoint = step.EntryPoint;
            ScriptType scriptType = null == entryPoint ? ScriptType.Function : ScriptType.MultipleMethods;
            return new StepOutput((ParameterBag)scriptEngine.Run(step.Language, step.Body, scriptType, host, parameters, null, entryPoint));
        }

        public StepOutput ExecuteInternal(TestStep step, ParameterBag parms)
        {
            // HACK: This is not a proper interpreter, and should be!
            bool result = (bool)Evaluate(step.Condition, parms);
            IList<Step> steps = result ? step.TrueSteps : step.FalseSteps;
            foreach (Step s in steps)
            {
                StepOutput stepResult = Execute(s, parms);
                if (null == stepResult.ParameterBag)
                    return stepResult;
                parms = stepResult.ParameterBag;
            }
            return new StepOutput(parms);
        }

        public object Evaluate(Expression expression, ParameterBag parameters)
        {
            if (expression.Body.StartsWith("="))
            {
                IScriptEngine scriptEngine = host.GetScriptEngine(expression.Language);
                return scriptEngine.Run(expression.Language, expression.Body.Substring(1), ScriptType.Expression, host, parameters, null, null);
            }
            if (int.TryParse(expression.Body, out int candidateInt))
                return candidateInt;
            if (double.TryParse(expression.Body, NumberStyles.Float, CultureInfo.InvariantCulture, out double candidateDouble))
                return candidateDouble;
            if (bool.TryParse(expression.Body, out bool candidateBoolean))
                return candidateBoolean;
            if (DateTime.TryParse(expression.Body, out DateTime candidateDateTime))
                return candidateDateTime;
            return expression.Body;
        }

        /// <summary>
        /// for any gidx call - cdat().bins is not populated
        /// this sub calculates the bins if required e.g. by rpt_frequency
        /// </summary>
        /// <remarks>
        /// The categories of a column of numbers: one for each value that the column has, in the order in which the values are
        /// first met, with the number of times that the value is there; its label is the number as text.  The missing values are
        /// in no category.  The data of what is returned are the numbers themselves, and the identifier of a category is its value.
        /// </remarks>
        public static ClassifierVariable gidx_bins(DoubleVariable v)
        {
            // find number of categories
            int ng = 1;
            // Space/time trade-off: never reallocate g or gin, but they're large!
            double[] g = new double[v.Length]; // There will be at most v.Length groups
            int[] gin = new int[v.Length]; // There will be at most v.Length groups
            // the place of the first value that is not missing
            int first = -1;
            for (int j = 0; j < v.Length; j++)
            {
                if (v.Data[j] != Constant.MISSING)
                {
                    g[0] = v.Data[j];
                    gin[0] = 1;
                    first = j;
                    break;
                }
            }
            // no value that is not missing: no categories
            if (first < 0)
                ng = 0;
            for (int j = first + 1; first >= 0 && j < v.Length; j++)
            {
                bool newa = true;
                int mg = 0;
                if (v.Data[j] == Constant.MISSING)
                {
                    newa = false;
                }
                else
                {
                    for (int i = 0; i < ng; i++)
                    {
                        if (v.Data[j] == g[i])
                        {
                            newa = false;
                            mg = i;
                            break;
                        }
                    }
                }
                if (newa)
                {
                    g[ng] = v.Data[j];
                    gin[ng] = 1;
                    ng++;
                }
                else
                {
                    if (v.Data[j] != Constant.MISSING)
                        gin[mg]++;
                }
            }

            ClassifierVariable cv = new() { Title = v.Title, Data = v.Data };
            for (int i = 0; i < ng; i++)
                cv.Groups.Add(new Group(g[i].ToString(), g[i]) { NBin = gin[i] });
            return cv;
        }

        public int NextOriginGroup()
        {
            return takeAnOriginGroup.Next();
        }
    }
}

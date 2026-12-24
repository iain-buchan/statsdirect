using StatsDirect.Charting;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.Utilities;
using System;
using System.Collections.Generic;

namespace StatsDirect.Builtins
{
    public static partial class Regress
    {
        /// <summary>
        /// The funnel plot of the units (hospitals, surgeons) whose cases a logistic regression was fitted to.
        /// </summary>
        /// <remarks>
        /// For each unit, over its rows that the model used: the cases n, the observed events O and the expected events E, the sum
        /// of the model's probabilities of the event. The ratio O / E compares the unit with what the model expects of its cases, and
        /// the risk-adjusted proportion is O / E times the overall proportion of events.
        /// The plot is of the risk-adjusted proportion against n, about the target proportion with the exact binomial limits of the
        /// target, or of O / E against E about 1 with exact Poisson limits (Spiegelhalter 2005; see FunnelLimits).
        /// The model merges rows of the same covariate pattern, so each row's probability is worked out here from the coefficients.
        /// </remarks>
        public static StepOutput RptLogisticRegressionFunnelPlot(ParameterBag parameters)
        {
            const string caption = "Logistic Regression";
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            if (HasPriorWeights(parameters))
                throw new TemplateOperationCancelledException("A funnel plot counts each case once, so it cannot follow a model fitted with prior weights. Fit the model without prior weights, then choose Funnel plot again.", caption);

            bool grouped = "grouped".Equals(parameters["grouping"].AsString);
            DoubleVariable responseVariable = (DoubleVariable)parameters["response"].AsDataFrame.Variables[0];
            double[] response = responseVariable.Data;
            double[] total = grouped ? ((DoubleVariable)parameters["total"].AsDataFrame.Variables[0]).Data : null;
            DataFrame predictorsFrame = parameters["predictors"].AsDataFrame;
            int predictors = predictorsFrame.VariableCount;
            double[][] x = new double[predictors][];
            for (int k = 0; k < predictors; k++)
                x[k] = ((DoubleVariable)predictorsFrame.Variables[k]).Data;

            ClassifierVariable unitVariable = parameters.ContainsKey("unit") && parameters["unit"] != null && parameters["unit"].AsDataFrame.VariableCount > 0
                ? parameters["unit"].AsDataFrame.Variables[0] as ClassifierVariable
                : null;
            if (unitVariable == null)
                throw new TemplateOperationCancelledException("A funnel plot needs the column that identifies the unit (for example the hospital or surgeon) of each row.", caption);
            double[] unitIds = unitVariable.Data;

            int rows = grouped ? total.Length : response.Length;
            bool sameRows = response.Length >= rows && unitIds.Length == rows;
            for (int k = 0; sameRows && k < predictors; k++)
                sameRows = x[k].Length >= rows;
            if (!sameRows)
                throw new TemplateOperationCancelledException("The unit column must cover the same worksheet rows as the data of the logistic regression.", caption);

            double[] b = context.B;
            int first = context.DoC ? 1 : 0;   // the constant, when there is one, is the first coefficient
            if (context.P - first != predictors)
                throw new TemplateOperationCancelledException("The predictors of this result do not match its model. Run the logistic regression again, then choose Funnel plot.", caption);

            // the units in the order of the classifier, each with its place in the sums
            Dictionary<double, int> place = new();
            List<string> labels = new();
            foreach (Group group in unitVariable.Groups)
            {
                if (group == null || place.ContainsKey(group.Id))
                    continue;
                place[group.Id] = labels.Count;
                labels.Add(group.Label);
            }
            double[] cases = new double[labels.Count], observed = new double[labels.Count], expected = new double[labels.Count];

            // the blank rows that whole columns have below the data are not rows that the model could not use
            rows = parameters.RowsWithData("total", "response", "predictors", "unit");
            int notInModel = 0, noUnit = 0;
            for (int i = 0; i < rows; i++)
            {
                double t = grouped ? total[i] : 1.0;
                double r = response[i];
                bool inModel = t != Constant.MISSING && r != Constant.MISSING;
                double logit = context.DoC ? b[1] : 0.0;
                for (int k = 0; inModel && k < predictors; k++)
                {
                    if (x[k][i] == Constant.MISSING)
                        inModel = false;
                    else
                        logit += x[k][i] * b[k + 1 + first];
                }
                if (!inModel)
                {
                    notInModel++;
                    continue;
                }
                if (t <= 0.0)
                    continue;   // a row of no cases adds nothing to any unit
                if (unitIds[i] == Constant.MISSING || !place.TryGetValue(unitIds[i], out int u))
                {
                    noUnit++;
                    continue;
                }
                cases[u] += t;
                observed[u] += r;
                expected[u] += t * PFromLogit(logit);
            }

            int units = 0;
            double totalCases = 0.0, totalObserved = 0.0, totalExpected = 0.0;
            for (int u = 0; u < labels.Count; u++)
            {
                if (cases[u] <= 0.0)
                    continue;
                units++;
                totalCases += cases[u];
                totalObserved += observed[u];
                totalExpected += expected[u];
            }
            if (units < 2)
                throw new TemplateOperationCancelledException("A funnel plot compares units: the unit column must identify at least two units among the rows that the model used.", caption);
            double overall = totalObserved / totalCases;
            if (!(overall > 0.0 && overall < 1.0))
                throw new TemplateOperationCancelledException("A funnel plot needs both events and non-events among the rows that have a unit.", caption);

            FunnelKind kind = parameters.ContainsKey("plot") && "ratio".Equals(parameters["plot"].AsString) ? FunnelKind.Ratio : FunnelKind.Proportion;
            bool typedTarget = kind == FunnelKind.Proportion && parameters.ContainsKey("targetkind") && "typed".Equals(parameters["targetkind"].AsString)
                && parameters.ContainsKey("target") && parameters["target"] != null;
            double target = kind == FunnelKind.Ratio ? 1.0 : typedTarget ? parameters["target"].AsDouble : overall;
            if (!(target > 0.0) || (kind == FunnelKind.Proportion && !(target < 1.0)) || target == Constant.MISSING)
                throw new TemplateOperationCancelledException("The target proportion must be greater than 0 and less than 1.", caption);

            // each unit's place on the plot: the precision along and its value up; a unit of which the model expects no event has no ratio
            double[] along = new double[labels.Count], up = new double[labels.Count], ratio = new double[labels.Count], adjusted = new double[labels.Count];
            List<double> plottedValues = new(), plottedPrecisions = new();
            for (int u = 0; u < labels.Count; u++)
            {
                ratio[u] = adjusted[u] = up[u] = Constant.MISSING;
                if (cases[u] <= 0.0)
                    continue;
                along[u] = kind == FunnelKind.Proportion ? cases[u] : expected[u];
                if (!(expected[u] > 0.0))
                    continue;
                ratio[u] = observed[u] / expected[u];
                adjusted[u] = ratio[u] * overall;
                up[u] = kind == FunnelKind.Proportion ? adjusted[u] : ratio[u];
                plottedValues.Add(up[u]);
                plottedPrecisions.Add(along[u]);
            }

            bool allowOverdispersion = parameters.ContainsKey("overdispersion") && parameters["overdispersion"] != null && parameters["overdispersion"].AsBoolean;
            double phi = Constant.MISSING, tau2 = 0.0;
            if (allowOverdispersion)
                FunnelLimits.Overdispersion(kind, plottedValues.ToArray(), plottedPrecisions.ToArray(), target, out phi, out tau2);

            ParameterBag outputParameters = new();
            outputParameters.AddOutput("plotname", kind == FunnelKind.Proportion ? "risk-adjusted proportion against number of cases" : "observed/expected against expected events");
            outputParameters.AddOutput("unittitle", unitVariable.Title?.Trim() ?? string.Empty);
            outputParameters.AddOutput("units", units);
            AddFunnelCount(outputParameters, "cases", totalCases);
            AddFunnelCount(outputParameters, "events", totalObserved);
            outputParameters.AddOutput("expected", totalExpected);
            outputParameters.AddOutput("overall", overall);
            outputParameters.AddOutput("targetused", target);   // not "target": the typed target stays an input, offered again at the next run
            outputParameters.AddOutput("targetnote", kind == FunnelKind.Ratio ? " (observed = expected)" : typedTarget ? " (entered)" : " (overall proportion)");
            outputParameters.AddOutput("limits", tau2 > 0.0 ? "allowing for over-dispersion between units (random effects)" : kind == FunnelKind.Proportion ? "exact binomial" : "exact Poisson");

            List<ParameterBag> unitList = new();
            outputParameters.AddOutput("*unit", unitList);
            List<double> xs = new(), ys = new();
            List<string> pointLabels = new();
            List<int> pointFlags = new();
            int outsideInner = 0, outsideOuter = 0;
            for (int u = 0; u < labels.Count; u++)
            {
                if (cases[u] <= 0.0)
                    continue;
                ParameterBag unit = new();
                unitList.Add(unit);
                unit.AddOutput("label", labels[u]);
                AddFunnelCount(unit, "n", cases[u]);
                AddFunnelCount(unit, "o", observed[u]);
                unit.AddOutput("e", expected[u]);
                unit.AddOutput("oe", ratio[u]);
                unit.AddOutput("rap", adjusted[u]);
                double lowerInner = Constant.MISSING, upperInner = Constant.MISSING, lowerOuter = Constant.MISSING, upperOuter = Constant.MISSING;
                string flagText = string.Empty;
                if (up[u] != Constant.MISSING)
                {
                    FunnelLimits.Limits(kind, target, along[u], FunnelLimits.InnerTail, tau2, out lowerInner, out upperInner);
                    FunnelLimits.Limits(kind, target, along[u], FunnelLimits.OuterTail, tau2, out lowerOuter, out upperOuter);
                    int flag = FunnelLimits.Flag(up[u], lowerInner, upperInner, lowerOuter, upperOuter);
                    if (flag != 0)
                        outsideInner++;
                    if (Math.Abs(flag) == 2)
                        outsideOuter++;
                    flagText = flag switch
                    {
                        2 => "above 99.8% limit",
                        1 => "above 95% limit",
                        -1 => "below 95% limit",
                        -2 => "below 99.8% limit",
                        _ => string.Empty
                    };
                    xs.Add(along[u]);
                    ys.Add(up[u]);
                    pointLabels.Add(labels[u]);
                    pointFlags.Add(flag);
                }
                unit.AddOutput("l95", lowerInner);
                unit.AddOutput("u95", upperInner);
                unit.AddOutput("l998", lowerOuter);
                unit.AddOutput("u998", upperOuter);
                unit.AddOutput("flag", flagText);
            }
            outputParameters.AddOutput("outside95", outsideInner);
            outputParameters.AddOutput("outside998", outsideOuter);

            List<ParameterBag> overdispersionList = new();
            outputParameters.AddOutput("*od", overdispersionList);
            if (allowOverdispersion)
            {
                ParameterBag od = new();
                overdispersionList.Add(od);
                od.AddOutput("phi", phi);
                od.AddOutput("tau2", tau2);
                od.AddOutput("odscale", kind == FunnelKind.Proportion ? "arcsine square root" : "square root");
                od.AddOutput("odtext", tau2 > 0.0
                    ? "The limits allow for this variance between units as a random effect, in place of the exact limits."
                    : "No over-dispersion to allow for: the limits are the exact limits.");
            }

            List<ParameterBag> noteList = new();
            outputParameters.AddOutput("*note", noteList);
            if (notInModel > 0)
                noteList.Add(new ParameterBag("note", new FilledStringParameter(FilledParameterDirection.Output,
                    notInModel + (notInModel == 1 ? " row was" : " rows were") + " left out because the model could not use " + (notInModel == 1 ? "it" : "them") + " (missing data).")));
            if (noUnit > 0)
                noteList.Add(new ParameterBag("note", new FilledStringParameter(FilledParameterDirection.Output,
                    noUnit + (noUnit == 1 ? " row of the model was" : " rows of the model were") + " left out because " + (noUnit == 1 ? "it has" : "they have") + " no unit.")));
            if (xs.Count < units)
                noteList.Add(new ParameterBag("note", new FilledStringParameter(FilledParameterDirection.Output,
                    (units - xs.Count) + (units - xs.Count == 1 ? " unit is" : " units are") + " not plotted because the model expects no event there.")));

            string responseTitle = responseVariable.Title?.Trim();
            string unitTitle = unitVariable.Title?.Trim();
            FunnelOptions options = new(kind, target, tau2, xs.ToArray(), ys.ToArray(), pointLabels.ToArray(), pointFlags.ToArray())
            {
                Title = "Funnel plot" + (string.IsNullOrEmpty(responseTitle) ? string.Empty : " of " + responseTitle) + (string.IsNullOrEmpty(unitTitle) ? string.Empty : " by " + unitTitle),
                XAxisTitle = kind == FunnelKind.Proportion ? "Number of cases" : "Expected events",
                YAxisTitle = kind == FunnelKind.Proportion ? "Risk-adjusted proportion" : "Observed / expected"
            };
            outputParameters.AddOutput("chart", ChartRendererFactory.PrepForLater(ChartType.Funnel, options));
            return new StepOutput(outputParameters);
        }

        // A count is given as a whole number where it is one, so that the report prints it without decimal places.
        private static void AddFunnelCount(ParameterBag bag, string name, double value)
        {
            if (value == Math.Floor(value) && Math.Abs(value) < int.MaxValue)
                bag.AddOutput(name, (int)value);
            else
                bag.AddOutput(name, value);
        }

        /// <summary>
        /// The proportion first offered where the funnel plot's target is to be entered: the overall proportion of events among the
        /// rows of the regression that have a response and a total, to four decimal places; 0.5 where it cannot be worked out.
        /// </summary>
        public static double FunnelPlotOverallProportion(ParameterBag parameters)
        {
            try
            {
                bool grouped = "grouped".Equals(parameters["grouping"].AsString);
                double[] response = ((DoubleVariable)parameters["response"].AsDataFrame.Variables[0]).Data;
                double[] total = grouped ? ((DoubleVariable)parameters["total"].AsDataFrame.Variables[0]).Data : null;
                int rows = grouped ? Math.Min(total.Length, response.Length) : response.Length;
                double cases = 0.0, events = 0.0;
                for (int i = 0; i < rows; i++)
                {
                    double t = grouped ? total[i] : 1.0;
                    if (t == Constant.MISSING || response[i] == Constant.MISSING || t <= 0.0)
                        continue;
                    cases += t;
                    events += response[i];
                }
                double overall = Math.Round(events / cases, 4);
                return overall > 0.0 && overall < 1.0 ? overall : 0.5;
            }
            catch (Exception)
            {
                return 0.5;
            }
        }
    }
}

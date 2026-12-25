using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;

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

            ParameterBag outputParameters = new();
            outputParameters.AddOutput("plotname", kind == FunnelKind.Proportion ? "risk-adjusted proportion against number of cases" : "observed/expected against expected events");
            outputParameters.AddOutput("unittitle", Funnel.Bracketed(unitVariable.Title));
            outputParameters.AddOutput("units", units);
            Funnel.AddCount(outputParameters, "cases", totalCases);
            Funnel.AddCount(outputParameters, "events", totalObserved);
            outputParameters.AddOutput("expected", totalExpected);
            outputParameters.AddOutput("overall", overall);
            outputParameters.AddOutput("targetused", target);   // not "target": the typed target stays an input, offered again at the next run
            outputParameters.AddOutput("targetnote", kind == FunnelKind.Ratio ? " (observed = expected)" : typedTarget ? " (entered)" : " (overall proportion)");

            // each unit's place on the plot: the precision along and its value up; a unit of which the model expects no event has no ratio
            List<Funnel.Unit> plotted = new();
            for (int u = 0; u < labels.Count; u++)
            {
                if (cases[u] <= 0.0)
                    continue;
                double ratio = expected[u] > 0.0 ? observed[u] / expected[u] : Constant.MISSING;
                double adjusted = expected[u] > 0.0 ? ratio * overall : Constant.MISSING;
                ParameterBag unit = new();
                unit.AddOutput("label", labels[u]);
                Funnel.AddCount(unit, "n", cases[u]);
                Funnel.AddCount(unit, "o", observed[u]);
                unit.AddOutput("e", expected[u]);
                unit.AddOutput("oe", ratio);
                unit.AddOutput("rap", adjusted);
                plotted.Add(new Funnel.Unit(labels[u], kind == FunnelKind.Proportion ? cases[u] : expected[u], kind == FunnelKind.Proportion ? adjusted : ratio, unit));
            }
            List<ParameterBag> noteList = Funnel.Add(outputParameters, kind, target, Funnel.AllowsOverdispersion(parameters), plotted, Funnel.Title(responseVariable.Title?.Trim(), unitVariable.Title?.Trim()),
                kind == FunnelKind.Proportion ? "Number of cases" : "Expected events", kind == FunnelKind.Proportion ? "Risk-adjusted proportion" : "Observed / expected");

            if (notInModel > 0)
                Funnel.AddNote(noteList, notInModel + (notInModel == 1 ? " row was" : " rows were") + " left out because the model could not use " + (notInModel == 1 ? "it" : "them") + " (missing data).");
            if (noUnit > 0)
                Funnel.AddNote(noteList, noUnit + (noUnit == 1 ? " row of the model was" : " rows of the model were") + " left out because " + (noUnit == 1 ? "it has" : "they have") + " no unit.");
            int noRatio = plotted.Count(unit => unit.Up == Constant.MISSING);
            if (noRatio > 0)
                Funnel.AddNote(noteList, noRatio + (noRatio == 1 ? " unit is" : " units are") + " not plotted because the model expects no event there.");
            return new StepOutput(outputParameters);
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

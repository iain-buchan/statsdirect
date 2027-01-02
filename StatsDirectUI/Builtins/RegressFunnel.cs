using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.Utilities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace StatsDirect.Builtins
{
    public static partial class Regress
    {
        /// <summary>
        /// The units (hospitals, surgeons) that the rows of a regression belong to, and what the rows of the model add up to in each of them.
        /// </summary>
        private sealed class FunnelUnits
        {
            private readonly double[] unitIds, b;
            private readonly double[][] x;
            private readonly double constant;
            private readonly int first;   // how many coefficients come before those of the predictors
            private readonly Dictionary<double, int> place = new();

            /// <summary>The units in the order in which the unit column first names them.</summary>
            public readonly List<string> Labels = new();
            public readonly string Title;

            /// <summary>By unit: its rows of the model, their size (cases, or person-time) and their observed and expected events.</summary>
            public readonly int[] Rows;
            public readonly double[] Size, Observed, Expected;

            private int notInModel, noUnit;

            /// <param name="rows">the number of rows of the data of the regression</param>
            /// <param name="shortest">the length of the shortest of its columns apart from the predictors</param>
            public FunnelUnits(ParameterBag parameters, int rows, int shortest, string regression, string caption)
            {
                MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
                if (HasPriorWeights(parameters))
                    throw new TemplateOperationCancelledException("A funnel plot counts each " + (regression.StartsWith("logistic") ? "case" : "event") + " once, so it cannot follow a model fitted with prior weights. Fit the model without prior weights, then choose Funnel plot.", caption);
                DataFrame predictorsFrame = parameters["predictors"].AsDataFrame;
                x = predictorsFrame.Variables.Select(variable => ((DoubleVariable)variable).Data).ToArray();

                if (!(parameters.TryGetValue("unit", out FilledParameter unit) && unit != null && unit.AsDataFrame.VariableCount > 0 && unit.AsDataFrame.Variables[0] is ClassifierVariable unitVariable))
                    throw new TemplateOperationCancelledException("A funnel plot needs the column that identifies the unit (for example the hospital or surgeon) of each row.", caption);
                unitIds = unitVariable.Data;
                if (shortest < rows || unitIds.Length != rows || x.Any(predictor => predictor.Length < rows))
                    throw new TemplateOperationCancelledException("The unit column must cover the same worksheet rows as the data of the " + regression + ".", caption);

                b = context.B;
                first = context.DoC ? 1 : 0;   // the constant, when there is one, is the first coefficient
                constant = context.DoC ? b[1] : 0.0;
                if (context.P - first != x.Length)
                    throw new TemplateOperationCancelledException("The predictors of this result do not match its model. Run the " + regression + " again, then choose Funnel plot.", caption);

                Title = unitVariable.Title;
                foreach (Group group in unitVariable.Groups)
                {
                    if (group == null || place.ContainsKey(group.Id))
                        continue;
                    place[group.Id] = Labels.Count;
                    Labels.Add(group.Label);
                }
                Rows = new int[Labels.Count];
                Size = new double[Labels.Count];
                Observed = new double[Labels.Count];
                Expected = new double[Labels.Count];
            }

            /// <summary>
            /// What the model's coefficients give for a row, on the scale of its link and without an offset; or not, for a row that the model could
            /// not use, because its own figures are missing or a predictor is.
            /// </summary>
            public bool TryPredict(int row, bool hasFigures, out double linear)
            {
                linear = constant;
                for (int k = 0; hasFigures && k < x.Length; k++)
                {
                    if (x[k][row] == Constant.MISSING)
                        hasFigures = false;
                    else
                        linear += x[k][row] * b[k + 1 + first];
                }
                if (!hasFigures)
                    notInModel++;
                return hasFigures;
            }

            /// <summary>Adds a row of the model to its unit.</summary>
            public void Add(int row, double size, double observed, double expected)
            {
                if (unitIds[row] == Constant.MISSING || !place.TryGetValue(unitIds[row], out int u))
                {
                    noUnit++;
                    return;
                }
                Rows[u]++;
                Size[u] += size;
                Observed[u] += observed;
                Expected[u] += expected;
            }

            /// <summary>The units that have rows of the model, of which a funnel plot needs two.</summary>
            public int[] Used(string caption)
            {
                int[] used = Enumerable.Range(0, Labels.Count).Where(u => Rows[u] > 0).ToArray();
                if (used.Length < 2)
                    throw new TemplateOperationCancelledException("A funnel plot compares units: the unit column must identify at least two units among the rows that the model used.", caption);
                return used;
            }

            /// <summary>A unit's observed over its expected events; a unit of which the model expects no event has no ratio.</summary>
            public double Ratio(int u) => Expected[u] > 0.0 ? Observed[u] / Expected[u] : Constant.MISSING;

            /// <summary>What was left out of the plot, and why.</summary>
            public void AddNotes(List<ParameterBag> notes, string unusable, List<Funnel.Unit> plotted)
            {
                if (notInModel > 0)
                    Funnel.AddNote(notes, notInModel + (notInModel == 1 ? " row was" : " rows were") + " left out because the model could not use " + (notInModel == 1 ? "it" : "them") + " (" + unusable + ").");
                if (noUnit > 0)
                    Funnel.AddNote(notes, noUnit + (noUnit == 1 ? " row of the model was" : " rows of the model were") + " left out because " + (noUnit == 1 ? "it has" : "they have") + " no unit.");
                int noRatio = plotted.Count(unit => unit.Up == Constant.MISSING);
                if (noRatio > 0)
                    Funnel.AddNote(notes, noRatio + (noRatio == 1 ? " unit is" : " units are") + " not plotted because the model expects no event there.");
            }
        }

        private static bool Chose(ParameterBag parameters, string name, string value) => parameters.ContainsKey(name) && parameters[name] != null && value.Equals(parameters[name].AsString);

        /// <summary>
        /// The funnel plot of the units (hospitals, surgeons) whose cases a logistic regression was fitted to.
        /// </summary>
        /// <remarks>
        /// For each unit, over its rows that the model used: the cases n, the observed events O and the expected events E, the sum
        /// of the model's probabilities of the event. The ratio O / E compares the unit with what the model expects of its cases, and
        /// the risk-adjusted proportion is O / E times the overall proportion of events.
        /// The plot is of the risk-adjusted proportion against n, about the target proportion with the exact binomial limits of the
        /// target (Spiegelhalter 2005; see FunnelLimits), or of O / E against E about 1. The events are the outcomes of cases, so the limits
        /// of O / E are binomial too: those of the cases that have E expected events at the overall proportion. The limits by n take every
        /// unit's cases as of average risk; those by E follow the risk of the cases, so a note names the units that they place differently.
        /// The model merges rows of the same covariate pattern, so each row's probability is worked out here from the coefficients.
        /// </remarks>
        public static StepOutput RptLogisticRegressionFunnelPlot(ParameterBag parameters)
        {
            const string caption = "Logistic Regression";
            // With separation a group's expected count may tend to zero.
            // Dividing by the last positive iterate can present 0/0 as a zero ratio.
            string warning = GetMultipleLinearRegressionContext(parameters).LogisticWarning;
            if (warning != null)
                throw new TemplateOperationCancelledException(warning + " A risk-adjusted funnel plot is unavailable.", caption);
            bool grouped = "grouped".Equals(parameters["grouping"].AsString);
            DoubleVariable responseVariable = (DoubleVariable)parameters["response"].AsDataFrame.Variables[0];
            double[] response = responseVariable.Data;
            double[] total = grouped ? ((DoubleVariable)parameters["total"].AsDataFrame.Variables[0]).Data : null;
            FunnelUnits units = new(parameters, grouped ? total.Length : response.Length, response.Length, "logistic regression", caption);

            // the blank rows that whole columns have below the data are not rows that the model could not use
            int rows = parameters.RowsWithData("total", "response", "predictors", "unit");
            for (int i = 0; i < rows; i++)
            {
                double t = grouped ? total[i] : 1.0;
                if (units.TryPredict(i, t != Constant.MISSING && response[i] != Constant.MISSING, out double logit) && t > 0.0)   // a row of no cases adds nothing to any unit
                    units.Add(i, t, response[i], t * PFromLogit(logit));
            }
            int[] used = units.Used(caption);
            double totalCases = units.Size.Sum(), totalObserved = units.Observed.Sum(), overall = totalObserved / totalCases;
            if (!(overall > 0.0 && overall < 1.0))
                throw new TemplateOperationCancelledException("A funnel plot needs both events and non-events among the rows that have a unit.", caption);

            FunnelKind kind = Chose(parameters, "plot", "ratio") ? FunnelKind.Ratio : FunnelKind.Proportion;
            bool typedTarget = kind == FunnelKind.Proportion && Chose(parameters, "targetkind", "typed") && parameters.ContainsKey("target") && parameters["target"] != null;
            double target = kind == FunnelKind.Ratio ? 1.0 : typedTarget ? parameters["target"].AsDouble : overall;
            if (!(target > 0.0) || (kind == FunnelKind.Proportion && !(target < 1.0)) || target == Constant.MISSING)
                throw new TemplateOperationCancelledException("The target proportion must be greater than 0 and less than 1.", caption);

            ParameterBag outputParameters = new();
            outputParameters.AddOutput("plotname", kind == FunnelKind.Proportion ? "risk-adjusted proportion against number of cases" : "observed/expected against expected events");
            outputParameters.AddOutput("unittitle", Funnel.Bracketed(units.Title));
            outputParameters.AddOutput("units", used.Length);
            Funnel.AddCount(outputParameters, "cases", totalCases);
            Funnel.AddCount(outputParameters, "events", totalObserved);
            outputParameters.AddOutput("expected", units.Expected.Sum());
            outputParameters.AddOutput("overall", overall);
            outputParameters.AddOutput("targetused", target);   // not "target": the typed target stays an input, offered again at the next run
            outputParameters.AddOutput("targetnote", kind == FunnelKind.Ratio ? " (observed = expected)" : typedTarget ? " (entered)" : " (overall proportion)");

            // each unit's place on the plot: the precision along and its value up
            List<Funnel.Unit> byCases = new(), byExpected = new();
            foreach (int u in used)
            {
                double ratio = units.Ratio(u), adjusted = ratio == Constant.MISSING ? Constant.MISSING : ratio * overall;
                ParameterBag unit = new();
                unit.AddOutput("label", units.Labels[u]);
                Funnel.AddCount(unit, "n", units.Size[u]);
                Funnel.AddCount(unit, "o", units.Observed[u]);
                unit.AddOutput("e", units.Expected[u]);
                unit.AddOutput("oe", ratio);
                unit.AddOutput("rap", adjusted);
                byCases.Add(new Funnel.Unit(units.Labels[u], units.Size[u], adjusted, unit, units.Size[u]));
                byExpected.Add(new Funnel.Unit(units.Labels[u], units.Expected[u], ratio, unit, units.Size[u]));
            }
            string title = Funnel.Title(responseVariable.Title?.Trim(), units.Title?.Trim());
            bool allowOverdispersion = Funnel.AllowsOverdispersion(parameters);
            int leastCases = Funnel.LeastCases(parameters, byCases, caption);
            List<ParameterBag> notes = kind == FunnelKind.Proportion
                ? Funnel.Add(outputParameters, kind, target, allowOverdispersion, byCases, title, "Number of cases", "Risk-adjusted proportion", leastCases: leastCases)
                : Funnel.Add(outputParameters, kind, target, allowOverdispersion, byExpected, title, "Expected events", "Observed / expected", overall, leastCases: leastCases);

            if (kind == FunnelKind.Proportion)
            {
                List<Funnel.Unit> withRatio = byExpected.Where(unit => unit.Up != Constant.MISSING).ToList();
                int[] placed = Funnel.Flags(kind, target, allowOverdispersion, byCases.Where(unit => unit.Up != Constant.MISSING).ToList());
                int[] placedByRisk = Funnel.Flags(FunnelKind.Ratio, target / overall, allowOverdispersion, withRatio, overall);
                List<string> moved = withRatio.Where((_, i) => placed[i] != placedByRisk[i]).Select(unit => unit.Label).ToList();
                if (moved.Count > 0)
                    Funnel.AddNote(notes, "These limits go by the number of cases, as if the cases of every unit were of average risk. Limits that follow the risk of the cases, as on the plot of observed/expected, place "
                        + (moved.Count == 1 ? "this unit" : "these units") + " differently: " + Funnel.Names(moved) + ".");
            }
            units.AddNotes(notes, "missing data", byCases);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The funnel plot of the units (hospitals, wards) whose counts of events a Poisson regression was fitted to.
        /// </summary>
        /// <remarks>
        /// For each unit, over its rows that the model used: the exposure T (person-time) where the model has one, the observed events O and the
        /// expected events E, the sum of the model's counts. The plot is of O / E against E about 1, with the exact Poisson limits of a count
        /// of which E is expected (Spiegelhalter 2005; see FunnelLimits), or of the same as risk-adjusted rates, O / E times the overall rate,
        /// about the overall rate or a rate that is entered. Both have the same limits and place the units alike. The adjusted rates go against
        /// E, not against T: how far a rate that is adjusted varies by chance follows from the events expected, and a unit with
        /// much person-time at little risk expects few.
        /// </remarks>
        public static StepOutput RptPoissonRegressionFunnelPlot(ParameterBag parameters)
        {
            const string caption = "Poisson regression";
            bool timed = Chose(parameters, "has-exposure", "true");
            DoubleVariable responseVariable = (DoubleVariable)parameters["response"].AsDataFrame.Variables[0];
            DoubleVariable exposureVariable = timed ? (DoubleVariable)parameters["exposure"].AsDataFrame.Variables[0] : null;
            double[] response = responseVariable.Data;
            FunnelUnits units = new(parameters, response.Length, timed ? exposureVariable.Data.Length : response.Length, "Poisson regression", caption);

            // the blank rows that whole columns have below the data are not rows that the model could not use
            int rows = parameters.RowsWithData("response", "exposure", "predictors", "unit");
            for (int i = 0; i < rows; i++)
            {
                double t = timed ? exposureVariable.Data[i] : 1.0;
                if (units.TryPredict(i, response[i] != Constant.MISSING && t != Constant.MISSING && t > 0.0, out double logarithm))
                    units.Add(i, t, response[i], t * Math.Exp(logarithm));
            }
            int[] used = units.Used(caption);
            double totalObserved = units.Observed.Sum();
            if (!(totalObserved > 0.0))
                throw new TemplateOperationCancelledException("A funnel plot needs at least one event among the rows that have a unit.", caption);

            double per = timed ? FunnelPlotRateUnit(parameters) : 1.0, overall = per * totalObserved / units.Size.Sum();
            bool rates = timed && Chose(parameters, "plot", "rate");
            bool typedTarget = rates && Chose(parameters, "targetkind", "typed") && parameters.ContainsKey("target") && parameters["target"] != null;
            double target = !rates ? 1.0 : typedTarget ? parameters["target"].AsDouble : overall;
            if (!(target > 0.0) || target == Constant.MISSING)
                throw new TemplateOperationCancelledException("The target rate must be greater than 0.", caption);

            ParameterBag outputParameters = new();
            AddPoissonFitWarning(parameters, outputParameters);
            outputParameters.AddOutput("plotname", (rates ? "risk-adjusted rate" + PerText(per) : "observed/expected") + " against expected events");
            outputParameters.AddOutput("unittitle", Funnel.Bracketed(units.Title));
            outputParameters.AddOutput("units", used.Length);
            Funnel.AddCount(outputParameters, "eventcount", totalObserved);
            outputParameters.AddOutput("expected", units.Expected.Sum());
            outputParameters.AddOutput("targetused", target);   // not "target": the typed target stays an input, offered again at the next run
            outputParameters.AddOutput("targetnote", !rates ? " (observed = expected)" : typedTarget ? " (entered)" : " (overall rate)");
            // what the report says of the exposure and the rates, where the model has an exposure
            List<ParameterBag> time = new();
            outputParameters.AddOutput("*time", time);
            if (timed)
            {
                ParameterBag about = new();
                time.Add(about);
                about.AddOutput("exposuretitle", string.IsNullOrWhiteSpace(exposureVariable.Title) ? "Exposure" : exposureVariable.Title.Trim());
                Funnel.AddCount(about, "exposuretotal", units.Size.Sum());
                about.AddOutput("per", PerText(per));
                about.AddOutput("overall", overall);
            }

            List<Funnel.Unit> plotted = new();
            foreach (int u in used)
            {
                double ratio = units.Ratio(u), rate = ratio == Constant.MISSING ? Constant.MISSING : ratio * overall;
                ParameterBag unit = new();
                unit.AddOutput("label", units.Labels[u]);
                Funnel.AddCount(unit, "o", units.Observed[u]);
                unit.AddOutput("e", units.Expected[u]);
                unit.AddOutput("oe", ratio);
                List<ParameterBag> unitTime = new();
                unit.AddOutput("*unittime", unitTime);
                if (timed)
                {
                    ParameterBag figures = new();
                    unitTime.Add(figures);
                    Funnel.AddCount(figures, "t", units.Size[u]);
                    figures.AddOutput("rate", rate);
                }
                plotted.Add(new Funnel.Unit(units.Labels[u], units.Expected[u], rates ? rate : ratio, unit));
            }
            List<ParameterBag> notes = Funnel.Add(outputParameters, FunnelKind.Ratio, target, Funnel.AllowsOverdispersion(parameters), plotted, Funnel.Title(responseVariable.Title?.Trim(), units.Title?.Trim()),
                "Expected events", rates ? "Risk-adjusted rate" + PerText(per) : "Observed / expected", 0.0, rates ? overall : 1.0);
            units.AddNotes(notes, timed ? "missing data, or no exposure" : "missing data", plotted);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The proportion first offered where the funnel plot's target is to be entered: the overall proportion of events among the
        /// rows of the regression that have a response and a total, to four decimal places; 0.5 where it cannot be worked out.
        /// </summary>
        public static double FunnelPlotOverallProportion(ParameterBag parameters)
        {
            double overall = Math.Round(OverallOf(parameters, Chose(parameters, "grouping", "grouped") ? "total" : null), 4);
            return overall > 0.0 && overall < 1.0 ? overall : 0.5;
        }

        /// <summary>
        /// How much exposure the rates of a funnel plot are given for: the smallest of 1, 100, 1,000 and the further powers of ten to 1,000,000 that
        /// brings the overall rate of the data to at least 1, as in 2.1 infections per 1,000 bed-days.
        /// </summary>
        public static double FunnelPlotRateUnit(ParameterBag parameters)
        {
            double overall = OverallOf(parameters, "exposure");
            return new[] { 1.0, 100.0, 1000.0, 10000.0, 100000.0 }.FirstOrDefault(per => overall * per >= 1.0, overall > 0.0 ? 1000000.0 : 1.0);
        }

        /// <summary>The rate first offered where the funnel plot's target rate is to be entered: the overall rate of the data, to three decimal places.</summary>
        public static double FunnelPlotOverallRate(ParameterBag parameters)
        {
            double overall = Math.Round(OverallOf(parameters, "exposure") * FunnelPlotRateUnit(parameters), 3);
            return overall > 0.0 ? overall : 1.0;
        }

        /// <summary>What a rate of the funnel plot is per, to go after its name: " per 1,000", or nothing where it is per unit of the exposure.</summary>
        public static string FunnelPlotPer(ParameterBag parameters) => PerText(FunnelPlotRateUnit(parameters));

        private static string PerText(double per) => per == 1.0 ? string.Empty : " per " + per.ToString("N0", CultureInfo.InvariantCulture);

        // The events of a regression over its cases or its exposure, among the rows that have both; 0 where there are none. Without a name each row is one case.
        private static double OverallOf(ParameterBag parameters, string sizeName)
        {
            try
            {
                double[] response = ((DoubleVariable)parameters["response"].AsDataFrame.Variables[0]).Data;
                double[] size = sizeName == null ? null : ((DoubleVariable)parameters[sizeName].AsDataFrame.Variables[0]).Data;
                int rows = size == null ? response.Length : Math.Min(size.Length, response.Length);
                double all = 0.0, events = 0.0;
                for (int i = 0; i < rows; i++)
                {
                    double t = size == null ? 1.0 : size[i];
                    if (t == Constant.MISSING || response[i] == Constant.MISSING || t <= 0.0)
                        continue;
                    all += t;
                    events += response[i];
                }
                return all > 0.0 ? events / all : 0.0;
            }
            catch (Exception)
            {
                return 0.0;
            }
        }
    }
}

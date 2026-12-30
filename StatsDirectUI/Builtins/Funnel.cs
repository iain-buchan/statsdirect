using StatsDirect.Charting;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StatsDirect.Builtins
{
    /// <summary>
    /// Funnel plots that compare units such as hospitals or surgeons: the plot of their crude proportions (Graphics, Funnel), and what
    /// it shares with the risk-adjusted plots that follow a logistic or a Poisson regression (RegressFunnel.cs).
    /// </summary>
    public static class Funnel
    {
        /// <summary>
        /// One unit: its name, how far along the plot it lies, its value up the plot (missing where it has none), its line of the report and
        /// its number of cases, where the plot may leave out units that have few.
        /// </summary>
        internal sealed record Unit(string Label, double Along, double Up, ParameterBag Report, double Cases = double.MaxValue);

        /// <summary>
        /// The funnel plot of the units' proportions of events, as they are observed: no model and no adjustment for risk.
        /// </summary>
        /// <remarks>
        /// The data are grouped (a number of events and a number of cases in each row) or individual (one case in each row, with an
        /// outcome of 1 or 0). The rows of a unit are added together. The proportions are plotted against the numbers of cases, about
        /// the overall proportion or a target that is entered, with the exact binomial limits of the target (Spiegelhalter 2005; see
        /// FunnelLimits), or with limits that allow for over-dispersion between the units.
        /// </remarks>
        public static StepOutput RptFunnelPlot(ParameterBag parameters)
        {
            const string caption = "Funnel plot";
            bool individual = "individual".Equals(parameters["grouping"].AsString);
            string eventsName = individual ? "outcome" : "events";
            if (Column(parameters, "unit") is not ClassifierVariable unitVariable)
                throw new TemplateOperationCancelledException("A funnel plot needs the column that identifies the unit (for example the hospital or surgeon) of each row.", caption);
            DoubleVariable eventsVariable = (DoubleVariable)Column(parameters, eventsName);
            double[] unitIds = unitVariable.Data, events = eventsVariable.Data;
            double[] total = individual ? null : ((DoubleVariable)Column(parameters, "total")).Data;
            if (events.Length != unitIds.Length || (total != null && total.Length != unitIds.Length))
                throw new TemplateOperationCancelledException("The columns of a funnel plot must cover the same worksheet rows.", caption);

            // the units in the order in which the unit column first names them, each with its place in the sums
            Dictionary<double, int> place = new();
            List<string> labels = new();
            foreach (Group group in unitVariable.Groups)
            {
                if (group == null || place.ContainsKey(group.Id))
                    continue;
                place[group.Id] = labels.Count;
                labels.Add(group.Label);
            }
            double[] cases = new double[labels.Count], observed = new double[labels.Count];
            bool[] nought = new bool[labels.Count];   // whether a row of the unit gives 0 cases

            // the blank rows that whole columns have below the data are not rows with something missing
            int rows = individual ? parameters.RowsWithData("unit", "outcome") : parameters.RowsWithData("unit", "events", "total");
            int noUnit = 0, noEvents = 0, noTotal = 0;
            for (int i = 0; i < rows; i++)
            {
                double t = individual ? 1.0 : total[i];
                if (unitIds[i] == Constant.MISSING || !place.TryGetValue(unitIds[i], out int u))
                {
                    noUnit++;
                    continue;
                }
                if (t == Constant.MISSING)
                {
                    noTotal++;
                    continue;
                }
                if (events[i] == Constant.MISSING)
                {
                    noEvents++;
                    continue;
                }
                if (events[i] > t)
                    throw new TemplateOperationCancelledException($"{labels[u]} has {events[i]:0} events in {t:0} cases. The number of events cannot be more than the number of cases: check which columns you selected for EVENTS and for TOTAL.", caption);
                cases[u] += t;
                observed[u] += events[i];
                nought[u] |= t == 0.0;
            }

            // the last line of a pivot table, which holds the totals of its other lines, is not a unit
            string totalsLine = null;
            if (!individual && cases.Count(c => c > 0.0) > 2)
            {
                double allCases = cases.Sum(), allObserved = observed.Sum();
                int line = Enumerable.Range(0, labels.Count).FirstOrDefault(u => cases[u] > 0.0 && 2.0 * cases[u] == allCases && 2.0 * observed[u] == allObserved
                    && labels[u].Contains("total", StringComparison.OrdinalIgnoreCase), -1);
                if (line >= 0)
                {
                    totalsLine = labels[line];
                    cases[line] = observed[line] = 0.0;
                }
            }

            int units = cases.Count(c => c > 0.0);
            double totalCases = cases.Sum(), totalObserved = observed.Sum();
            if (units < 2)
                throw new TemplateOperationCancelledException("A funnel plot compares units: the unit column must identify at least two units that have cases.", caption);
            double overall = totalObserved / totalCases;
            bool typedTarget = parameters.ContainsKey("targetkind") && "typed".Equals(parameters["targetkind"].AsString);
            if (!typedTarget && !(overall > 0.0 && overall < 1.0))
                throw new TemplateOperationCancelledException("The overall proportion of events is " + (overall > 0.0 ? "1" : "0") + ", which leaves no limits to draw about it. Choose a target proportion that you enter, or check the columns that you selected.", caption);
            double target = typedTarget ? parameters.ContainsKey("target") && parameters["target"] != null ? parameters["target"].AsDouble : Constant.MISSING : overall;
            if (!(target > 0.0 && target < 1.0))
                throw new TemplateOperationCancelledException("The target proportion must be greater than 0 and less than 1.", caption);

            ParameterBag output = new();
            output.AddOutput("unittitle", Bracketed(unitVariable.Title));
            output.AddOutput("units", units);
            AddCount(output, "cases", totalCases);
            AddCount(output, "eventcount", totalObserved);   // not "events": the column of events stays an input
            output.AddOutput("overall", overall);
            output.AddOutput("targetused", target);   // not "target": the typed target stays an input
            output.AddOutput("targetnote", typedTarget ? " (entered)" : " (overall proportion)");

            List<Unit> plotted = new();
            for (int u = 0; u < labels.Count; u++)
            {
                if (cases[u] <= 0.0)
                    continue;
                ParameterBag line = new();
                line.AddOutput("label", labels[u]);
                AddCount(line, "n", cases[u]);
                AddCount(line, "o", observed[u]);
                double proportion = observed[u] / cases[u];
                line.AddOutput("p", proportion);
                plotted.Add(new Unit(labels[u], cases[u], proportion, line, cases[u]));
            }

            string eventsTitle = eventsVariable.Title?.Trim(), unitTitle = unitVariable.Title?.Trim();
            List<ParameterBag> notes = Add(output, FunnelKind.Proportion, target, AllowsOverdispersion(parameters), plotted, Title(eventsTitle, unitTitle), "Number of cases", "Proportion",
                leastCases: LeastCases(parameters, plotted, caption));

            if (totalsLine != null)
                AddNote(notes, $"The line \"{totalsLine}\" was left out: it holds the totals of the other lines.");
            List<string> noCases = labels.Where((_, u) => nought[u] && cases[u] <= 0.0).ToList();
            if (noCases.Count > 0)
                AddNote(notes, "Left out because the number of cases is 0: " + Names(noCases) + ".");
            if (noUnit > 0)
                AddNote(notes, Rows(noUnit) + " left out because " + (noUnit == 1 ? "it has" : "they have") + " no unit.");
            if (noTotal > 0)
                AddNote(notes, Rows(noTotal) + " left out because the number of cases is missing.");
            if (noEvents > 0)
                AddNote(notes, Rows(noEvents) + " left out because the " + (individual ? "outcome is missing." : "number of events is missing. Enter 0 where a unit had no events, then draw the plot again."));
            return new StepOutput(output);

            static string Rows(int count) => count == 1 ? "1 row was" : count + " rows were";
        }

        private static IVariable Column(ParameterBag parameters, string name) =>
            parameters.TryGetValue(name, out FilledParameter column) && column != null && column.IsDataFrame && column.AsDataFrame.VariableCount > 0 ? column.AsDataFrame.Variables[0] : null;

        internal static bool AllowsOverdispersion(ParameterBag parameters) =>
            parameters.ContainsKey("overdispersion") && parameters["overdispersion"] != null && parameters["overdispersion"].AsBoolean;

        /// <summary>
        /// How many cases a unit must have to be shown on the plot: 1, which shows every unit, unless more is asked for.
        /// </summary>
        /// <remarks>
        /// This is about the picture alone. The smaller units stay in the report's table, in the overall proportion and in the allowance for
        /// over-dispersion, and the plot and the report say that they are not shown (see Add).
        /// </remarks>
        internal static int LeastCases(ParameterBag parameters, List<Unit> units, string caption)
        {
            int least = parameters.ContainsKey("leastcases") && parameters["leastcases"] != null ? parameters["leastcases"].AsInt32 : 1;
            double largest = units.Where(unit => unit.Up != Constant.MISSING).Max(unit => unit.Cases);
            if (largest < least)
                throw new TemplateOperationCancelledException($"The plot would be empty: no unit has {least} cases or more. The largest has {largest:0}. Enter a smaller number of cases.", caption);
            return least;
        }

        internal static string Title(string eventsTitle, string unitTitle) =>
            "Funnel plot" + (string.IsNullOrEmpty(eventsTitle) ? string.Empty : " of " + eventsTitle) + (string.IsNullOrEmpty(unitTitle) ? string.Empty : " by " + unitTitle);

        // the heading of the unit column as the report shows it after "Units", or nothing for a column without a heading
        internal static string Bracketed(string title) => string.IsNullOrWhiteSpace(title) ? string.Empty : " (" + title.Trim() + ")";

        internal static void AddNote(List<ParameterBag> notes, string text) =>
            notes.Add(new ParameterBag("note", new FilledStringParameter(FilledParameterDirection.Output, text)));

        // A count is given as a whole number where it is one, so that the report prints it without decimal places.
        internal static void AddCount(ParameterBag bag, string name, double value)
        {
            if (value == Math.Floor(value) && Math.Abs(value) < int.MaxValue)
                bag.AddOutput(name, (int)value);
            else
                bag.AddOutput(name, value);
        }

        /// <summary>Where a unit lies: its limits, where its value is about their lines, and where the unit is once its own count is looked at.</summary>
        private sealed record Place(double LowerInner, double UpperInner, double LowerOuter, double UpperOuter, int ByLines, int Flag);

        // The plot of the units that have a value, and the place of each: with the exact limits, or allowing for over-dispersion where that is asked for.
        private static FunnelOptions Plot(FunnelKind kind, double target, bool allowOverdispersion, List<Unit> placed, double proportion, double scale, out double phi, out Place[] places)
        {
            double[] along = placed.Select(unit => unit.Along).ToArray(), up = placed.Select(unit => unit.Up).ToArray();
            double tau2 = 0.0;
            phi = Constant.MISSING;
            if (allowOverdispersion)
                FunnelLimits.Overdispersion(kind, Array.ConvertAll(up, value => value / scale), along, target / scale, out phi, out tau2, proportion);
            FunnelOptions plot = new(kind, target, tau2, along, up, placed.Select(unit => unit.Label).ToArray(), null) { Proportion = proportion, Scale = scale };
            places = placed.Select(unit =>
            {
                plot.Limits(unit.Along, FunnelLimits.InnerTail, out double lowerInner, out double upperInner);
                plot.Limits(unit.Along, FunnelLimits.OuterTail, out double lowerOuter, out double upperOuter);
                int byLines = FunnelLimits.Flag(unit.Up, lowerInner, upperInner, lowerOuter, upperOuter);
                return new Place(lowerInner, upperInner, lowerOuter, upperOuter, byLines, plot.Place(unit.Along, unit.Up, byLines));
            }).ToArray();
            plot.Flags = places.Select(place => place.Flag).ToArray();
            return plot;
        }

        /// <summary>Where each unit would lie on a plot, as FunnelLimits.Flag gives it; every unit must have a value.</summary>
        internal static int[] Flags(FunnelKind kind, double target, bool allowOverdispersion, List<Unit> units, double proportion = 0.0) =>
            Plot(kind, target, allowOverdispersion, units, proportion, 1.0, out _, out _).Flags;

        /// <summary>
        /// What every funnel plot reports: the limits at each unit and where the unit lies about them, in the unit's line of the report;
        /// how many units lie outside; the allowance for over-dispersion where it is asked for; the chart; and the notes, which are
        /// returned for the command to add its own. For the proportion and the scale of a ratio see FunnelOptions, for the least number
        /// of cases see LeastCases.
        /// </summary>
        internal static List<ParameterBag> Add(ParameterBag output, FunnelKind kind, double target, bool allowOverdispersion, List<Unit> units, string title, string alongTitle, string upTitle,
            double proportion = 0.0, double scale = 1.0, int leastCases = 1)
        {
            List<Unit> placed = units.Where(unit => unit.Up != Constant.MISSING).ToList();
            FunnelOptions plot = Plot(kind, target, allowOverdispersion, placed, proportion, scale, out double phi, out Place[] places);
            double tau2 = plot.Tau2;
            int[] flags = plot.Flags;
            bool binomial = kind == FunnelKind.Proportion || proportion > 0.0;
            output.AddOutput("limits", tau2 > 0.0 ? "allowing for over-dispersion between units (random effects)" : binomial ? "exact binomial" : "exact Poisson");

            List<ParameterBag> lines = new();
            output.AddOutput("*unit", lines);
            List<string> byLineOnly = new();   // outside a line, but not by their own count
            int next = 0;
            foreach (Unit unit in units)
            {
                Place place = unit.Up == Constant.MISSING ? new Place(Constant.MISSING, Constant.MISSING, Constant.MISSING, Constant.MISSING, 0, 0) : places[next++];
                if (place.Flag != place.ByLines && unit.Cases >= leastCases)
                    byLineOnly.Add(unit.Label);
                unit.Report.AddOutput("l95", place.LowerInner);
                unit.Report.AddOutput("u95", place.UpperInner);
                unit.Report.AddOutput("l998", place.LowerOuter);
                unit.Report.AddOutput("u998", place.UpperOuter);
                unit.Report.AddOutput("flag", place.Flag switch
                {
                    2 => "above 99.8% limit",
                    1 => "above 95% limit",
                    -1 => "below 95% limit",
                    -2 => "below 99.8% limit",
                    _ => string.Empty
                });
                lines.Add(unit.Report);
            }
            output.AddOutput("outside95", flags.Count(flag => flag != 0));
            output.AddOutput("outside998", flags.Count(flag => Math.Abs(flag) == 2));

            List<ParameterBag> overdispersion = new();
            output.AddOutput("*od", overdispersion);
            if (allowOverdispersion)
            {
                ParameterBag od = new();
                overdispersion.Add(od);
                od.AddOutput("phi", phi);
                od.AddOutput("tau2", tau2);
                od.AddOutput("odscale", binomial ? "arcsine square root" : "square root");
                od.AddOutput("odtext", tau2 > 0.0
                    ? "The limits allow for this variance between units as a random effect, in place of the exact limits."
                    : "No over-dispersion to allow for: the limits are the exact limits.");
            }

            // the units that the plot shows; it says itself that others are left out, because a chart is often used without its report
            int[] shown = Enumerable.Range(0, placed.Count).Where(i => placed[i].Cases >= leastCases).ToArray();
            string few = $"fewer than {leastCases} cases";
            if (shown.Length < placed.Count)
            {
                plot.X = Array.ConvertAll(shown, i => plot.X[i]);
                plot.Y = Array.ConvertAll(shown, i => plot.Y[i]);
                plot.Labels = Array.ConvertAll(shown, i => plot.Labels[i]);
                plot.Flags = Array.ConvertAll(shown, i => plot.Flags[i]);
                alongTitle += $" (units with {few} not shown)";
            }
            plot.Title = title;
            plot.XAxisTitle = alongTitle;
            plot.YAxisTitle = upTitle;
            output.AddOutput("chart", ChartRendererFactory.PrepForLater(ChartType.Funnel, plot));

            List<ParameterBag> notes = new();
            output.AddOutput("*note", notes);
            int hidden = placed.Count - shown.Length;
            if (hidden > 0)
            {
                List<string> outside = placed.Where((unit, i) => flags[i] != 0 && unit.Cases < leastCases).Select(unit => unit.Label).ToList();
                AddNote(notes, (hidden == 1 ? $"1 unit with {few} is not shown on the plot. It is" : $"{hidden} units with {few} are not shown on the plot. They are") + " in the table and in all the calculations."
                    + (outside.Count == 0 ? string.Empty : hidden == 1 ? " It lies outside the 95% limits." : $" Of these, {Names(outside)} {(outside.Count == 1 ? "lies" : "lie")} outside the 95% limits."));
            }
            if (byLineOnly.Count > 0)
                AddNote(notes, "Just outside a line on the plot, but by " + (tau2 > 0.0 ? "an event or so" : "less than one event") + ", so not counted as outside that limit: " + Names(byLineOnly) + ".");
            return notes;
        }

        // "A", "A and B", "A, B and C"; of a long list the first ten and how many more there are
        internal static string Names(List<string> names)
        {
            const int most = 10;
            if (names.Count > most + 1)
                return string.Join(", ", names.Take(most)) + " and " + (names.Count - most) + " more";
            return names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
        }
    }
}

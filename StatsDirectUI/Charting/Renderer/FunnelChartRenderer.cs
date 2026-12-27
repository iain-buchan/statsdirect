using StatsDirect.Charting.Scales;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using System;
using System.Collections.Generic;
using System.Drawing;

namespace StatsDirect.Charting.Renderer
{
    /// <summary>
    /// A funnel plot for comparing units: each unit's value against its precision, the target as a line, and the 95% (dashed)
    /// and 99.8% control limits about the target, which narrow as the precision grows. Units beyond the 99.8% limits are labelled.
    /// </summary>
    internal class FunnelChartRenderer : AbstractChartRenderer, IChartRenderer
    {
        public FunnelChartRenderer(ChartDefinition definition, ICanvasFactory canvasFactory)
            : base(definition, canvasFactory)
        {
        }

        ScaleParameters IChartRenderer.GetScaleParameters()
        {
            return new ScaleParameters
            {
                X = new AxisScaleParameters { ScaleType = ScaleType.Linear },
                Y = new AxisScaleParameters { ScaleType = ScaleType.Linear }
            };
        }

        ParameterBag IChartRenderer.Plot(/* TODO: IPreferences*/ ITemplateHost _, bool isForReturnedParametersOnly)
        {
            if (isForReturnedParametersOnly)
                return new ParameterBag();

            FunnelOptions options = (FunnelOptions)Definition.ChartOptions;
            int points = options.X.Length;
            StartVectorPlot();

            // Along: from nothing to the largest unit. Up: the units, the target, and the outer limits, as far as they leave the units
            // room (see HeightOfLimits).
            double smallest = double.MaxValue, largest = 0.0;
            double lowest = options.Target, highest = options.Target;
            for (int i = 0; i < points; i++)
            {
                smallest = Math.Min(smallest, options.X[i]);
                largest = Math.Max(largest, options.X[i]);
                lowest = Math.Min(lowest, options.Y[i]);
                highest = Math.Max(highest, options.Y[i]);
            }
            if (points > 0 && smallest > 0.0)
            {
                options.Limits(smallest, FunnelLimits.OuterTail, out double lowerAtSmallest, out double upperAtSmallest);
                lowest = Math.Min(lowest, lowerAtSmallest);
                highest = Math.Max(highest, HeightOfLimits(options, upperAtSmallest, highest));
            }
            // a little room above and below, so that neither a unit nor the limits of the smallest unit lie on the edge of the plot
            double room = 0.04 * (highest - lowest);
            lowest = Math.Max(0.0, lowest - room);
            // A plain proportion ends at 1. A risk-adjusted one, observed / expected times the overall proportion, can lie above 1
            // in a small unit, and is shown there.
            highest = options.Kind == FunnelKind.Proportion && highest <= 1.0 ? Math.Min(1.0, highest + room) : highest + room;
            DataMinX = 0.0;
            DataMaxX = largest > 0.0 ? largest : 1.0;
            DataMinY = lowest;
            DataMaxY = highest > lowest ? highest : lowest + 1.0;

            const int LabelGap = 7;
            const string innerLabel = "95%", outerLabel = "99.8%";
            AxisScales axisScales = LayoutChartAndDrawAxes(options.Title,
                new AxisDefinition(options.XAxisTitle, AxisMode.Scale, ScaleType.Linear) { ExtraSpaceAfterAxisEnds = LabelGap + LegendWidthInCanvasCoordinates(outerLabel) },
                new AxisDefinition(options.YAxisTitle, AxisMode.Scale, ScaleType.Linear),
                false, false);
            double xMinimum = axisScales.X.MinimumScaleValue, xMaximum = axisScales.X.MaximumScaleValue;
            double yMinimum = axisScales.Y.MinimumScaleValue, yMaximum = axisScales.Y.MaximumScaleValue;

            // the target
            DrawLineInChartCoordinates(GrBlack, xMinimum, options.Target, xMaximum, options.Target);

            // the limits, worked out across the axis: at each whole number of cases, or at steps of the expected events
            List<double> grid = new();
            const int segments = 200;
            if (options.Kind == FunnelKind.Proportion)
            {
                long from = Math.Max(1L, (long)Math.Ceiling(xMinimum)), to = (long)Math.Floor(xMaximum);
                long step = Math.Max(1L, (to - from) / segments);
                for (long n = from; n < to; n += step)
                    grid.Add(n);
                if (to >= from)
                    grid.Add(to);
            }
            else
            {
                double from = Math.Max(xMinimum, xMaximum / 2000.0);
                for (int segment = 0; segment <= segments; segment++)
                    grid.Add(from + (xMaximum - from) * segment / segments);
            }
            PenDescriptor innerPen = new(GrBlack);
            PenDescriptor outerPen = new(GrRed);
            double[] dashed = new double[2];   // how far along each inner limit its dashes have been laid
            double[] previous = null;
            double previousX = 0.0;
            foreach (double x in grid)
            {
                double[] limits = new double[4];
                options.Limits(x, FunnelLimits.InnerTail, out limits[0], out limits[1]);
                options.Limits(x, FunnelLimits.OuterTail, out limits[2], out limits[3]);
                if (previous != null)
                    for (int line = 0; line < 4; line++)
                    {
                        if (line < 2)
                            DrawDashesInChartCoordinates(axisScales, innerPen, previousX, previous[line], x, limits[line], ref dashed[line]);
                        else
                            MaybeDrawLineInChartCoordinates(axisScales, outerPen, previousX, previous[line], x, limits[line]);
                    }
                previous = limits;
                previousX = x;
            }

            // each pair of limits is named where it ends, at the right of the plot; names that would lie on one another are moved apart
            if (previous != null)
            {
                double labelX = ToCanvasX(xMaximum) + LabelGap;
                List<string> names = new();
                List<double> places = new();
                foreach (int line in new[] { 2, 0, 1, 3 })   // from the lowest to the highest: 99.8%, 95%, 95%, 99.8%
                    if (previous[line] >= yMinimum && previous[line] <= yMaximum)
                    {
                        names.Add(line < 2 ? innerLabel : outerLabel);
                        places.Add(ToCanvasY(previous[line]));
                    }
                // A name on the axis itself would reach down to the numbers under the axis, so the lowest stands a quarter of a line higher.
                double lineHeight = LabelHeightInCanvasCoordinates(outerLabel);
                double[] apart = Apart(places, lineHeight, ToCanvasY(yMinimum) + lineHeight / 4);
                for (int name = 0; name < names.Count; name++)
                    DrawStringLegendLC(names[name], labelX, apart[name]);
            }

            // the units, and the names of those beyond the outer limits
            MarkerType marker = ChartPreferences.MarkerTypes[0];
            for (int i = 0; i < points; i++)
            {
                DrawMarkerInChartCoordinates(options.X[i], options.Y[i], 6, marker);
                if (options.Flags != null && Math.Abs(options.Flags[i]) == 2 && options.Labels != null && !string.IsNullOrEmpty(options.Labels[i]))
                {
                    bool nearRightEdge = options.X[i] > xMinimum + 0.8 * (xMaximum - xMinimum);
                    DrawStringLabel(options.Labels[i], ToCanvasX(options.X[i]) + (nearRightEdge ? -LabelGap : LabelGap), ToCanvasY(options.Y[i]),
                        nearRightEdge ? StringAlignment.Far : StringAlignment.Near, StringAlignment.Center);
                }
            }

            EndVectorPlot();
            return new ParameterBag();
        }

        /// <summary>
        /// How far up the plot has to go for the outer limits: to that of the smallest unit, where the funnel is at its widest, unless the
        /// units would then be pressed together at the bottom.
        /// </summary>
        /// <remarks>
        /// The limits of observed / expected, and of a rate, rise without end as the expected events go to none, so among many small units
        /// the smallest alone would set the scale. The plot then ends at its highest unit, or at the outer limit of the middle unit where
        /// that is higher, and the limits leave it at the top. A unit beyond a limit still has that limit below it on the plot. The limits
        /// of a proportion end at 1 and are shown whole. The R recipes of the funnel plots set their axis in the same way.
        /// </remarks>
        private static double HeightOfLimits(FunnelOptions options, double upperAtSmallest, double highestShown)
        {
            const double Pressed = 1.5;   // the limits may take up to this many times the height that the units need
            if (options.Kind == FunnelKind.Proportion)
                return upperAtSmallest;
            double[] along = (double[])options.X.Clone();
            Array.Sort(along);
            int middle = along.Length / 2;
            options.Limits(along.Length % 2 == 1 ? along[middle] : (along[middle - 1] + along[middle]) / 2.0, FunnelLimits.OuterTail, out _, out double upperAtMiddle);
            double needed = Math.Max(highestShown, upperAtMiddle);
            return upperAtSmallest > Pressed * needed ? needed : upperAtSmallest;
        }

        /// <summary>
        /// Places for names that are wanted at the given heights on the canvas (which counts upwards), the lowest first: each at least
        /// one line above the one before, together as near to where they are wanted as that allows, and none below the given bottom.
        /// </summary>
        internal static double[] Apart(IReadOnlyList<double> wanted, double line, double bottom)
        {
            // Names that would touch form a group, which stands about the middle of the heights wanted for it.
            List<(double Sum, int Count)> groups = new();
            for (int i = 0; i < wanted.Count; i++)
            {
                (double Sum, int Count) group = (wanted[i] - i * line, 1);
                while (groups.Count > 0 && groups[^1].Sum / groups[^1].Count > group.Sum / group.Count)
                {
                    group = (group.Sum + groups[^1].Sum, group.Count + groups[^1].Count);
                    groups.RemoveAt(groups.Count - 1);
                }
                groups.Add(group);
            }
            double[] places = new double[wanted.Count];
            int next = 0;
            foreach ((double sum, int count) in groups)
                for (int i = 0; i < count; i++, next++)
                    places[next] = Math.Max(sum / count + next * line, next == 0 ? bottom : places[next - 1] + line);
            return places;
        }

        /// <summary>
        /// One piece of a dashed curve: the dashes are laid along the curve, 6 units of line then 4 of gap on the canvas, from
        /// where the piece before left off.
        /// </summary>
        /// <remarks>
        /// The canvas draws one straight line at a time, and a pen's own dash pattern would begin again at each short piece of
        /// a curve, which draws a curve of short pieces as an unbroken line.
        /// </remarks>
        private void DrawDashesInChartCoordinates(AxisScales axisScales, PenDescriptor pen, double x1, double y1, double x2, double y2, ref double along)
        {
            const double Dash = 6.0, Period = 10.0;
            double dx = ToCanvasX(x2) - ToCanvasX(x1), dy = ToCanvasY(y2) - ToCanvasY(y1);
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (!(length > 0.0) || double.IsInfinity(length))
                return;
            double done = 0.0;
            while (done < length)
            {
                double phase = along % Period;
                bool isDash = phase < Dash;
                double piece = Math.Max(1e-6, Math.Min(length - done, (isDash ? Dash : Period) - phase));
                if (isDash)
                {
                    double from = done / length, to = Math.Min(1.0, (done + piece) / length);
                    MaybeDrawLineInChartCoordinates(axisScales, pen, x1 + (x2 - x1) * from, y1 + (y2 - y1) * from, x1 + (x2 - x1) * to, y1 + (y2 - y1) * to);
                }
                done += piece;
                along += piece;
            }
        }
    }
}

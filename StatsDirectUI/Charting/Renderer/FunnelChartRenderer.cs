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

            // Along: from nothing to the largest unit. Up: the units, the target, and the outer limits at the smallest unit,
            // where the funnel is at its widest among the units.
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
                FunnelLimits.Limits(options.Kind, options.Target, smallest, FunnelLimits.OuterTail, options.Tau2, out double lowerAtSmallest, out double upperAtSmallest);
                lowest = Math.Min(lowest, lowerAtSmallest);
                highest = Math.Max(highest, upperAtSmallest);
            }
            // a little room above and below, so that neither a unit nor the limits of the smallest unit lie on the edge of the plot
            double room = 0.04 * (highest - lowest);
            lowest = Math.Max(0.0, lowest - room);
            highest = options.Kind == FunnelKind.Proportion ? Math.Min(1.0, highest + room) : highest + room;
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
                FunnelLimits.Limits(options.Kind, options.Target, x, FunnelLimits.InnerTail, options.Tau2, out limits[0], out limits[1]);
                FunnelLimits.Limits(options.Kind, options.Target, x, FunnelLimits.OuterTail, options.Tau2, out limits[2], out limits[3]);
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

            // each pair of limits is named where it ends, at the right of the plot
            if (previous != null)
            {
                double labelX = ToCanvasX(xMaximum) + LabelGap;
                for (int line = 0; line < 4; line++)
                    if (previous[line] >= yMinimum && previous[line] <= yMaximum)
                        DrawStringLegendLC(line < 2 ? innerLabel : outerLabel, labelX, ToCanvasY(previous[line]));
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

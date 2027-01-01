using StatsDirect.Charting.Scales;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using System;
using System.Drawing;
using System.Linq;

namespace StatsDirect.Charting.Renderer
{
    class LinearizedEstimationChartRenderer : AbstractChartRenderer, IChartRenderer
    {
        public LinearizedEstimationChartRenderer(ChartDefinition definition, ICanvasFactory canvasFactory)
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
            const int MARKER_SIZE = 6;

            if (isForReturnedParametersOnly)
                return new ParameterBag();

            LinearizedEstimationOptions options = (LinearizedEstimationOptions)Definition.ChartOptions;

            StartVectorPlot();
            AssignMarkersToSeries();
            //  What extra space do we need before the X axis?
            double xtra = 0;
            if (Definition.XSeries.Count > 1)
            {
                foreach (ISeries s in Definition.XSeries)
                {
                    double w = LegendWidthInCanvasCoordinates(s.Title);
                    if (w > xtra)
                        xtra = w;
                }
            }

            DoubleSeries xs = (DoubleSeries)Definition.XSeries[0];
            DoubleSeries ys = (DoubleSeries)Definition.YSeries[0];
            double Fitted(double x)
            {
                switch (options.Model)
                {
                    case 0:
                        return options.A * Math.Exp(options.B * x);
                    case 1:
                        return options.A * Math.Pow(x, options.B);
                    case 2:
                        double denom = options.A + x * options.B;
                        if (denom == 0.0)
                            denom = 0.0000001;
                        return x / denom;
                    default:
                        throw new Exception("Unknown mode");
                }
            }
            TakeInAtBothEnds(xs, Fitted);
            AxisScales axisScales = LayoutChartAndDrawAxes(options.Title,
                new AxisDefinition(options.XAxisTitle, AxisMode.Scale, Definition.ScaleParameters.X.ScaleType) { ExtraSpaceBeforeAxisStarts = xtra },
                new AxisDefinition(options.YAxisTitle, AxisMode.Scale, Definition.ScaleParameters.Y.ScaleType),
                ChartPreferences.DefaultBoxAxes, false);

            // plot points
            double[] xdat = xs.Data;
            double[] ydat = ys.Data;
            PointF[] xys = new PointF[xs.Data.Length];
            for (int r = 0; r < xs.Data.Length; r++)
            {
                if (xdat[r] != Constant.MISSING & ydat[r] != Constant.MISSING)
                {
                    xys[r].X = Convert.ToSingle(ToCanvasX(xdat[r]));
                    xys[r].Y = Convert.ToSingle(ToCanvasY(ydat[r]));
                }
                else
                {
                    xys[r].X = -1;
                    xys[r].Y = -1;
                }
            }
            DrawMarkerSeriesInCanvasCoordinates(xys, MARKER_SIZE, ys.MarkerType, false, true);

            // Plot regression: also from the first and to the last reading, as the curve may have no value at the end of the axis
            PenDescriptor p = new(GrBlack, 2);
            double oldx = Constant.MISSING;
            double oldy = Constant.MISSING;
            foreach (double calcx in PlacesAlong(axisScales.X.MinimumScaleValue, axisScales.X.MaximumScaleValue, 2 * Math.Max(1, axisScales.X.Tics().Count))
                .Append(xs.Min).Append(xs.Max).Order())
            {
                double calcy = Fitted(calcx);
                // x / (a + bx) has no value where the denominator is zero: its two branches are not joined there
                if (options.Model != 2 || (options.A + options.B * calcx) * (options.A + options.B * oldx) > 0)
                    MaybeDrawLineInChartCoordinates(axisScales, p, calcx, calcy, oldx, oldy);
                oldx = calcx;
                oldy = calcy;
            }
            EndVectorPlot();
            return new ParameterBag();
        }
    }
}

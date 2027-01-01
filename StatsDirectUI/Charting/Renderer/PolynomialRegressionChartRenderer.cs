using StatsDirect.Charting.Scales;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace StatsDirect.Charting.Renderer
{
    class PolynomialRegressionChartRenderer : AbstractXYZChartRenderer, IChartRenderer
    {
        public PolynomialRegressionChartRenderer(ChartDefinition definition, ICanvasFactory canvasFactory)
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

            PolynomialRegressionOptions options = (PolynomialRegressionOptions)Definition.ChartOptions;

            StartVectorPlot();
            AssignMarkersToSeries();

            DoubleSeries xs = (DoubleSeries)Definition.XSeries[0];
            DoubleSeries ys = (DoubleSeries)Definition.YSeries[0];
            MathDbl.civ(options.nx - options.p, out double cit, options.gamma, out double _);
            double rdf = Convert.ToDouble(options.nx - 1 - (options.p - 1));
            double rms = options.rss / rdf;

            double Fitted(double x)
            {
                x = (x - options.Origin) / options.Unit;
                double y = 0;
                for (int jj = 1; jj <= options.p; jj++)
                    y += options.bd[jj] * Math.Pow(x, jj - 1);
                return y;
            }

            // Half the width of the confidence interval (mode 1) or of the prediction interval (mode 2)
            double HalfWidth(double x)
            {
                x = (x - options.Origin) / options.Unit;
                double[] px = new double[options.p + 1];
                for (int k = 1; k <= options.p; k++)
                    px[k] = Math.Pow(x, k - 1);
                double xcx = 0;
                for (int i = 1; i <= options.p; i++)
                {
                    double s = 0;
                    for (int k = 1; k <= options.p; k++)
                        s += options.xtxi[i, k] * px[k];
                    xcx += s * px[i];
                }
                return cit * Math.Sqrt(options.mode == 1 ? Math.Abs(rms * xcx) : Math.Abs(rms * (1.0 + xcx)));
            }

            List<(ColorDescriptor Colour, Func<double, double> Curve)> curves = new() { (GrGreen, Fitted) };
            if (options.mode > 0)
            {
                curves.Add((GrBlack, x => Fitted(x) - HalfWidth(x)));
                curves.Add((GrBlack, x => Fitted(x) + HalfWidth(x)));
            }
            TakeInAtBothEnds(xs, curves.Select(c => c.Curve).ToArray());

            AxisScales axisScales = LayoutChartAndDrawAxes(options.Title,
                new AxisDefinition(options.XAxisTitle, AxisMode.Scale, Definition.ScaleParameters.X.ScaleType),
                new AxisDefinition(options.YAxisTitle, AxisMode.Scale, Definition.ScaleParameters.Y.ScaleType),
                ChartPreferences.DefaultBoxAxes, false);

            // plot points
            double[] xdat = xs.Data;
            double[] ydat = ys.Data;
            PointF[] xys = new PointF[xs.Data.Length];
            for (int r = 0; r < xs.Data.Length; r++)
            {
                if (xdat[r] != Constant.MISSING && ydat[r] != Constant.MISSING)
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

            //  Fine enough for the curve and its bands to look curved: two steps a tic (16 segments in the help's example) was visibly angular.
            //  Not much finer than this, though: low-resolution displays round line ends to pixels, which shows as a wobble when the segments are only a few pixels long.
            const int STEPS = 64;
            foreach ((ColorDescriptor colour, Func<double, double> curve) in curves)
            {
                double oldx = Constant.MISSING;
                double oldy = Constant.MISSING;
                foreach (double calcx in PlacesAlong(axisScales.X.MinimumScaleValue, axisScales.X.MaximumScaleValue, STEPS))
                {
                    double calcy = curve(calcx);
                    MaybeDrawLineInChartCoordinates(axisScales, colour, calcx, calcy, oldx, oldy);
                    oldx = calcx;
                    oldy = calcy;
                }
            }
            EndVectorPlot();
            return new ParameterBag();
        }
    }
}

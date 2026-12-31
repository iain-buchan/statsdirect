using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StatsDirect.Charting.Renderer
{
    class RocChartRenderer : AbstractChartRenderer, IChartRenderer
    {
        public RocChartRenderer(ChartDefinition cd, ICanvasFactory canvasFactory)
            : base(cd, canvasFactory)
        {
        }

        ScaleParameters IChartRenderer.GetScaleParameters()
        {
            return new ScaleParameters
            {
                X =
                {
                    AllowedScaleTypes = new[] { ScaleType.Linear },
                    Max = 1,
                    Min = 0
                },
                Y =
                {
                    AllowedScaleTypes = new[] { ScaleType.Linear },
                    Max = 1,
                    Min = 0
                }
            };
        }

        ///  <summary>
        ///  Plot a ROC chart.
        ///  </summary>
        /// <param name="host"></param>
        ParameterBag IChartRenderer.Plot(ITemplateHost host, bool isForReturnedParametersOnly)
        {
            ROCOptions rOptions = (ROCOptions)Definition.ChartOptions;
            double gamma = rOptions.GAMMA;
            if (gamma <= 0)
                return null;
            MathDbl.civ(0, out double cit, gamma, out double p0);

            //  Assume data passed as series - X is positive, Y is negative.

            IList<ROCSeriesRecord> seriesRecords = MakeAndMaybeAmendSeriesRecords(host, Definition, isForReturnedParametersOnly);

            AssignMarkersToSeries(rOptions);
            Legend legend = new();
            for (int cs = 0; cs < Definition.XSeries.Count; cs++)
                legend.LegendEntries.Add(new LegendEntry { Label = rOptions.SeriesTitles[cs], MarkerType = ((DoubleSeries)Definition.YSeries[cs]).MarkerType });

            StartVectorPlot(rOptions, legend);

            DataMinX = 0;
            DataMaxX = 1;
            DataMinY = 0;
            DataMaxY = 1;

            // Draw the scale
            LayoutChartAndDrawAxes(rOptions.Title,
                new AxisDefinition("1-Specificity", AxisMode.Scale, ScaleType.Linear),
                new AxisDefinition("Sensitivity", AxisMode.Scale, ScaleType.Linear),
                true, false,
                legend, ChartAreaShape.Square);

            // null effect diagonal
            PenDescriptor tenPenDiagonal = new(ChartPreferences.MarkerTypes[10].LineColor, rOptions.AxisLineThickness);
            DrawLineInCanvasCoordinates(tenPenDiagonal, XAxisCanvas, YAxisCanvas, XAxisCanvas + XExtCanvas, YAxisCanvas + YExtCanvas);

            // get the offsets for the markers
            OffX = XAxisCanvas;
            OffY = YAxisCanvas;

            ParameterBag results = new();
            // Keep the calculator's final choices with the run, separately for each series.
            // The chart dialog's defaults alone cannot replay a manually moved cutoff.
            results.AddInput("rocCutoffs", seriesRecords.Select(record =>
            {
                ParameterBag selected = new();
                selected.AddInput("comparison", (int)record.comparison);
                selected.AddInput("weight", record.weight);
                selected.AddInput("cutoff", record.cutoff);
                selected.AddInput("a", record.a); selected.AddInput("b", record.b);
                selected.AddInput("c", record.c); selected.AddInput("d", record.d);
                return selected;
            }).ToList());
            IList<ParameterBag> allResults = new List<ParameterBag>();
            results.AddOutput("*datasets", allResults);
            for (int cs = 0; cs < Definition.XSeries.Count; cs++)
            {
                ROCSeriesRecord seriesRecord = seriesRecords[cs];
                DoubleSeries xs = (DoubleSeries)Definition.XSeries[cs];
                DoubleSeries ys = (DoubleSeries)Definition.YSeries[cs];

                // make first mark
                double cutoff = seriesRecord.cutoff;
                int a = seriesRecord.pdata.Count(value => seriesRecord.comparisonFunction(value, cutoff));
                int c = seriesRecord.pdata.Length - a;
                int b = seriesRecord.adata.Count(value => seriesRecord.comparisonFunction(value, cutoff));
                int d = seriesRecord.adata.Length - b;
                double sens = a / (double)(a + c);
                double mspec = 1.0 - d / (double)(b + d);
                double x1 = OffX + mspec * XExtCanvas;
                double y1 = OffY + sens * YExtCanvas;

                int stps = seriesRecord.tdata.Length;
                double[] rx = new double[stps];
                double[] ry = new double[stps];

                Func<double, int> present = Counter(seriesRecord.pdata, seriesRecord.comparison), absent = Counter(seriesRecord.adata, seriesRecord.comparison);
                for (int r = 0; r < stps; r++)
                {
                    cutoff = seriesRecord.tdata[r];
                    a = present(cutoff);
                    c = seriesRecord.pdata.Length - a;
                    b = absent(cutoff);
                    d = seriesRecord.adata.Length - b;
                    sens = a / (double)(a + c);
                    ry[r] = sens;
                    mspec = 1.0 - d / (double)(b + d);
                    rx[r] = mspec;
                }

                // Draw markers
                for (int r = 0; r < stps; r++)
                {
                    double x2 = OffX + rx[r] * XExtCanvas;
                    double y2 = OffY + ry[r] * YExtCanvas;
                    DrawMarkerInCanvasCoordinates(x2, y2, ys.MarkerType.MarkerSize, (DoubleSeries)Definition.YSeries[cs]);
                }

                // Draw lines between markers
                double lastX2 = x1;
                double lastY2 = y1;
                PenDescriptor linePen = GetLinePen(xs.MarkerType, false);
                for (int r = 0; r < stps; r++)
                {
                    double x2 = OffX + rx[r] * XExtCanvas;
                    double y2 = OffY + ry[r] * YExtCanvas;
                    if (r > 0 && (x2 != lastX2 || y2 != lastY2))
                        DrawLineInCanvasCoordinates(linePen, lastX2, lastY2, x2, y2);
                    lastX2 = x2;
                    lastY2 = y2;
                }

                bool lowerIsPositive = seriesRecord.comparison == Comparison.LessThan || seriesRecord.comparison == Comparison.LessEqual;
                // Sensitivity and specificity already use the selected comparison.
                if (rOptions.ShowOptimumCutOff)
                {
                    DrawMarkerInChartCoordinates(1.0 - seriesRecord.spec, seriesRecord.sens,
                        rOptions.MarkerTypes[Definition.XSeries.Count + cs].MarkerSize, rOptions.MarkerTypes[Definition.XSeries.Count + cs]);
                }
                // The integrator expects decreasing false-positive and true-positive rates.
                // Ascending cutoffs give the opposite order when lower values are positive.
                if (lowerIsPositive) { Array.Reverse(rx); Array.Reverse(ry); }
                seriesRecord.auc = MathDbl.trapezoid_xy_roc(rx, ry, 0, stps);

                if (rOptions.ShowOptimumCutOff)
                {
                    ParameterBag thisResults = new();
                    allResults.Add(thisResults);
                    // Wilcoxon estimate for AUC
                    // Hanley JA, mcNeil BJ, Radiology 143:29-36
                    // Note that mwx and mwr are 1-based
                    double[] mwx = new double[seriesRecord.pdata.Length + seriesRecord.adata.Length + 1];
                    Array.Copy(seriesRecord.pdata, 0, mwx, 1, seriesRecord.pdata.Length);
                    Array.Copy(seriesRecord.adata, 0, mwx, 1 + seriesRecord.pdata.Length, seriesRecord.adata.Length);
                    NonParametric.MannWhitneyUTest(mwx, mwx.Length - 1, seriesRecord.pdata.Length, seriesRecord.adata.Length, out double[] _, out double u, out double _, out double _, out double _, out bool fault);
                    double theta;
                    double ll;
                    double ul;
                    double sew = Constant.MISSING;
                    if (fault)
                    {
                        theta = Constant.MISSING;
                        ll = Constant.MISSING;
                        ul = Constant.MISSING;
                    }
                    else
                    {
                        theta = u / ((double)seriesRecord.pdata.Length * seriesRecord.adata.Length);
                        // DeLong's placements are written for higher-positive values. Their
                        // variance is unchanged when both placements and the mean are complemented.
                        sew = DeLongSE(seriesRecord.pdata, seriesRecord.adata, theta);
                        if (lowerIsPositive) theta = 1.0 - theta;
                        if (sew == Constant.MISSING)
                        {
                            ll = Constant.MISSING;
                            ul = Constant.MISSING;
                        }
                        else
                        {
                            ll = theta - cit * sew;
                            ul = theta + cit * sew;
                        }
                    }
                    // end of Wilcoxon estimate
                    thisResults.AddOutput("ti", rOptions.SeriesTitles[cs]);
                    thisResults.AddOutput("auc", seriesRecord.auc);
                    thisResults.AddOutput("theta", theta);
                    thisResults.AddOutput("se", sew);
                    thisResults.AddOutput("pc", 100.0 * (1.0 - p0));
                    if (ll != Constant.MISSING && ll < 0.0)
                        ll = 0.0;
                    thisResults.AddOutput("ll", ll);
                    if (ul > 1.0)
                        ul = 1.0;
                    thisResults.AddOutput("ul", ul);
                    thisResults.AddOutput("cut", seriesRecord.cutoff);
                    thisResults.AddOutput("a", seriesRecord.a);
                    thisResults.AddOutput("b", seriesRecord.b);
                    thisResults.AddOutput("c", seriesRecord.c);
                    thisResults.AddOutput("d", seriesRecord.d);
                    // sensitivity CI
                    MathDbl.binci(seriesRecord.a, seriesRecord.a + seriesRecord.c, out ll, out ul, gamma, out string warn);
                    thisResults.AddOutput("senspc", 100.0 * (1.0 - p0));
                    thisResults.AddOutput("sens", seriesRecord.sens);
                    thisResults.AddOutput("sensll", ll);
                    thisResults.AddOutput("sensul", ul);
                    thisResults.AddOutput("senswarn", warn);
                    // specificity CI
                    MathDbl.binci(seriesRecord.d, seriesRecord.d + seriesRecord.b, out ll, out ul, gamma, out warn);
                    thisResults.AddOutput("specpc", 100.0 * (1.0 - p0));
                    thisResults.AddOutput("spec", seriesRecord.spec);
                    thisResults.AddOutput("specll", ll);
                    thisResults.AddOutput("specul", ul);
                    thisResults.AddOutput("specwarn", warn);

                    //  BEWARE from this point on: a, b, c, d are integer, but divisions need to deal with floating-point.
                    // prevalence
                    double n = seriesRecord.a + seriesRecord.b + seriesRecord.c + seriesRecord.d;
                    double prevel = (seriesRecord.a + seriesRecord.c) / n;

                    // ppv
                    double ptld;
                    double temp1; double temp2;
                    if (seriesRecord.a + seriesRecord.b > 0)
                    {
                        ptld = seriesRecord.a / Convert.ToDouble(seriesRecord.a + seriesRecord.b);
                        temp1 = ptld * 100.0;
                        temp2 = 100.0 * (ptld - prevel);
                    }
                    else
                    {
                        ptld = Constant.MISSING;
                        temp1 = Constant.MISSING;
                        temp2 = Constant.MISSING;
                    }
                    thisResults.AddOutput("likely", ptld);
                    // Clopper-Pearson CI
                    double pil = Constant.MISSING, piu = Constant.MISSING;
                    warn = string.Empty;
                    if (seriesRecord.a + seriesRecord.b > 0)
                        MathDbl.binci(seriesRecord.a, seriesRecord.a + seriesRecord.b, out pil, out piu, gamma, out warn);
                    thisResults.AddOutput("likely_from", pil);
                    thisResults.AddOutput("likely_to", piu);
                    thisResults.AddOutput("likely_warn", warn);
                    // as percentage
                    thisResults.AddOutput("likely_pc", temp1);
                    thisResults.AddOutput("likely_from_pc", pil != Constant.MISSING ? 100.0 * pil : Constant.MISSING);
                    thisResults.AddOutput("likely_to_pc", piu != Constant.MISSING ? 100.0 * piu : Constant.MISSING);
                    // change
                    thisResults.AddOutput("likely_change", temp2);

                    // npv
                    double ptlng;
                    if (seriesRecord.d + seriesRecord.c > 0)
                    {
                        ptlng = seriesRecord.d / (double)(seriesRecord.d + seriesRecord.c);
                        temp1 = ptlng * 100.0;
                        temp2 = 100.0 * (ptlng - (seriesRecord.b + seriesRecord.d) / n);
                    }
                    else
                    {
                        ptlng = Constant.MISSING;
                        temp1 = Constant.MISSING;
                        temp2 = Constant.MISSING;
                    }
                    thisResults.AddOutput("likely_negative", ptlng);
                    // Clopper-Pearson CI
                    pil = piu = Constant.MISSING;
                    warn = string.Empty;
                    if (seriesRecord.d + seriesRecord.c > 0)
                        MathDbl.binci(seriesRecord.d, seriesRecord.d + seriesRecord.c, out pil, out piu, gamma, out warn);
                    thisResults.AddOutput("likely_negative_from", pil);
                    thisResults.AddOutput("likely_negative_to", piu);
                    thisResults.AddOutput("likely_negative_warn", warn);
                    // as percentage
                    thisResults.AddOutput("likely_negative_pc", temp1);
                    thisResults.AddOutput("likely_negative_from_pc", pil != Constant.MISSING ? 100.0 * pil : Constant.MISSING);
                    thisResults.AddOutput("likely_negative_to_pc", piu != Constant.MISSING ? 100.0 * piu : Constant.MISSING);
                    // change
                    thisResults.AddOutput("likely_negative_change", temp2);

                    // p[dx] despite -ve test
                    double ptlnd;
                    if (seriesRecord.d + seriesRecord.c > 0)
                    {
                        ptlnd = 1.0 - seriesRecord.d / (double)(seriesRecord.d + seriesRecord.c);
                        temp1 = ptlnd * 100.0;
                        temp2 = 100.0 * (ptlnd - prevel);
                    }
                    else
                    {
                        ptlnd = Constant.MISSING;
                        temp1 = Constant.MISSING;
                        temp2 = Constant.MISSING;
                    }
                    thisResults.AddOutput("likely_despite", ptlnd);
                    // The complementary interval reverses the limits of the negative predictive value.
                    // If there were no negative tests then neither interval exists.
                    double from = piu == Constant.MISSING ? Constant.MISSING : 1.0 - piu;
                    double to = pil == Constant.MISSING ? Constant.MISSING : 1.0 - pil;
                    thisResults.AddOutput("likely_despite_from", from);
                    thisResults.AddOutput("likely_despite_to", to);
                    thisResults.AddOutput("likely_despite_warn", warn);
                    thisResults.AddOutput("likely_despite_pc", temp1);
                    thisResults.AddOutput("likely_despite_from_pc", from == Constant.MISSING ? Constant.MISSING : 100.0 * from);
                    thisResults.AddOutput("likely_despite_to_pc", to == Constant.MISSING ? Constant.MISSING : 100.0 * to);
                    // change
                    thisResults.AddOutput("likely_despite_change", temp2);
                }
            }
            DrawLegend(legend);
            EndVectorPlot();
            return results;
        }

        private static ROCSeriesRecord SnapshotSeries(ROCSeriesRecord record)
        {
            ROCSeriesRecord snapshot = record.Clone();
            snapshot.pdata = (double[])record.pdata.Clone();
            snapshot.adata = (double[])record.adata.Clone();
            snapshot.tdata = (double[])record.tdata.Clone();
            return snapshot;
        }

        private static IList<ROCSeriesRecord> MakeAndMaybeAmendSeriesRecords(ITemplateHost host, ChartDefinition definition, bool newResultsPass)
        {
            ROCOptions rOptions = (ROCOptions)definition.ChartOptions;
            double gamma = rOptions.GAMMA;
            if (gamma <= 0)
                return null;

            // A report can render the chart repeatedly. Reuse the final calculator
            // choices for that result; changing data or statistical options invalidates them.
            double weight = rOptions.Weight <= 0 ? 1 : rOptions.Weight;
            bool reusable = !newResultsPass && rOptions.FinalSeriesRecords?.Count == definition.XSeries.Count
                && rOptions.FinalSeriesShowOptimum == rOptions.ShowOptimumCutOff
                && rOptions.FinalSeriesShowCalculator == rOptions.ShowCutOffCalculator;
            if (reusable)
                for (int cs = 0; cs < definition.XSeries.Count; cs++)
                {
                    ROCSeriesRecord record = rOptions.FinalSeriesRecords[cs];
                    if (record.comparison != rOptions.Comparison || record.weight != weight
                        || !record.pdata.SequenceEqual(((DoubleSeries)definition.XSeries[cs]).Data)
                        || !record.adata.SequenceEqual(((DoubleSeries)definition.YSeries[cs]).Data))
                    { reusable = false; break; }
                }
            if (reusable) return rOptions.FinalSeriesRecords.Select(SnapshotSeries).ToList();

            IList<ROCSeriesRecord> seriesRecords = MakeSeriesRecords(definition);

            if (rOptions.ShowOptimumCutOff)
            {
                for (int cs = 0; cs < seriesRecords.Count; cs++)
                {
                    ROCSeriesRecord seriesRecord = seriesRecords[cs];
                    if (rOptions.ShowCutOffCalculator)
                    {
                        string title = "ROC plot for " + rOptions.SeriesTitles[cs];
                        seriesRecord = ShowCutoff(host, seriesRecord, title);
                    }
                    seriesRecords[cs] = seriesRecord;
                }
            }
            rOptions.FinalSeriesRecords = seriesRecords.Select(SnapshotSeries).ToList();
            rOptions.FinalSeriesShowOptimum = rOptions.ShowOptimumCutOff;
            rOptions.FinalSeriesShowCalculator = rOptions.ShowCutOffCalculator;
            return seriesRecords;
        }

        private static IList<ROCSeriesRecord> MakeSeriesRecords(ChartDefinition definition)
        {
            ROCOptions rOptions = (ROCOptions)definition.ChartOptions;
            double gamma = rOptions.GAMMA;
            if (gamma <= 0)
                return null;

            //  Assume data passed as series - X is positive, Y is negative.

            Func<double, double, bool> comparisonFunction = ToComparisonFunction(rOptions.Comparison);
            ROCSeriesRecord[] seriesRecords = new ROCSeriesRecord[definition.XSeries.Count];
            for (int c = 0; c < definition.XSeries.Count; c++)
            {
                DoubleSeries xs = (DoubleSeries)definition.XSeries[c];
                DoubleSeries ys = (DoubleSeries)definition.YSeries[c];
                double[] tdata = new double[xs.Points + ys.Points];
                Array.Copy(xs.Data, tdata, xs.Points);
                Array.Copy(ys.Data, 0, tdata, xs.Points, ys.Points);
                Array.Sort(tdata);
                seriesRecords[c] = new ROCSeriesRecord()
                {
                    comparison = rOptions.Comparison,
                    comparisonFunction = comparisonFunction,
                    pdata = xs.Data,
                    adata = ys.Data,
                    pmn = xs.Sum / xs.Points,
                    amn = ys.Sum / ys.Points,
                    min = Math.Min(xs.Min, ys.Min),
                    max = Math.Max(xs.Max, ys.Max),
                    // a sorted list of the different values, each of which is a cut point
                    tdata = tdata.Distinct().ToArray()
                };
            }

            for (int cs = 0; cs < definition.XSeries.Count; cs++)
            {
                ROCSeriesRecord seriesRecord = seriesRecords[cs];
                double weight = rOptions.Weight;
                if (weight <= 0)
                    weight = 1.0;
                seriesRecord.weight = weight;

                if (rOptions.ShowOptimumCutOff)
                {
                    // work out cutoff for max(weight*sens+spec)
                    double maxss = 0.0;
                    Func<double, int> present = Counter(seriesRecord.pdata, seriesRecord.comparison), absent = Counter(seriesRecord.adata, seriesRecord.comparison);
                    for (int r = 0; r < seriesRecord.tdata.Length; r++)
                    {
                        double cutoff = seriesRecord.tdata[r];
                        int a = present(cutoff);
                        int c = seriesRecord.pdata.Length - a;
                        int b = absent(cutoff);
                        int d = seriesRecord.adata.Length - b;
                        double sens = a / (double)(a + c);
                        double spec = d / (double)(b + d);
                        if (weight * sens + spec > maxss + 1e-12)   // the first of equal ones, whatever rounding makes of the sums
                        {
                            maxss = weight * sens + spec;
                            seriesRecord.cutoff = cutoff;
                            seriesRecord.a = a;
                            seriesRecord.b = b;
                            seriesRecord.c = c;
                            seriesRecord.d = d;
                            seriesRecord.sens = sens;
                            seriesRecord.spec = spec;
                        }
                    }
                }
            }
            return seriesRecords;
        }

        // How many of these values are positive at a cutoff. They are sorted once and searched for each cutoff, however many of both there are.
        private static Func<double, int> Counter(double[] values, Comparison comparison)
        {
            double[] sorted = (double[])values.Clone();
            Array.Sort(sorted);
            return comparison switch
            {
                Comparison.LessThan => cutoff => CountBelow(sorted, cutoff, false),
                Comparison.LessEqual => cutoff => CountBelow(sorted, cutoff, true),
                Comparison.GreaterThan => cutoff => sorted.Length - CountBelow(sorted, cutoff, true),
                _ => cutoff => sorted.Length - CountBelow(sorted, cutoff, false)
            };
        }

        private static Func<double, double, bool> ToComparisonFunction(Comparison comparisonValue)
        {
            // TODO: Is there a way of using Double's native operator< etc. to prevent the intermediate functions?
            switch (comparisonValue)
            {
                case Comparison.LessThan:
                    return (value, threshold) => value < threshold;
                case Comparison.LessEqual:
                    return (value, threshold) => value <= threshold;
                case Comparison.GreaterThan:
                    return (value, threshold) => value > threshold;
                default:
                    return (value, threshold) => value >= threshold;
            }
        }

        private static double DeLongSE(double[] x, double[] y, double auc)
        {
            if (x.Length < 2 || y.Length < 2) return Constant.MISSING;
            double[] v10 = Placements(x, y, true);
            double[] v01 = Placements(y, x, false);
            double s10 = 0.0;
            double s01 = 0.0;
            for (int i = 0; i < x.Length; i++)
                s10 += Math.Pow(v10[i] - auc, 2.0);
            s10 /= x.Length - 1;
            for (int j = 0; j < y.Length; j++)
                s01 += Math.Pow(v01[j] - auc, 2.0);
            s01 /= y.Length - 1;
            double var = s10 / x.Length + s01 / y.Length;
            return var < 0.0 
                ? Constant.MISSING 
                : Math.Sqrt(var);
        }

        /// <summary>
        /// DeLong's placements: for each value, the share of the other group that it is above (or below), where an equal value counts as a half. The other
        /// group is sorted once and searched, since comparing every pair of values takes more than a minute with 50,000 in each group.
        /// </summary>
        private static double[] Placements(double[] values, double[] others, bool above)
        {
            double[] sorted = (double[])others.Clone();
            Array.Sort(sorted);
            double[] placements = new double[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                int smaller = CountBelow(sorted, values[i], false), upTo = CountBelow(sorted, values[i], true);
                placements[i] = ((above ? smaller : sorted.Length - upTo) + 0.5 * (upTo - smaller)) / sorted.Length;
            }
            return placements;
        }

        // How many of the sorted values are smaller than this one, or equal to it as well.
        private static int CountBelow(double[] sorted, double value, bool orEqual)
        {
            int from = 0, to = sorted.Length;
            while (from < to)
            {
                int middle = from + (to - from) / 2;
                if (sorted[middle] < value || (orEqual && sorted[middle] == value))
                    from = middle + 1;
                else
                    to = middle;
            }
            return from;
        }

        ///  <summary>
        ///  Cause the host to amend the thisData record in-place with any revisions to the cutoff data.
        ///  </summary>
        private static ROCSeriesRecord ShowCutoff(ITemplateHost host, ROCSeriesRecord seriesRecord, string title)
        {
            ROCCutoff payload = new() { SeriesRecord = seriesRecord, Title = title };
            host.Amend(payload, null);
            return payload.SeriesRecord;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using StatsDirect.Charting;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.Utilities;

namespace StatsDirect.Builtins
{
    /// <summary>
    /// The least and the greatest x and y of a plot.
    /// </summary>
    [Serializable]
    public class MinMax
    {
        public double MinX;
        public double MaxX;
        public double MinY;
        public double MaxY;
    }

    /// <summary>
    /// The data of a grouped regression, and what has been worked out from them, as they are passed from one report to the next.
    /// </summary>
    /// <remarks>
    /// There are k groups.  Group g has nxi[g] levels of x, which are xt[g, level]; at each level there are ny[g, level] values of y, which are
    /// y[g, level, replicate].  a and b are the intercept and slope of the line of each group, xmean and ymean its means, and rssx the reciprocal of
    /// its sum of squares of x about its mean.  Everything is counted from 1.
    /// </remarks>
    [Serializable]
    public class GroupedCovarianceData
    {
        public double[] a;
        public double[] b;
        public string[] bnam;
        public ColumnData[] cx;
        public double GAMMA;
        public int k;
        public int maxr;
        public int maxreps;
        public MinMax minMax;
        public int[] nxi;
        public int[,] ny;
        public double[] rssx;
        public string xlab;
        public double[] xmean;
        public double[,] xt;
        public double[, ,] y;
        public double[] ymean;

        /// <summary>Takes the rounding of the worksheet's arithmetic out of the readings (Rounding.SettleReadings).</summary>
        public void SettleReadings()
        {
            List<(int g, int j, int r)> level = new(), reading = new();
            for (int g = 1; g <= k; g++)
                for (int j = 1; j <= nxi[g]; j++)
                {
                    level.Add((g, j, 0));
                    for (int r = 1; r <= ny[g, j]; r++)
                        reading.Add((g, j, r));
                }
            double[] x = level.Select(at => xt[at.g, at.j]).ToArray(), values = reading.Select(at => y[at.g, at.j, at.r]).ToArray();
            Rounding.SettleReadings(new[] { x, values }, Enumerable.Empty<double[]>());
            for (int g = 1; g <= k; g++)
                cx[g].Sum = 0.0;
            for (int i = 0; i < x.Length; i++)
                cx[level[i].g].Sum += xt[level[i].g, level[i].j] = x[i];
            for (int i = 0; i < values.Length; i++)
                y[reading[i].g, reading[i].j, reading[i].r] = values[i];
            if (minMax != null && x.Length > 0 && values.Length > 0)
                (minMax.MinX, minMax.MaxX, minMax.MinY, minMax.MaxY) = (x.Min(), x.Max(), values.Min(), values.Max());
        }
    }

    public static class RegressRpt
    {
        /// <summary>
        /// The regression of y on x when there are several y at each x, with a test of whether the relation is a straight line.
        /// </summary>
        /// <remarks>
        /// The sum of squares of y about its mean is split three ways: the regression on x, with 1 degree of freedom; the deviations of the means at
        /// each x from the line, with two fewer degrees of freedom than there are levels of x; and the residual, which is the variation of the y about
        /// the mean at their own x.  The regression, and the deviations from the line, are each tested against the residual mean square.
        /// </remarks>
        public static StepOutput RptGroupedLinearity(ParameterBag parameters)
        {
            DataFrame predictorFrame = parameters["predictor"].AsDataFrame;
            int nx = predictorFrame.Variables[0].Length;
            double[] x = ((DoubleVariable) predictorFrame.Variables[0]).Data; //  0-based

            DataFrame outcomesFrame = parameters["outcomes"].AsDataFrame;

            // Pool all replicates at the same numerical x, including a repeated column.
            // The number of distinct populated levels determines the lack-of-fit degrees of freedom.
            var levels = Enumerable.Range(0, nx).GroupBy(j => x[j])
                .Select(g => (X: g.Key, Y: g.SelectMany(j =>
                {
                    var v = (DoubleVariable)outcomesFrame.Variables[j];
                    return v.Data.Take(v.Length);
                }).ToArray())).Where(g => g.Y.Length > 0).ToArray();
            nx = levels.Length;
            if (nx < 2)
                throw new TemplateOperationCancelledException("There must be at least two levels of x.", "Linearity with replicates of Y");
            int n = levels.Sum(g => g.Y.Length);
            if (n <= nx)
                throw new TemplateOperationCancelledException("There must be replicates: at least one level of x needs two or more values of y.", "Linearity with replicates of Y");

            // Removing origins before taking means avoids cancellation under a change of units.
            // Scale x by a power of two so even very small or very large spacings can be squared.
            int exponent = Math.ILogB(levels.Max(g => Math.Abs(g.X)));
            double x0 = Math.ScaleB(levels[0].X, -exponent), y0 = levels[0].Y[0];
            double[] dx = new double[nx], dy = new double[nx];
            double mx = 0, my = 0, rsdssq = 0;
            for (int j = 0; j < nx; j++)
            {
                double[] ys = levels[j].Y;
                dx[j] = Math.ScaleB(levels[j].X, -exponent) - x0;
                double m = ys.Average(y => y - ys[0]);
                dy[j] = (ys[0] - y0) + m;
                mx += ys.Length * dx[j];
                my += ys.Length * dy[j];
                foreach (double y in ys)
                {
                    double e = (y - ys[0]) - m;
                    rsdssq += e * e;
                }
            }
            mx /= n;
            my /= n;
            double xx = 0, xy = 0, totssq = rsdssq;
            for (int j = 0; j < nx; j++)
            {
                int count = levels[j].Y.Length;
                dx[j] -= mx;
                dy[j] -= my;
                xx += count * dx[j] * dx[j];
                xy += count * dx[j] * dy[j];
                totssq += count * dy[j] * dy[j];
            }
            double slope = xy / xx, regssq = slope * xy, devssq = 0;
            if (nx > 2)
                for (int j = 0; j < nx; j++)
                {
                    double e = dy[j] - slope * dx[j];
                    devssq += levels[j].Y.Length * e * e;
                }
            double mse = rsdssq / (n - nx);
            if (!double.IsFinite(totssq) || !double.IsFinite(regssq) || !double.IsFinite(devssq) ||
                (mse == 0 && levels.Any(g => g.Y.Any(y => y != g.Y[0]))))
                throw new TemplateOperationCancelledException("Rescale the outcome before calculating sums of squares.", "Linearity with replicates of Y");
            bool testable = mse > 0;
            double regF = testable ? regssq / mse : Constant.MISSING;
            double devF = testable && nx > 2 ? devssq / (nx - 2) / mse : Constant.MISSING;
            double regP = testable ? PDF.fvalp(regF, 1.0, n - nx) : Constant.MISSING;
            double devP = testable && nx > 2 ? PDF.fvalp(devF, nx - 2, n - nx) : Constant.MISSING;
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("reg_ssq", regssq);
            outputParameters.AddOutput("reg_df", "1");
            outputParameters.AddOutput("reg_msq", regssq);
            outputParameters.AddOutput("reg_vr", regF);
            outputParameters.AddOutput("reg_p", regP);
            outputParameters.AddOutput("dev_ssq", devssq);
            outputParameters.AddOutput("dev_df", nx - 2);
            outputParameters.AddOutput("dev_msq", nx > 2 ? devssq / (nx - 2) : Constant.MISSING);
            outputParameters.AddOutput("dev_vr", devF);
            outputParameters.AddOutput("dev_p", devP);
            outputParameters.AddOutput("res_ssq", rsdssq);
            outputParameters.AddOutput("res_df", n - nx);
            outputParameters.AddOutput("res_msq", mse);
            outputParameters.AddOutput("tot_ssq", totssq);
            outputParameters.AddOutput("tot_df", n - 1);
            string reg = regP > 0.05 ? "NOT " : string.Empty;
            string lin = devP <= 0.05 ? "NOT " : string.Empty;
            outputParameters.AddOutput("reg", reg);
            outputParameters.AddOutput("lin", lin);
            ParameterBag verdict = new();
            verdict.AddOutput("reg", reg);
            verdict.AddOutput("lin", lin);
            outputParameters.AddOutput("*tested", testable && nx > 2 ? new List<ParameterBag> { verdict } : new List<ParameterBag>());
            outputParameters.AddOutput("*untested", testable && nx == 2 ? new List<ParameterBag> { verdict } : new List<ParameterBag>());
            outputParameters.AddOutput("*noerror", !testable ? new List<ParameterBag> { verdict } : new List<ParameterBag>());
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The mean of x over every observation of every group, which is offered as the x at which the corrected means of y are to be compared.
        /// </summary>
        public static StepOutput RptGroupedCovariancePreprocess(ParameterBag parameters)
        {
            double grandn = 0; double grandx = 0;

            GroupedCovarianceData groupedCovarianceData = (GroupedCovarianceData)parameters["gcd"].AsObject;
            int k = groupedCovarianceData.k;
            int[] nxi = groupedCovarianceData.nxi;
            int[,] ny = groupedCovarianceData.ny;
            double[,] xt = groupedCovarianceData.xt;

            for (int g = 1; g <= k; g++)
            {
                double sx = 0.0;
                double tny = 0.0;
                for (int j = 1; j <= nxi[g]; j++)
                {
                    tny += ny[g, j];
                    sx += ny[g, j] * xt[g, j];
                }
                grandn += tny;
                grandx += sx;
            }
            // mean xmean as basline mean x for later corrected y means
            double mx0 = grandx / grandn;
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("mx0", mx0);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Regression in several groups: a line for each, the comparison of their slopes, and the analysis of covariance.
        /// </summary>
        /// <remarks>
        /// For each group the line y = a + b x is fitted by least squares.  The residual about the separate lines has two degrees of freedom fewer
        /// for each group than there are observations.  Against it are tested the slope that is common to the groups, and the differences between
        /// the slopes, which is the test of whether the lines are parallel; the slopes are also compared two at a time.
        /// The analysis of covariance then takes the lines to be parallel, with the slope bs that is found within groups.  The mean of y of each group
        /// is corrected to a common x, mx0: ymean + bs (mx0 - xmean).  The corrected means are tested for equality, and the vertical distances between
        /// the lines are given two at a time, with their confidence intervals.
        /// </remarks>
        public static StepOutput RptGroupedCovariance(ParameterBag parameters)
        {
            double grandn = 0, grandsqx = 0, grandsqy = 0;
            double tsy = 0; double tsx = 0; double grandcpr = 0;
            double residssq = 0; double t;
            double tn = 0;

            GroupedCovarianceData groupedCovarianceData = (GroupedCovarianceData)parameters["gcd"].AsObject;
            double[] a = groupedCovarianceData.a;
            double[] b = groupedCovarianceData.b;
            string[] bnam = groupedCovarianceData.bnam;
            ColumnData[] cx = groupedCovarianceData.cx;
            double gamma = groupedCovarianceData.GAMMA;
            int k = groupedCovarianceData.k;
            int maxReplicates = groupedCovarianceData.maxreps;
            int[] nxi = groupedCovarianceData.nxi;
            int[,] ny = groupedCovarianceData.ny;
            double[] rssx = groupedCovarianceData.rssx;
            string xlab = groupedCovarianceData.xlab;
            double[] xmean = new double[k + 1];
            double[,] xt = groupedCovarianceData.xt;
            double[, ,] y = groupedCovarianceData.y;
            double[] ymean = new double[k + 1];

            double mx0 = parameters["mx0-prompted"].AsDouble;
            double[] tnyg = new double[k + 1];   //  observations in each group: with Y replicates, every replicate counts

            bool hasYReplicates = maxReplicates > 1;

            //  By now:
            //  hasYReplicates is true if y replicates are being used, false otherwise (in which case a single predictor is being used and maxreps = 1)
            //  - y(k, maxr, maxreps) contains the outcome data for each predictor - the p'th predictor is in y(, , p)
            // Compute within-group sums from deviations. Offsets shared by the groups
            // keep contrasts between their means accurate without changing the chart data.
            double xOrigin = xt[1, 1], yOrigin = y[1, 1, 1];
            //  How far rounding can have moved the values, as they are: the differences from the origins have that rounding too
            double reachX = 0, reachY = 0;
            for (int g = 1; g <= k; g++)
                for (int j = 1; j <= nxi[g]; j++)
                    for (int r = 1; r <= ny[g, j]; r++)
                    {
                        reachX = Math.Max(reachX, Rounding.Reach(xt[g, j]));
                        reachY = Math.Max(reachY, Rounding.Reach(y[g, j, r]));
                    }
            double[] ssxg = new double[k + 1];
            double baseline = mx0 - xOrigin;
            for (int g = 1; g <= k; g++)
            {
                List<double> xs = new(), ys = new();   //  the observations of the group: with Y replicates, every replicate
                for (int j = 1; j <= nxi[g]; j++)
                    for (int r = 1; r <= ny[g, j]; r++)
                    {
                        xs.Add(xt[g, j] - xOrigin);
                        ys.Add(y[g, j, r] - yOrigin);
                    }
                int tny = xs.Count;
                if (tny < 2) throw new TemplateOperationCancelledException("Each group needs at least two complete observations.", "Grouped covariance");
                Rounding.Spread(xs, 0, tny, out xmean[g], out double ssx);
                Rounding.Spread(ys, 0, tny, out ymean[g], out double ssy);
                ssx = Rounding.SumOfSquares(ssx, tny, reachX);
                ssy = Rounding.SumOfSquares(ssy, tny, reachY);
                groupedCovarianceData.xmean[g] = xOrigin + xmean[g];
                groupedCovarianceData.ymean[g] = yOrigin + ymean[g];
                if (!(ssx > 0)) throw new TemplateOperationCancelledException("Each group needs at least two different predictor values.", "Grouped covariance");
                ssxg[g] = ssx;
                rssx[g] = 1.0 / ssx;
                double ssxy = 0;
                for (int i = 0; i < tny; i++)
                    ssxy += (xs[i] - xmean[g]) * (ys[i] - ymean[g]);
                //  a slope that is no more than rounding makes of a level line is 0
                if (Rounding.SumOfSquares(ssxy * ssxy / ssx, tny, reachY + reachX * Math.Sqrt(ssy / ssx)) == 0)
                    ssxy = 0;
                b[g] = ssxy / ssx;
                a[g] = yOrigin - b[g] * xOrigin + (ymean[g] - b[g] * xmean[g]);
                bnam[g] = g.ToString() + " (" + cx[g].Title + ")";
                grandn += tny;
                grandsqx += ssx;
                grandsqy += ssy;
                grandcpr += ssxy;
                //  about the line of the group: taken from the total it lost figures when the observations are close to the line
                for (int i = 0; i < tny; i++)
                {
                    double distance = ys[i] - ymean[g] - b[g] * (xs[i] - xmean[g]);
                    residssq += distance * distance;
                }
                tsx += xmean[g] * tny;
                tsy += ymean[g] * tny;
                tn += tny;
                tnyg[g] = tny;
            }
            // mean xmean as basline mean x for later corrected y means - now acquired between our preprocess and this operation
            // double mx0 = grandx / grandn;
            // mx0 = host.GetDouble("Enter basline mean for predictors (default is the overall mean of predictor values)", "Covariance Analysis", mx0, out bool cancelled);
            // if (cancelled)
            //     throw new TemplateOperationCancelledException();

            ParameterBag outputParameters = new();
            // The sum of squares for a slope common to the groups; that for the differences between the slopes of the groups, which is what the separate
            // slopes account for beyond the common one; and the residual mean square about the separate lines
            double reach = reachY + reachX * Math.Sqrt(grandsqy / grandsqx);
            residssq = Rounding.SumOfSquares(residssq, grandn, reach);
            double comssq = Rounding.SumOfSquares(grandcpr * grandcpr / grandsqx, grandn, reach);
            if (comssq == 0)
                grandcpr = 0;
            // The slope within groups: that of parallel lines
            double bs = grandcpr / grandsqx;
            double btwnssq = 0;
            for (int g = 1; g <= k; g++)
                btwnssq += ssxg[g] * (b[g] - bs) * (b[g] - bs);
            btwnssq = Rounding.SumOfSquares(btwnssq, grandn, reach);
            double residmsq = residssq / (grandn - 2 * k);
            double vr = comssq / (residssq / (grandn - 2 * k));
            double p = PDF.fvalp(vr, 1.0, grandn - 2 * k);
            string q = p <= 0.05 ? string.Empty : "NOT ";   //  not significant either if there is no slope and nothing to test it against
            outputParameters.AddOutput("com_ssq", comssq);
            outputParameters.AddOutput("com_df", "1");
            outputParameters.AddOutput("com_msq", comssq);
            outputParameters.AddOutput("com_vr", vr);
            outputParameters.AddOutput("com_p", p);
            vr = btwnssq / Convert.ToDouble(k - 1) / (residssq / (grandn - 2 * k));
            p = PDF.fvalp(vr, k - 1, grandn - 2 * k);
            string q2 = p <= 0.05 ? string.Empty : "NOT ";
            outputParameters.AddOutput("bet_ssq", btwnssq);
            outputParameters.AddOutput("bet_df", k - 1);
            outputParameters.AddOutput("bet_msq", btwnssq / (k - 1));
            outputParameters.AddOutput("bet_vr", vr);
            outputParameters.AddOutput("bet_p", p);
            outputParameters.AddOutput("res_ssq", residssq);
            outputParameters.AddOutput("res_df", grandn - 2 * k);
            outputParameters.AddOutput("res_msq", residmsq);
            outputParameters.AddOutput("grp_ssq", grandsqy);
            outputParameters.AddOutput("grp_df", grandn - k);
            outputParameters.AddOutput("com", q);
            outputParameters.AddOutput("diff", q2);
            int degf = Convert.ToInt32(grandn - 2 * k);
            MathDbl.civ(degf, out double cit, gamma, out double p0);
            IList<ParameterBag> slopeList = new List<ParameterBag>();
            outputParameters.AddOutput("*slope", slopeList);
            for (int g = 1; g < k; g++)
            {
                for (int j = g + 1; j <= k; j++)
                {
                    ParameterBag slopeParameters = new();
                    slopeList.Add(slopeParameters);
                    slopeParameters.AddOutput("lab1", bnam[g]);
                    slopeParameters.AddOutput("lab2", bnam[j]);
                    slopeParameters.AddOutput("res1", b[g]);
                    slopeParameters.AddOutput("res2", b[j]);
                    double difference = Rounding.OrZero(b[g] - b[j], reach * (Math.Sqrt(tnyg[g] * rssx[g]) + Math.Sqrt(tnyg[j] * rssx[j])));
                    double dif = Math.Abs(difference);
                    t = Math.Sqrt(residmsq * (rssx[g] + rssx[j])) * cit;
                    slopeParameters.AddOutput("pc", (1 - p0) * 100);
                    slopeParameters.AddOutput("dif", dif);
                    slopeParameters.AddOutput("from", dif - t);
                    slopeParameters.AddOutput("to", dif + t);
                    t = difference / Math.Sqrt(residmsq * (rssx[g] + rssx[j]));
                    slopeParameters.AddOutput("t", t);
                    p = PDF.tvalp(Math.Abs(t), grandn - 2 * k);
                    if (p > 1.0 - p)
                        p = 1.0 - p;
                    slopeParameters.AddOutput("p", p * 2.0);
                }
            }
            // The sums of squares and products between the groups (b), in all (t) and within the groups (w).  The corrected sums of squares are those
            // of y about a line: csst about one line for all the observations, and cssw about parallel lines through the means of the groups.  Their
            // difference, cssb, is the sum of squares between the corrected means: the distances of the means of the groups from the one line, whose
            // slope is bt, and what the slope of the parallel lines, bs, accounts for beyond it.
            double syyb = 0, sxxb = 0, sxyb = 0, betweenSize = 0;
            for (int g = 1; g <= k; g++)
            {
                double dx = xmean[g] - tsx / tn, dy = ymean[g] - tsy / tn;
                syyb += tnyg[g] * dy * dy;
                sxxb += tnyg[g] * dx * dx;
                double term = tnyg[g] * dx * dy;
                sxyb += term;
                betweenSize += Math.Abs(term);
            }
            syyb = Rounding.SumOfSquares(syyb, grandn, reachY);
            sxxb = Rounding.SumOfSquares(sxxb, grandn, reachX);
            sxyb = syyb == 0 || sxxb == 0 ? 0 : Rounding.OrZero(sxyb, Rounding.Reach(betweenSize));
            double sxyw = grandcpr, sxxw = grandsqx, syyw = grandsqy;
            double syyt = syyb + syyw, sxxt = sxxb + sxxw;
            double sxyt = Rounding.OrZero(sxyb + sxyw, Rounding.Reach(Math.Max(Math.Abs(sxyb), Math.Abs(sxyw))));
            double bt = sxyt / sxxt;
            double cssw = residssq + btwnssq;
            double cssb = sxxw * (bs - bt) * (bs - bt);
            for (int g = 1; g <= k; g++)
            {
                double distance = ymean[g] - tsy / tn - bt * (xmean[g] - tsx / tn);
                cssb += tnyg[g] * distance * distance;
            }
            cssb = Rounding.SumOfSquares(cssb, grandn, reachY + reachX * Math.Sqrt(syyt / sxxt));
            double csst = cssw + cssb;
            // Uncorrected
            outputParameters.AddOutput("uc_bet_yy", syyb);
            outputParameters.AddOutput("uc_bet_xy", sxyb);
            outputParameters.AddOutput("uc_bet_xx", sxxb);
            outputParameters.AddOutput("uc_bet_df", k - 1);
            outputParameters.AddOutput("uc_with_yy", syyw);
            outputParameters.AddOutput("uc_with_xy", sxyw);
            outputParameters.AddOutput("uc_with_xx", sxxw);
            outputParameters.AddOutput("uc_with_df", Convert.ToInt32(grandn) - k);
            outputParameters.AddOutput("uc_tot_yy", syyt);
            outputParameters.AddOutput("uc_tot_xy", sxyt);
            outputParameters.AddOutput("uc_tot_xx", sxxt);
            outputParameters.AddOutput("uc_tot_df", Convert.ToInt32(grandn) - 1);
            // Corrected
            //  The sums of squares and products are over every observation (with Y replicates, every replicate), so the degrees of
            //  freedom count the observations too; they had counted the x levels, which with replicates left the residual mean square
            //  about ten times too large and every test and standard error below it wrong
            double crWithDf = grandn - k - 1;
            vr = cssb / (k - 1) / (cssw / crWithDf);
            p = PDF.fvalp(vr, k - 1, crWithDf);
            outputParameters.AddOutput("cr_bet_ssq", cssb);
            outputParameters.AddOutput("cr_bet_df", k - 1);
            outputParameters.AddOutput("cr_bet_msq", cssb / (k - 1));
            outputParameters.AddOutput("cr_bet_vr", vr);
            outputParameters.AddOutput("cr_with_ssq", cssw);
            outputParameters.AddOutput("cr_with_df", crWithDf);
            outputParameters.AddOutput("cr_with_msq", cssw / crWithDf);
            outputParameters.AddOutput("cr_tot_ssq", csst);
            outputParameters.AddOutput("cr_tot_df", Convert.ToInt32(grandn) - 2);
            q = p <= 0.05 ? "NOT " : string.Empty;
            outputParameters.AddOutput("p", p);
            // The slope within groups, by which the mean of y of each group is corrected to the x that was chosen
            outputParameters.AddOutput("x_mean", mx0);
            IList<ParameterBag> cmyList = new List<ParameterBag>();
            outputParameters.AddOutput("*cmy", cmyList);
            for (int g = 1; g <= k; g++)
            {
                ParameterBag cmyParameters = new();
                cmyList.Add(cmyParameters);
                double cmy = yOrigin + (ymean[g] + bs * (baseline - xmean[g]));
                double secmy = Math.Sqrt(cssw / crWithDf * (1.0 / tnyg[g] + (baseline - xmean[g]) * (baseline - xmean[g]) / sxxw));
                cmyParameters.AddOutput("y", cmy);
                cmyParameters.AddOutput("res", secmy);
            }
            // Line separations
            outputParameters.AddOutput("slope", bs);
            cit = PDF.tfromp(p0 / 2, crWithDf);
            if (q2.Length == 0)
            {
                // Lines not parallel
                outputParameters.AddOutput("*notParallel", new List<ParameterBag> { new ParameterBag() });
            }
            else
            {
                outputParameters.AddOutput("*notParallel", null);
            }
            IList<ParameterBag> sepList = new List<ParameterBag>();
            outputParameters.AddOutput("*sep", sepList);
            for (int g = 1; g < k; g++)
            {
                for (int j = g + 1; j <= k; j++)
                {
                    t = Rounding.OrZero(ymean[g] - ymean[j] - bs * (xmean[g] - xmean[j]), reach * (2 + Math.Abs(xmean[g] - xmean[j]) * Math.Sqrt(grandn / sxxw)));
                    ParameterBag sepParameters = new();
                    sepList.Add(sepParameters);
                    sepParameters.AddOutput("lab1", bnam[g]);
                    sepParameters.AddOutput("lab2", bnam[j]);
                    sepParameters.AddOutput("sep", t);
                    double zz = cit * Math.Sqrt(cssw / crWithDf * (1.0 / tnyg[g] + 1.0 / tnyg[j] + (xmean[g] - xmean[j]) * (xmean[g] - xmean[j]) / sxxw));
                    sepParameters.AddOutput("pc", (1 - p0) * 100);
                    sepParameters.AddOutput("fromSep", t - zz);
                    sepParameters.AddOutput("toSep", t + zz);
                    t /= Math.Sqrt(cssw / crWithDf * (1.0 / tnyg[g] + 1.0 / tnyg[j] + (xmean[g] - xmean[j]) * (xmean[g] - xmean[j]) / sxxw));
                    sepParameters.AddOutput("t", t);
                    sepParameters.AddOutput("df", Convert.ToInt32(grandn) - k - 1);
                    p = PDF.tvalp(Math.Abs(t), crWithDf);
                    if (p > 1.0 - p)
                        p = 1.0 - p;
                    sepParameters.AddOutput("pSep", p * 2.0);
                }
            }
            string ylab = hasYReplicates ? "Y Replicates" : "Y";
            outputParameters.AddOutput("chart", ChartRendererFactory.PrepForLater(ChartType.Xyr, new XyrOptions(xt, y, k, nxi, ny, b, a, xlab, ylab, "Grouped Linear Regression", bnam, groupedCovarianceData.minMax)));

            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The report of a conditional logistic regression: the coefficients of the predictors, and their odds ratios, for cases and controls matched in strata.
        /// </summary>
        /// <remarks>
        /// Within a stratum of n people, m of them cases, the conditional likelihood is the probability that those m are the cases, given that there are
        /// m cases among the n: exp(sum of z'b over the cases) divided by the sum of the same quantity over every set of m of the n.  Nothing has to be
        /// estimated for the strata themselves.  The fit is made by clogit.  It is made twice: the first fit, with a single predictor that is 1 for
        /// everybody, gives the deviance of no effect at all, from which the likelihood ratio chi-square of the model is taken.
        /// A record is left out if its stratum, its case-control indicator or any of its predictors is missing.
        /// A predictor that has one value within each stratum, or that can be worked out from the predictors before it, has no coefficient of its own: it
        /// is left out of the fit, and the report says to drop it, as those of the other regressions do.
        /// </remarks>
        public static StepOutput RptConditionalLogisticRegression(ParameterBag parameters)
        {
            const string capti = "Conditional logistic regression";

            double GAMMA = parameters["gamma"].AsDouble;
            if (GAMMA <= 0)
                throw new TemplateOperationCancelledException();
            MathDbl.civ(0, out double cit, GAMMA, out double _);

            DataFrame stratumFrame = parameters["stratum"].AsDataFrame;
            ClassifierVariable stratumVariable = (ClassifierVariable) stratumFrame.Variables[0];
            int rows = stratumVariable.Length;
            int[] isi = new int[rows + 1];
            int[] ic = new int[rows + 1];
            int strata = stratumVariable.GroupCount;
            string[] stratlab = new string[strata + 1];
            // isi is the stratum of each record, numbered from 1, or 0 for a record that is to be left out
            for (int i = 1; i <= rows; i++)
                isi[i] = stratumVariable.Data[i - 1] == Constant.MISSING
                    ? 0
                    : Convert.ToInt32(stratumVariable.Data[i - 1]) + 1; //  Groups are numbered 0 to n-1 in SD3, were 1 to n in SD2. The +1 causes the array offsets to line up.
            for (int i = 1; i <= strata; i++)
                stratlab[i] = stratumVariable.Groups[i - 1].Label;

            DataFrame caseControlFrame = parameters["case-control"].AsDataFrame;
            DoubleVariable caseControlVariable = (DoubleVariable) caseControlFrame.Variables[0];
            for (int i = 1; i <= rows; i++)
            {
                //  Pre-validated to 0 or 1: user codes 1 = case, 0 = control; AS 196 codes 0 = case, 1 = control
                if (caseControlVariable.Data[i - 1] == Constant.MISSING)
                    isi[i] = 0;
                else if (caseControlVariable.Data[i - 1] == 0.0 || caseControlVariable.Data[i - 1] == 1.0)
                    ic[i] = 1 - Convert.ToInt32(caseControlVariable.Data[i - 1]);
                else
                    throw new TemplateOperationCancelledException("Case-control indicator must contain only 1 (case) or 0 (control).", capti);
            }

            DataFrame predictorsFrame = parameters["predictors"].AsDataFrame;
            // Store the predictor Data
            int cols = predictorsFrame.VariableCount;
            double[,] x = new double[cols + 1, rows + 1];
            ColumnData[] cd = new ColumnData[cols + 1];
            for (int c = 1; c <= cols; c++)
            {
                DoubleVariable v = (DoubleVariable) predictorsFrame.Variables[c - 1];
                cd[c] = new ColumnData { Title = v.Title };

                for (int r = 1; r <= rows; r++)
                    x[c, r] = v.Data[r - 1];
            }
            // check predictors for categorical data not yet dummied
            // transpose x into z
            double[,] z = new double[rows + 1, cols + 1];
            for (int c = 1; c <= cols; c++)
            {
                for (int r = 1; r <= rows; r++)
                {
                    z[r, c] = x[c, r];
                    if (z[r, c] == Constant.MISSING)
                        isi[r] = 0;
                }
            }

            double[] b = new double[cols + 1];
            double[] cov = new double[(int)Math.Floor((double)cols * (cols + 1) / 2) + 1];
            double[] sc = new double[cols + 1 ];
            double[] se = new double[cols + 1];
            int[] isz = new int[cols + 1];
            int[] NCA = new int[strata + 1 ];
            int[] nct = new int[strata + 1 ];

            bool show_counts = parameters["show-counts"].AsBoolean;
            // Most fits take fewer than 10 passes.  The likelihood of one with a coefficient that grows without limit converges after about 20.
            const int maxit = 50;

            // first with a single unity predictor to get LR chi-square baseline
            // This fit stops with fault 5, since a predictor that is the same for everybody carries no information, but not before the likelihood of no
            // effect has been worked out, which is all that is wanted of it
            double[,] z_dum = new double[rows + 1, 1 + 1];
            int[] isz_dum = new int[1 + 1 ];
            isz_dum[1] = 1;
            for (int i = 1; i <= rows; i++)
                z_dum[i, 1] = 1.0;

            clogit(rows, 1, strata, z_dum, rows, isz_dum, 1, ic, isi, out double devx, b, out _, se, sc, cov, NCA, nct, Constant.CONVERGENCE, maxit, out int iter, out int ifault);

            bool[] kept = EstimableWithinStrata(z, isi, ic, rows, cols, strata, out double[] scales);
            int used = kept.Count(k => k);
            for (int i = 1; i <= cols; i++)
                isz[i] = kept[i] ? 1 : 0;
            double dev = devx;
            Array.Clear(b);
            double[] at = null;     // the coefficients that the standard errors belong to, one step before the estimates
            if (used > 0)
                clogit(rows, cols, strata, z, rows, isz, used, ic, isi, out dev, b, out at, se, sc, cov, NCA, nct, Constant.CONVERGENCE, maxit, out iter, out ifault);
            else if (ifault == 5)
                ifault = 0;     // there is nothing to fit, and the fit of no effect stops with this fault
            // The estimates are in the order of the predictors that were used: those of the others, and all of them if the fit stopped, are missing
            double[] estimates = new double[cols + 1], errors = new double[cols + 1];
            for (int i = 1, k = 0; i <= cols; i++)
            {
                if (kept[i])
                    k++;
                estimates[i] = kept[i] && ifault != 5 ? b[k] / scales[i] : Constant.MISSING;
                errors[i] = kept[i] && ifault != 5 ? se[k] / scales[i] : Constant.MISSING;
                if (!double.IsFinite(estimates[i]) || !double.IsFinite(errors[i]))
                    throw new TemplateOperationCancelledException("Rescale the predictors before fitting this model.", capti);
            }
            // The likelihood ratio chi-square of the model: the fall in the deviance from that of no effect
            double lrx2 = Math.Abs(devx - dev);

            string warn = string.Empty;
            switch (ifault)
            {
                case 1:
                case 2:
                    throw new TemplateOperationCancelledException("Fault in calculation.", capti);
                case 5:
                    warn = Formatting.ERRCOLON + "Matrix singularity.";
                    if (cols > 2)
                        warn += " Try using fewer predictors.";
                    break;
                case 6:
                    warn = Formatting.WRNCOLON + "Regression failed to converge.  Try using fewer predictors.";
                    break;
            }
            // The coefficients that nothing tells any more, but the differences that are on their way out of the likelihood, may be infinite
            bool[] named = new bool[cols + 1];
            string infinite = null;
            if (used > 0 && (ifault == 0 || ifault == 6))
            {
                bool[] told = ToldByWhatStays(z, isi, ic, rows, strata, kept, at, LastStep(used, sc, cov));
                string[] names = new string[cols + 1];
                for (int i = 1, k = 0; i <= cols; i++)
                {
                    names[i] = cd[i].Title;
                    named[i] = kept[i] && !told[++k];
                }
                infinite = Regress.InfiniteCoefficientWarning(named, names, i => kept[i], "when the cases that differ from their controls always differ in the same direction", confirmTest: ifault == 0);
                if (infinite != null)
                    warn = warn.Length == 0 ? Formatting.WRNCOLON + infinite : warn + " " + infinite;
            }
            ParameterBag outputParameters = new();
            if (infinite != null || ifault is 5 or 6)
            {
                // Keep the original predictor positions, including columns left out of the fit.
                // R can produce apparently finite estimates even if no finite maximum exists.
                bool unstable = ifault is 5 or 6;
                for (int i = 1; i <= cols; i++)
                    if (named[i] || unstable)
                        estimates[i] = errors[i] = Constant.MISSING;
                string mask = unstable ? "all" : new string(named.Skip(1).Select(held => held ? '1' : '0').ToArray());
                string notice = unstable ? "The conditional logistic fit is unstable. Check the original report." : infinite;
                outputParameters.AddOutput("regressionWarning", notice.Length <= 2000 ? notice
                    : "Some coefficients may be infinite. See the original report for the affected terms.");
                outputParameters.AddOutput("regressionUnavailable", mask.Length <= 2000 ? mask : "all");
                outputParameters.AddOutput("regressionUnstable", unstable);
            }
            List<ParameterBag> warnings = new();
            outputParameters.AddOutput("*warn", warnings);
            if (warn.Length > 0)
                warnings.Add(new ParameterBag("warn", new FilledStringParameter(FilledParameterDirection.Output, warn)));
            if (used < cols)
                warnings.Add(new ParameterBag("warn", new FilledStringParameter(FilledParameterDirection.Output,
                    Formatting.WRNCOLON + "a variable marked below was left out of the model, because it does not vary within the strata or can be worked out from the others.")));
            if (show_counts)
            {
                IList<ParameterBag> countsList = new List<ParameterBag>();
                outputParameters.AddOutput("*counts", countsList);
                ParameterBag countsParameters = new();
                countsList.Add(countsParameters);
                IList<ParameterBag> countList = new List<ParameterBag>();
                countsParameters.AddOutput("*count", countList);
                for (int i = 1; i <= strata; i++)
                {
                    if (stratlab[i] == Formatting.MISSINGLABEL)
                        continue;   // the records without a stratum are left out: they are not a stratum with no case and no control
                    ParameterBag countParameters = new();
                    countList.Add(countParameters);
                    countParameters.AddOutput("st", stratlab[i]);
                    countParameters.AddOutput("ca", NCA[i]);
                    countParameters.AddOutput("ct", nct[i]);
                }
            }
            else
            {
                outputParameters.AddOutput("*counts", null);
            }

            bool reportFit = ifault is not (5 or 6);
            outputParameters.AddOutput("dv", reportFit ? dev : Constant.MISSING);
            outputParameters.AddOutput("x2", reportFit ? lrx2 : Constant.MISSING);
            outputParameters.AddOutput("p_dev", reportFit && used > 0 ? PDF.chivalp(lrx2, used) : Constant.MISSING);
            outputParameters.AddOutput("r2", reportFit ? lrx2 / devx : Constant.MISSING);
            IList<ParameterBag> estList = new List<ParameterBag>();
            outputParameters.AddOutput("*est", estList);
            for (int i = 1; i <= cols; i++)
            {
                ParameterBag estParameters = new();
                estList.Add(estParameters);
                estParameters.AddOutput("lab", cd[i].Title);
                estParameters.AddOutput("b", estimates[i]);
                estParameters.AddOutput("se", errors[i]);
                double zz;
                if (!kept[i] || errors[i] == 0.0)
                {
                    zz = Constant.MISSING;
                    estParameters.AddOutput("z", zz);
                    estParameters.AddOutput("p", "* error: drop this variable *");
                }
                else if (errors[i] == Constant.MISSING)
                {
                    estParameters.AddOutput("z", Constant.MISSING);
                    estParameters.AddOutput("p", Constant.MISSING);
                }
                else
                {
                    zz = estimates[i] / errors[i];
                    double p = 1.0 - PDF.alnorm(zz);
                    if (p > 1.0 - p)
                        p = 1.0 - p;
                    p = 2.0 * p;
                    estParameters.AddOutput("z", zz);
                    estParameters.AddOutput("p", p);
                }
            }

            outputParameters.AddOutput("pc", GAMMA * 100);
            IList<ParameterBag> orList = new List<ParameterBag>();
            outputParameters.AddOutput("*or", orList);
            for (int i = 1; i <= cols; i++)
            {
                ParameterBag orParameters = new();
                orList.Add(orParameters);
                orParameters.AddOutput("lab", cd[i].Title);
                // The odds ratio for a rise of one in the predictor, and its confidence interval, from the coefficient and its standard error
                if (estimates[i] == Constant.MISSING)
                {
                    foreach (string figure in new[] { "or", "from", "to" })
                        orParameters.AddOutput(figure, Constant.MISSING);
                    continue;
                }
                orParameters.AddOutput("or", Formatting.SafeExp(estimates[i]));
                double lci = Formatting.SafeExp(estimates[i] - errors[i] * cit);
                double uci = Formatting.SafeExp(estimates[i] + errors[i] * cit);
                if (lci > uci)
                    Utilities.Utilities.Swap(ref lci, ref uci);
                orParameters.AddOutput("from", lci);
                orParameters.AddOutput("to", uci);
            }
            return new StepOutput(outputParameters);
        }

        /// <summary>The last step of a conditional logistic regression: the covariance matrix, in packed form, times the score.</summary>
        private static double[] LastStep(int coefficients, double[] score, double[] covariance)
        {
            double[] step = new double[coefficients + 1];
            for (int i = 1; i <= coefficients; i++)
                for (int j = 1; j <= coefficients; j++)
                    step[i] += covariance[j <= i ? i * (i - 1) / 2 + j : j * (j - 1) / 2 + i] * score[j];
            return step;
        }

        /// <summary>
        /// Which coefficients of a conditional logistic regression, by their numbers from 1 among those fitted, have a finite estimate.
        /// </summary>
        /// <remarks>
        /// In a stratum with m cases the sets of m compete.  A set that differs from the most probable one by record j in place of record i has a
        /// probability that is smaller by exp(u[i] - u[j]), where u is the linear predictor.  If the predictors separate cases from controls in some
        /// direction, u[i] - u[j] grows without limit along it for some pairs, whose sets go out of the likelihood, and is 0 for the others.  The
        /// likelihood nears that of the pairs that stay, and a coefficient has a finite estimate if their differences tell it apart from all others
        /// (Geyer CJ. Likelihood inference in exponential families and directions of recession.  Electronic Journal of Statistics 2009;3:259-289).
        ///
        /// A pair is on its way out if the last step still moved it apart, or if u[i] - u[j] is so large that the pair counts for nothing.
        /// z holds the predictors as they were fitted, scaled, and 0 for a record that does not count.
        /// </remarks>
        private static bool[] ToldByWhatStays(double[,] z, int[] isi, int[] ic, int rows, int strata, bool[] kept, double[] b, double[] step)
        {
            int[] fitted = Enumerable.Range(1, kept.Length - 1).Where(c => kept[c]).ToArray();
            int ip = fitted.Length;
            double[] u = new double[rows + 1], move = new double[rows + 1];
            List<int>[] records = new List<int>[strata + 1];
            int[] cases = new int[strata + 1];
            for (int r = 1; r <= rows; r++)
            {
                for (int k = 1; k <= ip; k++)
                {
                    u[r] += b[k] * z[r, fitted[k - 1]];
                    move[r] += step[k] * z[r, fitted[k - 1]];
                }
                (records[isi[r]] ??= new List<int>()).Add(r);
                if (ic[r] == 0)
                    cases[isi[r]]++;
            }
            double[,] sums = new double[ip + 1, ip + 1];    // the sums of squares and products of the differences that stay
            double[] apart = new double[ip + 1];
            for (int s = 1; s <= strata; s++)
            {
                if (records[s] == null || cases[s] == 0 || cases[s] == records[s].Count)
                    continue;
                int[] order = records[s].OrderByDescending(r => u[r]).ThenBy(r => ic[r]).ToArray();
                for (int i = 0; i < cases[s]; i++)
                {
                    for (int j = cases[s]; j < order.Length; j++)
                    {
                        if (u[order[i]] - u[order[j]] > Regress1.OutOfTheLikelihood || move[order[i]] - move[order[j]] > Regress1.StillMoving)
                            continue;
                        for (int k = 1; k <= ip; k++)
                        {
                            apart[k] = z[order[i], fitted[k - 1]] - z[order[j], fitted[k - 1]];
                            for (int l = 1; l <= k; l++)
                                sums[k, l] += apart[k] * apart[l];
                        }
                    }
                }
            }
            bool[] told = Enumerable.Repeat(true, ip + 1).ToArray();
            foreach (double[] change in Regress1.ChangesThatNothingTells(sums, ip))
                for (int k = 1; k <= ip; k++)
                    told[k] &= change[k] == 0.0;
            return told;
        }

        /// <summary>
        /// Which of the predictors have a coefficient of their own in a conditional fit, by their numbers from 1.
        /// </summary>
        /// <remarks>
        /// Only the differences between the people of a stratum count, and only in the strata that have both a case and a control.  Each predictor in turn
        /// has the mean of its stratum taken away and is regressed on the predictors that have been kept so far, which are orthogonal to one another.
        /// It is kept if more than 1e-12 of its sum of squares is left: otherwise it has one value within each stratum, or can be worked out from them.
        /// </remarks>
        private static bool[] EstimableWithinStrata(double[,] z, int[] isi, int[] ic, int rows, int cols, int strata, out double[] scales)
        {
            int[] cases = new int[strata + 1], people = new int[strata + 1];
            for (int r = 1; r <= rows; r++)
            {
                people[isi[r]]++;
                if (ic[r] == 0)
                    cases[isi[r]]++;
            }
            bool Counts(int r) => isi[r] > 0 && cases[isi[r]] > 0 && cases[isi[r]] < people[isi[r]];
            if (!Enumerable.Range(1, rows).Any(Counts))
                throw new TemplateOperationCancelledException("At least one complete stratum must contain both a case and a control.", "Conditional logistic regression");
            bool[] kept = new bool[cols + 1];
            scales = new double[cols + 1];
            List<double[]> basis = new();
            for (int c = 1; c <= cols; c++)
            {
                // The conditional likelihood depends only on within-stratum differences. Use a local
                // origin before calculating a mean, and scale the differences before squaring them.
                // Keep this transformed column for the fit. Its coefficient and SE are converted back.
                double[] origin = new double[strata + 1], sum = new double[strata + 1], v = new double[rows + 1];
                for (int r = 1; r <= rows; r++)
                    if (Counts(r))
                        origin[isi[r]] = z[r, c];
                for (int r = 1; r <= rows; r++)
                {
                    z[r, c] = Counts(r) ? z[r, c] - origin[isi[r]] : 0;
                    scales[c] = Math.Max(scales[c], Math.Abs(z[r, c]));
                }
                if (scales[c] == 0) continue;
                if (!double.IsFinite(scales[c]))
                    throw new TemplateOperationCancelledException("Rescale the predictors before fitting this model.", "Conditional logistic regression");
                for (int r = 1; r <= rows; r++)
                {
                    z[r, c] /= scales[c];
                    sum[isi[r]] += z[r, c];
                }
                double within = 0, left = 0;
                for (int r = 1; r <= rows; r++)
                    if (Counts(r))
                    {
                        v[r] = z[r, c] - sum[isi[r]] / people[isi[r]];
                        within += v[r] * v[r];
                    }
                for (int pass = 1; pass <= 2; pass++)   // twice, since the first pass leaves a rounding error
                    foreach (double[] q in basis)
                    {
                        double product = 0.0;
                        for (int r = 1; r <= rows; r++)
                            product += q[r] * v[r];
                        for (int r = 1; r <= rows; r++)
                            v[r] -= product * q[r];
                    }
                for (int r = 1; r <= rows; r++)
                    left += v[r] * v[r];
                if (!(left > 1E-12 * within))
                    continue;
                for (int r = 1; r <= rows; r++)
                    v[r] /= Math.Sqrt(left);
                basis.Add(v);
                kept[c] = true;
            }
            return kept;
        }

        ///  <summary>
        ///  conditional logistic - from as 196
        ///  </summary>
        ///  <param name="n">The number of records.</param>
        ///  <param name="m">The number of columns of z.</param>
        ///  <param name="ns">The number of strata.</param>
        ///  <param name="z">The predictors: z[record, column].</param>
        ///  <param name="ldz">The number of rows that z has, which must be at least n.</param>
        ///  <param name="isz">For each column of z, more than zero if it is in the model.</param>
        ///  <param name="ip">The number of columns that are in the model.</param>
        ///  <param name="ic">For each record, 0 for a case and 1 for a control.</param>
        ///  <param name="isi">For each record its stratum, from 1 to ns, or 0 to leave the record out.</param>
        ///  <param name="dev">On return, the deviance: minus twice the conditional log likelihood.</param>
        ///  <param name="b">On entry the starting values of the coefficients, and on return their estimates.</param>
        ///  <param name="se">On return, the standard errors of the coefficients.</param>
        ///  <param name="sc">On return, the score at the last pass.</param>
        ///  <param name="cov">On return, the covariance matrix of the coefficients, in packed form.</param>
        ///  <param name="nca">On return, the number of cases in each stratum.</param>
        ///  <param name="nct">On return, the number of controls in each stratum.</param>
        ///  <param name="tol">The fit stops when the log likelihood changes by no more than tol (1 + |log likelihood|).</param>
        ///  <param name="maxit">The most passes that may be made.</param>
        ///  <param name="iter">On return, the number of passes made.</param>
        ///  <param name="ifault">
        ///  On return 0 if all is well; 1 if the arguments do not agree with one another; 2 if a stratum or a case-control indicator is out of range, or
        ///  there are no more records than coefficients; 5 if the information matrix is not positive definite; 6 if the fit has not converged in maxit
        ///  passes.
        ///  </param>
        ///  <remarks>
        ///  Prepares the data for clmain2, which makes the fit.  The records that are to be used are put in order, stratum by stratum, with the cases of
        ///  each stratum before its controls, and only the columns of the model are kept.  Within each stratum every predictor then has the mean of its
        ///  cases taken away, from cases and controls alike.  That changes no difference between two people of the same stratum, and so does not change
        ///  the likelihood, but it makes the predictors of the cases of a stratum add up to nothing, which clmain2 relies upon.
        ///  While the records are being put in order nca and nct are used to keep places, not counts: see the comments in the body.
        ///  </remarks>
        private static void clogit(int n, int m, int ns, double[,] z, int ldz, int[] isz, int ip, int[] ic, int[] isi, out double dev, double[] b, out double[] before, double[] se, double[] sc, double[] cov, int[] nca, int[] nct, double tol, int maxit, out int iter, out int ifault)
        {
            int k; // Used in many ways through this function; this should be optimised, but not trivial to do so
            // int nrec = 1; 
            // tola = 10# * DPMACH(3)
            // double tola = 10.0 * 0.000000000000000111022302462516; 

            // Fault 1, unless the arguments agree with one another
            ifault = 1;
            iter = 0;
            before = null;
            dev = Constant.MISSING;

            if (m < 1 || n < 2 || ns < 1 || ip < 1 || ldz < n)
                return;
            int j = 0;
            for (int i = 1; i <= m; i++)
            {
                if (isz[i] < 0)
                    return;

                if (isz[i] > 0)
                    j++;
            }
            if (j != ip)
                return;

            // Fault 2, unless every stratum and indicator is in range and there are records enough.  The cases and controls of each stratum are counted.
            ifault = 2;
            int nobs = 0;
            for (int i = 1; i <= ns; i++)
            {
                nca[i] = 0;
                nct[i] = 0;
            }
            for (int i = 1; i <= n; i++)
            {
                j = isi[i];
                if (j < 0 || j > ns)
                    return;

                if (j > 0)
                {
                    nobs++;
                    j = isi[i];
                    if (ic[i] == 0)
                        nca[j]++;
                    else if (ic[i] == 1)
                        nct[j]++;
                    else
                        return;
                }
            }

            if (nobs <= ip)
                return;

            ifault = 0;

            // The counts are turned into places.  From here until the counts are restored, nca[i] is the number of records that come before the next
            // case of stratum i to be put in order, and nct[i] the same for its next control: the cases of a stratum come first, then its controls, then
            // the next stratum.  nobs becomes the number of records in use, and maxobs one more than the size of the largest stratum.
            nobs = nca[1] + nct[1];
            int maxobs = nobs;
            nct[1] = nca[1];
            nca[1] = 0;
            for (int i = 2; i <= ns; i++)
            {
                k = nca[i];
                int l = nct[i];
                if (k + l > maxobs)
                    maxobs = k + l;

                nca[i] = nobs;
                nobs += k;
                nct[i] = nobs;
                nobs += l;
            }
            maxobs += 1;
            k = ip * nobs + maxobs * (ip + 2) * (ip + 1) / 2 + maxobs - 1;
            double[] wk = new double[k + 1 ];

            // int l1 = ip * nobs + 1; 
            // int l2 = maxobs + l1; 
            // int l3 = maxobs * ip + l2; 
            // int l4 = maxobs * ip * ( ip + 1 ) / 2 + l3; 

            //  sort by strata then case-control
            //  The predictors of each record go to the place that is next for its stratum and kind, ip to a record, in wk.  (wk is larger than this
            //  needs: the rest of it is not used.)  Afterwards nca[i] is the place where the controls of stratum i start, and nct[i] the place where
            //  the next stratum starts.
            for (int i = 1; i <= n; i++)
            {
                int l = isi[i];
                if (l > 0)
                {
                    if (ic[i] == 0)
                    {
                        k = nca[l];
                        nca[l] = k + 1;
                    }
                    else if (ic[i] == 1)
                    {
                        k = nct[l];
                        nct[l] = k + 1;
                    }
                    k = ip * k;
                    for (j = 1; j <= m; j++)
                    {
                        if (isz[j] > 0)
                        {
                            k++;
                            wk[k] = z[i, j];
                        }
                    }
                }
            }

            //  center covariates
            //  In each stratum the mean of each predictor over the cases is taken from every record of the stratum.  k is the place in wk where the
            //  stratum starts, ncase the number of its cases and ncc the number of its records.
            int ncase = nca[1];
            int ncc = nct[1];
            k = 0;
            for (int l = 1; l <= ns; l++)
            {
                if (ncase > 0)
                {
                    for (j = 1; j <= ip; j++)
                    {
                        double sum = 0.0;
                        int jk = k + j;
                        for (int i = 1; i <= ncase; i++)
                        {
                            sum += wk[jk];
                            jk += ip;
                        }
                        sum /= Convert.ToDouble(ncase);
                        jk = k + j;
                        for (int i = 1; i <= ncc; i++)
                        {
                            wk[jk] -= sum;
                            jk += ip;
                        }
                    }
                }
                if (l < ns)
                {
                    k = nct[l] * ip;
                    ncase = nca[l + 1] - nct[l];
                    ncc = nct[l + 1] - nct[l];
                }
            }

            // The counts restored: nca[i] the cases of stratum i, and nct[i] its controls
            for (int i = ns; i >= 2; i--)
            {
                nct[i] -= nca[i];
                nca[i] -= nct[i - 1];
            }

            nct[1] -= nca[1];

            // The predictors as clmain2 takes them: wz[predictor, record], with the records in their new order
            double[,] wz = new double[ip + 1, nobs + 1];
            for (j = 1; j <= nobs; j++)
                for (int i = 1; i <= ip; i++)
                    wz[i, j] = wk[i + (j - 1) * ip];

            clmain2(nobs, maxobs, ns, wz, nca, nct, ip, out dev, b, out before, sc, cov, maxit, tol, out iter, ref ifault);

            // clmain2 returns the log likelihood: the deviance is minus twice that.  The standard errors are the square roots of the diagonal of the
            // covariance matrix, which is at i(i + 1)/2 in the packed form.
            dev = Math.Max(0.0, -2.0 * dev);
            k = 0;
            for (int i = 1; i <= ip; i++)
            {
                k += i;
                se[i] = cov[k] > 0.0
                    ? Math.Sqrt(cov[k])
                    : 0.0;
            }
        }

        /// <summary>
        /// The conditional logistic fit, by Newton's method, from data that clogit has put in order and centred.
        /// </summary>
        /// <remarks>
        /// For a stratum with m cases among n people, write u = exp(z'b) for each person, and B for the sum, over every set of m of the n, of the product
        /// of the u of the set.  Because clogit has made the predictors of the cases add up to nothing, the log likelihood of the stratum is -log B, the
        /// score is minus the first derivative of log B, which is dB / B, and the information is its second derivative, d2B / B - (dB / B)(dB / B)'.
        /// Howard2 supplies B, dB and d2B.  Each pass adds these up over the strata, solves (information) (step) = score for the step with the packed
        /// Cholesky factor of the information, and adds the step to b.  The fit stops when a whole step changes the log likelihood by no more than
        /// tol (1 + |log likelihood|).
        ///
        /// The predictors of a set are counted from those of the most probable set of the stratum, which holds the m people with the greatest u.  That
        /// changes neither the score nor the information.  When the predictors separate the cases of a stratum from its controls, all but nothing of the
        /// probability is with that set.  What the others tell is then a small sum, and not a small difference that rounding error would swamp.
        ///
        /// To keep B within range the u of each person becomes the chance p = u / (u + exp(c)), with 1 - p for a person who is not in the set.  c is the
        /// level at which the chances of the stratum add up to about m, so that B becomes the probability of m cases among n independent people of whom
        /// about m are expected, which is never small.  What this takes out of log B is put back into the log likelihood, and the derivatives of log B
        /// are not changed by it.
        ///
        /// The log likelihood has one maximum and no other hill, but a step can go past it when a few people are far from the rest.  A step after which
        /// the log likelihood is lower than before is halved, until it is not.
        ///
        /// A coefficient that grows without limit takes with it what the records tell on it.  Once that has fallen to about the rounding error of the
        /// information, the step would be made of nothing else.  Damping is therefore added to the diagonal of the information before the step is worked
        /// out.  It leaves such a coefficient about where it is and makes no difference to the others.
        ///
        /// z is z[predictor, record].  nca and nct are the numbers of cases and controls in each stratum; a stratum with no case, or with no control,
        /// adds nothing.  On return b holds the coefficients after the last step and before holds them as they were before it.  To these belong dlik, sc and
        /// cov (the log likelihood, the score, and the inverse of the information in packed form, which is the covariance matrix of the coefficients): at
        /// convergence the difference is too small to matter, unless a coefficient grows without limit.
        /// </remarks>
        private static void clmain2(int nobs, int maxobs, int ns, double[,] z, int[] nca, int[] nct, int ip, out double dlik, double[] b, out double[] before, double[] sc, double[] cov, int maxit, double tol, out int iter, ref int ifault)
        {
            //      based on applied statistics algorithm as 196 (logcch)
            //      dimension b(ip), cov(ip*(ip+1)/2), sc(ip), u(*), wb(*), wd2b(ip*(ip+1)/2,*), wdb(ip,*), z(ldz,*), nca(ns), nct(ns)

            int info;
            double dlikx = 0;
            double[] wb = new double[maxobs + 1];
            double[,] wdb = new double[ip + 1, maxobs + 1];
            double[,] wd2b = new double[ip * (ip + 1) / 2 + 1, maxobs + 1];
            double[] u = new double[maxobs + 1 ];

            double[] p = new double[maxobs + 1], q = new double[maxobs + 1];    // for each record of a stratum the chance, and what is left of 1
            bool[] likely = new bool[maxobs + 1];                               // whether the record is in the most probable set of the stratum
            double[,] apart = new double[ip + 1, maxobs + 1];                   // its predictors less those of the last record to come into that set
            before = new double[ip + 1];                                        // the coefficients that the last step was added to
            double[] whole = new double[ip + 1];                                // the diagonal of the information matrix before the means are taken away
            double[] start = new double[ip + 1];                                // the same in the first pass
            double[] damped = new double[ip * (ip + 1) / 2 + 1];                // the information matrix with its diagonal raised, and then its factor
            const double damping = 1E-14, least = 1E-40;                        // the parts of whole and of start that are added
            bool halved = false;                                                // whether no more than a part of the last step was taken
            iter = 0;

            do
            {

                // The log likelihood, the score and the information (in packed form, in cov) start each pass at zero
                iter += 1;
                dlik = 0.0;
                int k = 0;
                for (int j = 1; j <= ip; j++)
                {
                    sc[j] = 0.0;
                    whole[j] = 0.0;
                    for (int jj = 1; jj <= j; jj++)
                    {
                        k += 1;
                        cov[k] = 0.0;
                    }
                }

                // Stratum by stratum: nid is the number of records that come before the stratum, m the number of its cases and n the number of its records
                int nid = 0;
                for (int i = 1; i <= ns; i++)
                {
                    int m = nca[i];
                    int n = m + nct[i];
                    if (nca[i] > 0 & nct[i] > 0)
                    {
                        // The linear predictor z'b of each record of the stratum, in u, with the least and the greatest of them
                        double low = double.PositiveInfinity, high = double.NegativeInfinity;
                        for (int j = 1; j <= n; j++)
                        {
                            int j1 = j + nid;
                            double t = 0.0;
                            for (k = 1; k <= ip; k++)
                            {
                                t += b[k] * z[k, j1];
                            }
                            u[j] = t;
                            low = Math.Min(low, t);
                            high = Math.Max(high, t);
                        }
                        // c is found by halving the range that it must be in: were everybody at the least u, or at the greatest, it would be this far below
                        // or above.  A sum within a tenth of m will do.
                        double shift = Math.Log((n - m) / Convert.ToDouble(m)), c = low + shift;
                        low += shift;
                        high += shift;
                        for (int halving = 0; halving < 100; halving++)
                        {
                            c = 0.5 * (low + high);
                            double expected = 0.0;
                            for (int j = 1; j <= n; j++)
                                expected += 1.0 / (1.0 + Math.Exp(c - u[j]));
                            if (Math.Abs(expected - m) <= 0.1)
                                break;
                            if (expected > m)
                                low = c;
                            else
                                high = c;
                        }
                        // log B = log(what Howard2 finds) + scale
                        double scale = m * c;
                        for (int j = 1; j <= n; j++)
                        {
                            double d = u[j] - c;
                            p[j] = 1.0 / (1.0 + Math.Exp(-d));
                            q[j] = 1.0 / (1.0 + Math.Exp(d));
                            scale += Math.Max(d, 0.0) + Math.Log(1.0 + Math.Exp(-Math.Abs(d)));
                        }
                        // The m records with the greatest u.  The cases are the first m records, and a case comes before a control with the same u.
                        Array.Clear(likely);
                        int last = 0;
                        for (int found = 0; found < m; found++)
                        {
                            last = 0;
                            for (int j = 1; j <= n; j++)
                                if (!likely[j] && (last == 0 || u[j] > u[last]))
                                    last = j;
                            likely[last] = true;
                        }
                        for (int j = 1; j <= n; j++)
                            for (k = 1; k <= ip; k++)
                                apart[k, j] = z[k, nid + j] - z[k, nid + last];
                        // B, dB and d2B for the sets of m of the n records are left in column m + 1 of wb, wdb and wd2b
                        Howard2(m, n, p, q, likely, apart, ip, wb, wdb, wd2b);
                        double bmn = wb[m + 1];
                        dlik = dlik - Math.Log(bmn) - scale;
                        int l = 0;
                        int ir = 1;
                        int iis = 0;
                        //  cumulative score to stratum
                        //  The score gains what the cases differ by from the most probable set, and loses dB / B.  The information gains
                        //  d2B / B - (dB / B)(dB / B)'.  l runs through the packed form, and ir and iis are the row and the column of element l.
                        for (k = 1; k <= ip; k++)
                        {
                            for (int j = 1; j <= n; j++)
                                if (likely[j] != j <= m)
                                    sc[k] += j <= m ? apart[k, j] : -apart[k, j];
                            sc[k] = sc[k] - wdb[k, m + 1] / bmn;
                            whole[k] += wd2b[k * (k + 1) / 2, m + 1] / bmn;
                            for (int kk = 1; kk <= k; kk++)
                            {
                                l += 1;
                                iis += 1;
                                if (iis > ir)
                                {
                                    ir += 1;
                                    iis = 1;
                                }
                                cov[l] = cov[l] + wd2b[l, m + 1] / bmn - wdb[ir, m + 1] * wdb[iis, m + 1] / (bmn * bmn);
                            }
                        }
                    }
                    nid += n;
                }

                // A step that lowered the log likelihood went too far.  The pass is made again from half way, and dlikx stays what it was.
                if (iter > 1 && iter < maxit && !(dlik >= dlikx - (1.0 + Math.Abs(dlikx)) * tol))
                {
                    for (int i = 1; i <= ip; i++)
                        b[i] = 0.5 * (b[i] + before[i]);
                    halved = true;
                    continue;
                }

                //  factorize u (info mat)
                //  cov holds the information matrix in packed form.  With its diagonal raised it is factorised as U'U, which fails (fault 5) if nothing is
                //  told on some coefficient at the start.
                if (iter == 1)
                    Array.Copy(whole, start, ip + 1);
                Array.Copy(cov, damped, damped.Length);
                for (int i = 1; i <= ip; i++)
                    damped[i * (i + 1) / 2] += damping * whole[i] + least * start[i];
                dpptrf(ip, damped, out info);
                if (info > 0)
                {
                    ifault = 5;
                    return;
                }

                //  new parameter estimates
                //  The Newton step is the solution of (information matrix) (step) = score, found from the factorisation, and is added to b

                if (maxit > 0)
                {
                    for (int i = 1; i <= ip; i++)
                        wdb[i, 1] = sc[i];
                    dpptrs(ip, damped, wdb, out info);
                    for (int i = 1; i <= ip; i++)
                    {
                        before[i] = b[i];
                        b[i] = b[i] + wdb[i, 1];
                    }
                }

                // Converged when a whole step has changed the log likelihood by no more than tol (1 + |log likelihood|).  Fault 6 if maxit
                // passes have been made without that.  With maxit of 0 one pass is made and no step is taken, which gives the likelihood, the score and
                // the information at the coefficients as they were given.
                if (iter != 1)
                {
                    if (halved || Math.Abs(dlikx - dlik) > (1.0 + Math.Abs(dlikx)) * tol)
                    {
                        if (iter >= maxit)
                        {
                            ifault = 6;
                            break;
                        }
                        dlikx = dlik;
                        halved = false;
                    }
                    else
                        break;
                }
                else if (maxit > 1)
                {
                    dlikx = dlik;
                }
                else if (maxit == 1)
                {
                    ifault = 6;
                    break;
                }
                else
                    break;
            }
            while (true);

            //  invert u (info mat)
            //  The inverse of the information matrix, put in its place: the covariance matrix of the coefficients, in packed form.  If what the records tell
            //  on some coefficient has fallen to the rounding error, it is the inverse of the damped matrix, by which its standard error is very large.
            dpptrf(ip, cov, out info);
            for (int i = 1; i <= ip && info == 0; i++)
                if (!(cov[i * (i + 1) / 2] * cov[i * (i + 1) / 2] > 10.0 * damping * whole[i]))
                    info = i;
            if (info > 0)
                Array.Copy(damped, cov, damped.Length);
            dpptri(ip, cov, out info);
            if (info > 0)
                ifault = 5;
        }

        /// <summary>
        /// For one stratum, the sum over every set of m of its n records of the product of the p of the set and the q of the others, with its first and
        /// second derivatives with respect to the coefficients.
        /// </summary>
        /// <remarks>
        /// Write B(j, i) for the sum over the sets of j of the first i records.  A set either leaves record i out or has it in, so
        ///     B(j, i) = q[i] B(j, i - 1) + p[i] B(j - 1, i - 1)
        /// with B(0, i) = q[1] ... q[i].  p[i] / q[i] is exp(z'b) times a constant.  The derivatives are those of B divided by the product for the likely
        /// set, and multiplied by it again: a set counts for the predictors z of the records that it has and the likely set has not, less those of the
        /// records that the likely set has and it has not.  So z comes in with p[i] if record i is not in the likely set:
        ///     dB(j, i)  = q[i] dB(j, i - 1)  + p[i] (dB(j - 1, i - 1) + z B(j - 1, i - 1))
        ///     d2B(j, i) = q[i] d2B(j, i - 1) + p[i] (d2B(j - 1, i - 1) + z z' B(j - 1, i - 1) + z dB(j - 1, i - 1)' + dB(j - 1, i - 1) z')
        /// and with q[i], and the other sign, if it is:
        ///     dB(j, i)  = q[i] (dB(j, i - 1) - z B(j, i - 1)) + p[i] dB(j - 1, i - 1)
        ///     d2B(j, i) = q[i] (d2B(j, i - 1) + z z' B(j, i - 1) - z dB(j, i - 1)' - dB(j, i - 1) z') + p[i] d2B(j - 1, i - 1)
        /// where z is that of record i.
        ///
        /// The work is done in place.  Column j + 1 of wb, wdb and wd2b holds B(j, .), dB(j, .) and d2B(j, .).  Pass im of the outer loop brings record
        /// j + im - 1 into column j + 1, for j from 1 to m in turn, so that the column on its left has always just been brought up to the record before,
        /// and then record im into column 1.  After n - m + 1 passes column m + 1 holds the sums over the sets of m of all n records.  A column to the
        /// left of it, j + 1, holds the sums over the sets of j of the first n - m + j records only, which is all that was needed of it.
        ///
        /// The records of the stratum are p[1] to p[n], and their predictors are in columns 1 to n of z.  wd2b is in packed form: l runs through the lower
        /// triangle by rows, and ir and iis are the row and the column of element l.
        /// </remarks>
        private static void Howard2(int m, int n, double[] p, double[] q, bool[] likely, double[,] z, int ip, double[] wb, double[,] wdb, double[,] wd2b)
        {
            //      from as 196
            //       dimension p(n), q(n), wb(n+1), wd2b(ip*(ip+1)/2,n+1),wdb(ip,n+1), z(ip,n)

            for (int j = 1; j <= m + 1; j++)
            {
                wb[j] = 0.0;
                for (int i = 1; i <= ip; i++)
                    wdb[i, j] = 0.0;
                for (int i = 1; i <= ip * (ip + 1) / 2; i++)
                    wd2b[i, j] = 0.0;
            }

            // B(0, 0) = 1.  Then the recursion: record i is brought into column j + 1 from column j.
            wb[1] = 1.0;
            for (int im = 1; im <= n - m + 1; im++)
            {
                for (int j = 1; j <= m; j++)
                    BringIn(j + im - 1, j + 1, j);
                // no set of none has the record
                BringIn(im, 1, 0);
            }

            // Record i into column to, whose sets have it if they are those of column from with it added
            void BringIn(int i, int to, int from)
            {
                double pi = from > 0 ? p[i] : 0.0;
                // z comes in through the sets without the record if it is in the likely set, and through those with it if not
                int by = likely[i] ? to : from;
                double sign = likely[i] ? -1.0 : 1.0, share = likely[i] ? q[i] : pi;
                int l = 0;
                for (int ir = 1; ir <= ip; ir++)
                {
                    for (int iis = 1; iis <= ir; iis++)
                    {
                        l++;
                        wd2b[l, to] = q[i] * wd2b[l, to] + pi * wd2b[l, from]
                            + share * (z[ir, i] * z[iis, i] * wb[by] + sign * (z[ir, i] * wdb[iis, by] + z[iis, i] * wdb[ir, by]));
                    }
                }
                for (l = 1; l <= ip; l++)
                    wdb[l, to] = q[i] * wdb[l, to] + pi * wdb[l, from] + share * sign * z[l, i] * wb[by];
                wb[to] = q[i] * wb[to] + pi * wb[from];
            }
        }


        // -----------------------------------------------------------------------------------------------------------------------------------------
        // The routines from here to the end of the file are the linear algebra of the conditional logistic fit, on a symmetric positive definite
        // matrix A (the information matrix) held in packed form.  They have the names of the BLAS and LAPACK routines that do the same jobs, so that
        // the documentation of those can be read alongside.
        //
        // Packed form: only the upper triangle is kept, one column after another, in a vector.  Element (i, j), i no more than j, is at
        // i + j(j - 1)/2, so that column j starts at 1 + j(j - 1)/2 and the diagonal element (j, j) is at j(j + 1)/2.  A matrix of order n takes
        // n(n + 1)/2 elements.  (For a symmetric matrix this is the same vector as the lower triangle packed by rows.)  Elements are counted from 1:
        // element 0 of each array is unused.
        //
        //     dpptrf    A = U'U, the Cholesky factorisation: U, which is upper triangular, replaces A
        //     dpptrs    solves A x = b from the factorisation: U'y = b, and then U x = y
        //     dpptri    the inverse of A from the factorisation: the inverse of U (dtptri), and then its product with its own transpose
        //     dtpsv     solves U x = b or U'x = b
        //     dtpmv     x := U x or x := U'x
        //     dtptri    the inverse of U, in place
        //     dspr      A := A + alpha x x'
        //
        // Where the Fortran routines take letters, these take flags: ntrans is true for the matrix itself and false for its transpose, and udiag is
        // true if the diagonal is to be taken as ones, whatever is stored there.  Where Fortran passes part of an array, these take the array and the
        // place to start: idap in ap and idx in x.  incx is the step from one element of x to the next.
        //
        // info is zero if all is well.  dpptrf sets it to j if the leading block of order j is not positive definite; dtptri and dpptri set it to j
        // if diagonal element j of the triangle is zero.  In the routines that have an info, a negative n or a step of zero is also reported through
        // it, by the position of that argument in the Fortran routine.
        // -----------------------------------------------------------------------------------------------------------------------------------------
        /// <summary>
        ///  Computes the inverse of a real symmetric positive definite
        ///  matrix a using the cholesky factorization a = u**t*u or a = l*l**t
        ///  computed by dpptrf.
        /// </summary>
        /// <param name="n"></param>
        /// <param name="ap"></param>
        /// <param name="info"></param>
        /// <remarks>
        /// With A = U'U, the inverse of A is V V', where V is the inverse of U.  dtptri puts V in place of U.  The product is then formed a column at a
        /// time, in place: when column j is reached, the triangle of order j - 1 before it has x x' added to it (dspr), where x is column j of V above
        /// the diagonal, and column j is then multiplied by its diagonal element.
        /// On entry ap holds U as dpptrf left it; on return it holds the upper triangle of the inverse of A, packed.  info is j if diagonal element j
        /// of U is zero, when there is no inverse.  jc and jj are the places in ap where column j starts and ends.
        /// </remarks>
        private static void dpptri(int n, double[] ap, out int info)
        {
            info = 0;
            if (n < 0)
                info = -2;
            if (info != 0)
            {
                info = -info;
                return;
            }
            if (n == 0)
                return;
            // The inverse V of U, in place
            dtptri(false, n, ap, out info);
            if (info > 0)
                return;
            // V V', a column at a time
            int jj = 0;
            for (int j = 1; j <= n; j++)
            {
                int jc = jj + 1;
                jj += j;
                if (j > 1)
                    dspr(j - 1, 1.0, ap, jc, 1, ap, 1);
                double ajj = ap[jj];
                int ict = jc;
                int k;
                for (k = 1; k <= j; k++)
                {
                    ap[ict] = ap[ict] * ajj;
                    ict += 1;
                }
            }
        }

        /// <summary>
        /// Solves a system of linear equations a*x = b with an upper symmetric
        /// positive definite matrix a in packed storage using the cholesky
        /// factorization a = u**t*u or a = l*l**t computed by dpptrf.
        /// </summary>
        /// <remarks>
        /// With A = U'U, A x = b is solved in two steps: U'y = b, working down, and then U x = y, working up.  ap holds U as dpptrf left it, and is not
        /// changed.  Only the first column of b is used: it holds the right-hand side on entry and the solution on return.
        /// </remarks>
        private static void dpptrs(int n, double[] ap, double[,] b, out int info)
        {
            double[] tb = new double[n + 1 ];

            info = 0;
            if (n < 0)
                info = -2;
            if (info != 0)
            {
                info = -info;
                return;
            }
            if (n == 0)
                return;

            for (int i = 1; i <= n; i++)
                tb[i] = b[i, 1];

            // U'y = b, and then U x = y
            dtpsv(false, false, n, ap, 1, tb, 1, 1, out info);
            dtpsv(true, false, n, ap, 1, tb, 1, 1, out info);

            for (int i = 1; i <= n; i++)
                b[i, 1] = tb[i];
        }

        /// <summary>
        /// Computes the cholesky factorization of an upper real symmetric positive definite matrix a stored in packed format.
        /// </summary>
        /// <remarks>
        /// A = U'U with U upper triangular, worked a column at a time.  For column j, with the columns before it done, the part above the diagonal is the
        /// solution of U'x = a, where a is that part of column j of A and U is the triangle of order j - 1 found so far (dtpsv).  The diagonal element
        /// is the square root of what is left of a(j, j) when the squares of that solution have been taken away.  If what is left is not positive the
        /// matrix is not positive definite: info is set to j, what is left is put in the diagonal position, and the routine returns.
        /// On entry ap holds A in packed form; on return it holds U.  jc and jj are the places in ap where column j starts and ends.
        /// </remarks>
        private static void dpptrf(int n, double[] ap, out int info)
        {
            info = 0;
            if (n < 0)
                info = -2;
            if (info != 0)
            {
                info = -info;
                return;
            }
            if (n == 0)
                return;
            int jj = 0;
            for (int j = 1; j <= n; j++)
            {
                int jc = jj + 1;
                jj += j;
                // Column j above the diagonal: the solution of U'x = a, with the triangle of order j - 1 found so far
                if (j > 1)
                    dtpsv(false, false, j - 1, ap, 1, ap, jc, 1, out info);
                // The diagonal element: the square root of a(j, j) less the squares of that solution
                double ddot = 0.0;
                for (int i = jc; i <= jc + j - 2; i++)
                    ddot += ap[i] * ap[i];
                double ajj = ap[jj] - ddot;
                if (ajj <= 0.0)
                {
                    ap[jj] = ajj;
                    info = j;
                    return;
                }
                ap[jj] = Math.Sqrt(ajj);
            }
        }

        /// <summary>
        /// Performs the symmetric rank 1 operation
        /// 
        ///      a := alpha*x*x' + a,
        /// 
        ///   where alpha is a real scalar, x is an n element vector and a is an
        ///   n by n upper symmetric matrix, supplied in packed form.
        /// </summary>
        /// <remarks>
        /// x starts at x[idx] and the matrix at ap[idap].  x and ap may be the same array, as they are when dpptri calls this with a column of the
        /// matrix as x.  Nothing is reported if n is negative or incx is zero: the routine returns with nothing done.
        /// </remarks>
        private static void dspr(int n, double alpha, double[] x, int idx, int incx, double[] ap, int idap)
        {
            int info = 0;
            if (n < 0)
                info = 2;
            else if (incx == 0)
                info = 5;
            if (info != 0)
                return;
            if (n == 0 || alpha == 0.0)
                return;
            // A column at a time: column j of the upper triangle gains alpha x[j] times the elements of x up to j.  kk is the place where column j starts.
            int kx = incx <= 0 ? idx - (n - 1) * incx : idx;
            int kk = idap;
            int jx = kx;
            for (int j = 1; j <= n; j++)
            {
                if (x[jx] != 0.0)
                {
                    double temp = alpha * x[jx];
                    int ix = kx;
                    for (int k = kk; k < kk + j; k++)
                    {
                        ap[k] = ap[k] + x[ix] * temp;
                        ix += incx;
                    }
                }
                jx += incx;
                kk += j;
            }
        }

        /// <summary>
        /// Solves one of the systems of equations
        /// 
        ///      a*x = b,   or   a'*x = b,
        /// 
        ///   where b and x are n element vectors and a is an n by n unit, or
        ///   non-unit, upper triangular matrix, supplied in packed form.
        /// 
        ///   no test for singularity or near-singularity is included in this
        ///   routine. such tests must be performed before calling this routine.
        /// </summary>
        /// <remarks>
        /// ntrans true solves U x = b, by back substitution from the last element up; ntrans false solves U'x = b, by forward substitution from the first
        /// element down.  x holds b on entry and the solution on return.  x and ap may be the same array: dpptrf solves for a column of the factor that
        /// lies in ap itself.
        /// </remarks>
        private static void dtpsv(bool ntrans, bool udiag, int n, double[] ap, int idap, double[] x, int idx, int incx, out int info)
        {
            info = 0;
            if (n < 0)
                info = 4;
            else if (incx == 0)
                info = 7;
            if (info != 0)
                return;
            if (n == 0)
                return;

            int kx = incx <= 0 ? idx - (n - 1) * incx : idx;
            if (ntrans)
            {
                // U x = b: x[j] is found, from the last up, and its multiple of column j is then taken from the elements of x above it.  kk is the place
                // of the diagonal element of column j.
                int kk = idap + n * (n + 1) / 2 - 1;
                int jx = kx + (n - 1) * incx;
                for (int j = n; j >= 1; j--)
                {
                    if (x[jx] != 0.0)
                    {
                        if (!udiag)
                            x[jx] = x[jx] / ap[kk];
                        double temp = x[jx];
                        int ix = jx;
                        for (int k = kk - 1; k >= kk - j + 1; k--)
                        {
                            ix -= incx;
                            x[ix] = x[ix] - temp * ap[k];
                        }
                    }
                    jx -= incx;
                    kk -= j;
                }
            }
            else
            {
                // U'x = b: x[j] is found, from the first down, from the elements of column j above the diagonal and the elements of x found already.  kk
                // is the place where column j starts.
                int kk = idap;
                int jx = kx;
                for (int j = 1; j <= n; j++)
                {
                    double temp = x[jx];
                    int ix = kx;
                    for (int k = kk; k <= kk + j - 2; k++)
                    {
                        temp -= ap[k] * x[ix];
                        ix += incx;
                    }
                    if (!udiag)
                        temp /= ap[kk + j - 1];
                    x[jx] = temp;
                    jx += incx;
                    kk += j;
                }
            }

        }

        /// <summary>
        /// Performs one of the matrix-vector operations
        /// 
        ///      x := a*x,   or   x := a'*x,
        /// 
        ///   where x is an n element vector and  a is an n by n unit, or non-unit,
        ///   upper triangular matrix, supplied in packed form.
        /// </summary>
        /// <remarks>
        /// ntrans true forms U x, working from the first element; ntrans false forms U'x, working from the last.  The product replaces x.  x and ap may
        /// be the same array: dtptri multiplies a column of the matrix that lies in ap itself.
        /// </remarks>
        private static void dtpmv(bool ntrans, bool udiag, int n, double[] ap, int idap, double[] x, int idx, int incx, out int info)
        {
            info = 0;
            if (n < 0)
                info = 4;
            else if (incx == 0)
                info = 7;
            if (info != 0)
                return;
            if (n == 0)
                return;
            int kx = incx <= 0 ? idx - (n - 1) * incx : idx;

            if (ntrans)
            {
                // U x: x[j] times column j is added into the elements of x above it, and x[j] is then multiplied by the diagonal element.  kk is the place
                // where column j starts.
                int kk = idap;
                int jx = kx;
                for (int j = 1; j <= n; j++)
                {
                    if (x[jx] != 0.0)
                    {
                        double temp = x[jx];
                        int ix = kx;
                        for (int k = kk; k <= kk + j - 2; k++)
                        {
                            x[ix] = x[ix] + temp * ap[k];
                            ix += incx;
                        }
                        if (!udiag)
                            x[jx] = x[jx] * ap[kk + j - 1];
                    }
                    jx += incx;
                    kk += j;
                }
            }
            else
            {
                // U'x: x[j] becomes the sum of the products of column j with the elements of x up to j.  kk is the place of the diagonal element of column j.
                int kk = idap + n * (n + 1) / 2 - 1;
                int jx = kx + (n - 1) * incx;
                for (int j = n; j >= 1; j--)
                {
                    double temp = x[jx];
                    int ix = jx;
                    if (!udiag)
                        temp *= ap[kk];
                    for (int k = kk - 1; k >= kk - j + 1; k--)
                    {
                        ix -= incx;
                        temp += ap[k] * x[ix];
                    }
                    x[jx] = temp;
                    jx -= incx;
                    kk -= j;
                }
            }
        }

        /// <summary>
        /// Computes the inverse of a real upper triangular matrix a stored in packed format.
        /// </summary>
        /// <remarks>
        /// The inverse V of an upper triangular U is upper triangular, and is found a column at a time.  The diagonal element of column j is the
        /// reciprocal of that of U.  The part above it is minus that reciprocal times V u, where V is the inverse of order j - 1 found so far (dtpmv) and
        /// u is the part of column j of U above the diagonal.  On return V has replaced U in ap.  info is j if diagonal element j of U is zero, when
        /// nothing has been changed.
        /// </remarks>
        private static void dtptri(bool udiag, int n, double[] ap, out int info)
        {
            info = 0;
            if (n < 0)
                info = -3;
            if (info != 0)
            {
                info = -info;
                return;
            }
            // There is no inverse if a diagonal element is zero: info is left at its place
            if (!udiag)
            {
                int jj = 0;
                for (info = 1; info <= n; info++)
                {
                    jj += info;
                    if (ap[jj] == 0.0)
                        return;
                }
                info = 0;
            }
            // A column at a time: jc is the place where column j starts
            int jc = 1;
            for (int j = 1; j <= n; j++)
            {
                double ajj;
                if (!udiag)
                {
                    ap[jc + j - 1] = 1.0 / ap[jc + j - 1];
                    ajj = -ap[jc + j - 1];
                }
                else
                {
                    ajj = -1.0;
                }
                dtpmv(true, udiag, j - 1, ap, 1, ap, jc, 1, out info);
                int ict = jc;
                int k;
                for (k = 1; k < j; k++)
                {
                    ap[ict] = ap[ict] * ajj;
                    ict += 1;
                }
                jc += j;
            }
        }
    }
}

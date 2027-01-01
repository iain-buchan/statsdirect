using System;
using System.Collections.Generic;
using System.Linq;

using StatsDirect.Numerics;
using StatsDirect.Data;
using StatsDirect.Templates;
using StatsDirect.Utilities;

namespace StatsDirect.Builtins
{
    /// <summary>
    /// The reports of the Analysis of Variance menu: the one way, two way (randomized blocks), replicated two way, fully nested
    /// and Latin square analyses, the crossover trial, the comparisons that follow an analysis (Bonferroni, Tukey, Scheffe,
    /// Newman-Keuls and Dunnett), the equality of variance tests, and the means of a nested analysis; and the analysis of
    /// agreement, which the Agreement menu shows. Most of the working arrays are used from element 1, as the comments of the
    /// routines say. A confidence level that is not above 0 and below 1 is taken as 95% (XLevel).
    /// </summary>
    public static class Anova
    {
        ///  <summary>
        ///  The sums of squares of a fully nested analysis, whose subgroups may be of unequal sizes: y, from element 1, holds the
        ///  observations subgroup after subgroup and group after group, nobs[1..L] the size of each subgroup, and the frame says
        ///  how many subgroups each group has. ngp and gbar are the size and mean of each group, sgbar the mean of each subgroup,
        ///  gm the grand mean; ss[1] is the sum of squares between the groups, the sum of n (gbar - gm)^2, ss[2] between the
        ///  subgroups within the groups, the sum of n (sgbar - gbar)^2, ss[3] within the subgroups and ss[4] the total, with idf
        ///  their degrees of freedom k - 1, L - k, N - L and N - 1; f[1] is the mean square of the groups over that of the
        ///  residual and f[2] that of the subgroups over the residual, with their P values in fp. fault is true with fewer than
        ///  two groups, a subgroup without observations, sizes that do not add up, a total of 0 or a residual of 0.
        ///  </summary>
        private static void XTwoHier(DataFrame2D frame, double[] y, int N, int[] nobs, int L, ref int[] ngp, ref double[] gbar, ref double[] sgbar, ref double gm, ref double[] ss, ref int[] idf, ref double[] f, ref double[] fp, out bool fault)
        {
            fault = true;
            if (frame.VariableCount < 2)
                return;

            //  Check the expected number of subgroups
            int lsum = 0;
            for (int i = 0; i < frame.VariableCount; i++)
                lsum += frame.Variables[i].Count;
            if (lsum != L)
                return;

            //  Check the expected number of observations
            int nsum = 0;
            for (int i = 1; i <= L; i++)
            {
                if (nobs[i] <= 0)
                    return;
                nsum += nobs[i];
            }
            if (nsum != N)
                return;

            int nlo = 1;
            int nsub = 0;
            double ydd = 0.0;
            double s4 = 0.0;

            ngp = new int[frame.VariableCount + 1];
            gbar = new double[frame.VariableCount + 1];
            for (int i = 0; i < frame.VariableCount; i++)
            {
                int ngpi = 0;
                double yid = 0.0;
                for (int j = 0; j < frame.Variables[i].Count; j++)
                {
                    double yij = 0.0;
                    nsub += 1;
                    int nij = nobs[nsub];
                    ngpi += nij;
                    int nhi = nlo + nij - 1;
                    for (int M = nlo; M <= nhi; M++)
                    {
                        double yy = y[M];
                        ydd += yy;
                        yid += yy;
                        yij += yy;
                    }
                    sgbar[nsub] = yij / Convert.ToDouble(nij);
                    nlo += nij;
                }
                ngp[i + 1] = ngpi;
                gbar[i + 1] = yid / Convert.ToDouble(ngpi);
            }

            gm = ydd / Convert.ToDouble(N);
            //  each mean is corrected by the mean of the deviations from it, which is the rounding of the first pass when the
            //  values are large beside their spread (values of about a million that differ by units had the sums of squares
            //  between the groups and between the subgroups off by a part in ten thousand million)
            double left = 0.0;
            for (int i = 1; i <= N; i++)
                left += y[i] - gm;
            gm += left / Convert.ToDouble(N);
            nlo = 1;
            nsub = 0;
            for (int i = 0; i < frame.VariableCount; i++)
            {
                int gfirst = nlo;
                for (int j = 0; j < frame.Variables[i].Count; j++)
                {
                    nsub += 1;
                    int nij = nobs[nsub];
                    double sleft = 0.0;
                    for (int M = nlo; M <= nlo + nij - 1; M++)
                        sleft += y[M] - sgbar[nsub];
                    sgbar[nsub] += sleft / Convert.ToDouble(nij);
                    nlo += nij;
                }
                double gleft = 0.0;
                for (int M = gfirst; M < nlo; M++)
                    gleft += y[M] - gbar[i + 1];
                gbar[i + 1] += gleft / Convert.ToDouble(ngp[i + 1]);
            }
            for (int i = 1; i <= N; i++)
            {
                double z = y[i] - gm;
                s4 += z * z;
            }
            //  a sum of squares that is only the rounding of the means is 0
            double reach = Rounding.Reach(Rounding.Largest(y, 1, N));
            s4 = Rounding.SumOfSquares(s4, N, reach);

            for (int i = 1; i <= 4; i++)
                ss[i] = 0.0;
            if (s4 <= 0.0)
                return;

            double S1 = 0.0;
            double S2 = 0.0;
            nsub = 0;

            for (int i = 0; i < frame.VariableCount; i++)
            {
                double z = gbar[i + 1] - gm;
                S1 += z * z * Convert.ToDouble(ngp[i + 1]);
                for (int j = 0; j < frame.Variables[i].Count; j++)
                {
                    nsub += 1;
                    z = sgbar[nsub] - gbar[i + 1];
                    S2 += z * z * Convert.ToDouble(nobs[nsub]);
                }
            }

            //  the residual from the deviations about the subgroup means (it was the total less the other sums of squares, which
            //  loses figures when the values are large beside their spread)
            double S3 = 0.0;
            nlo = 1;
            for (int i = 1; i <= L; i++)
            {
                for (int M = nlo; M <= nlo + nobs[i] - 1; M++)
                {
                    double z = y[M] - sgbar[i];
                    S3 += z * z;
                }
                nlo += nobs[i];
            }
            ss[1] = Rounding.SumOfSquares(S1, N, reach);
            ss[2] = Rounding.SumOfSquares(S2, N, reach);
            ss[3] = Rounding.SumOfSquares(S3, N, reach);
            ss[4] = s4;

            idf[1] = frame.VariableCount - 1;
            idf[2] = L - frame.VariableCount;
            idf[3] = N - L;
            idf[4] = N - 1;
            if (ss[3] <= 0.0)
                return;

            double fden = ss[3] / Convert.ToDouble(idf[3]);
            for (int i = 1; i <= 2; i++)
            {
                double ff = ss[i] / Convert.ToDouble(idf[i]);
                f[i] = ff / fden;
                fp[i] = PDF.fvalp(f[i], Convert.ToDouble(idf[i]), Convert.ToDouble(idf[3]));
            }
            fault = false;
        }

        /// <summary>
        /// The sums of squares of a two way table y[k, i, j] of nm repeats in nr rows and nc columns: between the rows,
        /// nc nm times the sum of (row mean - grand mean)^2; between the columns, nr nm times the same for the columns; the
        /// interaction, nm times the sum over the cells of (cell mean - row mean - column mean + grand mean)^2; the total,
        /// the sum of (y - grand mean)^2; and the residual, which is the sum of squares within the cells when there are
        /// repeats and the interaction when there are none (randomized blocks). The degrees of freedom go with them, and col
        /// returns the column means from element 0, for the comparisons that follow. fault is 1 with fewer than two rows or
        /// columns or no repeat, and 2 with a total of 0. The means and sums of squares are of the values less the first value,
        /// about which they are the same, so that values that are large beside their spread keep their figures.
        /// </summary>
        private static void XTwoWay(double[,,] y, out double[] col, int nr, int nc, int nm, out double ssrow, out double sscol, out double ssint, out double sstot, out double ssres, out int dfrow, out int dfcol, out int dfint, out int dftot, out int dfres, out int fault)
        {
            fault = 1;
            if (nr <= 1 || nc <= 1 || nm < 1)
            {
                ssrow = Constant.MISSING;
                sscol = Constant.MISSING;
                ssint = Constant.MISSING;
                sstot = Constant.MISSING;
                ssres = Constant.MISSING;
                dfrow = 0;
                dfcol = 0;
                dfint = 0;
                dftot = 0;
                dfres = 0;
                col = null;
                return;
            }
            double dnr = Convert.ToDouble(nr);
            double dnc = Convert.ToDouble(nc);
            double dnm = Convert.ToDouble(nm);
            // The means and the sums of squares are of the values less the first value: the sums of squares are the same about
            // any centre, and values that are large beside their spread (1e12 differing by units) keep their figures, which the
            // sums of the values as they are lost; the column means are put back at the end
            double shift = y[1, 1, 1];
            double largest = 0.0;   //  of the values as they are, whose rounding the differences from the first value have
            double[,] cell = new double[nr + 1, nc + 1];
            double[] row = new double[nr + 1];
            col = new double[nc + 1];
            for (int i = 1; i <= nr; i++)
            {
                for (int j = 1; j <= nc; j++)
                {
                    cell[i, j] = Rounding.Mean(nm, k => y[k, i, j] - shift);
                    for (int k = 1; k <= nm; k++)
                        largest = Math.Max(largest, Math.Abs(y[k, i, j]));
                }
                row[i] = Rounding.Mean(nc, j => cell[i, j]);
            }
            double gm = Rounding.Mean(nr, i => row[i]);
            sscol = 0.0;
            ssrow = 0.0;
            ssint = 0.0;
            sstot = 0.0;
            for (int j = 1; j <= nc; j++)
            {
                double mean = Rounding.Mean(nr, i => cell[i, j]);
                col[j] = mean;
                sscol += (mean - gm) * (mean - gm);
            }
            double within = 0.0;   //  the sum of squares within the cells, from the deviations about the cell means
            for (int i = 1; i <= nr; i++)
            {
                ssrow += (row[i] - gm) * (row[i] - gm);
                for (int j = 1; j <= nc; j++)
                {
                    ssint += (cell[i, j] - (row[i] - gm) - col[j]) * (cell[i, j] - (row[i] - gm) - col[j]);
                    for (int k = 1; k <= nm; k++)
                    {
                        double v = y[k, i, j] - shift;
                        sstot += (v - gm) * (v - gm);
                        within += (v - cell[i, j]) * (v - cell[i, j]);
                    }
                }
            }
            //  a sum of squares that is only the rounding of the means is 0
            double reach = Rounding.Reach(largest);
            ssrow = Rounding.SumOfSquares(ssrow, nr, reach);
            sscol = Rounding.SumOfSquares(sscol, nc, reach);
            ssint = Rounding.SumOfSquares(ssint, dnr * dnc, reach);
            within = Rounding.SumOfSquares(within, dnm * dnr * dnc, reach);
            sstot = Rounding.SumOfSquares(sstot, dnm * dnr * dnc, reach);
            fault = 2;
            if (sstot <= 0.0)
            {
                ssrow = Constant.MISSING;
                sscol = Constant.MISSING;
                ssint = Constant.MISSING;
                sstot = Constant.MISSING;
                ssres = Constant.MISSING;
                dfrow = 0;
                dfcol = 0;
                dfint = 0;
                dftot = 0;
                dfres = 0;
                return;
            }
            ssrow = dnc * dnm * ssrow;
            sscol = dnr * dnm * sscol;
            ssint = dnm * ssint;
            // sstot = sstot; 
            //  with repeats the residual is the sum of squares within the cells (it was the total less the other sums of squares,
            //  which loses figures when the values are large beside their spread); without repeats it is the interaction
            ssres = nm == 1 ? ssint : within;
            dfrow = nr - 1;
            dfcol = nc - 1;
            dfint = (nr - 1) * (nc - 1);
            dfres = (nm - 1) * nr * nc;
            dftot = nm * nr * nc - 1;
            if (nm == 1)
            {
                dfres = dfint;
            }
            for (int j = 1; j <= nc; j++)
                col[j - 1] = col[j] + shift;
            fault = 0;
        }

        /// <summary>
        /// Tie test for XAgreeKendall: the means and standard deviations compared are computed values,
        /// so two values that agree to a relative tolerance of 1e-12 are treated as tied, as are two that differ by no more than
        /// the tolerance given, which is for values whose rounding error is not in proportion to their own size
        /// </summary>
        private static bool XAgreeTied(double a, double b, double tolerance = 0.0)
        {
            return a == b || Math.Abs(a - b) <= Math.Max(tolerance, 1e-12 * Math.Max(Math.Abs(a), Math.Abs(b)));
        }

        /// <summary>
        /// Gives calculated values consistent tie groups. A tolerance comparison
        /// alone is not transitive: a can be near b and b near c while a is not
        /// near c. Anchoring each sorted group at its first value makes ranking
        /// and tie-count variance use the same equivalence relation, independent
        /// of the order in which the subjects were supplied.
        /// </summary>
        private static void XAgreeCanonicalTies(double[] values, int count, double tolerance = 0.0)
        {
            if (count < 2)
                return;
            int[] order = new int[count];
            for (int i = 0; i < count; i++)
                order[i] = i + 1;
            Array.Sort(order, (a, b) => values[a].CompareTo(values[b]));
            double anchor = values[order[0]];
            for (int i = 1; i < count; i++)
            {
                int at = order[i];
                if (XAgreeTied(anchor, values[at], tolerance))
                    values[at] = anchor;
                else
                    anchor = values[at];
            }
        }

        /// <summary>
        /// Records a tied value so that each tie group is credited once (cf. RptKendall); returns false if already recorded
        /// </summary>
        /// <param name="v">tied value</param>
        /// <param name="tv">1-based list of tie group values already counted</param>
        /// <param name="tvn">number of values in tv</param>
        private static bool XAgreeNewTie(double v, double[] tv, ref int tvn, double tolerance = 0.0)
        {
            for (int n = 1; n <= tvn; n++)
            {
                if (XAgreeTied(v, tv[n], tolerance))
                    return false;
            }
            tvn += 1;
            tv[tvn] = v;
            return true;
        }

        /// <summary>
        /// Kendall's rank correlation between two lists of calculated values, with its two sided P value: used for the standard deviation
        /// of each subject against its mean in the analysis of agreement, and in meta-analysis.
        /// Every pair of points is looked at.  A pair is concordant if the point with the greater x has the greater y, discordant if it
        /// has the lesser y, and tied in x or in y if the two values are the same (see XAgreeTied).  The score S is the number of
        /// concordant pairs less the number of discordant pairs, and tau is S over the number of pairs, n (n - 1) / 2.  With ties the
        /// divisor is the square root of (the pairs not tied in x) times (the pairs not tied in y), which gives tau b.
        /// Without ties P is from the distribution of S over all the orderings (kendp: by counting them up to 50 points, by a series
        /// beyond).  With ties it is from the normal distribution, with the variance of S that allows for ties and with S brought 1
        /// nearer to zero for continuity.
        /// </summary>
        /// <param name="host">Where progress is shown.</param>
        /// <param name="ssd">The first list (x), from element lowerBound.</param>
        /// <param name="av">The second list (y), from element lowerBound.</param>
        /// <param name="lowerBound">The element at which the lists start.</param>
        /// <param name="rx">The number of points.  A point with a missing value in either list is left out.</param>
        /// <param name="tau">On return tau, or tau b if there are ties; missing if it cannot be calculated.</param>
        /// <param name="p2">On return, the two sided P value.</param>
        /// <param name="isLowPower">On return, true if there are fewer than 11 points.</param>
        /// <param name="isTauB">On return, true if there are ties.</param>
        /// <param name="xTolerance">Two values of x that differ by no more than this are tied, whatever their size.</param>
        public static void XAgreeKendall(IProgressBarHost host, double[] ssd, double[] av, int lowerBound, ref int rx, out double tau, out double p2, out bool isLowPower, out bool isTauB, double xTolerance = 0.0)
        {
            int nxx = 0; int ls = 0;
            double sigat1 = 0; double sigat2 = 0; double sigat3 = 0;
            double sigbt1 = 0; double sigbt2 = 0; double sigbt3 = 0;
            double ps; double s = 0; double varf = 0;
            double hn = 0;
            //  Note: x and y are 1-based
            double[] x = new double[rx + 1];
            double[] y = new double[rx + 1];
            tau = Constant.MISSING;
            p2 = Constant.MISSING;
            isLowPower = false;
            isTauB = false;
            bool fault = true;
            double siga = 0;
            double sigb = 0;
            double p = 0;
            double q = 0;
            int nx = 0;
            for (int n = lowerBound; n < rx + lowerBound; n++)
            {
                if (ssd[n] != Constant.MISSING && av[n] != Constant.MISSING)
                {
                    nx += 1;
                    x[nx] = ssd[n];
                    y[nx] = av[n];
                }
            }
            // x/y are private copies. The actual means and standard deviations
            // passed to the plots retain their original values and subject order.
            XAgreeCanonicalTies(x, nx, xTolerance);
            XAgreeCanonicalTies(y, nx);
            try
            {
                if (nx >= 2)
                {
                    nxx = nx;
                    double gd = nxx - 1;
                    //  Tie group values already counted (1-based), so each tie group is credited once
                    double[] xtv = new double[nxx + 1];
                    double[] ytv = new double[nxx + 1];
                    int xtvn = 0;
                    int ytvn = 0;
                    using (IProgressBar progress = host.StartProgress("Calculating Kendall", true))
                    {
                        int pn;
                        for (pn = 1; pn < nxx; pn++)
                        {
                            if (progress.Update(Convert.ToDouble(pn) / gd))
                                return;

                            int xtie = 0;
                            int ytie = 0;
                            for (int N = pn + 1; N <= nxx; N++)
                            {
                                bool xTied = XAgreeTied(x[pn], x[N], xTolerance);
                                bool yTied = XAgreeTied(y[pn], y[N]);
                                if (!xTied && !yTied)
                                {
                                    if ((x[pn] > x[N] && y[pn] > y[N]) || (x[pn] < x[N] && y[pn] < y[N]))
                                        p += 1.0;
                                    if ((x[pn] > x[N] && y[pn] < y[N]) || (x[pn] < x[N] && y[pn] > y[N]))
                                        q += 1.0;
                                }
                                if (xTied)
                                    xtie += 1;
                                if (yTied)
                                    ytie += 1;
                            }
                            // the point pn and the points after it with the same x make a group of cnt tied values.  A group is counted
                            // once, when the first of its points is met (then cnt is the size of the whole group): it has
                            // cnt (cnt - 1) / 2 tied pairs, and adds to the three sums over the groups that the variance of S needs
                            int cnt = xtie + 1;
                            if (cnt > 1 && XAgreeNewTie(x[pn], xtv, ref xtvn, xTolerance))
                            {
                                siga += cnt * (cnt - 1) / 2.0;
                                sigat1 += cnt * (cnt - 1);
                                sigat2 += cnt * (cnt - 1) * (cnt - 2);
                                sigat3 += cnt * (cnt - 1) * (2 * cnt + 5);
                            }
                            cnt = ytie + 1;
                            if (cnt > 1 && XAgreeNewTie(y[pn], ytv, ref ytvn))
                            {
                                sigb += cnt * (cnt - 1) / 2.0;
                                sigbt1 += cnt * (cnt - 1);
                                sigbt2 += cnt * (cnt - 1) * (cnt - 2);
                                sigbt3 += cnt * (cnt - 1) * (2 * cnt + 5);
                            }
                        }
                    }
                    s = p - q;
                    double xn = nx;
                    hn = xn * (xn - 1.0) / 2.0;
                    // the variance of S when there is no association.  Without ties it is n (n - 1) (2n + 5) / 18.  With groups of t
                    // values tied in x and of u values tied in y it is
                    //   [n (n - 1) (2n + 5) - sum of t (t - 1) (2t + 5) - sum of u (u - 1) (2u + 5)] / 18
                    //   + [sum of t (t - 1) (t - 2)] [sum of u (u - 1) (u - 2)] / [9 n (n - 1) (n - 2)]
                    //   + [sum of t (t - 1)] [sum of u (u - 1)] / [2 n (n - 1)]
                    double tievar1 = (xn * (xn - 1.0) * (2.0 * xn + 5.0) - sigat3 - sigbt3) / 18.0;
                    double tievar2 = sigat2 * sigbt2 / (9.0 * xn * (xn - 1.0) * (xn - 2.0));
                    double tievar3 = sigat1 * sigbt1 / (2.0 * xn * (xn - 1.0));
                    double tievar = tievar1 + tievar2 + tievar3;
                    double kendvar = xn * (xn - 1.0) * (2.0 * xn + 5.0) / 18.0;
                    if (siga != 0 || sigb != 0)
                        varf = tievar;
                    else
                        varf = kendvar;
                }
            }
            catch (Exception ex)
            {
                throw new TemplateOperationCancelledException(ex);
            }

            bool wasException = false;
            try
            {
                isTauB = siga != 0 || sigb != 0;
                if (isTauB)
                {
                    //  Every value of one variable tied: tau b is undefined
                    double denom = (hn - siga) * (hn - sigb);
                    if (denom <= 0.0)
                        throw new ArithmeticException("Kendall's tau b is undefined");
                    tau = s / Math.Sqrt(denom);
                }
                else
                    tau = s / Math.Sqrt(hn * hn);
                fault = false;
                ls = Convert.ToInt32(s);
            }
            catch (Exception)
            {
                wasException = true;
            }
            if (wasException)
            {
                ps = Constant.MISSING;
            }
            else
            {
                //  kendp gives P(S' >= ls), including ls, and the distribution of S is symmetric about zero, so the tail at and beyond a negative score is P(S' >= -ls).
                //  Folding P(S' >= ls) with its complement instead left the observed score out of that tail, so P was too small whenever tau was negative.
                ps = MathDbl.kendp(Math.Abs(ls), nxx, out fault);
                if (fault)
                    ps = Constant.MISSING;
            }
            if (wasException)
            {
                p2 = Constant.MISSING;
            }
            else if (ps == Constant.MISSING || fault || siga != 0 || sigb != 0)
            {
                //  the continuity correction moves |S| towards zero, never past it, so a score of zero keeps P = 1
                double kzc = Math.Max(0.0, Math.Abs(s) - 1.0) / Math.Sqrt(varf);
                double pvs = 1.0 - PDF.alnorm(kzc);
                if (pvs > 1.0 - pvs)
                    pvs = 1.0 - pvs;
                p2 = pvs * 2;
            }
            else
            {
                p2 = Math.Min(1.0, ps * 2);
            }
            isLowPower = nxx < 11;
        }

        /// <summary>
        /// Agreement of two or more measurements of the same quantity on each of a number of subjects: the columns are the measurements
        /// and the rows the subjects, and a row with a missing value is left out.  The report gives
        /// - for two columns, the limits of agreement: the mean of the differences between the two, plus and minus the normal deviate
        ///   of the confidence level times the standard deviation of the differences;
        /// - the intraclass correlation coefficient, from the one way analysis of variance in which the subjects are the groups;
        /// - the within-subjects standard deviation, which is the square root of the mean of the subjects' variances, and the
        ///   repeatability, root 2 times the normal deviate times that standard deviation: the size that the difference between two
        ///   measurements of a subject stays within for the given proportion of pairs of measurements;
        /// - Kendall's rank correlation of the subjects' standard deviations with their means, which shows whether the error of
        ///   measurement changes with the size of what is measured.
        /// The mean, standard deviation and greatest difference of each subject are passed on for the plots.
        /// </summary>
        /// <param name="host">Where progress is shown.</param>
        /// <param name="parameters">"data": the columns of measurements; "ci": the confidence level.</param>
        public static StepOutput RptAgreement(IProgressBarHost host, ParameterBag parameters)
        {
            double sum;
            double sumvr = 0;
            double tot = 0;
            double scale = 0;

            double GAMMA = parameters["ci"].AsDouble;
            if (GAMMA <= 0)
                return null;

            DataFrame frame = parameters["data"].AsDataFrame;
            int rows = frame.Variables[0].Length;
            int cols = frame.VariableCount;
            double[][] ARR2 = new double[cols][];
            for (int c = 0; c < cols; c++)
                ARR2[c] = ((DoubleVariable)frame.Variables[c]).Data;

            double[] av = new double[rows + 1];
            double[] mxd = new double[rows + 1];
            double[] xd = new double[rows + 1];
            double[] vr = new double[rows + 1];
            double[] ssd = new double[rows + 1];
            double[] xxm = new double[rows + 1];

            // Get Min, Max range (into xd) for all rows
            // For each subject with all its measurements (they are numbered from 0 to rx - 1 as they are met):
            //   mxd  the difference between two of its measurements that is greatest in size, an earlier column less a later one;
            //   xd   that difference over the number of pairs of columns: with two columns, the first less the second;
            //   av, vr and ssd  the mean, variance and standard deviation of its measurements;
            //   xxm  the sum of the sizes of the differences of its measurements from their mean.
            int rx = 0;
            for (int r = 0; r < rows; r++)
            {
                bool ok = true;
                for (int c = 0; c < cols; c++)
                {
                    if (ARR2[c][r] == Constant.MISSING)
                        ok = false;
                }
                if (ok)
                {
                    double mx = ARR2[0][r] - ARR2[1][r];
                    int cnt = 0;
                    for (int c = 0; c < cols - 1; c++)
                    {
                        for (int j = c + 1; j < cols; j++)
                        {
                            double xq = ARR2[c][r] - ARR2[j][r];
                            if (Math.Abs(xq) > Math.Abs(mx))
                                mx = xq;
                            cnt++;
                        }
                    }
                    xd[rx] = mx / cnt;
                    mxd[rx] = mx;
                    sum = 0;
                    for (int c = 0; c < cols; c++)
                    {
                        sum += ARR2[c][r];
                        if (Math.Abs(ARR2[c][r]) > scale)
                            scale = Math.Abs(ARR2[c][r]);
                    }
                    // the mean of one value throughout is that value, which rounding of the sum can miss
                    double avg = Enumerable.Range(1, cols - 1).All(c => ARR2[c][r] == ARR2[0][r]) ? ARR2[0][r] : sum / Convert.ToDouble(cols);
                    double sumsqdev = 0;
                    for (int c = 0; c < cols; c++)
                    {
                        if (Math.Abs(sumsqdev) > 1.0E+300)
                        {
                            sumsqdev = Constant.MISSING;
                            break;
                        }
                        sumsqdev += (ARR2[c][r] - avg) * (ARR2[c][r] - avg);
                    }
                    if (sumsqdev == Constant.MISSING)
                        vr[rx] = Constant.MISSING;
                    else
                        vr[rx] = sumsqdev / Convert.ToDouble(cols - 1);
                    ssd[rx] = Math.Sqrt(vr[rx]);
                    sumvr += vr[rx];
                    av[rx] = avg;
                    tot += xd[rx];
                    for (int c = 0; c < cols; c++)
                        xxm[rx] += Math.Abs(ARR2[c][r] - av[rx]);
                    rx++;
                }
            }
            double meanvr = sumvr / rx;
            double mean = tot / rx;
            // the sum of squares of the differences is taken about their mean: taken as the sum of the squares less the square of the sum over
            // n, it loses its figures when the differences are large beside their spread
            double ss = 0.0;
            for (int r = 0; r < rx; r++)
                ss += (xd[r] - mean) * (xd[r] - mean);
            ss = Rounding.SumOfSquares(ss, rx, Rounding.Reach(scale));
            double sd = Math.Sqrt(ss / (rx - 1));
            double z = PDF.gauinv(1 - (1 - GAMMA) / 2);
            // create temp variable for copying values 
            double[] transTemp0 = new double[rx];
            Array.Copy(av, transTemp0, Math.Min(av.Length, transTemp0.Length));
            av = transTemp0;
            // create temp variable for copying values 
            double[] transTemp1 = new double[rx];
            Array.Copy(mxd, transTemp1, Math.Min(mxd.Length, transTemp1.Length));
            mxd = transTemp1;
            // xd not used from here
            // double[] transTemp2 = new double[rx]; 
            // Array.Copy( xd, transTemp2, Math.Min( xd.Length, transTemp2.Length ) ); 
            // xd = transTemp2; 
            // vr not used from here
            // double[] transTemp3 = new double[rx]; 
            // Array.Copy( vr, transTemp3, Math.Min( vr.Length, transTemp3.Length ) ); 
            // vr = transTemp3; 
            // create temp variable for copying values 
            double[] transTemp4 = new double[rx];
            Array.Copy(ssd, transTemp4, Math.Min(ssd.Length, transTemp4.Length));
            ssd = transTemp4;
            // create temp variable for copying values 
            double[] transTemp5 = new double[rx];
            Array.Copy(xxm, transTemp5, Math.Min(xxm.Length, transTemp5.Length));
            xxm = transTemp5;
            // the variance of the difference between two measurements of a subject is twice the variance within subjects, which is
            // where the root 2 of the repeatability comes from
            double wssd = Math.Sqrt(meanvr);
            double rep = Math.Sqrt(2) * z * wssd;
            // cit is the normal deviate of the confidence level again, and P0 is 1 less the confidence level
            MathDbl.civ(0, out double cit, GAMMA, out double P0);
            double lla = mean - cit * sd;
            double ula = mean + cit * sd;
            // the sum of squares between subjects, for the intraclass correlation, from the means of the subjects (the complete rows) about
            // the grand mean: sums of squares taken about zero lose their figures when the values are large beside their spread
            double grand = 0.0;
            for (int r = 0; r < rx; r++)
                grand += av[r];
            grand /= rx;
            double ssgroup = 0.0;
            for (int r = 0; r < rx; r++)
                ssgroup += (av[r] - grand) * (av[r] - grand);
            ssgroup = cols * Rounding.SumOfSquares(ssgroup, rx, Rounding.Reach(scale));
            string tlist = string.Empty;
            for (int c = 0; c < cols; c++)
            {
                if (c > 0)
                    tlist += ", ";
                tlist += frame.Variables[c].Title;
            }
            double m = cols;
            //  One-way random effects ANOVA estimator ICC(1) = (MSB - MSW) / (MSB + (m - 1) MSW)
            //  with the exact F-based confidence interval (Shrout & Fleiss 1979; McGraw & Wong 1996)
            //  MSB is the mean square between subjects, m times the sum of squares of the subjects' means about the grand mean over
            //  n - 1, and MSW the mean square within subjects, on n (m - 1) degrees of freedom; m is the number of measurements of
            //  each subject.  The coefficient is the share of the variance of a single measurement that is between subjects
            double n = rx;
            double icc_df1 = n - 1.0;
            double icc_df2 = n * (m - 1.0);
            double msb = ssgroup / icc_df1;
            // the mean square within subjects is the mean of the subjects' variances, each of them taken about the subject's own mean
            double msw = meanvr;
            double icc = (msb - msw) / (msb + (m - 1.0) * msw);
            double fratio = msb / msw;
            //  PDF.ffromp(dfd, dfn, p) returns the F quantile whose upper tail area is p
            double fupper = PDF.ffromp(icc_df2, icc_df1, (1.0 - GAMMA) / 2.0);
            double flower = PDF.ffromp(icc_df2, icc_df1, 1.0 - (1.0 - GAMMA) / 2.0);
            //  F = MSB / MSW over the upper and the lower quantile of F gives the limits of the ratio that F estimates, and
            //  (ratio - 1) / (ratio + m - 1) turns each into a limit of the coefficient, which can be no less than -1 / (m - 1)
            double icc_lcl = (fratio / fupper - 1.0) / (fratio / fupper + m - 1.0);
            double icc_ucl = (fratio / flower - 1.0) / (fratio / flower + m - 1.0);
            double icc_min = -1.0 / (m - 1.0);
            icc_lcl = Math.Max(icc_min, Math.Min(1.0, icc_lcl));
            icc_ucl = Math.Max(icc_min, Math.Min(1.0, icc_ucl));
            double tau;
            double p2;
            bool isLowPower = false;
            bool isTauB = false;
            if (rx > 2)
            {
                // the measurements are rounded to about 1 part in 10^16 of their size, and so are the standard deviations made from them,
                // however small those are: two standard deviations within 4 parts in 10^15 of the greatest measurement are taken as tied
                XAgreeKendall(host, ssd, av, 0, ref rx, out tau, out p2, out isLowPower, out isTauB, 4e-15 * scale);
            }
            else
            {
                tau = Constant.MISSING;
                p2 = Constant.MISSING;
            }

            ParameterBag outputParameters = new();

            outputParameters.AddOutput("tlist", tlist);
            if (cols == 2)
            {
                ParameterBag blockParameters = new();
                blockParameters.AddOutput("pc", 100 * (1 - P0));
                blockParameters.AddOutput("from", lla);
                blockParameters.AddOutput("to", ula);
                IList<ParameterBag> allResults = new List<ParameterBag>();
                allResults.Add(blockParameters);
                //  The name after the asterisk must match agree.creole's <block name="all">, or the limits of agreement are not printed
                outputParameters.AddOutput("*all", allResults);
            }
            outputParameters.AddOutput("icc", icc);
            outputParameters.AddOutput("icc_pc", 100 * GAMMA);
            outputParameters.AddOutput("icc_lcl", icc_lcl);
            outputParameters.AddOutput("icc_ucl", icc_ucl);
            outputParameters.AddOutput("icc_df1", icc_df1);
            outputParameters.AddOutput("icc_df2", icc_df2);
            outputParameters.AddOutput("wssd", wssd);
            outputParameters.AddOutput("tau_b_addendum", isTauB ? "b " : string.Empty);
            outputParameters.AddOutput("tau", tau);
            outputParameters.AddOutput("p2", p2);
            outputParameters.AddOutput("low_power_warn", isLowPower ? " (low power)" : string.Empty);
            outputParameters.AddOutput("pc", 1 - GAMMA);
            outputParameters.AddOutput("rep", rep);

            //  Add our derived arrays to the output so that charts can be plotted from them
            outputParameters.AddOutput("av", new DataFrame(new DoubleVariable(av)));
            outputParameters.AddOutput("ssd", new DataFrame(new DoubleVariable(ssd)));
            outputParameters.AddOutput("mxd", new DataFrame(new DoubleVariable(mxd)));
            outputParameters.AddOutput("P0", P0);
            outputParameters.AddOutput("mean", mean);
            outputParameters.AddOutput("lla", lla);
            outputParameters.AddOutput("ula", ula);
            //  Repeatability
            //  SDChart.PlotXY(av, ssd, rx, "subject mean", "subject standard deviation", "Repeatability Plot", False, -1)
            //  Agreement plot (elided)
            //  Q-Q plot
            //  the sums of the sizes of the differences from the subject's mean (xxm), in order, against quantiles of chi-square on
            //  m - 1 degrees of freedom: as many quantiles as subjects, at probabilities in equal steps from 0.01 to 0.99
            const double p_start = 0.01;
            const double p_finish = 0.99;
            double p_inc = (p_finish - p_start) / (rx - 1);
            double P = p_start;
            double df = cols - 1;
            double[] pvalues = new double[rx];
            for (int r = 0; r < rx; r++)
            {
                pvalues[r] = PDF.ppchi2(P, df, out int fault);
                P += p_inc;
            }
            Array.Sort(xxm);
            outputParameters.AddOutput("df", df);
            outputParameters.AddOutput("pvalues", new DataFrame(new DoubleVariable(pvalues)));
            outputParameters.AddOutput("xxm", new DataFrame(new DoubleVariable(xxm)));
            return new StepOutput(outputParameters);
        }

        // In a tight cluster subtraction of the common level is exact.
        // A fixed offset need not be integral. Differences in whole, half
        // and quarter units give exact integer coordinates after scaling by four.
        // Keep the ordinary input rounding allowance for other decimals.
        private static bool ExactOffset(double value, double origin)
        {
            double offset = value - origin;
            return Math.Abs(offset) <= Math.Abs(origin) * Math.Sqrt(Constant.EPSNEG)
                && double.IsInteger(4 * offset);
        }

        // A real contrast of means can be smaller than one step at the
        // original scale. Form sums and contrasts about the same exact origin.
        private static double OneWayOrigin(DataFrame frame)
        {
            double low = double.PositiveInfinity, high = double.NegativeInfinity;
            foreach (DoubleVariable column in frame.Variables)
                foreach (double value in column.Data)
                {
                    if (value == Constant.MISSING) continue;
                    if (Math.Abs(value) > 9007199254740992.0 ||
                        (double.IsFinite(low) && !ExactOffset(value, low))) return 0;
                    low = Math.Min(low, value);
                    high = Math.Max(high, value);
                }
            double near = low > 0 ? low : high < 0 ? high : 0;
            return high > low && high - low <= Math.Abs(near) * Math.Sqrt(Constant.EPSNEG) ? near : 0;
        }

        private static double[] OneWayValues(DoubleVariable column, double origin)
        {
            double[] values = Array.FindAll(column.Data, value => value != Constant.MISSING);
            if (origin != 0)
                for (int i = 0; i < values.Length; i++) values[i] -= origin;
            return values;
        }

        /// <summary>
        /// One way analysis of variance of the groups in the columns (a missing value is left out): the sum of squares between
        /// the groups, the sum of n (group mean - grand mean)^2 on k - 1 degrees of freedom; within the groups, the sum of the
        /// squared deviations about the group means on N - k; the total on N - 1; and F, the between mean square over the
        /// within, tested against F on k - 1 and N - k degrees of freedom. The means, the sizes, the residual mean square and
        /// its degrees of freedom are cached for the comparisons that follow. Fewer than two groups, a group without
        /// observations, no residual degrees of freedom and observations that are all the same are refused.
        /// </summary>
        public static StepOutput RptOneWay(ParameterBag parameters)
        {
            DataFrame frame = parameters["data"].AsDataFrame;

            int[] tnx = new int[frame.VariableCount];
            double[] mean = new double[frame.VariableCount];
            int ntot = 0;
            double sserror = 0;   // within groups, accumulated directly rather than by subtraction from the total
            double origin = OneWayOrigin(frame);
            List<double> all = new();
            string tlist = string.Empty;
            for (int d = 0; d < frame.VariableCount; d++)
            {
                DoubleVariable v = frame.Variables[d]as DoubleVariable;
                double[] values = OneWayValues(v, origin);
                tnx[d] = values.Length;
                ntot += values.Length;
                Rounding.Spread(values, 0, values.Length, out mean[d], out double within);
                sserror += within;
                all.AddRange(values);

                if (d > 0)
                    tlist += ", ";
                tlist += v.Title;
            }
            //  what the analysis cannot be made of (it used to give asterisks)
            if (frame.VariableCount < 2 || Array.Exists(tnx, n => n == 0))
                throw new TemplateOperationCancelledException("The one way ANOVA needs at least two groups, each with at least one observation.", "One Way ANOVA");
            if (ntot - frame.VariableCount < 1)
                throw new TemplateOperationCancelledException("There are no residual degrees of freedom: at least one group needs two observations or more.", "One Way ANOVA");

            Rounding.Spread(all, 0, ntot, out double gm, out double sstot);
            if (sstot <= 0.0)
                throw new TemplateOperationCancelledException("The analysis cannot be calculated when all of the observations are the same.", "One Way ANOVA");

            double ssgroup = 0;
            for (int d = 0; d < frame.VariableCount; d++)
                ssgroup += (mean[d] - gm) * (mean[d] - gm) * tnx[d];
            ssgroup = Rounding.SumOfSquares(ssgroup, ntot, Rounding.Reach(Rounding.Largest(all, 0, ntot)));

            int dftot = ntot - 1;
            int dfgroup = frame.VariableCount - 1;
            int dferr = ntot - frame.VariableCount;
            double msgroup = ssgroup / dfgroup;
            double mserr = sserror / dferr;

            ParameterBag outputParameters = new();
            outputParameters.AddOutput("tlist", tlist);
            outputParameters.AddOutput("b_sum", ssgroup);
            outputParameters.AddOutput("b_df", dfgroup);
            outputParameters.AddOutput("b_mean", msgroup);

            outputParameters.AddOutput("w_sum", sserror);
            outputParameters.AddOutput("w_df", dferr);
            outputParameters.AddOutput("w_mean", mserr);

            outputParameters.AddOutput("t_sum", sstot);
            outputParameters.AddOutput("t_df", dftot);

            outputParameters.AddOutput("f", msgroup / mserr);
            double P = PDF.fvalp(msgroup / mserr, dfgroup, dferr);
            outputParameters.AddOutput("p", P);

            //  For other operations
            outputParameters.AddInput("dfres", dferr);
            outputParameters.AddInput("msres", mserr);
            if (origin != 0)
            {
                outputParameters.AddInput("oneway_offsets", mean);
                mean = Array.ConvertAll(mean, value => value + origin);
            }
            outputParameters.AddInput("mean", mean);
            outputParameters.AddInput("tnx", tnx);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Two way analysis of variance without replication (randomized blocks): the columns are the treatments and the rows
        /// the blocks or subjects; a row with a missing value is left out and counted in the note. The sums of squares between
        /// the rows, between the columns and the residual, which is the interaction, are from XTwoWay with one repeat, and the
        /// variance ratios of the rows and of the columns are against the residual. The treatment means, the residual mean
        /// square and its degrees of freedom are cached for the comparisons that follow. Fewer than two columns or complete
        /// rows, observations that are all the same and a residual of 0 are refused.
        /// </summary>
        ///  <remarks>Precondition: the frame passed in has equal-length columns.</remarks>
        public static StepOutput RptTwoWay(ParameterBag parameters)
        {
            DataFrame frame = parameters["data"].AsDataFrame;

            int nc = frame.VariableCount;
            int nr = 0;
            int[] tnx = new int[nc + 1];
            int rows = parameters.RowsWithData("data");
            double[,,] y = new double[2, rows + 1, nc + 1];

            int skipped = 0;
            for (int N = 0; N < rows; N++)
            {
                bool skip = false;
                for (int d = 0; d < frame.VariableCount; d++)
                {
                    if ((frame.Variables[d] as DoubleVariable).Data[N] == Constant.MISSING)
                    {
                        skip = true;
                        skipped++;
                        break;
                    }
                }
                if (!skip)
                {
                    nr++;
                    for (int d = 0; d < frame.VariableCount; d++)
                        y[1, nr, d + 1] = (frame.Variables[d] as DoubleVariable).Data[N];
                }
            }
            for (int d = 0; d < frame.VariableCount; d++)
                tnx[d] = nr;

            string wrn;
            if (skipped != 0)
                wrn = "   (" + Formatting.WRNCOLON + skipped + " out of " + (skipped + nr) + " rows were skipped due to missing values)";
            else
                wrn = string.Empty;

            XTwoWay(y, out double[] mean, nr, nc, 1, out double ssrow, out double sscol, out double scrap, out double sstot, out double ssres, out int dfrow, out int dfcol, out int iscrap, out int dftot, out int dfres, out int fault);

            //  what the analysis cannot be made of (it used to stop with "Invalid calculation", or give an infinite ratio)
            if (fault == 1)
                throw new TemplateOperationCancelledException("The two way ANOVA needs at least two columns and at least two rows with a value in every column.", "Two Way ANOVA");
            if (fault != 0)
                throw new TemplateOperationCancelledException("The analysis cannot be calculated when all of the observations are the same.", "Two Way ANOVA");
            if (ssres <= 0.0)
                throw new TemplateOperationCancelledException("The analysis cannot be calculated when the residual sum of squares is 0: the values are exactly the sums of row and column effects.", "Two Way ANOVA");

            string tlist = string.Empty;
            for (int d = 0; d < frame.VariableCount; d++)
            {
                //  Col(0).AddItem(frame.Variables(D).Title & " (" & Formatting.XRound(mean(D), 4) & ")")
                if (d == 0)
                    tlist = frame.Variables[d].Title;
                else
                    tlist = tlist + ", " + frame.Variables[d].Title;
            }

            double msrow = ssrow / Convert.ToDouble(dfrow);
            double mscol = sscol / Convert.ToDouble(dfcol);
            double msres = ssres / Convert.ToDouble(dfres);

            if (wrn.Length > 0)
                tlist = tlist + "\r\n" + wrn;
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("tlist", tlist);
            outputParameters.AddOutput("sub_sum", ssrow);
            outputParameters.AddOutput("sub_df", dfrow);
            outputParameters.AddOutput("sub_mean", msrow);
            outputParameters.AddOutput("grp_sum", sscol);
            outputParameters.AddOutput("grp_df", dfcol);
            outputParameters.AddOutput("grp_mean", mscol);
            outputParameters.AddOutput("res_sum", ssres);
            outputParameters.AddOutput("res_df", dfres);
            outputParameters.AddOutput("res_mean", msres);
            outputParameters.AddOutput("tot_sum", sstot);
            outputParameters.AddOutput("tot_df", dftot);
            outputParameters.AddOutput("sub_vr", msrow / msres);
            outputParameters.AddOutput("sub_p", PDF.fvalp(msrow / msres, Convert.ToDouble(dfrow), Convert.ToDouble(dfres)));
            outputParameters.AddOutput("grp_vr", mscol / msres);
            double P = PDF.fvalp(mscol / msres, Convert.ToDouble(dfcol), Convert.ToDouble(dfres));
            outputParameters.AddOutput("grp_p", P);

            //  Add our calculated values for potential later consumption by other functions
            outputParameters.AddInput("dfres", dfres);
            outputParameters.AddInput("mean", mean);
            outputParameters.AddInput("msres", msres);
            outputParameters.AddInput("ssgp", sscol);
            outputParameters.AddInput("sstot", sstot);
            outputParameters.AddInput("tnx", tnx);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Replicated two way analysis of variance: the frames of the two dimensional table are the blocks, the columns of
        /// each frame the treatments, and the values of a column the repeats of that cell. A missing repeat is replaced by
        /// the mean of the others in its cell and takes a residual degree of freedom, and a total one, away, with a warning
        /// (see the comment at the equivalent sizes); a cell without observations is refused. The sums of squares between the
        /// blocks, between the treatments, the interaction, the residual within the cells and the total are from XTwoWay,
        /// each with its variance ratio against the residual. The treatment means, the residual mean square and degrees of
        /// freedom, and the sizes (equivalent sizes when repeats were missing) are cached for the comparisons that follow.
        /// </summary>
        public static StepOutput RptTwoMulti(ParameterBag parameters)
        {
            DataFrame2D frame = parameters["data2d"].AsDataFrame2D;

            int nc = frame.Variables[0].Count;
            int nr = frame.VariableCount;
            int nm = frame.MaxRows;
            double[] tnx = new double[nc + 1];
            double[,,] y = new double[nm + 1, nr + 1, nc + 1];
            int absconders = 0;

            DataFrame outputFrame = new();
            outputFrame.EnsureVariables(nc);   //  one column per treatment, whatever the number of blocks

            for (int d = 0; d < nc; d++)
            {
                int missingInTreatment = 0;
                double sumOfReciprocals = 0.0;   //  of the cell counts, over the blocks
                for (int n = 1; n <= nr; n++)
                {
                    int adit = 0;
                    double adsum = 0;
                    IVariable candidate = frame.Variables[n - 1][d];
                    if (candidate == null)   //  a block and treatment combination with no rows at all (data selected by group identifiers)
                        throw new TemplateOperationCancelledException("Invalid data: a few repeat observations can be missing but not whole cells.", "Replicated Two Way ANOVA");
                    {
                        DoubleVariable v = candidate as DoubleVariable;
                        for (int q = 0; q < nm; q++)
                        {
                            if (v.Data[q] != Constant.MISSING)
                            {
                                adit++;
                                adsum += v.Data[q];
                            }
                            else
                            {
                                absconders++;
                            }
                        }
                        if (adit <= 0)
                            throw new TemplateOperationCancelledException("Invalid data: a few repeat observations can be missing but not whole cells.", "Replicated Two Way ANOVA");
                        double spare = adsum / adit;
                        for (int q = 0; q < nm; q++)
                        {
                            double item = v.Data[q] == Constant.MISSING ? spare : v.Data[q];
                            y[q + 1, n, d + 1] = item;
                        }
                        missingInTreatment += nm - adit;
                        sumOfReciprocals += 1.0 / adit;
                    }
                }
                //  Observations per treatment, for the multiple comparison methods that may follow. A treatment mean is the average
                //  of its cell means, so its variance is the residual mean square times the sum over the blocks of 1/(cell count),
                //  divided by the square of the number of blocks. The methods take the size that gives that variance: blocks squared
                //  over the sum, which is blocks times repeats when no repeat is missing. A missing repeat is replaced by the mean of
                //  its cell, which adds no information, so the nominal count would make the intervals too narrow.
                tnx[d] = missingInTreatment == 0 ? nr * nm : nr * nr / sumOfReciprocals;
                string title = "Treatment " + (1 + d).ToString();
                outputFrame.Variables[d] = new DoubleVariable(null, title);
            }

            XTwoWay(y, out double[] mean, nr, nc, nm, out double ssrow, out double sscol, out double ssint, out double sstot, out double ssres, out int dfrow, out int dfcol, out int dfint, out int dftot, out int dfres, out int fault);

            string tlist = string.Empty;
            for (int d = 0; d < nc; d++)
            {
                //  Col(0).AddItem(CDAT1(D).title & " (" & Formatting.XRound(mean(D), 4) & ")")
                if (d == 0)
                    tlist = outputFrame.Variables[d].Title;
                else
                    tlist = tlist + ", " + outputFrame.Variables[d].Title;
            }

            //  what the analysis cannot be made of (it used to stop with "Invalid calculation")
            if (fault == 1)
                throw new TemplateOperationCancelledException("The replicated two way ANOVA needs at least two blocks and two treatments, each cell with at least one observation.", "Replicated Two Way ANOVA");
            if (fault != 0)
                throw new TemplateOperationCancelledException("The analysis cannot be calculated when all of the observations are the same.", "Replicated Two Way ANOVA");
            if (ssres <= 0.0)
                throw new TemplateOperationCancelledException("The analysis cannot be calculated when the residual sum of squares is 0: the repeats of every cell are the same.", "Replicated Two Way ANOVA");

            if (absconders > 0)
            {
                //  A missing repeat observation was replaced by the mean of the others in its cell, so it adds nothing to
                //  the residual sum of squares and earns no residual (or total) degree of freedom
                dfres -= absconders;
                dftot -= absconders;
                if (dfres < 1)
                    throw new TemplateOperationCancelledException("Too many missing repeat observations: no residual degrees of freedom remain.", "Replicated Two Way ANOVA");
            }

            double msrow = ssrow / Convert.ToDouble(dfrow);
            double mscol = sscol / Convert.ToDouble(dfcol);
            double msint = ssint / Convert.ToDouble(dfint);
            double msres = ssres / Convert.ToDouble(dfres);
            // double mstot = sstot / Convert.ToDouble( dftot ); mstot is unused.  PJC 2012/04/09

            ParameterBag outputParameters = new();
            outputParameters.AddOutput("tlist", frame.Name);

            outputParameters.AddOutput("sub_sum", ssrow);
            outputParameters.AddOutput("sub_df", dfrow);
            outputParameters.AddOutput("sub_mean", msrow);

            outputParameters.AddOutput("grp_sum", sscol);
            outputParameters.AddOutput("grp_df", dfcol);
            outputParameters.AddOutput("grp_mean", mscol);

            outputParameters.AddOutput("int_sum", ssint);
            outputParameters.AddOutput("int_df", dfint);
            outputParameters.AddOutput("int_mean", msint);

            outputParameters.AddOutput("res_sum", ssres);
            outputParameters.AddOutput("res_df", dfres);
            outputParameters.AddOutput("res_mean", msres);

            outputParameters.AddOutput("tot_sum", sstot);
            outputParameters.AddOutput("tot_df", dftot);

            outputParameters.AddOutput("sub_vr", msrow / msres);
            outputParameters.AddOutput("sub_p", PDF.fvalp(msrow / msres, Convert.ToDouble(dfrow), Convert.ToDouble(dfres)));

            outputParameters.AddOutput("grp_vr", mscol / msres);
            double P = PDF.fvalp(mscol / msres, Convert.ToDouble(dfcol), Convert.ToDouble(dfres));
            outputParameters.AddOutput("grp_p", P);

            outputParameters.AddOutput("int_vr", msint / msres);
            outputParameters.AddOutput("int_p", PDF.fvalp(msint / msres, Convert.ToDouble(dfint), Convert.ToDouble(dfres)));

            if (absconders != 0)
            {
                IList<ParameterBag> warnList = new List<ParameterBag>();
                ParameterBag warnParameters = new();
                warnParameters.AddOutput("warn", "WARNING - " + absconders.ToString() + " missing data - substitution made, residual degrees of freedom reduced by " + absconders.ToString());
                warnList.Add(warnParameters);
                outputParameters.AddOutput("*warn", warnList);
            }
            else
            {
                outputParameters.AddOutput("*warn", null);
            }

            //  Add our calculated values for potential later consumption by other functions
            outputParameters.AddInput("dfres", dfres);
            outputParameters.AddInput("mean", mean);
            outputParameters.AddInput("msres", msres);
            outputParameters.AddInput("ssgp", sscol);
            outputParameters.AddInput("sstot", sstot);
            outputParameters.AddInput("tnx", tnx);
            outputParameters.AddInput("equivalent_sizes", absconders > 0);
            outputParameters.AddInput("data", outputFrame);

            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Fully nested (hierarchical) analysis of variance: the frames of the two dimensional table are the groups and the
        /// columns of each frame the subgroups, which may be of unequal sizes; a missing value is left out. The sums of
        /// squares are from XTwoHier, with F for the groups against the residual (f_1), for the groups against the subgroups
        /// (f_2) and for the subgroups against the residual (f_3). The group and subgroup means are cached for the report of
        /// the means. Observations that are all the same, a residual of 0, fewer than two groups and a subgroup without
        /// observations are refused.
        /// </summary>
        public static StepOutput RptTwoNest(ParameterBag parameters)
        {
            DataFrame2D frame = parameters["data2d"].AsDataFrame2D;

            int ivar = 0;
            for (int j = 0; j < frame.VariableCount; j++)
                ivar += frame.Variables[j].Count;
            int[] nobs = new int[ivar + 1];
            double[] sgbar = new double[ivar + 1];
            ivar = 0;
            int ctr = 0;
            string tlist = string.Empty;
            double[] y = new double[1 + 1];
            for (int j = 0; j < frame.VariableCount; j++)
            {
                tlist += " (";
                for (int i = 0; i < frame.Variables[j].Count; i++)
                {
                    //  Input variables may be jagged; ensure that null variables don't cause issues
                    IVariable v = frame.Variables[j][i];
                    if (v != null)
                    {
                        if (i == 0)
                            tlist += v.Title;
                        else
                            tlist += ", " + v.Title;
                        ivar += 1;
                        int eobs = 0;
                        DoubleVariable dv = v as DoubleVariable;
                        foreach (double val in dv.Data)
                        {
                            if (val != Constant.MISSING)
                            {
                                ctr += 1;
                                eobs += 1;
                                // create temp variable for copying values 
                                double[] transTemp6 = new double[ctr + 1];
                                Array.Copy(y, transTemp6, Math.Min(y.Length, transTemp6.Length));
                                y = transTemp6;
                                y[ctr] = val;
                            }
                        }
                        nobs[ivar] = eobs;
                    }
                }
                tlist += ")";
            }

            double[] ss = new double[5 + 1];
            int[] idf = new int[5 + 1];
            double[] f = new double[3 + 1];
            double[] fp = new double[3 + 1];
            int[] ngp = null;
            double[] gbar = null;
            double gm = 0;
            //  observations that are all the same have no analysis (they used to be refused with the message about the subgroups)
            bool allTheSame = ctr >= 2;
            for (int i = 2; i <= ctr && allTheSame; i++)
                if (y[i] != y[1])
                    allTheSame = false;
            if (allTheSame)
                throw new TemplateOperationCancelledException("The analysis cannot be calculated when all of the observations are the same.", "Nested ANOVA");

            XTwoHier(frame, y, ctr, nobs, ivar, ref ngp, ref gbar, ref sgbar, ref gm, ref ss, ref idf, ref f, ref fp, out bool fault);

            //  a residual sum of squares of 0, with a total above 0, is the other fault after the sums are worked out
            if (fault && ss[4] > 0.0 && ss[3] <= 0.0)
                throw new TemplateOperationCancelledException("The analysis cannot be calculated when the residual sum of squares is 0: the observations of every subgroup are the same.", "Nested ANOVA");

            ParameterBag outputParameters = new();
            if (!fault)
            {
                outputParameters.AddOutput("tlist", tlist);

                outputParameters.AddOutput("grp_sum", ss[1]);
                outputParameters.AddOutput("grp_df", idf[1]);
                outputParameters.AddOutput("grp_mean", ss[1] / Convert.ToDouble(idf[1]));

                outputParameters.AddOutput("sub_sum", ss[2]);
                outputParameters.AddOutput("sub_df", idf[2]);
                outputParameters.AddOutput("sub_mean", ss[2] / Convert.ToDouble(idf[2]));

                outputParameters.AddOutput("res_sum", ss[3]);
                outputParameters.AddOutput("res_df", idf[3]);
                outputParameters.AddOutput("res_mean", ss[3] / Convert.ToDouble(idf[3]));

                outputParameters.AddOutput("tot_sum", ss[4]);
                outputParameters.AddOutput("tot_df", idf[4]);

                outputParameters.AddOutput("f_1", f[1]);
                outputParameters.AddOutput("p_1", fp[1]);

                double xx = ss[1] / Convert.ToDouble(idf[1]) / (ss[2] / Convert.ToDouble(idf[2]));
                outputParameters.AddOutput("f_2", xx);
                outputParameters.AddOutput("p_2", PDF.fvalp(xx, Convert.ToDouble(idf[1]), Convert.ToDouble(idf[2])));

                outputParameters.AddOutput("f_3", f[2]);
                outputParameters.AddOutput("p_3", fp[2]);
            }
            else
            {
                throw new TemplateOperationCancelledException("Each subgroup must contain at least one observation, and there must be at least two groups.", "Nested ANOVA");
            }

            //  Add our calculated values for potential later consumption by other functions
            outputParameters.AddInput("ctr", ctr);
            outputParameters.AddInput("ngp", ngp);
            outputParameters.AddInput("gbar", gbar);
            outputParameters.AddInput("sgbar", sgbar);
            outputParameters.AddInput("gm", gm);

            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// One comparison of two of the groups after an analysis of variance, from what the analysis cached, or worked out from
        /// the data as a one way analysis (FindOrCalculateParameters): the difference of the two means with its standard
        /// error sqrt(residual mean square times (1 / n_a + 1 / n_b)), t on the residual degrees of freedom with its two
        /// sided P, the confidence interval of the difference at the level, and the interval adjusted for the number of
        /// comparisons that are made, each at the level 1 - (1 - gamma) / k, with (1 - gamma) / k as the critical P.
        /// </summary>
        public static StepOutput RptBonferroni(ParameterBag parameters)
        {
            DataFrame frame = parameters["data"].AsDataFrame;
            double GAMMA = XLevel(parameters["gamma"].AsDouble);
            int[] variables = (int[])parameters["variables"].AsObject;
            int z_va = variables[0];
            int z_vb = variables[1];
            int comparisons = parameters["comparisons"].AsInt32;

            ParameterCarrier carrier = FindOrCalculateParameters(parameters);
            if (carrier.Dferr < 1)
                throw new TemplateOperationCancelledException("These comparisons need at least one residual degree of freedom.", "Bonferroni Comparisons");

            if (comparisons < 1)
                comparisons = 1;

            double means = carrier.Mean[z_va] - carrier.Mean[z_vb];
            double se = Math.Sqrt(carrier.Msx * (1.0 / carrier.Tnx[z_vb] + 1.0 / carrier.Tnx[z_va]));
            double tav = means / se;
            MathDbl.civ(carrier.Dferr, out double cit, GAMMA, out double P0);
            //  Simultaneous (Bonferroni-adjusted) interval: each of the k comparisons at confidence 1 - alpha/k
            MathDbl.civ(carrier.Dferr, out double citAdj, 1.0 - (1.0 - GAMMA) / comparisons, out double P0Adj);

            ParameterBag outputParameters = new();
            outputParameters.AddOutput("var_a", frame.Variables[z_va].Title);
            outputParameters.AddOutput("var_b", frame.Variables[z_vb].Title);
            outputParameters.AddOutput("a-b", means);
            outputParameters.AddOutput("std_err", se);
            outputParameters.AddOutput("groups", frame.VariableCount);
            outputParameters.AddOutput("pc", 100 * (1 - P0));
            outputParameters.AddOutput("from", means - cit * se);
            outputParameters.AddOutput("to", means + cit * se);
            outputParameters.AddOutput("adj_pc", 100 * (1 - P0Adj));
            outputParameters.AddOutput("adj_from", means - citAdj * se);
            outputParameters.AddOutput("adj_to", means + citAdj * se);
            outputParameters.AddOutput("t", tav);
            outputParameters.AddOutput("df", carrier.Dferr);
            double P = PDF.tvalp(Math.Abs(tav), carrier.Dferr);
            if (P > 1.0 - P)
                P = 1.0 - P;
            outputParameters.AddOutput("p", P * 2.0);
            string qx = comparisons + " comparison" + (comparisons == 1 ? string.Empty : "s");
            outputParameters.AddOutput("comp", qx);
            outputParameters.AddOutput("bonf", (1.0 - GAMMA) / comparisons);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// All pairwise comparisons after an analysis of variance by Tukey's method, Tukey-Kramer with unequal sizes. q is the
        /// point of the studentized range of k means with the residual degrees of freedom at the level; the standard error of
        /// a difference is sqrt(residual mean square / n), or with unequal sizes sqrt(residual mean square / 2 times
        /// (1 / n_i + 1 / n_j)); each difference has the limits difference plus and minus q times that standard error, the
        /// statistic |difference| over the standard error, and the P of the range beyond the statistic. The differences are
        /// in descending order of the statistic and the first that is not significant is marked as where to stop (see the
        /// comment at the statistic); the summary lists for each group the groups it differs from significantly.
        /// </summary>
        public static StepOutput RptTukey(ParameterBag parameters)
        {
            DataFrame frame = parameters["data"].AsDataFrame;
            double gamma = XLevel(parameters["gamma"].AsDouble);
            ParameterCarrier carrier = FindOrCalculateParameters(parameters);
            double[] tnx = carrier.Tnx;
            double[] mean = carrier.Mean;
            double mserr = carrier.Msx;
            if (carrier.Dferr < 1)
                throw new TemplateOperationCancelledException("These comparisons need at least one residual degree of freedom.", "Tukey Contrasts");

            int k = frame.VariableCount - 1;
            int kn = k + 1;
            double[] lam = new double[k + 1]; //  1-based
            Contraster[] hold = new Contraster[kn * (int)Math.Floor((kn - 1) / 2.0 + 0.5) + 1]; //  1-based

            bool nSame = true;
            double ntot = 0;
            double lastTnx = 0;
            for (int n = 0; n <= k; n++)
            {
                ntot += tnx[n];
                if (n > 0 && nSame && !SameSize(tnx[n], lastTnx))
                    nSame = false;
                lastTnx = tnx[n];
            }
            int nu = carrier.Dferr;   //  the residual degrees of freedom of the analysis these comparisons follow (one way, or two way)
            double pse = Math.Sqrt(mserr);

            for (int i = 1; i <= k; i++)
                lam[i] = 1.0 / Math.Sqrt(2.0);

            double dalpha = 1.0 - gamma;
            double cc = gamma;

            int ifault;
            double q = PDF.quantsr(cc, Convert.ToDouble(k + 1), Convert.ToDouble(nu));
            if (q == Constant.MISSING)
                throw new TemplateOperationCancelledException("Fault in calculation", "Tukey Contrasts");
            double d = q / Math.Sqrt(2.0); //  Hsu's |q*|, the two-sided critical value for all the pairwise comparisons: with equal correlations, as here, the Studentized range point over root 2

            ParameterBag outputParameters = new();

            string lab = nSame ? "Tukey" : "Tukey-Kramer";
            outputParameters.AddOutput("method", lab);
            outputParameters.AddOutput("q", q);
            outputParameters.AddOutput("d", d);
            outputParameters.AddOutput("psd", pse);
            outputParameters.AddOutput("cn", tnx[0]);
            outputParameters.AddOutput("pc", 100 * cc);

            int ctr = 0;
            for (int i = 0; i < k; i++)
            {
                for (int j = i + 1; j <= k; j++)
                {
                    ctr++;
                    double delta = mean[i] - mean[j];
                    hold[ctr] = new Contraster { Delta = delta, Lab1 = frame.Variables[i].Title, Lab2 = frame.Variables[j].Title, Mean1 = carrier.DisplayMean[i], Mean2 = carrier.DisplayMean[j] };
                    double t;
                    if (nSame)
                        t = 1.0 / Math.Sqrt(tnx[0]) * pse;
                    else
                        t = Math.Sqrt(mserr / 2.0 * (1.0 / tnx[j] + 1.0 / tnx[i]));
                    // The Shaffer-Holm statistic p 18 Hsu: the Studentized range statistic |L| / (s / root n), or its Tukey-Kramer form.
                    // With no residual variation (t = 0) a zero difference gets 0 and any other difference infinity.
                    hold[ctr].Absdelta = t > 0.0 ? Math.Abs(delta / t) : (delta == 0.0 ? 0.0 : double.PositiveInfinity);
                    // Lci = delta - d * pse * Sqr(1# / tnx(j) + 1# / tnx(i))
                    double lci = delta - t * q;
                    hold[ctr].Ll = lci;
                    // Uci = delta + d * pse * Sqr(1# / tnx(j) + 1# / tnx(i))
                    double uci = delta + t * q;
                    hold[ctr].Ul = uci;
                    // Call PPQ2(CLng(k), lam(1), NU, py, delta / (pse * Sqr(1# / tnx(j) + 1# / tnx(i))), ifault)
                    // py = 1# - Abs(py)
                    double px;
                    if (t > 0.0)
                    {
                        px = PDF.probsr(hold[ctr].Absdelta, Convert.ToDouble(k + 1), Convert.ToDouble(nu));
                        if (px != Constant.MISSING)
                        {
                            px = 1.0 - px;
                        }
                        else
                        {
                            ExFortran.ppq2(k, lam, nu, out px, delta / (pse * Math.Sqrt(1.0 / Convert.ToDouble(tnx[j]) + 1.0 / Convert.ToDouble(tnx[i]))), out ifault);
                            if (ifault == 0)
                                px = 1.0 - Math.Abs(px);
                            else
                                px = Constant.MISSING;
                        }
                    }
                    else
                    {
                        px = delta == 0.0 ? 1.0 : 0.0;
                    }
                    hold[ctr].P = px;
                    hold[ctr].Significant = px != Constant.MISSING && px < dalpha;
                }
            }

            //  Sort in descending order of ABSDELTA
            SortContrasts(hold, ctr);

            IList<ParameterBag> differencesList = new List<ParameterBag>();
            bool halted = false;
            for (int i = 1; i <= ctr; i++)
            {
                ParameterBag differencesParameters = new();
                differencesList.Add(differencesParameters);
                differencesParameters.AddOutput("cf1", hold[i].Lab1);
                differencesParameters.AddOutput("cf2", hold[i].Lab2);
                differencesParameters.AddOutput("delta", hold[i].Delta);
                differencesParameters.AddOutput("lci", hold[i].Ll);
                differencesParameters.AddOutput("uci", hold[i].Ul);
                differencesParameters.AddOutput("t", hold[i].Absdelta);
                if (!halted && hold[i].P >= dalpha)
                {
                    halted = true;
                    differencesParameters.AddOutput("stop_marker", " {stop}");
                }
                differencesParameters.AddOutput("p", hold[i].P);
            }
            outputParameters.AddOutput("*differences", differencesList);
            outputParameters.AddOutput("*summary", ContrasterSummary(hold, 1, ctr, dalpha));
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// All pairwise comparisons after an analysis of variance by Scheffe's method: the critical value is sqrt((k - 1) F)
        /// with F the point of F on k - 1 and the residual degrees of freedom at the level; each difference has its standard
        /// error sqrt(residual mean square times (1 / n_i + 1 / n_j)), the limits difference plus and minus the critical value
        /// times that standard error, the statistic |difference| over the standard error, and the P from F of the statistic
        /// squared over k - 1. The differences are in descending order of the statistic, with the stop marker and the summary
        /// as in RptTukey.
        /// </summary>
        public static StepOutput RptScheffe(ParameterBag parameters)
        {
            DataFrame frame = parameters["data"].AsDataFrame;
            double gamma = XLevel(parameters["gamma"].AsDouble);
            ParameterCarrier carrier = FindOrCalculateParameters(parameters);
            double[] tnx = carrier.Tnx;
            double[] mean = carrier.Mean;
            double msx = carrier.Msx;
            if (carrier.Dferr < 1)
                throw new TemplateOperationCancelledException("These comparisons need at least one residual degree of freedom.", "Scheffe Contrasts");

            int kn = frame.VariableCount;
            Contraster[] hold = new Contraster[kn * (int)Math.Floor((kn - 1) / 2.0 + 0.5) + 1]; //  1-based

            double totn = 0;
            for (int n = 0; n < kn; n++)
                totn += tnx[n];

            double palpha = 1.0 - gamma;

            double dfn = kn - 1;
            double dfd = carrier.Dferr;   //  the residual degrees of freedom of the analysis these comparisons follow
            double f = PDF.ffromp(dfd, dfn, palpha);
            double crit = Math.Sqrt(dfn * f);
            if (f == Constant.MISSING)
                crit = Constant.MISSING;

            ParameterBag outputParameters = new();
            outputParameters.AddOutput("critical", crit);

            int ctr = 0;
            for (int i = 0; i < frame.VariableCount; i++)
            {
                for (int j = i + 1; j < frame.VariableCount; j++)
                {
                    ctr += 1;
                    double DELTA = mean[i] - mean[j];
                    double se = Math.Sqrt(msx * (1.0 / Convert.ToDouble(tnx[i]) + 1.0 / Convert.ToDouble(tnx[j])));
                    //  With no residual variation (se = 0) a zero difference gets 0 and any other difference infinity, as in RptTukey
                    double L = se > 0.0 ? DELTA / se : (DELTA == 0.0 ? 0.0 : double.PositiveInfinity);
                    double lci = DELTA - crit * se;
                    double uci = DELTA + crit * se;
                    double pScheffe = se > 0.0 ? PDF.fvalp(L * L / dfn, dfn, dfd) : (DELTA == 0.0 ? 1.0 : 0.0);
                    hold[ctr] = new Contraster
                    {
                        Lab1 = frame.Variables[i].Title,
                        Lab2 = frame.Variables[j].Title,
                        Mean1 = carrier.DisplayMean[i],
                        Mean2 = carrier.DisplayMean[j],
                        Delta = DELTA,
                        Absdelta = Math.Abs(L),
                        P = pScheffe,
                        Significant = pScheffe != Constant.MISSING && pScheffe < palpha,
                        Ll = lci,
                        Ul = uci
                    };
                }
            }

            //  Sort in descending order of ABSDELTA
            SortContrasts(hold, ctr);

            outputParameters.AddOutput("pc", 100.0 * (1.0 - palpha));
            IList<ParameterBag> differencesList = new List<ParameterBag>();
            bool halted = false;
            for (int i = 1; i <= ctr; i++)
            {
                ParameterBag differencesParameters = new();
                differencesList.Add(differencesParameters);
                differencesParameters.AddOutput("cf1", hold[i].Lab1);
                differencesParameters.AddOutput("cf2", hold[i].Lab2);
                differencesParameters.AddOutput("delta", hold[i].Delta);
                differencesParameters.AddOutput("lci", hold[i].Ll);
                differencesParameters.AddOutput("uci", hold[i].Ul);
                differencesParameters.AddOutput("t", hold[i].Absdelta);
                if (!halted && hold[i].P >= palpha)
                {
                    halted = true;
                    differencesParameters.AddOutput("stop_marker", " {stop}");
                }
                differencesParameters.AddOutput("p", hold[i].P);
            }
            outputParameters.AddOutput("*differences", differencesList);
            outputParameters.AddOutput("*summary", ContrasterSummary(hold, 1, ctr, palpha));
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Return a list suitable for inserting into an output ParameterBag of significant contrasts between variables.
        /// </summary>
        /// <param name="contrasters">Contrasts between pairs</param>
        /// <param name="lowerBound">The lowest index in contrasters containing a valid value</param>
        /// <param name="upperBound">The highest index in contrasters containing a valid value</param>
        /// <param name="palpha">The value below which values are considered significant</param>
        /// <returns></returns>
        private static List<ParameterBag> ContrasterSummary(Contraster[] contrasters, int lowerBound, int upperBound, double palpha)
        {
            Dictionary<string, SignificantContrasts> contrasts = new();
            for (int i = lowerBound; i <= upperBound; i++)
            {
                Contraster contraster = contrasters[i];
                // Ensure there's always an entry for each label - do this both ways round so that we get labels early enough
                if (!contrasts.TryGetValue(contraster.Lab1, out SignificantContrasts contrast1))
                {
                    contrast1 = new SignificantContrasts { Mean = contraster.Mean1 };
                    contrasts.Add(contraster.Lab1, contrast1);
                }
                if (!contrasts.TryGetValue(contraster.Lab2, out SignificantContrasts contrast2))
                {
                    contrast2 = new SignificantContrasts { Mean = contraster.Mean2 };
                    contrasts.Add(contraster.Lab2, contrast2);
                }
                if (contraster.Significant)
                {
                    // Significant
                    if (!contrast1.Significant.Contains(contraster.Lab2))
                        contrast1.Significant.Add(contraster.Lab2);
                    if (!contrast2.Significant.Contains(contraster.Lab1))
                        contrast2.Significant.Add(contraster.Lab1);
                }
            }
            List<ParameterBag> outputList = new(contrasts.Count);
            foreach (KeyValuePair<string, SignificantContrasts> pair in contrasts)
            {
                ParameterBag output = new();
                outputList.Add(output);
                output.AddOutput("cf1", pair.Key);
                output.AddOutput("mean", pair.Value.Mean);
                output.AddOutput("sigs", pair.Value.Significant.Count == 0 ? "none" : string.Join(", ", pair.Value.Significant.ToArray()));
            }
            return outputList;
        }

        /// <summary>
        /// All pairwise comparisons after an analysis of variance by the Newman-Keuls method, which needs equal sizes: the
        /// statistic of a pair is |difference| over sqrt(residual mean square / n), and its P is the tail of the studentized
        /// range of as many means as the pair spans among the ordered means (the two and those between them), with the
        /// residual degrees of freedom. A pair inside a wider range that is not significant is not tested (see the comment at
        /// the step-down). The differences are in descending order of their size, with the summary as in RptTukey.
        /// </summary>
        public static StepOutput RptNewmanKeuls(ParameterBag parameters)
        {
            DataFrame frame = parameters["data"].AsDataFrame;
            double gamma = XLevel(parameters["gamma"].AsDouble);
            ParameterCarrier carrier = FindOrCalculateParameters(parameters);
            double[] tnx = carrier.Tnx;
            double[] mean = carrier.Mean;
            double msx = carrier.Msx;
            double dferr = carrier.Dferr;
            if (carrier.Dferr < 1)
                throw new TemplateOperationCancelledException("These comparisons need at least one residual degree of freedom.", "Newman-Keuls Contrasts");

            int kn = frame.VariableCount;
            Contraster[] hold = new Contraster[kn * (int)Math.Floor((kn - 1) / 2.0 + 0.5) + 1]; //  1-based

            double palpha = 1.0 - gamma;

            double qx = 0;
            for (int n = 0; n < frame.VariableCount; n++)
            {
                if (n != 0 && !SameSize(tnx[n], qx))
                    throw new TemplateOperationCancelledException(carrier.EquivalentSizes
                        ? "All group sizes must be equal for the Newman-Keuls method: after a replicated two way analysis with missing repeat observations the equivalent treatment sizes differ, so use Tukey comparisons instead (Tukey-Kramer with unequal sizes)."
                        : "All group sizes must be equal for the Newman-Keuls method.", "Newman-Keuls Contrasts");
                qx = tnx[n];
            }

            double se = Math.Sqrt(msx / Convert.ToDouble(qx));
            int ctr = 0;
            for (int i = 0; i < frame.VariableCount - 1; i++)
            {
                for (int j = i + 1; j < frame.VariableCount; j++)
                {
                    ctr += 1;
                    double delta = mean[i] - mean[j];
                    //  With no residual variation a zero difference gets 0 and any other difference infinity, as in RptTukey
                    double q = msx > 0.0 ? Math.Abs(delta) / se : (delta == 0.0 ? 0.0 : double.PositiveInfinity);
                    hold[ctr] = new Contraster
                    {
                        Lab1 = frame.Variables[i].Title,
                        Lab2 = frame.Variables[j].Title,
                        Mean1 = carrier.DisplayMean[i],
                        Mean2 = carrier.DisplayMean[j],
                        Delta = delta,
                        Absdelta = Math.Abs(delta),
                        Q = q
                    };
                    // find separation of contrast, ties are included in separation
                    double a;
                    double b;
                    if (mean[i] < mean[j])
                    {
                        a = mean[i];
                        b = mean[j];
                    }
                    else
                    {
                        b = mean[i];
                        a = mean[j];
                    }
                    int ismaller = 0;
                    int ibigger = 0;
                    for (int l = 0; l < frame.VariableCount; l++)
                    {
                        if (mean[l] < a)
                            ismaller += 1;
                        if (mean[l] > b)
                            ibigger += 1;
                    }
                    hold[ctr].Gps = kn - ismaller - ibigger;
                    hold[ctr].Lo = ismaller + 1;
                    hold[ctr].Hi = kn - ibigger;
                    // calculate P(q)
                    double P = msx > 0.0 ? 1.0 - PDF.probsr(hold[ctr].Q, Convert.ToDouble(hold[ctr].Gps), dferr) : (delta == 0.0 ? 1.0 : 0.0);
                    hold[ctr].P = P;
                    hold[ctr].Significant = P != Constant.MISSING && P < palpha;
                }
            }

            //  The Newman-Keuls step-down: a pair of means inside a wider range of ordered means that is not significant
            //  is not tested, whatever its own P value, so it is not declared different. Ranges are settled from the
            //  widest down.
            for (int span = kn; span >= 2; span--)
                for (int i = 1; i <= ctr; i++)
                    if (hold[i].Gps == span)
                        for (int j = 1; j <= ctr; j++)
                            if (hold[j].Gps > span && hold[j].Lo <= hold[i].Lo && hold[i].Hi <= hold[j].Hi && !hold[j].Significant)
                            {
                                hold[i].NotTested = true;
                                hold[i].Significant = false;
                                break;
                            }

            //  sort descending on |diff| between means
            SortContrasts(hold, ctr);

            ParameterBag outputParameters = new();
            IList<ParameterBag> differencesList = new List<ParameterBag>();
            for (int i = 1; i <= ctr; i++)
            {
                ParameterBag differencesParameters = new();
                differencesList.Add(differencesParameters);
                differencesParameters.AddOutput("cf1", hold[i].Lab1);
                differencesParameters.AddOutput("cf2", hold[i].Lab2);
                differencesParameters.AddOutput("delta", hold[i].Delta);
                differencesParameters.AddOutput("gps", hold[i].Gps);
                differencesParameters.AddOutput("t", hold[i].Q);
                if (hold[i].NotTested)
                    differencesParameters.AddOutput("stop_marker", " {not tested}");
                differencesParameters.AddOutput("p", hold[i].P);
            }
            outputParameters.AddOutput("*differences", differencesList);
            outputParameters.AddOutput("*summary", ContrasterSummary(hold, 1, ctr, palpha));
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Comparisons of each group with the control, the group named by indexvariable, by Dunnett's method. The k statistics
        /// are the differences from the control over their standard errors, and their correlations are lambda_i lambda_j with
        /// lambda_i = sqrt(n_i / (n_i + n_c)); d is the two sided critical value of the greatest of them at the level (dmcc).
        /// Each difference has the limits difference plus and minus d times sqrt(residual mean square) times
        /// sqrt(1 / n_c + 1 / n_i), and its P, the probability that the greatest statistic exceeds it (ppd2). The differences
        /// are in descending order of their size. Fewer than two residual degrees of freedom are refused.
        /// </summary>
        public static StepOutput RptDunnett(ParameterBag parameters)
        {
            DataFrame frame = parameters["data"].AsDataFrame;
            double gamma = XLevel(parameters["gamma"].AsDouble);
            int[] indexvariable = (int[])parameters["indexvariable"].AsObject;
            int ic = indexvariable[0];
            ParameterCarrier carrier = FindOrCalculateParameters(parameters);
            double[] tnx = carrier.Tnx;
            double[] mean = carrier.Mean;
            double mserr = carrier.Msx;

            int kn = frame.VariableCount;

            double dalpha = 1.0 - gamma;

            int k = kn - 1;
            Contraster[] hold = new Contraster[kn + 2]; //  1-based
            double[] lam = new double[kn];

            int nu = carrier.Dferr;   //  the residual degrees of freedom of the analysis these comparisons follow
            double pse = Math.Sqrt(mserr);

            int ctr = 0;
            for (int i = 0; i < kn; i++)
            {
                if (i != ic)
                {
                    ctr++;
                    lam[ctr] = Math.Pow(1 + Convert.ToDouble(tnx[ic]) / Convert.ToDouble(tnx[i]), -0.5);
                }
            }

            double cc = 1.0 - dalpha;

            ExFortran.dmcc(k, lam, nu, cc, out double d, out int ifault);
            if (ifault != 0)
                throw new TemplateOperationCancelledException(ifault == 7 ? "Dunnett's method needs at least two residual degrees of freedom." : "Fault in calculation", "Dunnett Contrasts");

            ParameterBag outputParameters = new();
            outputParameters.AddOutput("d", d);
            outputParameters.AddOutput("psd", pse);
            outputParameters.AddOutput("control", frame.Variables[ic].Title);
            outputParameters.AddOutput("cn", WholeOrEquivalentSize(tnx[ic]));
            if (carrier.EquivalentSizes)
            {
                ParameterBag noteParameters = new();
                noteParameters.AddOutput("note", "The sizes in brackets are equivalent sizes, because repeat observations were missing from the analysis before.");
                outputParameters.AddOutput("*sizes_note", new List<ParameterBag> { noteParameters });
            }
            else
            {
                outputParameters.AddOutput("*sizes_note", null);
            }
            outputParameters.AddOutput("pc", 100.0 * cc);

            ctr = 0;
            for (int i = 0; i < kn; i++)
            {
                if (i != ic)
                {
                    ctr++;
                    double delta = mean[i] - mean[ic];
                    hold[ctr] = new Contraster
                    {
                        Delta = delta,
                        Absdelta = Math.Abs(delta),
                        Lab1 = frame.Variables[i].Title,
                        N = tnx[i]
                    };
                    double lci = delta - d * pse * Math.Sqrt(1.0 / Convert.ToDouble(tnx[ic]) + 1.0 / Convert.ToDouble(tnx[i]));
                    hold[ctr].Ll = lci;
                    double uci = delta + d * pse * Math.Sqrt(1.0 / Convert.ToDouble(tnx[ic]) + 1.0 / Convert.ToDouble(tnx[i]));
                    hold[ctr].Ul = uci;
                    ExFortran.ppd2(k, lam, nu, out double px, delta / (pse * Math.Sqrt(1.0 / Convert.ToDouble(tnx[ic]) + 1.0 / Convert.ToDouble(tnx[i]))), out ifault);
                    px = 1.0 - Math.Abs(px);
                    hold[ctr].P = px;
                }
            }

            //  sort descending on |diff| between means
            SortContrasts(hold, ctr);

            IList<ParameterBag> differencesList = new List<ParameterBag>();
            for (int i = 1; i <= k; i++)
            {
                ParameterBag differencesParameters = new();
                differencesList.Add(differencesParameters);
                differencesParameters.AddOutput("level", hold[i].Lab1);
                differencesParameters.AddOutput("cn", WholeOrEquivalentSize(hold[i].N));
                differencesParameters.AddOutput("delta", hold[i].Delta);
                differencesParameters.AddOutput("lci", hold[i].Ll);
                differencesParameters.AddOutput("uci", hold[i].Ul);
                differencesParameters.AddOutput("p", hold[i].P);
            }
            outputParameters.AddOutput("*differences", differencesList);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Tests of the equality of the variances of the groups in the columns. Levene's test on the absolute differences from
        /// the group medians (the Brown-Forsythe form), which is the one way analysis of variance of those differences, on
        /// k - 1 and N - k degrees of freedom. Bartlett's test M / C against chi-square on k - 1 degrees of freedom, with
        /// M = (sum of (n - 1)) ln(pooled variance) - sum of (n - 1) ln(variance) over the groups and
        /// C = 1 + (sum of 1 / (n - 1) - 1 / sum of (n - 1)) / (3 (k - 1)). Welch's analysis of variance for unequal
        /// variances, with w = n / variance for each group and W their sum: F = (sum of w (mean - weighted grand mean)^2)
        /// / (k - 1) over 1 + 2 (k - 2) / (k^2 - 1) times the sum of (1 - w / W)^2 / (n - 1), on k - 1 and
        /// (k^2 - 1) / (3 times that sum) degrees of freedom. Each group needs two observations and a variance above 0.
        /// </summary>
        public static StepOutput RptEqualityOfVariance(ParameterBag parameters)
        {
            DataFrame frame = parameters["data"].AsDataFrame;

            double[] ao = new double[frame.MaxRows + 1];
            int[] reali = new int[frame.VariableCount];
            bool whole = true;
            double minimum = double.PositiveInfinity, maximum = double.NegativeInfinity;
            double[] midLo = new double[frame.VariableCount], midHi = new double[frame.VariableCount];

            for (int d = 0; d < frame.VariableCount; d++)
            {
                DoubleVariable v = frame.Variables[d]as DoubleVariable;
                foreach (double val in v.Data)
                {
                    if (val != Constant.MISSING)
                    {
                        reali[d] += 1;
                        ao[reali[d]] = val;
                        whole &= double.IsInteger(val);
                    }
                }
                if (reali[d] > 1)
                {
                    Array.Sort(ao, 1, reali[d]);
                    minimum = Math.Min(minimum, ao[1]);
                    maximum = Math.Max(maximum, ao[reali[d]]);
                    midLo[d] = ao[(reali[d] + 1) / 2];
                    midHi[d] = ao[(reali[d] + 2) / 2];
                }
                else
                {
                    throw new TemplateOperationCancelledException("Each group needs at least two observations for the equality of variance tests.", "Homogeneity of Variance");
                }
            }

            if (frame.VariableCount < 2)
                throw new TemplateOperationCancelledException("The equality of variance tests need at least two groups.", "Homogeneity of Variance");

            int[] tnx = new int[frame.VariableCount];
            double[] means = new double[frame.VariableCount];
            double[] variances = new double[frame.VariableCount];
            double lns = 0;
            double sbar = 0;
            double svii = 0;
            double svi = 0;
            int ntot = 0;
            double largest = 0;
            //  Levene's test is a one way analysis of variance of the sizes of the differences from the medians of the groups
            double[] mdnDiffMeans = new double[frame.VariableCount];
            double largestDeviation = 0;
            // A common offset contributes nothing to the test. Removing it before taking means
            // keeps integer and fractional contrasts that are small beside the original readings.
            // Only subtract when all differences are representable exactly.
            double origin = minimum > 0 && maximum / 2 <= minimum ? minimum :
                maximum < 0 && minimum / 2 >= maximum ? maximum : 0;
            bool exact = whole || OneWayOrigin(frame) != 0;
            double sserror = 0;
            for (int d = 0; d < frame.VariableCount; d++)
            {
                double[] values = Array.FindAll((frame.Variables[d] as DoubleVariable).Data, val => val != Constant.MISSING);
                tnx[d] = values.Length;
                ntot += values.Length;
                double[] offsets = origin == 0 ? values : Array.ConvertAll(values, value => value - origin);
                Rounding.Spread(offsets, 0, values.Length, out means[d], out double squares);
                double df = tnx[d] - 1;
                variances[d] = squares / df;
                svi += df;
                svii += 1.0 / df;
                // Form the median after translating both middle observations, so
                // the midpoint of adjacent readings is not rounded to one of them.
                double median = (midLo[d] - origin) + (midHi[d] - midLo[d]) * .5;
                double[] distances = Array.ConvertAll(offsets, val => Math.Abs(val - median));
                largestDeviation = Math.Max(largestDeviation, Rounding.Largest(distances, 0, distances.Length));
                Rounding.Spread(distances, 0, values.Length, out mdnDiffMeans[d], out double within);
                sserror += within;
                largest = Math.Max(largest, Rounding.Largest(values, 0, values.Length));
            }
            double distanceReach = Math.Max(Rounding.Reach(largestDeviation), exact ? 0 : Rounding.Reach(largest) / 4);
            sserror = Rounding.SumOfSquares(sserror, ntot, distanceReach);
            double mdnDiffMean = 0;
            for (int d = 0; d < frame.VariableCount; d++)
                mdnDiffMean += mdnDiffMeans[d] * tnx[d] / ntot;
            double ssgroup = 0;
            for (int d = 0; d < frame.VariableCount; d++)
                ssgroup += (mdnDiffMeans[d] - mdnDiffMean) * (mdnDiffMeans[d] - mdnDiffMean) * tnx[d];
            ssgroup = Rounding.SumOfSquares(ssgroup, ntot, distanceReach);
            //  Bartlett's test takes the logarithm of each variance, and Welch's test divides by it (the tests used to give asterisks)
            if (Array.Exists(variances, v => v <= 0.0))
                throw new TemplateOperationCancelledException("The equality of variance tests cannot be calculated when all of the observations of a group are the same.", "Homogeneity of Variance");
            //  Bartlett's test from the variances about the group means: a sum of squares less the square of the sum
            //  loses figures when the values are large compared with their spread
            for (int d = 0; d < frame.VariableCount; d++)
                sbar += variances[d] * (tnx[d] - 1);
            sbar /= svi;
            for (int d = 0; d < frame.VariableCount; d++)
                lns += (tnx[d] - 1) * Math.Log(variances[d] / sbar);
            //  0 when the variances are the same: rounding must not take it below, where it would have no P value
            double M = Rounding.OrZero(-lns, 1e-14 * svi);
            long bdf = frame.VariableCount - 1;
            double C = 1.0 + 1.0 / (3.0 * bdf) * (svii - 1.0 / svi);
            double x2 = M / C;
            double[] ws = new double[frame.VariableCount]; //  Force to zeroes
            double wTot = 0;
            double wMeanTot = 0;
            for (int d = 0; d < frame.VariableCount; d++)
            {
                double w = tnx[d] / variances[d];
                ws[d] = w;
                wTot += w;
                double wMean = means[d] * w;
                wMeanTot += wMean;
            }
            double xBar = wMeanTot / wTot;
            // Each input is rounded by at most half a step. Two centred means can differ
            // by one such step even when the original decimal means agree.
            // Exact differences have no such error. Check equality across all groups
            // together so that no single term is lost when the overall contrast is real.
            bool same = origin != 0 && !exact && means.Max() - means.Min() <= Rounding.Reach(largest) / 4;
            double faTotal = 0;
            double fcTotal = 0;
            for (int d = 0; d < frame.VariableCount; d++)
            {
                double difference = same ? 0 : Rounding.OrZero(means[d] - xBar, Rounding.Reach(Math.Max(Math.Abs(means[d]), Math.Abs(xBar))));
                double fa = ws[d] * difference * difference;
                double something = 1.0 - tnx[d] / variances[d] / wTot;
                double fc = something * something / (tnx[d] - 1.0);
                faTotal += fa;
                fcTotal += fc;
            }
            long dfGroup = frame.VariableCount - 1;
            int dferr = ntot - frame.VariableCount;
            double msgroup = ssgroup / dfGroup;
            double mserr = sserror / dferr;
            ParameterBag outputParameters = new();

            // Levene: without variation within the groups there is no F. So it is whenever each group has two observations, which are
            // equally far from their median; an infinite F made that look like a certain difference between the variances
            double f = sserror > 0.0 ? msgroup / mserr : Constant.MISSING;
            outputParameters.AddOutput("f", f);
            outputParameters.AddOutput("df1", dfGroup);
            outputParameters.AddOutput("df2", dferr);
            outputParameters.AddOutput("pLevene", sserror > 0.0 ? PDF.fvalp(f, dfGroup, dferr) : Constant.MISSING);
            outputParameters.AddOutput("*noLevene", sserror > 0.0 ? null : new List<ParameterBag> { new ParameterBag() });

            // Bartlett
            outputParameters.AddOutput("x2", x2);
            outputParameters.AddOutput("df", bdf);
            outputParameters.AddOutput("pBartlett", PDF.chivalp(x2, bdf));

            // Welch
            double groups = frame.VariableCount;
            double fb = 2 * (groups - 2.0) / (groups * groups - 1.0);
            double fWelch = faTotal / (groups - 1.0) / (1.0 + fb * fcTotal);
            double dfdWelch = (groups * groups - 1) / (3.0 * fcTotal);
            double pWelch = PDF.fvalp(fWelch, dfGroup, dfdWelch);
            outputParameters.AddOutput("fWelch", fWelch);
            outputParameters.AddOutput("dfnWelch", dfGroup);
            outputParameters.AddOutput("dfdWelch", dfdWelch);
            outputParameters.AddOutput("pWelch", pWelch);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The means of the groups and of the subgroups of the nested analysis that went before, with their sizes and the
        /// grand mean, from what that analysis cached.
        /// </summary>
        public static StepOutput RptNestMeans(ParameterBag parameters)
        {
            if (parameters.ContainsKey("data2d") && parameters.ContainsKey("ctr") && parameters.ContainsKey("ngp") && parameters.ContainsKey("gbar") && parameters.ContainsKey("sgbar") && parameters.ContainsKey("gm") && parameters.ContainsKey("ctr"))
            {
                DataFrame2D frame = parameters["data2d"].AsDataFrame2D;
                int ctr = parameters["ctr"].AsInt32;
                int[] ngp = (int[])parameters["ngp"].AsObject;
                double[] gbar = (double[])parameters["gbar"].AsObject;
                double[] sgbar = (double[])parameters["sgbar"].AsObject;
                double gm = parameters["gm"].AsDouble;

                ParameterBag outputParameters = new();

                IList<ParameterBag> groupList = new List<ParameterBag>();
                outputParameters.AddOutput("*group", groupList);
                for (int j = 1; j <= frame.VariableCount; j++)
                {
                    ParameterBag groupParameters = new();
                    groupParameters.AddOutput("ggrp", j);
                    groupParameters.AddOutput("gmean", gbar[j]);
                    groupParameters.AddOutput("gn", ngp[j]);
                    groupList.Add(groupParameters);
                }
                outputParameters.AddOutput("g_mean", gm);
                outputParameters.AddOutput("g_n", ctr);

                IList<ParameterBag> subGroupList = new List<ParameterBag>();
                outputParameters.AddOutput("*subgroup", subGroupList);
                int ii = 0;
                for (int j = 0; j < frame.VariableCount; j++)
                {
                    for (int i = 0; i < frame.Variables[j].Count; i++)
                    {
                        ParameterBag subGroupParameters = new();
                        ii += 1;
                        subGroupParameters.AddOutput("sggrp", j + 1);
                        subGroupParameters.AddOutput("sgsub_grp", i + 1);
                        subGroupParameters.AddOutput("sgtitle", frame.Variables[j][i].Title);
                        subGroupParameters.AddOutput("sgmean", sgbar[ii]);
                        subGroupList.Add(subGroupParameters);
                    }
                }
                return new StepOutput(outputParameters);
            }

            throw new Exception("Trying to call rptNestMeans without the prerequisites set");
        }

        /// <summary>
        /// Latin square analysis of variance: the observations with the codes of their row, column and treatment, which may be
        /// any distinct values in any order (LatinSquareIndexes); there are to be n by n of them, each row and column met once
        /// and each treatment once in every row and once in every column, which is checked. The sums of squares of the rows,
        /// the columns and the treatments are each the sum of (total - grand total / n)^2 over n on n - 1 degrees of freedom,
        /// the total is the sum of (observation - grand mean)^2, and the residual is the total less the other three on
        /// (n - 1)(n - 2); each of the three has its variance ratio against the residual and its P.
        /// </summary>
        public static StepOutput RptLatin(ParameterBag parameters)
        {
            //  Get observations into a temporary vector v - precondition: the number of observations is a square
            DataFrame observationFrame = parameters["observations"].AsDataFrame;
            DoubleVariable observationVariable = observationFrame.Variables[0] as DoubleVariable ?? throw new TemplateOperationCancelledException("The observations and the three factor codes must be numeric.", "Latin Square");
            int nn = observationVariable.Length;
            double[] v = new double[nn + 1];
            double[] vcx = new double[nn + 1];
            double[] vrx = new double[nn + 1];
            double[] vlx = new double[nn + 1];
            int n = Convert.ToInt32(Math.Sqrt(nn));
            for (int i = 1; i <= nn; i++)
            {
                v[i] = observationVariable.Data[i - 1];
            }

            //  Get column classes
            DataFrame columnFrame = parameters["column"].AsDataFrame;
            DoubleVariable columnVariable = columnFrame.Variables[0] as DoubleVariable ?? throw new TemplateOperationCancelledException("The observations and the three factor codes must be numeric.", "Latin Square");
            for (int i = 1; i <= nn; i++)
            {
                vcx[i] = columnVariable.Data[i - 1];
            }
            string tlist = columnVariable.Title;

            // get row classes
            DataFrame rowFrame = parameters["row"].AsDataFrame;
            DoubleVariable rowVariable = rowFrame.Variables[0] as DoubleVariable ?? throw new TemplateOperationCancelledException("The observations and the three factor codes must be numeric.", "Latin Square");
            for (int i = 1; i <= nn; i++)
            {
                vrx[i] = rowVariable.Data[i - 1];
            }
            tlist += ", " + rowVariable.Title;

            // get treatment/Latin/random classes
            DataFrame treatmentFrame = parameters["treatment"].AsDataFrame;
            DoubleVariable treatmentVariable = treatmentFrame.Variables[0] as DoubleVariable ?? throw new TemplateOperationCancelledException("The observations and the three factor codes must be numeric.", "Latin Square");
            for (int i = 1; i <= nn; i++)
            {
                vlx[i] = treatmentVariable.Data[i - 1];
            }
            tlist += ", " + treatmentVariable.Title + ".";

            // set up calculation variables
            double[,] x = new double[n + 1, n + 1];
            double[] tx = new double[n + 1];
            double[] sr = new double[n + 1];
            double[] sc = new double[n + 1];

            if (n * n != nn)
                throw new TemplateOperationCancelledException("A Latin square needs n by n observations.", "Latin Square");
            if (n < 3)
                throw new TemplateOperationCancelledException("A Latin square needs at least three rows and columns to leave a residual degree of freedom.", "Latin Square");

            // each factor's codes may be any n distinct values, in any order and any rows: they are ranked to 1..n
            int[] ri = LatinSquareIndexes(vrx, nn, n, "row");
            int[] ci = LatinSquareIndexes(vcx, nn, n, "column");
            int[] ti = LatinSquareIndexes(vlx, nn, n, "treatment");

            // collapse observation vector v into row by col matrix x, get Latin factor totals tx, and check the design
            int[,] cellCount = new int[n + 1, n + 1];
            int[,] rowTreatment = new int[n + 1, n + 1];
            int[,] columnTreatment = new int[n + 1, n + 1];
            int[,] treatment = new int[n + 1, n + 1];
            double[,] byTreatment = new double[n + 1, n + 1];   //  the observations of each treatment, one from each row
            for (int i = 1; i <= nn; i++)
            {
                x[ri[i], ci[i]] = v[i];
                treatment[ri[i], ci[i]] = ti[i];
                byTreatment[ti[i], ri[i]] = v[i];
                cellCount[ri[i], ci[i]]++;
                rowTreatment[ri[i], ti[i]]++;
                columnTreatment[ci[i], ti[i]]++;
            }
            for (int i = 1; i <= n; i++)
                for (int j = 1; j <= n; j++)
                    if (cellCount[i, j] != 1 || rowTreatment[i, j] != 1 || columnTreatment[i, j] != 1)
                        throw new TemplateOperationCancelledException("The design is not a Latin square: each row and column combination must be observed once, and each treatment must occur once in every row and once in every column.", "Latin Square");

            //  The sums of squares are taken from the means of the observations less the first one, and the residual from the deviations
            //  themselves: taken from the total it lost figures, and could be less than 0 when there is no residual
            double reach = Rounding.Reach(Rounding.Largest(v, 1, nn)), an = n, first = v[1];
            for (int i = 1; i <= n; i++)
            {
                sr[i] = Rounding.Mean(n, j => x[i, j] - first);
                sc[i] = Rounding.Mean(n, j => x[j, i] - first);
                tx[i] = Rounding.Mean(n, j => byTreatment[i, j] - first);
            }
            double grand = Rounding.Mean(n, i => sr[i]);
            double ssqtot = 0;
            double ssqr = 0;
            double ssqc = 0;
            double ssqtr = 0;
            double ssqres = 0;
            for (int i = 1; i <= n; i++)
            {
                ssqr += (sr[i] - grand) * (sr[i] - grand);
                ssqc += (sc[i] - grand) * (sc[i] - grand);
                ssqtr += (tx[i] - grand) * (tx[i] - grand);
                for (int j = 1; j <= n; j++)
                {
                    double deviation = x[i, j] - first - grand;
                    ssqtot += deviation * deviation;
                    deviation -= (sr[i] - grand) + (sc[j] - grand) + (tx[treatment[i, j]] - grand);
                    ssqres += deviation * deviation;
                }
            }
            ssqr = an * Rounding.SumOfSquares(ssqr, an, reach);
            ssqc = an * Rounding.SumOfSquares(ssqc, an, reach);
            ssqtr = an * Rounding.SumOfSquares(ssqtr, an, reach);
            ssqres = Rounding.SumOfSquares(ssqres, an * an, reach);
            ssqtot = Rounding.SumOfSquares(ssqtot, an * an, reach);
            //  what the analysis cannot be made of, as in the two way analysis (it used to give infinite ratios and asterisks)
            if (ssqtot <= 0.0)
                throw new TemplateOperationCancelledException("The analysis cannot be calculated when all of the observations are the same.", "Latin Square");
            if (ssqres <= 0.0)
                throw new TemplateOperationCancelledException("The analysis cannot be calculated when the residual sum of squares is 0: the observations are exactly the sums of row, column and treatment effects.", "Latin Square");
            int ndf = n - 1;
            int ndftot = n * n - 1;
            int ndfres = (n - 1) * (n - 2);
            double df = ndf;
            double dfres = ndfres;
            double vr = ssqr / df;
            double vc = ssqc / df;
            double vtr = ssqtr / df;
            double vres = ssqres / dfres;
            double fr = vr / vres;
            double fc = vc / vres;
            double ftr = vtr / vres;
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("tlist", tlist);
            outputParameters.AddOutput("row_sum", ssqr);
            outputParameters.AddOutput("row_f", ndf);
            outputParameters.AddOutput("row_mean", vr);
            outputParameters.AddOutput("col_sum", ssqc);
            outputParameters.AddOutput("col_f", ndf);
            outputParameters.AddOutput("col_mean", vc);
            outputParameters.AddOutput("treat_sum", ssqtr);
            outputParameters.AddOutput("treat_f", ndf);
            outputParameters.AddOutput("treat_mean", vtr);
            outputParameters.AddOutput("res_sum", ssqres);
            outputParameters.AddOutput("res_f", ndfres);
            outputParameters.AddOutput("res_mean", vres);
            outputParameters.AddOutput("tot_sum", ssqtot);
            outputParameters.AddOutput("tot_f", ndftot);
            outputParameters.AddOutput("f_row", fr);
            outputParameters.AddOutput("p_row", PDF.fvalp(fr, df, dfres));
            outputParameters.AddOutput("f_col", fc);
            outputParameters.AddOutput("p_col", PDF.fvalp(fc, df, dfres));
            outputParameters.AddOutput("f_treat", ftr);
            outputParameters.AddOutput("p_treat", PDF.fvalp(ftr, df, dfres));
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Two period crossover trial of a drug against a placebo: group 1 had the drug first and group 2 the placebo first,
        /// so that the second group's drug column is its second period; a baseline, when given, is subtracted from both periods;
        /// a subject with a missing value is left out with a warning. For each group the mean of each period and of the drug
        /// less placebo differences. The relative effect is the mean of every subject's difference, the second group's with
        /// the sign changed, as a paired t test on n1 + n2 - 1 degrees of freedom. The treatment effect is half the difference
        /// between the two groups' mean differences, with its interval and t on n1 + n2 - 2 degrees of freedom from the pooled
        /// variance of the differences; the period effect is the sum of the two mean differences over the same standard
        /// error; and the treatment-period interaction compares the two groups' means of each subject's two periods added, by
        /// t with the pooled variance of the sums.
        /// </summary>
        public static StepOutput RptCrossover(ParameterBag parameters)
        {
            double corrector;

            double GAMMA = XLevel(parameters["gamma"].AsDouble);

            // Group 1
            DataFrame group1DrugFrame = parameters["group1drug"].AsDataFrame;
            double[] group1DrugData = (group1DrugFrame.Variables[0] as DoubleVariable).Data;
            int rows = parameters.RowsWithData("group1drug", "group1placebo", "group1baseline");

            DataFrame group1PlaceboFrame = parameters["group1placebo"].AsDataFrame;
            double[] group1PlaceboData = (group1PlaceboFrame.Variables[0] as DoubleVariable).Data;

            bool g1bl = parameters.ContainsKey("group1baseline") && parameters["group1baseline"] != null;
            double[] group1BaselineData;
            if (g1bl)
            {
                DataFrame group1BaselineFrame = parameters["group1baseline"].AsDataFrame;
                group1BaselineData = (group1BaselineFrame.Variables[0] as DoubleVariable).Data;
            }
            else
            {
                group1BaselineData = null;
            }
            double[] x1d = new double[rows + 1];
            double[] x1p = new double[rows + 1];
            int ng1 = 0;
            for (int j = 0; j < rows; j++)
            {
                if (group1DrugData[j] != Constant.MISSING && group1PlaceboData[j] != Constant.MISSING && (!g1bl || group1BaselineData[j] != Constant.MISSING))
                {
                    ng1 += 1;
                    corrector = g1bl ? group1BaselineData[j] : 0;
                    x1d[ng1] = group1DrugData[j] - corrector;
                    x1p[ng1] = group1PlaceboData[j] - corrector;
                }
            }

            // Group 2
            DataFrame group2DrugFrame = parameters["group2drug"].AsDataFrame;
            double[] group2DrugData = (group2DrugFrame.Variables[0] as DoubleVariable).Data;
            int skipped = rows - ng1;
            rows = parameters.RowsWithData("group2drug", "group2placebo", "group2baseline");

            DataFrame group2PlaceboFrame = parameters["group2placebo"].AsDataFrame;
            double[] group2PlaceboData = (group2PlaceboFrame.Variables[0] as DoubleVariable).Data;

            bool g2bl = parameters.ContainsKey("group2baseline") && parameters["group2baseline"] != null;
            double[] group2BaselineData;
            if (g2bl)
            {
                DataFrame group2BaselineFrame = parameters["group2baseline"].AsDataFrame;
                group2BaselineData = (group2BaselineFrame.Variables[0] as DoubleVariable).Data;
            }
            else
            {
                group2BaselineData = null;
            }
            double[] x2d = new double[rows + 1];
            double[] x2p = new double[rows + 1];
            int ng2 = 0;
            for (int j = 0; j < rows; j++)
            {
                if (group2DrugData[j] != Constant.MISSING && group2PlaceboData[j] != Constant.MISSING && (!g2bl || group2BaselineData[j] != Constant.MISSING))
                {
                    ng2 += 1;
                    corrector = g2bl ? group2BaselineData[j] : 0;
                    x2p[ng2] = group2DrugData[j] - corrector;
                    x2d[ng2] = group2PlaceboData[j] - corrector;
                }
            }

            //  The differences and the sums of the two periods, for each subject, with their means and the sums of the squares of the
            //  deviations from those; what is only the rounding of the values is 0
            double largest = Math.Max(Rounding.Largest(x1d, 1, ng1), Rounding.Largest(x1p, 1, ng1));
            largest = Math.Max(largest, Math.Max(Rounding.Largest(x2d, 1, ng2), Rounding.Largest(x2p, 1, ng2)));
            if (g1bl)
                largest = Math.Max(largest, Array.FindAll(group1BaselineData, value => value != Constant.MISSING).Select(Math.Abs).DefaultIfEmpty().Max());
            if (g2bl)
                largest = Math.Max(largest, Array.FindAll(group2BaselineData, value => value != Constant.MISSING).Select(Math.Abs).DefaultIfEmpty().Max());
            double reach = Rounding.Reach(largest);
            bool wholePairs = true;
            double centre = ng1 > 0 ? x1d[1] : 0;
            bool clustered = centre != 0 && Math.Abs(centre) <= 9007199254740992.0;
            double[] dif1 = new double[ng1 + 1], sum1 = new double[ng1 + 1], dif2 = new double[ng2 + 1], sum2 = new double[ng2 + 1];
            for (int j = 1; j <= ng1; j++)
            {
                dif1[j] = x1d[j] - x1p[j];
                wholePairs &= double.IsInteger(x1d[j]) && double.IsInteger(x1p[j]);
                if (clustered) clustered = ExactOffset(x1d[j], centre) && ExactOffset(x1p[j], centre);
                sum1[j] = x1d[j] + x1p[j];
            }
            for (int j = 1; j <= ng2; j++)
            {
                dif2[j] = x2d[j] - x2p[j];
                wholePairs &= double.IsInteger(x2d[j]) && double.IsInteger(x2p[j]);
                if (clustered) clustered = ExactOffset(x2d[j], centre) && ExactOffset(x2p[j], centre);
                sum2[j] = x2d[j] + x2p[j];
            }
            Rounding.Spread(dif1, 1, ng1, out double difbar1, out double difss1);
            Rounding.Spread(dif2, 1, ng2, out double difbar2, out double difss2);
            // The interaction uses the difference of the two mean sums. A common
            // origin cancels, and exact integer sums can be translated without loss.
            double sumReach = reach;
            if (clustered)
            {
                // Translate each observation before adding. A period sum at
                // full scale could lose a fractional change irreversibly.
                for (int j = 1; j <= ng1; j++) sum1[j] = (x1d[j] - centre) + (x1p[j] - centre);
                for (int j = 1; j <= ng2; j++) sum2[j] = (x2d[j] - centre) + (x2p[j] - centre);
                sumReach = Rounding.Reach(Math.Max(Rounding.Largest(sum1, 1, ng1), Rounding.Largest(sum2, 1, ng2)));
            }
            else if (wholePairs && largest <= (1L << 51) && ng1 > 0)
            {
                double origin = sum1[1];
                for (int j = 1; j <= ng1; j++) sum1[j] -= origin;
                for (int j = 1; j <= ng2; j++) sum2[j] -= origin;
                sumReach = Rounding.Reach(Math.Max(Rounding.Largest(sum1, 1, ng1), Rounding.Largest(sum2, 1, ng2)));
            }
            Rounding.Spread(sum1, 1, ng1, out double sumbar1, out double sumss1);
            Rounding.Spread(sum2, 1, ng2, out double sumbar2, out double sumss2);
            // Use the scale of the paired differences. A large common baseline disappears
            // in the subtraction and cannot turn a treatment effect into zero.
            // Allow one original input step for the rounding of the two readings.
            double inputStep = wholePairs || clustered ? 0 : reach / 4;
            double reach1 = Math.Max(inputStep, Rounding.Reach(Rounding.Largest(dif1, 1, ng1)));
            double reach2 = Math.Max(inputStep, Rounding.Reach(Rounding.Largest(dif2, 1, ng2)));
            double diffReach = Math.Max(reach1, reach2);
            difbar1 = Rounding.OrZero(difbar1, reach1);
            difbar2 = Rounding.OrZero(difbar2, reach2);
            sumbar1 = Rounding.OrZero(sumbar1, sumReach);
            sumbar2 = Rounding.OrZero(sumbar2, sumReach);
            double dbar1 = Rounding.Mean(ng1, j => x1d[j]), pbar1 = Rounding.Mean(ng1, j => x1p[j]);
            double dbar2 = Rounding.Mean(ng2, j => x2d[j]), pbar2 = Rounding.Mean(ng2, j => x2p[j]);
            //  the variances are from the deviations about the means (they were sums of squares less the squares of the sums,
            //  which lose figures when the values are large beside their spread): here of the drug less placebo differences of
            //  every subject, those of the second group with their signs changed
            Rounding.Spread(dif1.Skip(1).Concat(dif2.Skip(1).Select(value => -value)).ToArray(), 0, ng1 + ng2, out double totdifbar, out double totdifss);
            totdifbar = Rounding.OrZero(totdifbar, diffReach);
            double totdifvar = Rounding.SumOfSquares(totdifss, ng1 + ng2, diffReach) / Convert.ToDouble(ng1 + ng2 - 1);
            ParameterBag outputParameters = new();
            skipped += rows - ng2;
            if (skipped > 0)
            {
                IList<ParameterBag> warnList = new List<ParameterBag>();
                ParameterBag warnParameters = new();
                warnParameters.AddOutput("warn", "WARNING - " + skipped.ToString() + " subject(s) with a missing value left out");
                warnList.Add(warnParameters);
                outputParameters.AddOutput("*warn", warnList);
            }
            else
            {
                outputParameters.AddOutput("*warn", null);
            }
            outputParameters.AddOutput("grp1_p1", dbar1);
            outputParameters.AddOutput("grp1_p2", pbar1);
            outputParameters.AddOutput("grp1_diff", difbar1);
            outputParameters.AddOutput("grp2_p1", dbar2);
            outputParameters.AddOutput("grp2_p2", pbar2);
            outputParameters.AddOutput("grp2_diff", difbar2);
            double se = Math.Sqrt(totdifvar / (ng1 + ng2));
            outputParameters.AddOutput("relative_diff", totdifbar);
            outputParameters.AddOutput("relative_se", se);
            double df = Convert.ToDouble(ng1 + ng2 - 1L);
            double t = totdifbar / se;
            outputParameters.AddOutput("relative_t", t);
            outputParameters.AddOutput("relative_df", df);
            double p = PDF.tvalp(Math.Abs(t), df);
            if (p > 1.0 - p)
                p = 1.0 - p;
            outputParameters.AddOutput("relative_p", p * 2.0);
            double var = Rounding.SumOfSquares(difss1 + difss2, ng1 + ng2, diffReach) / (ng1 + ng2 - 2L);
            se = Math.Sqrt(var * (1.0 / ng2 + 1.0 / ng1));
            df = ng1 + ng2 - 2L;
            t = Rounding.OrZero(difbar1 - difbar2, diffReach) / se;
            double mag = (difbar1 - difbar2) / 2.0;
            double pot = 1.0 - GAMMA;
            double crit = PDF.tfromp(pot / 2.0, df);
            outputParameters.AddOutput("treatment_diff", difbar1 - difbar2);
            outputParameters.AddOutput("treatment_se", se);
            outputParameters.AddOutput("treatment_mag", mag);
            outputParameters.AddOutput("treatment_pc", 100 * GAMMA);
            outputParameters.AddOutput("treatment_from", mag - crit * se / 2.0);
            outputParameters.AddOutput("treatment_to", mag + crit * se / 2.0);
            outputParameters.AddOutput("treatment_t", t);
            outputParameters.AddOutput("treatment_df", df);
            p = PDF.tvalp(Math.Abs(t), df);
            if (p > 1.0 - p)
                p = 1.0 - p;
            outputParameters.AddOutput("treatment_p", p * 2.0);
            t = Rounding.OrZero(difbar1 + difbar2, diffReach) / se;
            outputParameters.AddOutput("period_diff", difbar1 + difbar2);
            outputParameters.AddOutput("period_se", se);
            outputParameters.AddOutput("period_t", t);
            outputParameters.AddOutput("period_df", df);
            p = PDF.tvalp(Math.Abs(t), df);
            if (p > 1.0 - p)
                p = 1.0 - p;
            outputParameters.AddOutput("period_p", p * 2.0);
            var = Rounding.SumOfSquares(sumss1 + sumss2, ng1 + ng2, sumReach) / (ng1 + ng2 - 2L);
            se = Math.Sqrt(var * (1.0 / ng2 + 1.0 / ng1));
            t = Rounding.OrZero(sumbar1 - sumbar2, sumReach) / se;
            outputParameters.AddOutput("tpi_sum", sumbar1 - sumbar2);
            outputParameters.AddOutput("tpi_se", se);
            outputParameters.AddOutput("tpi_t", t);
            outputParameters.AddOutput("tpi_df", df);
            p = PDF.tvalp(Math.Abs(t), df);
            if (p > 1.0 - p)
                p = 1.0 - p;
            outputParameters.AddOutput("tpi_p", p * 2.0);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// What the comparisons need from the analysis that went before: the residual degrees of freedom and mean square, the
        /// group means and the sizes, which the analysis cached (equivalent sizes after a replicated two way analysis with
        /// missing repeats), or worked out from the data as a one way analysis when nothing is cached.
        /// </summary>
        private static ParameterCarrier FindOrCalculateParameters(ParameterBag parameters)
        {
            ParameterCarrier carrier = new();
            if (parameters.ContainsKey("dfres") && parameters.ContainsKey("msres") && parameters.ContainsKey("mean") && parameters.ContainsKey("tnx"))
            {
                carrier.Dferr = parameters["dfres"].AsInt32;
                carrier.Mean = (double[])parameters["mean"].AsObject;
                if (parameters.TryGetValue("oneway_offsets", out var offsets))
                {
                    carrier.DisplayMean = carrier.Mean;
                    carrier.Mean = (double[])offsets.AsObject;
                }
                carrier.Msx = parameters["msres"].AsDouble;
                carrier.Tnx = parameters["tnx"].AsObject is int[] counts ? Array.ConvertAll(counts, n => (double)n) : (double[])parameters["tnx"].AsObject;
                carrier.EquivalentSizes = parameters.ContainsKey("equivalent_sizes") && parameters["equivalent_sizes"].AsBoolean;
            }
            else
            {
                DataFrame frame = parameters["data"].AsDataFrame;

                int[] tnx = new int[frame.VariableCount];
                double[] mean = new double[frame.VariableCount];
                int ntot = 0;
                double sserror = 0;   // within groups, accumulated directly from the deviations about the group means
                double origin = OneWayOrigin(frame);
                for (int d = 0; d < frame.VariableCount; d++)
                {
                    double[] values = OneWayValues(frame.Variables[d] as DoubleVariable, origin);
                    tnx[d] = values.Length;
                    ntot += values.Length;
                    Rounding.Spread(values, 0, values.Length, out mean[d], out double within);
                    sserror += within;
                }
                int dferr = ntot - frame.VariableCount;
                // double msgroup = ssgroup / dfgroup; Never used.  PJC 2012/04/09.
                double mserr = sserror / Convert.ToDouble(dferr);

                carrier.Dferr = dferr;
                carrier.Mean = mean;
                if (origin != 0)
                    carrier.DisplayMean = Array.ConvertAll(mean, value => value + origin);
                carrier.Msx = mserr;
                carrier.Tnx = Array.ConvertAll(tnx, n => (double)n);
            }
            //  Means that only rounding sets apart, by less than a thousand millionth of their standard error, are the same mean: the
            //  Newman-Keuls method counts how many different means a pair spans, and a difference of 0 is to be 0.
            carrier.Mean = (double[])carrier.Mean.Clone();
            double[] reach = new double[parameters["data"].AsDataFrame.VariableCount];
            for (int d = 0; d < reach.Length; d++)
                reach[d] = 1e-9 * Math.Sqrt(carrier.Msx / carrier.Tnx[d]) + Rounding.Reach(carrier.Mean[d]);
            ExFortran.SettleTies(carrier.Mean, reach, 0, reach.Length);
            carrier.DisplayMean ??= carrier.Mean;
            return carrier;
        }

        /// <summary>
        /// Puts n contrasts, from place 1 on, in descending order of their statistics. Those with the same statistic stay in the order of
        /// the columns, though rounding may have set their statistics a little apart.
        /// </summary>
        private static void SortContrasts(Contraster[] hold, int n)
        {
            double[] statistic = new double[n + 1];
            double largest = 0.0;
            for (int i = 1; i <= n; i++)
            {
                statistic[i] = hold[i].Absdelta;
                if (double.IsFinite(statistic[i]))
                    largest = Math.Max(largest, statistic[i]);
            }
            double[] reach = new double[n + 1];
            Array.Fill(reach, 1e-10 * largest);
            ExFortran.SettleTies(statistic, reach, 1, n);
            int[] order = Enumerable.Range(1, n).OrderByDescending(i => statistic[i]).ToArray();
            Contraster[] sorted = Array.ConvertAll(order, i => hold[i]);
            Array.Copy(sorted, 0, hold, 1, n);
        }

        //  A confidence level that is not above 0 and below 1 (0% or 100%, which the form allows) is taken as 95%, as the other
        //  reports of the program take it; the level that is used is the one that is printed.
        private static double XLevel(double level) => level > 0.0 && level < 1.0 ? level : 0.95;

        /// <summary>
        /// Whether two group sizes are the same: whole numbers compare exactly, equivalent sizes to within rounding.
        /// </summary>
        private static bool SameSize(double a, double b) => Math.Abs(a - b) <= 1e-9 * Math.Max(Math.Abs(a), Math.Abs(b));

        /// <summary>
        /// A group size for a report: a whole number as an integer, which prints as it always did, an equivalent size as a double, which the template rounds.
        /// </summary>
        private static object WholeOrEquivalentSize(double size) => size == Math.Floor(size) && size <= int.MaxValue ? (object)(int)size : size;

        /// <summary>
        /// Rank the codes of one Latin square factor to 1..n, whatever values they are and whatever order they come in.
        /// </summary>
        private static int[] LatinSquareIndexes(double[] codes, int nn, int n, string factor)
        {
            double[] sorted = new double[nn];
            Array.Copy(codes, 1, sorted, 0, nn);
            Array.Sort(sorted);
            List<double> levels = new();
            foreach (double code in sorted)
                if (levels.Count == 0 || levels[levels.Count - 1] != code)
                    levels.Add(code);
            if (levels.Count != n)
                throw new TemplateOperationCancelledException("The " + factor + " factor must have exactly " + n.ToString() + " distinct codes for a " + n.ToString() + " by " + n.ToString() + " Latin square (it has " + levels.Count.ToString() + ").", "Latin Square");
            int[] index = new int[nn + 1];
            for (int i = 1; i <= nn; i++)
                index[i] = levels.BinarySearch(codes[i]) + 1;
            return index;
        }

        private class Contraster
        {
            public double Absdelta;
            public double Delta;
            public double Mean1;
            public double Mean2;
            public double Ll;
            public double Ul;
            public double P;
            public double Q;
            public long Gps;
            public double N;           //  Dunnett: the size of the group (its equivalent size after a replicated two way analysis with missing repeats)
            public bool Significant;   //  declared different at the chosen level (for Newman-Keuls, after the step-down rule)
            public bool NotTested;     //  Newman-Keuls: inside a wider range of ordered means that is not significant
            public int Lo;             //  Newman-Keuls: the first and last positions, among the ordered means, that the contrast spans
            public int Hi;
            public string Lab1;
            public string Lab2;
        }

        private class ParameterCarrier
        {
            public double[] Tnx;   //  group sizes: whole numbers, except the equivalent sizes after a replicated two way analysis with missing repeats
            public bool EquivalentSizes;   //  the sizes are those equivalent sizes
            public double Msx;
            public double[] Mean;
            public double[] DisplayMean;
            public int Dferr;
        }

        private class SignificantContrasts
        {
            public readonly List<string> Significant;
            public double Mean;

            public SignificantContrasts()
            {
                Significant = new List<string>();
            }
        }
    }
}

using StatsDirect.Numerics;
using System;

namespace StatsDirect.Builtins
{
    /// <summary>
    /// Named "Context" because this was originally a way of storing regression calculations and passing them to follow-on operations.  It's now a general calculation tool in addition to that use.
    /// </summary>
    [Serializable]
    public class SimpleLinearRegressionContext
    {
        // What the fit leaves in the properties (CalculateLeastSquaresMethod), with mx and my the means of x and y:
        //     NX          the number of points
        //     SumX        the sum of x
        //     SSX, SSY    the sums of squares about the means: the sum of (x - mx)^2, and of (y - my)^2
        //     SDX         the standard deviation of x: sqrt(SSX / (NX - 1))
        //     Slope       the sum of (x - mx)(y - my) over SSX;  YIntercept  my - Slope mx, so that the line passes through the means
        //     R           the correlation coefficient: the sum of (x - mx)(y - my) over sqrt(SSX SSY)
        //     SSREG       the sum of squares that the line accounts for: the square of the sum of (x - mx)(y - my), over SSX
        //     MS          the residual mean square: ResidualSS / (NX - 2);  SeEst  its square root, or the missing value if it is not above 0
        // and from CalcRcia:
        //     DF          the degrees of freedom of the residual mean square: NX - 2
        //     CIT, PERT   the deviate of Student's t on DF degrees of freedom for the confidence that was asked for
        //     P0          1 less the confidence
        // A and G are set by the reports that use them.
        public double[] X { get; private set; }
        public double[] Y { get; private set; }
        private bool calculated;

        public double YIntercept { get; private set; }
        public double Slope { get; private set; }
        public int DF { get; private set; }
        public double CIT { get; private set; }
        public double P0 { get; private set; }
        public double SumX { get; private set; }
        public double SSX { get; private set; }
        public double SSY { get; private set; }
        public double SDX { get; private set; }
        public double SSREG { get; private set; }
        /// <summary>The sum of the squares of the vertical distances of the points from the line.</summary>
        public double ResidualSS { get; private set; }
        public double MS { get; private set; }
        public double PERT { get; private set; }
        /// <summary>
        /// Correlation coefficient
        /// </summary>
        public double R { get; private set; }
        /// <summary>
        /// Estimated standard error
        /// </summary>
        public double SeEst { get; private set; }
        public int NX { get; private set; }
        /// <summary>
        /// True when the fit is perfect within the precision of the readings
        /// </summary>
        public bool IsPerfectCorrelation { get; private set; }
        public double A { get; set; }
        public double G { get; set; }
        public string XTitle { get; }
        public string YTitle { get; }

        /// <summary>
        /// Create a context to calculate the results of a linear regression on x and y.
        /// </summary>
        /// <param name="x">0-based</param>
        /// <param name="y">0-based</param>
        public SimpleLinearRegressionContext(double[] x, double[] y, string xTitle, string yTitle)
        {
            X = x;
            Y = y;
            XTitle = xTitle;
            YTitle = yTitle;
            NX = X.Length;
        }

        /// <summary>
        /// Apply function to each element of X, storing the result back into X.
        /// </summary>
        public void ApplyToX(Func<double, double> function)
        {
            for (int i = 0; i < X.Length; i++)
                X[i] = function.Invoke(X[i]);
        }

        /// <summary>
        /// Apply function to each element of Y, storing the result back into Y.
        /// </summary>
        public void ApplyToY(Func<double, double> function)
        {
            for (int i = 0; i < Y.Length; i++)
                Y[i] = function.Invoke(Y[i]);
        }

        // With a constant in the model, subtracting the same amount from every outcome
        // changes only the intercept. Use this for tightly clustered readings, where
        // the baseline can cost over half the available precision. All these differences
        // are exact. Leave a span on the near side, so a fitted point does not acquire an
        // artificial zero at the origin in checks of an exact fit.
        internal static double ResponseOrigin(double[] values, int first, int count)
        {
            if (count < 2) return 0;
            double low = values[first], high = low;
            for (int i = first; i < first + count; i++)
            {
                double value = values[i];
                if (!double.IsFinite(value) || Math.Abs(value) > 9007199254740992.0 ||
                    (!double.IsInteger(value) && Rounding.Reach(value) < 5e-7)) return 0;
                low = Math.Min(low, value);
                high = Math.Max(high, value);
            }
            double span = high - low;
            double near = low > 0 ? low : high < 0 ? high : 0;
            if (span == 0 || span > Math.Abs(near) * Math.Sqrt(Constant.EPSNEG)) return 0;
            return near > 0 ? near - span : near + span;
        }

        /// <summary>
        /// Fits the line of y on x by least squares.  The fit is made once: a second call does nothing.
        /// </summary>
        public void CalculateLeastSquaresMethod()
        {
            if (calculated)
                return;

            // A large common predictor origin can make even the fitted
            // mean inaccurate if evaluated as intercept + slope * x.
            double x0 = CloseOrigin(X);
            double y0 = CloseOrigin(Y);
            double[] x = x0 == 0 ? X : Array.ConvertAll(X, value => value - x0);
            double[] y = y0 == 0 ? Y : Array.ConvertAll(Y, value => value - y0);
            Fit(x, y);
            double scale = Rounding.Largest(y, 0, NX);
            double trend = 0, level = 0;
            double factor = TrendScale(scale, NX, i => x[i], i => y[i]);
            if (SSX > 0 && Slope != 0 && double.IsFinite(Slope) && factor != 0)
            {
                // Removing a line changes neither the residuals nor their
                // variance. A large slope and intercept can occur together.
                double small = scale * Math.Sqrt(Constant.EPSNEG);
                trend = Math.Round(Slope * factor) / factor;
                if (trend == 0 || !SmallRemainder(x, y, trend, factor, small, out level))
                    trend = SmallRemainder(x, y, Slope, factor, small, out level) ? Slope : 0;
                if (trend == 0) level = 0;
                else
                {
                    double total = SSY;
                    double[] rest = new double[NX];
                    for (int i = 0; i < NX; i++)
                        rest[i] = RemoveLine(x[i], y[i], trend, level);
                    Fit(x, rest, detrended: true);
                    SSY = total;
                    SSREG = Math.Max(0, total - ResidualSS);
                    R = Math.CopySign(Math.Sqrt(SSREG / total), trend);
                    IsPerfectCorrelation = ResidualSS == 0;
                }
            }
            if (x0 != 0 || y0 != 0 || trend != 0)
            {
                LocalLine = new LocalFit(x0, y0, SumX / NX, trend, level, Slope, YIntercept);
                SumX += NX * x0;
                Slope += trend;
                YIntercept = LocalLine.Value(0);
            }
            if (SSREG > 0 && double.IsFinite(SSREG) && ResidualSS > 0 && double.IsFinite(ResidualSS))
            {
                // A rounded correlation of one is not evidence of a perfect fit.
                R = Math.Clamp(R, -1, 1);
                IsPerfectCorrelation = false;
            }
            calculated = true;
        }

        private static double CloseOrigin(double[] values)
        {
            if (values.Length < 2) return 0;
            double first = values[0], bound = Math.Abs(first) * Math.Sqrt(Constant.EPSNEG);
            if (bound == 0 || !double.IsFinite(bound)) return 0;
            foreach (double v in values)
                if (Math.Abs(v - first) > bound) return 0;
            return first;
        }

        // Small changes of unit should not turn a measurable lack of fit into
        // a perfect line. For smaller responses check the chord first. Keep
        // the usual decimal allowance unless a point departs by more than
        // four local steps and two steps at the largest reading.
        internal static double TrendScale(double scale, int n, Func<int, double> x, Func<int, double> y)
        {
            if (!(scale > 0 && scale <= 9007199254740992.0) || n < 3) return 0;
            if (Rounding.Reach(scale) >= 5e-7) return 1;
            int lo = 0, hi = 0;
            for (int i = 1; i < n; i++)
            {
                if (x(i) < x(lo)) lo = i;
                if (x(i) > x(hi)) hi = i;
            }
            double width = x(hi) - x(lo);
            if (!(width > 0 && double.IsFinite(width))) return 0;
            bool departed = false;
            double lower = Rounding.Reach(scale) / 2, upper = scale * Math.Sqrt(Constant.EPSNEG);
            for (int i = 0; i < n; i++)
            {
                double u = (x(i) - x(lo)) / width;
                double difference = Math.Abs(y(i) - Math.FusedMultiplyAdd(u, y(hi) - y(lo), y(lo)));
                if (!(difference <= upper)) return 0;
                if (difference > Math.Max(lower, Rounding.Reach(y(i)))) departed = true;
            }
            double factor = Math.ScaleB(1, 49 - Math.ILogB(scale));
            return departed && double.IsFinite(factor) ? factor : 0;
        }

        private static double RemoveLine(double x, double y, double slope, double level)
        {
            // Recover any part of y - level lost in the first subtraction.
            // In particular y may itself be a tiny measurement near zero.
            double d = y - level;
            double low = Math.Abs(y) >= Math.Abs(level) ? (y - d) - level : y - (d + level);
            return Math.FusedMultiplyAdd(-slope, x, d) + low;
        }

        private static bool SmallRemainder(double[] x, double[] y, double slope, double factor, double bound, out double level)
        {
            level = Math.FusedMultiplyAdd(-slope, x[0], y[0]);
            level = Math.Abs(level) <= bound ? 0 : Math.Round(level * factor) / factor;
            if (!double.IsFinite(level)) return false;
            for (int i = 0; i < x.Length; i++)
                if (!(Math.Abs(RemoveLine(x[i], y[i], slope, level)) <= bound)) return false;
            return true;
        }

        // Keep just the fitted coordinates for interpolation and interval plots.
        // No copy of either column is retained with the report.
        [Serializable]
        internal sealed record LocalFit(double X0, double Y0, double MeanX, double Trend, double Level, double Correction, double Offset)
        {
            internal double Difference(double x, double y) =>
                RemoveLine(x - X0, y - Y0, Trend, Level) - Math.FusedMultiplyAdd(Correction, x - X0, Offset);
            internal double Value(double x) =>
                Y0 + (Math.FusedMultiplyAdd(Trend, x - X0, Level) + Math.FusedMultiplyAdd(Correction, x - X0, Offset));
            internal double Distance(double x) => (x - X0) - MeanX;
        }

        internal LocalFit LocalLine { get; private set; }
        internal double Predicted(double x) => LocalLine?.Value(x) ?? Slope * x + YIntercept;
        internal double Distance(double x) => LocalLine?.Distance(x) ?? x - SumX / NX;
        internal double AtResponse(double y) => LocalLine == null ? (y - YIntercept) / Slope :
            LocalLine.X0 + (((y - LocalLine.Y0) - LocalLine.Level) - LocalLine.Offset) / Slope;

        private void Fit(double[] x, double[] y, bool detrended = false)
        {
            // The sums of squares and products are taken about the means.  Taken about zero and corrected afterwards (the sum of x squared less
            // the square of the sum over n, and so on) they lose their leading figures when the values are large beside their spread.
            Rounding.Spread(x, 0, NX, out double meanX, out double ssx);
            double origin = ResponseOrigin(y, 0, NX);
            double[] response = origin == 0 ? y : Array.ConvertAll(y, value => value - origin);
            Rounding.Spread(response, 0, NX, out double meanY, out double ssy);
            SumX = meanX * NX;
            SSX = ssx;
            SSY = ssy;
            double xy = 0.0;
            for (int n = 0; n < NX; n++)
                xy += (x[n] - meanX) * (response[n] - meanY);
            SDX = Math.Sqrt(SSX / (NX - 1));
            // How far rounding can have moved a point from the line.  A slope that is no more than that makes of a level line is 0, and
            // points that are no further than that from the line are on it.
            double reach = Rounding.Reach(Rounding.Largest(response, 0, NX)) + Rounding.Reach(Rounding.Largest(x, 0, NX)) * Math.Sqrt(SSY / SSX);
            SSREG = Rounding.SumOfSquares(xy * xy / SSX, NX, reach);
            if (SSREG == 0.0)
                xy = 0.0;
            Slope = xy / SSX;
            double atMean = Slope * meanX;
            YIntercept = origin + (meanY - atMean);
            // A small intercept can be visible at the origin even when it is below the
            // rounding of the fitted mean. Check the through-origin line at each reading.
            if (YIntercept != 0.0 && Math.Abs(YIntercept) <= Rounding.Reach(Math.Max(Math.Abs(meanY), Math.Abs(atMean))))
            {
                bool throughOrigin = true;
                for (int i = 0; i < NX; i++)
                {
                    double fitted = Slope * x[i];
                    if (Math.Abs(y[i] - fitted) > Rounding.Reach(Math.Max(Math.Abs(fitted), Math.Abs(y[i]))))
                    {
                        throughOrigin = false;
                        break;
                    }
                }
                if (throughOrigin) YIntercept = 0.0;
            }
            // With two predictor levels including zero the intercept is the mean
            // response at zero. The difference of the fitted means can lose it entirely.
            if (SSREG > 0 && (detrended || Math.Abs(YIntercept) <= Rounding.Reach(Math.Max(Math.Abs(meanY), Math.Abs(atMean)))))
            {
                double level = 0;
                int zeros = 0;
                bool twoLevels = true;
                for (int i = 0; i < NX; i++)
                    if (x[i] == 0) zeros++;
                    else if (level == 0) level = x[i];
                    else if (x[i] != level) { twoLevels = false; break; }
                if (twoLevels && zeros > 0 && zeros < NX)
                {
                    double[] group = new double[zeros];
                    for (int i = 0, j = 0; i < NX; i++)
                        if (x[i] == 0) group[j++] = y[i];
                    YIntercept = Rounding.Mean(zeros, i => group[i - 1]);
                }
            }
            R = xy / Math.Sqrt(SSX * SSY);
            // The residual sum of squares is that of the distances from the line: taken from the total less the regression sum of squares
            // it loses figures when the points are close to the line, and can be less than 0.
            double ssres = 0.0;
            for (int n = 0; n < NX; n++)
            {
                double distance = response[n] - meanY - Slope * (x[n] - meanX);
                ssres += distance * distance;
            }
            ResidualSS = Rounding.SumOfSquares(ssres, NX, reach);
            if (ResidualSS == 0.0 && SSREG > 0.0)
            {
                SSREG = SSY;
                R = Math.Sign(xy);
            }
            IsPerfectCorrelation = Math.Abs(R) >= 1;
            MS = ResidualSS / (NX - 2);
            SeEst = MS > 0.0 ? Math.Sqrt(MS) : Constant.MISSING;
        }

        /// <summary>
        /// Release any hold on large data arrays as we may be serialised
        /// </summary>
        public SimpleLinearRegressionContext StripForOutput()
        {
            X = null;
            Y = null;
            return this;
        }

        /// <summary>
        /// Sets the degrees of freedom and the deviate of Student's t for a confidence interval.
        /// </summary>
        /// <param name="regressionGamma">The confidence, as a proportion.</param>
        public void CalcRcia(double regressionGamma)
        {
            if (!(regressionGamma > 0.0 && regressionGamma < 1.0)) regressionGamma = 0.95;
            // Either this will have data, or CalculateLeastSquaresMethod() will have been run and NX will have been set.
            if (null != X)
                NX = X.Length;
            DF = NX - 2;
            MathDbl.civ(DF, out double cit, regressionGamma, out double P0);
            PERT = cit;
            CIT = cit;
            this.P0 = P0;
        }
    }
}

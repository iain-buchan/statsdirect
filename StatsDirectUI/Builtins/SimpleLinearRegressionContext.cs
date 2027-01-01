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
        /// True iff correlation coefficient is 1 or -1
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
        // changes only the intercept. Use this for tightly clustered whole readings, where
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
                if (!double.IsInteger(value) || Math.Abs(value) > 9007199254740992.0) return 0;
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

            // The sums of squares and products are taken about the means.  Taken about zero and corrected afterwards (the sum of x squared less
            // the square of the sum over n, and so on) they lose their leading figures when the values are large beside their spread.
            Rounding.Spread(X, 0, NX, out double meanX, out double ssx);
            double origin = ResponseOrigin(Y, 0, NX);
            double[] response = origin == 0 ? Y : Array.ConvertAll(Y, value => value - origin);
            Rounding.Spread(response, 0, NX, out double meanY, out double ssy);
            SumX = meanX * NX;
            SSX = ssx;
            SSY = ssy;
            double xy = 0.0;
            for (int n = 0; n < NX; n++)
                xy += (X[n] - meanX) * (response[n] - meanY);
            SDX = Math.Sqrt(SSX / (NX - 1));
            // How far rounding can have moved a point from the line.  A slope that is no more than that makes of a level line is 0, and
            // points that are no further than that from the line are on it.
            double reach = Rounding.Reach(Rounding.Largest(response, 0, NX)) + Rounding.Reach(Rounding.Largest(X, 0, NX)) * Math.Sqrt(SSY / SSX);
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
                    double y = Slope * X[i];
                    if (Math.Abs(Y[i] - y) > Rounding.Reach(Math.Max(Math.Abs(y), Math.Abs(Y[i]))))
                    {
                        throughOrigin = false;
                        break;
                    }
                }
                if (throughOrigin) YIntercept = 0.0;
            }
            // With two predictor levels including zero the intercept is the mean
            // response at zero. The difference of the fitted means can lose it entirely.
            if (SSREG > 0 && Math.Abs(YIntercept) <= Rounding.Reach(Math.Max(Math.Abs(meanY), Math.Abs(atMean))))
            {
                double level = 0;
                int zeros = 0;
                bool twoLevels = true;
                for (int i = 0; i < NX; i++)
                    if (X[i] == 0) zeros++;
                    else if (level == 0) level = X[i];
                    else if (X[i] != level) { twoLevels = false; break; }
                if (twoLevels && zeros > 0 && zeros < NX)
                {
                    double[] group = new double[zeros];
                    for (int i = 0, j = 0; i < NX; i++)
                        if (X[i] == 0) group[j++] = Y[i];
                    YIntercept = Rounding.Mean(zeros, i => group[i - 1]);
                }
            }
            R = xy / Math.Sqrt(SSX * SSY);
            // The residual sum of squares is that of the distances from the line: taken from the total less the regression sum of squares
            // it loses figures when the points are close to the line, and can be less than 0.
            double ssres = 0.0;
            for (int n = 0; n < NX; n++)
            {
                double distance = response[n] - meanY - Slope * (X[n] - meanX);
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
            calculated = true;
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

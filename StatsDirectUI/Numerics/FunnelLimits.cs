using System;

namespace StatsDirect.Numerics
{
    /// <summary>What a funnel plot shows: a proportion against the number of cases, or a ratio of observed to expected events against the expected events.</summary>
    public enum FunnelKind
    {
        Proportion,
        Ratio
    }

    /// <summary>
    /// Control limits of a funnel plot for comparing the performance of units such as hospitals or surgeons.
    /// The exact limits are those of Spiegelhalter DJ, Funnel plots for comparing institutional performance, Statistics in
    /// Medicine 2005;24:1185-1202: for a tail area p the limit is (r - a) / precision, where r is the smallest count whose
    /// cumulative probability under the target reaches p and a = (F(r) - p) / f(r) interpolates between r - 1 and r.
    /// The allowance for over-dispersion is the additive random effects variance estimated from Winsorised z-scores
    /// (Spiegelhalter DJ, Handling over-dispersion of performance indicators, Quality and Safety in Health Care 2005;14:347-351),
    /// with the z-scores taken on the scale that stabilises the variance: the arcsine of the square root of a proportion and the
    /// square root of a ratio (Spiegelhalter DJ and others, Statistical methods for healthcare regulation: rating, screening and
    /// surveillance, Journal of the Royal Statistical Society A 2012;175:1-47).
    /// </summary>
    /// <remarks>
    /// The events of a ratio are counted over time or place, and are Poisson, or they are the outcomes of cases, as after a logistic regression.
    /// A case has the event once or not at all, so the number of events among cases varies less than a Poisson count, the more so the more common
    /// the event. The functions then take the proportion of cases that have the event, and the count is binomial: that of the
    /// expected / proportion cases which, at the overall proportion, have as many expected events as the unit. This follows the risk of a
    /// unit's cases, which its number of cases does not. The proportion is 0 where the count is Poisson, to which the binomial tends as the
    /// proportion falls to 0. The number of those cases is seldom whole, which the incomplete beta ratio does not need it to be.
    /// </remarks>
    public static class FunnelLimits
    {
        /// <summary>The tail area beyond each inner (95%) limit.</summary>
        public const double InnerTail = 0.025;

        /// <summary>The tail area beyond each outer (99.8%) limit.</summary>
        public const double OuterTail = 0.001;

        /// <summary>The fraction of z-scores Winsorised at each end before the over-dispersion is estimated.</summary>
        public const double WinsorFraction = 0.1;

        /// <summary>P(R &lt;= r) for R binomial on n trials with probability theta. The number of trials need not be whole.</summary>
        public static double BinomialCdf(long r, double n, double theta)
        {
            if (r < 0)
                return 0.0;
            if (r >= n)
                return 1.0;
            if (theta <= 0.0)
                return 1.0;
            if (theta >= 1.0)
                return 0.0;
            // P(R <= r) is the incomplete beta ratio of n - r and r + 1 at 1 - theta
            double value = PDF.betain(1.0 - theta, theta, n - r, r + 1.0, out int ifault);
            if (ifault == 0 && !double.IsNaN(value))
                return Math.Min(1.0, Math.Max(0.0, value));
            double sum = 0.0;
            for (long k = 0; k <= r; k++)
                sum += BinomialPmf(k, n, theta);
            return Math.Min(1.0, sum);
        }

        /// <summary>
        /// P(R = r) for R binomial on n trials with probability theta. Of a number of trials that is not whole, the last count, the next whole
        /// number above it, has the probability that the counts below leave.
        /// </summary>
        public static double BinomialPmf(long r, double n, double theta)
        {
            if (r < 0 || r >= n + 1.0)
                return 0.0;
            if (theta <= 0.0)
                return r == 0 ? 1.0 : 0.0;
            if (theta >= 1.0)
                return r >= n ? 1.0 : 0.0;
            if (r > n)
                return 1.0 - BinomialCdf(r - 1, n, theta);
            return Math.Exp(PDF.alogam(n + 1.0) - PDF.alogam(r + 1.0) - PDF.alogam(n - r + 1.0)
                + r * Math.Log(theta) + (n - r) * double.LogP1(-theta));
        }

        /// <summary>P(R &lt;= r) for R Poisson with the given mean.</summary>
        public static double PoissonCdf(long r, double mean)
        {
            if (r < 0)
                return 0.0;
            if (mean <= 0.0)
                return 1.0;
            // P(R <= r) is the upper tail of the gamma distribution of shape r + 1 at the mean
            double value = PDF.gammad(mean, r + 1.0, true, out int ifault);
            if (ifault == 0 && !double.IsNaN(value))
                return Math.Min(1.0, Math.Max(0.0, value));
            double sum = 0.0;
            for (long k = 0; k <= r; k++)
                sum += PoissonPmf(k, mean);
            return Math.Min(1.0, sum);
        }

        /// <summary>P(R = r) for R Poisson with the given mean.</summary>
        public static double PoissonPmf(long r, double mean)
        {
            if (r < 0)
                return 0.0;
            if (mean <= 0.0)
                return r == 0 ? 1.0 : 0.0;
            return Math.Exp(-mean + r * Math.Log(mean) - PDF.alogam(r + 1.0));
        }

        /// <summary>The smallest r with P(R &lt;= r) &gt;= p for R binomial on n trials with probability theta.</summary>
        public static long BinomialQuantile(double theta, double n, double p)
        {
            long low = -1, high = (long)Math.Ceiling(n);   // the cumulative probability is below p at low and at least p at high
            while (high - low > 1)
            {
                long middle = low + (high - low) / 2;
                if (BinomialCdf(middle, n, theta) >= p)
                    high = middle;
                else
                    low = middle;
            }
            return high;
        }

        /// <summary>The smallest r with P(R &lt;= r) &gt;= p for R Poisson with the given mean.</summary>
        public static long PoissonQuantile(double mean, double p)
        {
            long low = -1;
            long high = (long)Math.Ceiling(mean + 10.0 * Math.Sqrt(Math.Max(mean, 1.0))) + 10;
            while (PoissonCdf(high, mean) < p && high < long.MaxValue / 4)
            {
                low = high;
                high *= 2;
            }
            while (high - low > 1)
            {
                long middle = low + (high - low) / 2;
                if (PoissonCdf(middle, mean) >= p)
                    high = middle;
                else
                    low = middle;
            }
            return high;
        }

        /// <summary>
        /// The interpolated exact limit of an observed proportion out of n cases at cumulative probability p, when the true
        /// proportion is the target: (r - a) / n, kept within 0 and 1.
        /// </summary>
        public static double BinomialProportionLimit(double target, long n, double p)
            => Math.Min(1.0, Math.Max(0.0, BinomialCountLimit(target, n, p) / n));

        /// <summary>
        /// The interpolated exact limit of a ratio of observed to expected events at cumulative probability p, when the true ratio is the
        /// target and the events are the outcomes of cases, of which the given proportion have the event: (r - a) / expected, never below 0.
        /// </summary>
        public static double BinomialRatioLimit(double target, double proportion, double expected, double p)
            => Math.Max(0.0, BinomialCountLimit(target * proportion, expected / proportion, p) / expected);

        // r - a for the smallest binomial count r whose cumulative probability reaches p
        private static double BinomialCountLimit(double theta, double n, double p)
        {
            long r = BinomialQuantile(theta, n, p);
            return r - Interpolation(BinomialCdf(r, n, theta), BinomialPmf(r, n, theta), p);
        }

        /// <summary>
        /// The interpolated exact limit of a ratio of observed to expected events at cumulative probability p, when the true
        /// ratio is the target and the observed count is Poisson: (r - a) / expected, never below 0.
        /// </summary>
        public static double PoissonRatioLimit(double target, double expected, double p)
        {
            double mean = target * expected;
            long r = PoissonQuantile(mean, p);
            double limit = (r - Interpolation(PoissonCdf(r, mean), PoissonPmf(r, mean), p)) / expected;
            return Math.Max(0.0, limit);
        }

        // a = (F(r) - p) / f(r): 0 where the cumulative probability at r is exactly p, towards 1 where it only just reaches p at r
        private static double Interpolation(double cumulative, double point, double p)
        {
            if (!(point > 0.0))
                return 0.0;
            return Math.Min(1.0, Math.Max(0.0, (cumulative - p) / point));
        }

        /// <summary>
        /// A value on the scale that stabilises its variance: the arcsine of the square root of a proportion, and the square root
        /// of a ratio. On that scale the variance of a unit's value about the target is close to 1 / (4 precision) whatever the target.
        /// </summary>
        public static double Stabilised(FunnelKind kind, double value)
            => kind == FunnelKind.Proportion ? Math.Asin(Math.Sqrt(Math.Min(1.0, Math.Max(0.0, value)))) : Math.Sqrt(Math.Max(0.0, value));

        /// <summary>The variance of a stabilised value at the given precision when there is no over-dispersion: 1 / (4 precision).</summary>
        public static double StabilisedVariance(double precision) => 1.0 / (4.0 * precision);

        /// <summary>
        /// The limits at one precision (the number of cases of a proportion, the expected events of a ratio) that leave the given
        /// tail area beyond each: exact where tau2 is 0. Where over-dispersion is allowed for, the limits are worked out on the
        /// stabilised scale, the stabilised target -/+ z sqrt(1 / (4 precision) + tau2), and brought back to the scale of the plot.
        /// The proportion is that of the cases that have the event, where the events of a ratio are the outcomes of cases: see the remarks above.
        /// </summary>
        public static void Limits(FunnelKind kind, double target, double precision, double tail, double tau2, out double lower, out double upper, double proportion = 0.0)
        {
            if (tau2 > 0.0)
            {
                if (IsOfCases(kind, proportion))
                {
                    Limits(FunnelKind.Proportion, target * proportion, precision / proportion, tail, tau2, out lower, out upper);
                    lower /= proportion;
                    upper /= proportion;
                    return;
                }
                double centre = Stabilised(kind, target);
                double halfWidth = PDF.gauinv(1.0 - tail) * Math.Sqrt(StabilisedVariance(precision) + tau2);
                double low = Math.Max(0.0, centre - halfWidth), high = centre + halfWidth;
                if (kind == FunnelKind.Proportion)
                {
                    double sineLow = Math.Sin(low), sineHigh = Math.Sin(Math.Min(Math.PI / 2.0, high));
                    lower = sineLow * sineLow;
                    upper = sineHigh * sineHigh;
                }
                else
                {
                    lower = low * low;
                    upper = high * high;
                }
            }
            else if (kind == FunnelKind.Proportion)
            {
                long n = Math.Max(1L, (long)Math.Round(precision));
                lower = BinomialProportionLimit(target, n, tail);
                upper = BinomialProportionLimit(target, n, 1.0 - tail);
            }
            else if (proportion > 0.0)
            {
                lower = BinomialRatioLimit(target, proportion, precision, tail);
                upper = BinomialRatioLimit(target, proportion, precision, 1.0 - tail);
            }
            else
            {
                lower = PoissonRatioLimit(target, precision, tail);
                upper = PoissonRatioLimit(target, precision, 1.0 - tail);
            }
        }

        // Whether the events of a ratio are the outcomes of cases, so that the ratio is a proportion of cases over the overall proportion.
        private static bool IsOfCases(FunnelKind kind, double proportion) => kind == FunnelKind.Ratio && proportion > 0.0;

        /// <summary>
        /// The over-dispersion of the units about the target. Each unit's z-score is taken on the stabilised scale: the stabilised
        /// value less the stabilised target, over s, where s^2 = 1 / (4 precision). The z-scores are Winsorised: those below the
        /// quantile of the Winsor fraction are set to it, and those above the quantile of its complement to that (quantiles by
        /// linear interpolation between order statistics). phi is the mean of the squared Winsorised z-scores; tau2, the additive
        /// variance between units on the stabilised scale, is (I phi - (I - 1)) / (sum w - sum w^2 / sum w) with w = 1 / s^2, or
        /// 0 where I phi does not exceed I - 1.
        /// A ratio of events that are the outcomes of cases is taken as the proportion that it stands for, y times the proportion, of
        /// precision / proportion cases, so its phi and tau2 are on the scale of a proportion.
        /// </summary>
        public static void Overdispersion(FunnelKind kind, double[] y, double[] precision, double target, out double phi, out double tau2, double proportion = 0.0)
        {
            if (IsOfCases(kind, proportion))
            {
                Overdispersion(FunnelKind.Proportion, Array.ConvertAll(y, ratio => ratio * proportion), Array.ConvertAll(precision, expected => expected / proportion),
                    target * proportion, out phi, out tau2);
                return;
            }
            int units = y.Length;
            phi = Constant.MISSING;
            tau2 = 0.0;
            if (units < 2)
                return;
            double centre = Stabilised(kind, target);
            double[] variances = new double[units];
            double[] z = new double[units];
            for (int i = 0; i < units; i++)
            {
                variances[i] = StabilisedVariance(precision[i]);
                double deviation = Stabilised(kind, y[i]) - centre;
                z[i] = Rounding.OrZero(deviation, Rounding.Reach(centre)) / Math.Sqrt(variances[i]);
            }
            double[] sorted = (double[])z.Clone();
            Array.Sort(sorted);
            double low = Quantile(sorted, WinsorFraction), high = Quantile(sorted, 1.0 - WinsorFraction);
            double sumSquares = 0.0, sumWeights = 0.0, sumSquaredWeights = 0.0;
            for (int i = 0; i < units; i++)
            {
                double winsorised = Math.Min(high, Math.Max(low, z[i]));
                sumSquares += winsorised * winsorised;
                double weight = 1.0 / variances[i];
                sumWeights += weight;
                sumSquaredWeights += weight * weight;
            }
            phi = sumSquares / units;
            double denominator = sumWeights - sumSquaredWeights / sumWeights;
            if (units * phi > units - 1 && denominator > 0.0)
                tau2 = (units * phi - (units - 1)) / denominator;
        }

        /// <summary>The quantile of sorted values at probability q, by linear interpolation between order statistics (R's default, type 7).</summary>
        public static double Quantile(double[] sorted, double q)
        {
            double position = (sorted.Length - 1) * q;
            int below = (int)Math.Floor(position);
            if (below >= sorted.Length - 1)
                return sorted[^1];
            return sorted[below] + (position - below) * (sorted[below + 1] - sorted[below]);
        }

        /// <summary>
        /// Where a value lies: 2 above the upper outer limit, 1 above the upper inner limit, 0 within the inner limits,
        /// -1 below the lower inner limit and -2 below the lower outer limit.
        /// </summary>
        public static int Flag(double y, double lowerInner, double upperInner, double lowerOuter, double upperOuter)
        {
            if (y > upperOuter)
                return 2;
            if (y > upperInner)
                return 1;
            if (y < lowerOuter)
                return -2;
            if (y < lowerInner)
                return -1;
            return 0;
        }

        /// <summary>
        /// Where a unit lies once its own count is looked at, given where it lies about the lines (see Flag, whose values it returns).
        /// The lines run between whole numbers of events, the upper ones below the last count that the tail area still allows, so a
        /// unit can lie just outside a line although a result like its own is not that unusual: one event in the only case of a unit,
        /// for example. A unit is outside a limit only where its count is as well: where the probability, at the target, of a count at
        /// least as far out is no more than the tail area (the first method of Manktelow BN and Seaton SE, Specifying the probability
        /// characteristics of funnel plot control limits, PLoS ONE 2012;7:e45723).
        /// </summary>
        public static int Place(FunnelKind kind, double target, double precision, double y, int byLines, double proportion = 0.0)
        {
            const double rounding = 1e-6;   // of an event: the value times the precision gives its count back only to rounding
            double count = y * precision;
            for (int level = Math.Abs(byLines); level > 0; level--)
            {
                double tail = level == 2 ? OuterTail : InnerTail;
                if (byLines > 0 && count > CountQuantile(kind, target, precision, 1.0 - tail, proportion) + rounding)
                    return level;
                if (byLines < 0 && count < CountQuantile(kind, target, precision, tail, proportion) - rounding)
                    return -level;
            }
            return 0;
        }

        // the smallest count whose cumulative probability at the target reaches p
        private static long CountQuantile(FunnelKind kind, double target, double precision, double p, double proportion)
            => kind == FunnelKind.Proportion ? BinomialQuantile(target, Math.Max(1L, (long)Math.Round(precision)), p)
                : proportion > 0.0 ? BinomialQuantile(target * proportion, precision / proportion, p) : PoissonQuantile(target * precision, p);
    }
}

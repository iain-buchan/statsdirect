using System;
using System.Globalization;

namespace StatsDirect.Builtins
{
    /// <summary>The limits of the classes that the window for grouping readings offers.</summary>
    public static class GroupLimits
    {
        /// <summary>
        /// The upper limit of the i-th class of equal width. It is worked out from the minimum in decimal numbers: the
        /// second limit from 150 by 0.2 is 150.4, and a reading of 150.4 is on it. Adding up the widths gives 150.39999999999998.
        /// </summary>
        public static double Step(double minimum, double interval, int i)
        {
            double limit = minimum + i * interval;
            // decimal numbers hold what was typed as it was typed, unless it is very large or very small
            if (Math.Abs(minimum) < 1e20 && Math.Abs(limit) < 1e20 && (double)(decimal)minimum == minimum && (double)(decimal)interval == interval)
                limit = double.Parse(((decimal)minimum + i * (decimal)interval).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            return limit;
        }

        /// <summary>
        /// The number of the group of a reading, from 1 to k + 1. A reading on a limit belongs to the group below the limit, or to the one that
        /// starts there: an age of 15 belongs to 15-19, not to the ages under 15.
        /// </summary>
        /// <param name="limits">The k limits in order, from place 1.</param>
        public static int Group(double reading, double[] limits, int k, bool startsAtLimit)
        {
            int group = 1;
            while (group <= k && (startsAtLimit ? reading >= limits[group] : reading > limits[group]))
                group++;
            return group;
        }

        /// <summary>
        /// The i-th of the limits that divide n readings into k equal parts. The place of the limit is found in whole numbers: 0.7 * 90 is
        /// 62.99999999999999, which is not the 63 that makes the seventh decile of 90 readings the mean of two of them.
        /// </summary>
        /// <param name="sorted">The readings in order, from place 1 to n.</param>
        /// <param name="interpolate">false: the reading at the next place after i n / k, or the mean of two if that is a whole number;
        /// true: between the readings on both sides of place i (n + 1) / k.</param>
        public static double Quantile(double[] sorted, int n, int i, int k, bool interpolate)
        {
            if (!interpolate)
            {
                int below = (int)((long)i * n / k), at = below + 1 > n ? n : below + 1;
                return (long)i * n % k == 0 ? (sorted[at - 1] + sorted[at]) / 2.0 : sorted[at];
            }
            int index = (int)((long)i * (n + 1) / k);
            double rest = (long)i * (n + 1) % k / (double)k;
            double bottom = sorted[index < 1 ? 1 : index > n ? n : index], top = sorted[index + 1 > n ? n : index + 1];
            return bottom + rest * (top - bottom);
        }
    }
}

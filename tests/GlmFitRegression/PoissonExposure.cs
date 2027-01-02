// Regression checks for the log link when the exposure is large or varies widely.
using StatsDirect.Builtins;

internal static partial class Program
{
    private static void PoissonExposureChecks()
    {
        // Without an intercept the two large fitted counts cannot both be made small.
        // Solve the single, strictly decreasing score equation by bisection independently of IRLS.
        double[] y = { 1, 2, 3, 4, 5, 6 }, x = { -3, -2, -1, 1, 2, 3 }, exposure = { 1e16, 2, 3, 1e16, 10, 1 };
        double left = -1, right = 1;
        for (int step = 0; step < 64; step++)
        {
            double slope = (left + right) / 2, score = 0;
            for (int i = 0; i < x.Length; i++)
                score += x[i] * (y[i] - exposure[i] * Math.Exp(slope * x[i]));
            if (score > 0) left = slope; else right = slope;
        }
        foreach (int sign in new[] { 1, -1 })
            CheckPoissonExposure("large counts, predictor sign " + sign, y, exposure, x.Select(v => sign * v).ToArray(),
                null, sign * left);

        // The first least-squares step would put the last log mean at 750. Bisection towards
        // zero must recover. The fitted slope solves 3 exp(b) - exp(-b) = 2 exp(-500).
        CheckPoissonExposure("recoverable overshoot", new double[] { 1, 1, 1, 1 },
            Enumerable.Repeat(Math.Exp(500), 4).ToArray(), new double[] { 1, 1, 1, -1 }, null, -Math.Log(3) / 2);

        // With a group indicator and intercept, each group's rate is its weighted count divided
        // by its weighted exposure. Changing the unit of exposure changes only the intercept.
        foreach (double scale in new[] { 1.0, 1e20 })
        {
            double[] times = { 1e-20 * scale, scale, scale, scale }, groups = { 0, 0, 1, 1 };
            CheckPoissonExposure("small mean, exposure scale " + scale, new double[] { 1, 1, 1, 1 }, times, groups,
                null, -Math.Log(2), Math.Log(2 / scale));
            CheckPoissonExposure("small mean, weights and omitted row, scale " + scale, new double[] { 1, 1, 77, 1 }, times, groups,
                new double[] { 2, 1, 0, 3 }, -Math.Log(3), Math.Log(3 / scale));
        }

        // The row with exposure 10^32 contributes 0 or approximately 1 to
        // the score, despite its enormous working response. With predictor
        // 10^-32, exp(b * 10^-32) rounds to one. Both orders must give
        // the same rate and must not change the Wald test at the 5% level.
        foreach (double contribution in new[] { 0.0, 1.0 })
        foreach (bool reverse in new[] { false, true })
        {
            double[] counts = { 1, 23, 1, 1 }, times = { 1e32, 30, 1, 1 }, groups = { contribution * 1e-32, 1, 1, 1 };
            if (reverse)
            {
                Array.Reverse(counts);
                Array.Reverse(times);
                Array.Reverse(groups);
            }
            CheckPoissonExposure($"unbalanced row, contribution {contribution}, reversed {reverse}",
                counts, times, groups, null, Math.Log((25 - contribution) / 32));
        }

        // Equal exposures and counts on opposite contrasts give an exact
        // zero coefficient. Roundoff alone would give z = 2 at this scale.
        CheckPoissonExposure("balanced contrast below numerical resolution",
            new double[] { 1, 1 }, new double[] { 1e32, 1e32 }, new double[] { 1, -1 },
            null, 0, unstable: true);

        // The first row contributes a huge constant to deviance but nothing to the score.
        // The fitted total on the three informative rows must still equal three.
        CheckPoissonExposure("fixed row, no intercept", new double[] { 1, 1, 1, 1 },
            new double[] { 1e12, 10000, 1, 1 }, new double[] { 0, 1, 1, 1 }, null, Math.Log(3.0 / 10002));
    }

    private static void CheckPoissonExposure(string label, double[] counts, double[] exposure, double[] predictor,
        double[] prior, double slope, double? intercept = null, bool unstable = false)
    {
        string title = "Poisson, " + label;
        int n = counts.Length, p = intercept.HasValue ? 2 : 1, df = 0, rank = 0;
        double deviance = 0;
        double[,] x = new double[n + 1, 2];
        double[] y = new double[n + 1], t = new double[n + 1], w = new double[n + 1], offset = new double[n + 1];
        double[] b = new double[p + 1], se = new double[p + 1], cov = new double[p * (p + 1) / 2 + 1];
        double[] fit = new double[n + 1], residual = new double[n + 1], leverage = new double[n + 1];
        for (int i = 1; i <= n; i++)
        {
            y[i] = counts[i - 1];
            x[i, 1] = predictor[i - 1];
            w[i] = prior?[i - 1] ?? 1;
            t[i] = exposure[i - 1];
            offset[i] = Math.Log(t[i]);
        }
        string message = "";
        Regress1.X_Poisson_Regression(intercept.HasValue, true, prior != null, n, x, 1, new[] { false, true }, p, y, t, w,
            ref deviance, ref df, b, ref rank, se, cov, 1e-9, 200, fit, residual, leverage, offset, out int fault, ref message);
        if (unstable)
        {
            Check(title + ": false significance refused", fault == 2 && message.Contains("unstable") ? 0 : 1, 0);
            return;
        }
        Check(title + ": convergence and rank " + message,
            fault == 0 && rank == p && df == w.Count(weight => weight > 0) - p ? 0 : 1, 0);
        double error = Math.Abs(b[p] - slope);
        if (intercept.HasValue) error = Math.Max(error, Math.Abs(b[1] - intercept.Value));
        Check(title + ": coefficients", error, 1e-7);

        double worst = 0, expected = 0, squares = 0, information = 0, baseline = 0;
        for (int i = 1; i <= n; i++)
        {
            if (w[i] == 0)
            {
                Check(title + ": zero weight contributes no residual or leverage", Math.Abs(residual[i]) + Math.Abs(leverage[i]), 0);
                continue;
            }
            double mu = t[i] * Math.Exp(intercept.GetValueOrDefault() + slope * x[i, 1]);
            // A small mean must be tested relatively: even returning zero would pass an absolute test.
            worst = Math.Max(worst, Math.Abs(fit[i] / mu - 1));
            expected += 2 * w[i] * (y[i] * Math.Log(y[i] / mu) + mu - y[i]);
            squares += residual[i] * residual[i];
            information += w[i] * mu * x[i, 1] * x[i, 1];
            if (x[i, 1] == 0) baseline += w[i] * mu;
        }
        Check(title + ": relative fitted counts", worst, 1e-7);
        Check(title + ": relative deviance", Math.Abs(deviance / expected - 1), 1e-8);
        Check(title + ": squared deviance residuals sum to deviance", Math.Abs(squares / deviance - 1), 1e-8);
        // In the two-group model the slope is the difference of independent log rates.
        double variance = 1 / information + (intercept.HasValue ? 1 / baseline : 0);
        Check(title + ": relative slope variance", Math.Abs(se[p] * se[p] / variance - 1), 1e-7);
    }
}

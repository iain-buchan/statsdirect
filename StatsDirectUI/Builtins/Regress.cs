using StatsDirect.Charting;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.Utilities;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace StatsDirect.Builtins
{
    public static partial class Regress
    {
        ///  <summary>
        ///  The equivalent of the PASS_* variables in SD2, so PASS_X is X in this class
        ///  </summary>
        ///  <remarks></remarks>
        [Serializable]
        private class MultipleLinearRegressionContext
        {
            public double[] Arg { get; set; }
            public double[] B { get; set; }
            public double[] Covariance { get; set; }
            public double DEV { get; set; }
            public double DEVX { get; set; }
            public int DF { get; set; }
            public int DFX { get; set; }
            public bool DoC { get; set; }
            public double[] DV { get; set; }
            public int M { get; set; }
            public double[] FV { get; set; }
            public double[] H1 { get; set; }
            public double[,] H { get; set; }
            public string[] Labels { get; set; }
            public double LLX { get; set; }
            public int N { get; set; }

            /// <summary>The row of the data, from 0, of each record that was fitted, from 1. Records that were left out for a missing value have rows too.</summary>
            public int[] RowOf { get; set; }

            /// <summary>The number of rows of the data.</summary>
            public int Rows { get; set; }

            /// <summary>A column for the worksheet, in which each value goes in the row of its record. The rows of records that were left out stay empty.</summary>
            public DoubleVariable Column(string title)
            {
                DoubleVariable column = new(Rows, title);
                Array.Fill(column.Data, Constant.MISSING);
                return column;
            }

            public string OutcomeTitle { get; set; }
            public int P { get; set; }
            public double[] R { get; set; }
            public double[,] R2 { get; set; }

            // Fit powers of a nearby predictor coordinate, while keeping
            // the original columns and equation for reporting.
            public LocalPolynomial Local { get; set; }

            /// <summary>The inverse of R, the triangular factor of the weighted design matrix; none after a fit by singular value decomposition.</summary>
            public double[,] RInverse { get; set; }

            /// <summary>
            /// x'(X'WX)^-1 x, the variance of the fitted value at x (from 1) over the residual mean square.
            /// </summary>
            /// <remarks>
            /// With R'R = X'WX it is the sum of the squares of the elements of x'R^-1.  Worked out with H, the inverse of X'WX itself, it loses twice
            /// as many figures: a polynomial of the seventh degree kept only six.
            /// </remarks>
            public double VarianceAt(double[] x)
            {
                if (Local != null)
                {
                    double z = Local.Coordinate(x[2]);
                    x = new double[P + 1];
                    for (int k = 1; k <= P; k++) x[k] = Math.Pow(z, k - 1);
                }
                double sum = 0.0;
                for (int j = 1; j <= P; j++)
                {
                    double s = 0.0;
                    if (RInverse == null)
                    {
                        for (int k = 1; k <= P; k++)
                            s += H[j, k] * x[k];
                        sum += s * x[j];
                    }
                    else
                    {
                        for (int k = 1; k <= j; k++)
                            s += RInverse[k, j] * x[k];
                        sum += s * s;
                    }
                }
                return sum;
            }
            public int RANK { get; set; }
            /// <summary>
            /// The records of a logistic regression whose prior weight is positive, counted before the fit: the n of the Schwarz criterion.
            /// (The fit gives a weight of zero to records it drops at the boundary, so WT cannot tell them apart afterwards.)
            /// </summary>
            public int PositiveWeightRecords { get; set; }
            public bool ConstantBinaryOutcome { get; set; }
            internal string LogisticWarning { get; set; }
            internal bool[] LogisticUnavailable { get; set; }
            internal bool LogisticUnstable { get; set; }
            public string PoissonFitWarning { get; set; }
            internal bool[] PoissonUnavailable { get; set; }
            internal bool PoissonUnstable { get; set; }
            public double[] RV { get; set; }
            public int[] RXI { get; set; }

            ///  <summary>
            ///  Weights
            ///  </summary>
            public double[] S { get; set; }

            public double[] Se { get; set; }
            public double SSREG { get; set; }
            public double SSY { get; set; }
            // Keep the residual directly. Adding it to the regression sum of squares
            // and subtracting again loses all of it when the signal is large.
            public double ResidualSS { get; set; }
            public double[] SV { get; set; }
            /// <summary>
            /// Trials
            /// </summary>
            public double[] T { get; set; }

            /// <remarks>1-based when used as predictor titles, 0-based when used for polynomial regression.  Sorry!</remarks>
            public string[] Titles { get; set; }

            //public double[] V1;
            public double[,] V { get; set; }
            public double[] VIF { get; set; }
            public string warn { get; set; }
            public bool WEIGHT { get; set; }
            public string weightTitle { get; set; }
            public double[] WT { get; set; }
            public double[,] X { get; set; }
            public double[] X1 { get; set; }
            /// <summary>
            /// Events
            /// </summary>
            public double[] Y { get; set; }

            // Design column numbers before any aliases or earlier subsets were removed.
            // Titles alone cannot identify two predictors with the same heading.
            internal int[] OriginalColumns { get; set; }

            internal bool[] PredictorMask()
            {
                int first = DoC ? 2 : 1;
                bool[] mask = new bool[OriginalColumns.Length - first];
                for (int j = first; j <= P; j++) mask[OriginalColumns[j] - first] = true;
                return mask;
            }

            // An analysis can have several live follow-ons. The subset search
            // refits repeatedly and can reorder the titles when dropping aliases.
            // Keep the full fit intact, including when no subset can be fitted.
            internal MultipleLinearRegressionContext ForSubset()
            {
                var subset = (MultipleLinearRegressionContext)MemberwiseClone();
                subset.Titles = (string[])Titles.Clone();
                subset.OriginalColumns = null; // map only the final refit, not the trials
                // x_glin gets a new design matrix and allocates new fit arrays.
                // The source response, weights and row indices are read-only.
                return subset;
            }

            internal MultipleLinearRegressionContext StripForOutput()
            {
                // No space saving required
                return this;
            }
        }

        /// <summary>
        /// Remove missing rows from assumed parameters y and x, and return the missings in the order Y, X.
        /// </summary>
        private static DoubleArraysAndBooleans GetSimpleLinearRegressionYX(ParameterBag parameters, out string yTitle, out string xTitle)
        {
            DataFrame fy = parameters["y"].AsDataFrame;
            DoubleVariable vy = (DoubleVariable)fy.Variables[0];
            DataFrame fx = parameters["x"].AsDataFrame;
            DoubleVariable vx = (DoubleVariable)fx.Variables[0];
            yTitle = vy.Title;
            xTitle = vx.Title;
            return Numerics.Utilities.RemoveMissingRows(new[] { vy.Data, vx.Data }, 0, vy.Length, 0);
        }

        private static double PoissonPearsonContribution(double observed, double mean)
        {
            if (observed == 0) return mean;
            if (mean == 0) return Constant.MISSING;
            double residual = (observed - mean) / Math.Sqrt(mean);
            return residual * residual;
        }

        // Keep the fit for diagnostics. Mark terms in the original coefficient order
        // (including any intercept), since two predictor names can be identical.
        private static void AddLogisticWarning(MultipleLinearRegressionContext context, ParameterBag output, bool parent = false)
        {
            string warning = context.LogisticWarning;
            if (!parent)
            {
                List<ParameterBag> rows = new();
                if (warning != null)
                    rows.Add(new ParameterBag().AddOutput("warning", Formatting.WRNCOLON + warning));
                output.AddOutput("*logisticWarnings", rows);
            }
            if (warning == null) return;
            if (context.LogisticUnstable)
                output.AddOutput("regressionUnstable", true);
            // A run record skips strings longer than 2,000 characters.
            output.AddOutput("regressionWarning", warning.Length <= 2000 ? warning
                : "Some coefficients may be infinite. See the original report for the affected terms.");
            string mask = new(context.LogisticUnavailable.Skip(1).Select(held => held ? '1' : '0').ToArray());
            output.AddOutput("regressionUnavailable", mask.Length <= 2000 ? mask : "all");
        }

        // With unresolved rank loss even the fitted probabilities may be wrong.
        // Do not derive classifications, plots or resampled odds from this model.
        private static void RequireStableLogisticFit(MultipleLinearRegressionContext context)
        {
            if (context.LogisticUnstable)
                throw new TemplateOperationCancelledException(context.LogisticWarning, "Logistic regression");
        }

        private static void RecordPoissonWarning(MultipleLinearRegressionContext context, ParameterBag output)
        {
            string warning = context.PoissonFitWarning;
            if (string.IsNullOrEmpty(warning)) return;
            // Run records omit strings longer than 2,000 characters.
            if (context.PoissonUnstable)
                output.AddOutput("poissonUnstable", true);
            if (context.PoissonUnavailable.Any(x => x))
            {
                // Positions include the intercept, when present. Names need not be unique.
                string mask = new(context.PoissonUnavailable.Skip(1).Select(held => held ? '1' : '0').ToArray());
                output.AddOutput("poissonUnavailable", mask.Length <= 2000 ? mask : "all");
            }
            output.AddOutput("poissonFitWarning", warning.Length <= 2000 ? warning
                : "Some coefficients may be infinite. See the original report for the affected terms and warnings. Do not rely on these tests.");
        }

        private static void AddPoissonFitWarning(ParameterBag parameters, ParameterBag output)
        {
            var context = GetMultipleLinearRegressionContext(parameters);
            string warning = context.PoissonFitWarning;
            IList<ParameterBag> rows = new List<ParameterBag>();
            if (!string.IsNullOrEmpty(warning))
            {
                rows.Add(new ParameterBag("warning", new FilledStringParameter(FilledParameterDirection.Output, Formatting.WRNCOLON + warning)));
                RecordPoissonWarning(context, output);
            }
            output.AddOutput("*poissonWarnings", rows);
        }

        private static SimpleLinearRegressionContext GetSimpleLinearRegressionContext(ParameterBag parameters)
        {
            // If there's already a cached context, assume it is from a previous operation with the same values and use it.
            if (parameters.ContainsKey("context"))
                return (SimpleLinearRegressionContext)parameters["context"].AsObject;

            // Create a new context holding these X and Y variables
            return GetSimpleLinearRegressionContextWithData(parameters);
        }

        private static SimpleLinearRegressionContext GetSimpleLinearRegressionContextWithData(ParameterBag parameters)
        {
            DoubleArraysAndBooleans copiesRemovingMissingRows = GetSimpleLinearRegressionYX(parameters, out string yTitle, out string xTitle);
            return new SimpleLinearRegressionContext(copiesRemovingMissingRows.ArraysWithMissingRowsRemoved[1], copiesRemovingMissingRows.ArraysWithMissingRowsRemoved[0], xTitle, yTitle);
        }

        private static MultipleLinearRegressionContext GetMultipleLinearRegressionContext(ParameterBag parameters)
        {
            if (parameters.ContainsKey("context"))
                return (MultipleLinearRegressionContext)parameters["context"].AsObject;
            throw new Exception("Expected to find a context parameter and didn't");
        }

        /// <summary>
        /// The y that the fitted line gives for a chosen x.
        /// </summary>
        public static StepOutput RptInterpolateXY(ParameterBag parameters)
        {
            SimpleLinearRegressionContext context = GetSimpleLinearRegressionContext(parameters);
            double newx = parameters["newx"].AsDouble;
            double newy = context.Predicted(newx);
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("t1", context.XTitle);
            outputParameters.AddOutput("v1", newx);
            outputParameters.AddOutput("t2", context.YTitle);
            outputParameters.AddOutput("v2", newy);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The x at which the fitted line gives a chosen y: (y - intercept) / slope.
        /// </summary>
        public static StepOutput RptInterpolateYX(ParameterBag parameters)
        {
            SimpleLinearRegressionContext context = GetSimpleLinearRegressionContext(parameters);
            double newy = parameters["newy"].AsDouble;
            double newx = context.AtResponse(newy);
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("t1", context.YTitle);
            outputParameters.AddOutput("v1", newy);
            outputParameters.AddOutput("t2", context.XTitle);
            outputParameters.AddOutput("v2", newx);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The analysis of variance of a simple linear regression.
        /// </summary>
        /// <remarks>
        /// The sum of squares of y about its mean is split into the part that the line accounts for, with 1 degree of freedom, and the residual, with
        /// n - 2.  F is the ratio of their mean squares.  The output called r is the proportion of the sum of squares accounted for, which is r squared.
        /// </remarks>
        public static StepOutput RptRanv(ParameterBag parameters)
        {
            SimpleLinearRegressionContext context = GetSimpleLinearRegressionContext(parameters);
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("reg_sum", context.SSREG);
            outputParameters.AddOutput("reg_df", "1");
            outputParameters.AddOutput("reg_mean", context.SSREG);
            outputParameters.AddOutput("res_sum", context.ResidualSS);
            double resDf = context.NX - 2;
            outputParameters.AddOutput("res_df", resDf);
            outputParameters.AddOutput("res_mean", context.ResidualSS / resDf);
            outputParameters.AddOutput("tot_sum", context.SSY);
            double totDf = context.NX - 1;
            outputParameters.AddOutput("tot_df", totDf);
            double vr = context.SSREG / (context.ResidualSS / resDf);
            outputParameters.AddOutput("f", vr);
            double prob = PDF.fvalp(vr, 1.0, resDf);
            outputParameters.AddOutput("p", prob);
            outputParameters.AddOutput("r", context.SSREG / context.SSY);
            outputParameters.AddOutput("mse", Math.Sqrt(context.ResidualSS / resDf));
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The report of a simple linear regression and correlation.
        /// </summary>
        /// <remarks>
        /// The line is fitted by least squares (SimpleLinearRegressionContext).  Reported with it: the standard error and confidence interval of the
        /// slope; the correlation coefficient r, with a confidence interval by Fisher's z transformation when there are more than three records; the t
        /// test of r against zero, on n - 2 degrees of freedom; and the power of that test.  With a perfect correlation only r is reported.
        /// </remarks>
        public static StepOutput RptSimpleLinearRegression(ParameterBag parameters)
        {
            // This entry point acquires X and Y for a new fit. A context carried by an earlier result may describe other data;
            // only operations that continue that fitted result should reuse it.
            SimpleLinearRegressionContext context = GetSimpleLinearRegressionContextWithData(parameters);

            double reggamma = parameters["gamma"].AsDouble;
            if (reggamma <= 0.0)
                throw new Exception("GAMMA must be greater than zero");

            context.CalculateLeastSquaresMethod();
            context.CalcRcia(reggamma);
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("ytitle", context.YTitle);
            outputParameters.AddOutput("slope", context.Slope);
            outputParameters.AddOutput("xtitle", context.XTitle);
            outputParameters.AddOutput("lnk", context.YIntercept < 0.0 ? "-" : "+");
            outputParameters.AddOutput("abs_yintercept", Math.Abs(context.YIntercept));
            if (!context.IsPerfectCorrelation)
            {
                IList<ParameterBag> seList = new List<ParameterBag>();
                outputParameters.AddOutput("*se", seList);
                ParameterBag seParameters = new();
                seList.Add(seParameters);
                // The standard error of the slope, s / sqrt(SSX): SDX sqrt(n - 1) is the square root of the sum of squares of x about its mean.
                // There is none when either variable has one value throughout: the report then shows * for it and for its limits
                bool hasError = context.SeEst != Constant.MISSING && context.SDX > 0.0;
                double seb = hasError ? context.SeEst / (context.SDX * Math.Sqrt(context.NX - 1)) : Constant.MISSING;
                seParameters.AddOutput("slope_err", seb);
                seParameters.AddOutput("se_pc", 100 * (1.0 - context.P0));
                seParameters.AddOutput("se_from", hasError ? context.Slope - context.CIT * seb : Constant.MISSING);
                seParameters.AddOutput("se_to", hasError ? context.Slope + context.CIT * seb : Constant.MISSING);
                seParameters.AddOutput("se_r", context.R);
                seParameters.AddOutput("se_r2", context.R * context.R);
                if (context.NX > 3)
                {
                    IList<ParameterBag> ciList = new List<ParameterBag>();
                    seParameters.AddOutput("*ci", ciList);
                    ParameterBag ciParameters = new();
                    ciList.Add(ciParameters);
                    double GAMMA = 1.0 - context.P0 / 2.0;
                    double rcit = PDF.gauinv(GAMMA);
                    // Fisher's z = atanh(r), whose standard error is 1 / sqrt(n - 3).  The limits of z are taken back to limits of r by tanh.
                    // Near a perfect line use r / sqrt(1-r²) directly from
                    // the two sums of squares. The rounded r can already be ±1.
                    bool near = Math.Abs(context.R) > .999999 && context.ResidualSS > 0 && context.SSREG > 0;
                    double ratio = near ? Math.CopySign(Math.Sqrt(context.SSREG) / Math.Sqrt(context.ResidualSS), context.Slope) : 0;
                    double fz = near ? Math.Asinh(ratio) : 0.5 * Math.Log((1.0 + context.R) / (1.0 - context.R));
                    double fz1 = fz - rcit / Math.Sqrt(context.NX - 3);
                    double fz2 = fz + rcit / Math.Sqrt(context.NX - 3);
                    double con1 = near ? Math.Tanh(fz1) : (Math.Exp(2.0 * fz1) - 1.0) / (Math.Exp(2.0 * fz1) + 1.0);
                    double con2 = near ? Math.Tanh(fz2) : (Math.Exp(2.0 * fz2) - 1.0) / (Math.Exp(2.0 * fz2) + 1.0);
                    ciParameters.AddOutput("ci_pc", 100 * (1.0 - context.P0));
                    ciParameters.AddOutput("ci_from", con1);
                    ciParameters.AddOutput("ci_to", con2);
                    // double af = 1; 
                    int df = context.NX - 2;
                    double r = context.R;
                    // t = r sqrt((n - 2) / (1 - r^2))
                    double st = near ? ratio * Math.Sqrt(df) : r * Math.Sqrt(Math.Abs(df / (1.0 - r * r)));
                    ciParameters.AddOutput("df", df);
                    ciParameters.AddOutput("tdf", st);
                    double P = PDF.tvalp(Math.Abs(st), df);
                    if (P > 1.0 - P)
                        P = 1.0 - P;
                    P = 2.0 * P;
                    ciParameters.AddOutput("p", P);
                    //  Power of the test of r at the chosen level: Fisher's z, as the sample size routine for a correlation uses it. The
                    //  routine used before applied Hotelling's correction to z twice and scaled by root(n - 1), so its power disagreed with
                    //  the sample size routine for the same r and n
                    double zsig = PDF.gauinv(1.0 - context.P0 / 2.0);
                    double zr = Math.Abs(fz) * Math.Sqrt(context.NX - 3.0);
                    double power = double.IsFinite(fz) && context.NX > 3 ? PDF.alnorm(zr - zsig) + PDF.alnorm(-zr - zsig) : Constant.MISSING;
                    ciParameters.AddOutput("pwr", Formatting.pwr(power, context.P0));
                    string x = "Correlation coefficient is ";
                    if (P > 0.05)
                        x += "not ";
                    // a variable with the same value throughout has no correlation, so there is no test of it to speak of
                    ciParameters.AddOutput("sig", double.IsNaN(P) || P == Constant.MISSING ? "Correlation coefficient cannot be tested with these data" : x + "significantly different from zero");
                }
                else
                {
                    seParameters.AddOutput("*ci", null);
                }
                outputParameters.AddOutput("*notcalc", null);
            }
            else
            {
                // Perfect correlation
                outputParameters.AddOutput("*se", null);
                IList<ParameterBag> notcalcList = new List<ParameterBag>();
                outputParameters.AddOutput("*notcalc", notcalcList);
                ParameterBag notcalcParameters = new();
                notcalcList.Add(notcalcParameters);
                notcalcParameters.AddOutput("r", context.R);
            }

            outputParameters.AddInput("context", context.StripForOutput());
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// What the plot of the fitted line needs: the slope, the intercept and the titles.
        /// </summary>
        public static StepOutput PlotSimpleLinearRegression(ParameterBag parameters)
        {
            SimpleLinearRegressionContext context = GetSimpleLinearRegressionContext(parameters);
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("mdnValue", context.Slope);
            outputParameters.AddOutput("interceptValue", context.YIntercept);
            outputParameters.AddOutput("xtitle", context.XTitle);
            outputParameters.AddOutput("ytitle", context.YTitle);
            outputParameters.AddOutput("chartIsFullWidth", true);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The residual plots of a simple linear regression: the residuals against the fitted values and against the predictor, and a normal plot.
        /// </summary>
        /// <remarks>
        /// The normal plot sets each residual against its van der Waerden score: the normal deviate for rank / (n + 1).
        /// </remarks>
        public static StepOutput PlotResidualsSimple(ParameterBag parameters)
        {
            SimpleLinearRegressionContext context = GetSimpleLinearRegressionContextWithData(parameters);
            context.CalculateLeastSquaresMethod();

            int nx = context.NX;
            ParameterBag outputParameters = new();
            double[] predicted = new double[nx];
            double[] residual = new double[nx];
            for (int j = 0; j < nx; j++)
            {
                predicted[j] = context.Predicted(context.X[j]);
                residual[j] = context.LocalLine?.Difference(context.X[j], context.Y[j]) ?? context.Y[j] - predicted[j];
            }
            outputParameters.AddOutput("residualsVsY", ChartRendererFactory.PrepForLater(ChartType.Xy, new XyOptions(predicted, residual, "Fitted " + context.YTitle, "Residuals (Y - y fit)", "Residuals vs. Fitted Y [linear regression]", true, DataMinMax.XCalc_YCalc)));
            outputParameters.AddOutput("residualsVsPredictor", ChartRendererFactory.PrepForLater(ChartType.Xy, new XyOptions(context.X, residual, "Predictor: " + context.XTitle, "Residuals (Y - y fit)", "Residuals vs. Predictor [linear regression]", true, DataMinMax.XCalc_YCalc)));

            double[] ranked = new double[nx];
            Array.Copy(residual, ranked, nx);
            double[] ranks = new double[nx];
            ExFortran.Rank(ranked, ranks, 0, nx, 0, out double _);
            for (int j = 0; j < nx; j++)
            {
                //  van der Waerden normal scores, Conover P 396
                ranks[j] = PDF.gauinv(ranks[j] / (nx + 1.0), out int ifault);
                if (ifault != 0)
                    predicted[j] = Constant.MISSING;
            }
            outputParameters.AddOutput("residualsNormalPlot", ChartRendererFactory.PrepForLater(ChartType.Xy, new XyOptions(ranked, ranks, "Residual (Y - y fit)", "van der Waerden normal score", "Normal Plot for Residuals [linear regression]", false, DataMinMax.XCalc_YCalc)));
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Plot Standard Error and 95% confidence interval for simple linear regression
        /// </summary>
        /// <param name="host"></param>
        /// <param name="parameters"></param>
        /// <returns></returns>
        public static StepOutput PlotSeCi(ParameterBag parameters)
        {
            SimpleLinearRegressionContext context = GetSimpleLinearRegressionContextWithData(parameters);
            context.CalculateLeastSquaresMethod();
            double REGGAMMA = parameters["reggamma"].AsDouble;
            context.CalcRcia(REGGAMMA);

            ParameterBag outputParameters = new();
            outputParameters.AddOutput("chart", ChartRendererFactory.PrepForLater(ChartType.LinearRegressionAndMaybeSeCiOrPredictionInterval, new LinearRegressionAndMaybeSeCiOrPredictionIntervalOptions("SE and " + Formatting.XRound((1.0 - context.P0) * 100, 1) + "% CI for regression estimate", context.Slope, context.YIntercept, true, context.XTitle, context.YTitle, context.PERT, context.NX, context.MS, context.SumX, context.SSX, false) { LocalLine = context.LocalLine }, new DoubleSeries(context.X, context.XTitle), new DoubleSeries(context.Y, context.YTitle)));
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Plot the fitted line with the prediction interval for a single new observation.
        /// </summary>
        public static StepOutput PlotPredictionInterval(ParameterBag parameters)
        {
            SimpleLinearRegressionContext context = GetSimpleLinearRegressionContextWithData(parameters);
            context.CalculateLeastSquaresMethod();
            double REGGAMMA = parameters["gamma"].AsDouble;
            context.CalcRcia(REGGAMMA);

            ParameterBag outputParameters = new();
            outputParameters.AddOutput("chart", ChartRendererFactory.PrepForLater(ChartType.LinearRegressionAndMaybeSeCiOrPredictionInterval, new LinearRegressionAndMaybeSeCiOrPredictionIntervalOptions(Formatting.XRound((1.0 - context.P0) * 100, 1) + "% Prediction Interval", context.Slope, context.YIntercept, true, context.XTitle, context.YTitle, context.PERT, context.NX, context.MS, context.SumX, context.SSX, true) { LocalLine = context.LocalLine }, new DoubleSeries(context.X, context.XTitle), new DoubleSeries(context.Y, context.YTitle)));
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// For a chosen x: the fitted y, with the confidence interval of the mean of y there and the prediction interval for a single new observation.
        /// </summary>
        public static StepOutput RptCiMeanY(ParameterBag parameters)
        {
            SimpleLinearRegressionContext context = GetSimpleLinearRegressionContext(parameters);
            int nx = context.NX;
            double reggamma = parameters["reggamma"].AsDouble;
            context.CalcRcia(reggamma);
            double xa = parameters["xa"].AsDouble;
            // The standard error of the mean of y at xa: s sqrt(1 / n + (xa - mean of x)^2 / SSX)
            double sey = Math.Sqrt(context.MS * (1.0 / nx + Math.Pow(context.Distance(xa), 2.0) / context.SSX));
            double ya = context.Predicted(xa);
            double pcon = ya + sey * context.PERT;
            double ncon = ya - sey * context.PERT;
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("xtitle", context.XTitle);
            outputParameters.AddOutput("ytitle", context.YTitle);
            outputParameters.AddOutput("var_x", xa);
            outputParameters.AddOutput("var_y", ya);
            outputParameters.AddOutput("ci_y", sey);
            outputParameters.AddOutput("pci", 100 * (1.0 - context.P0));
            outputParameters.AddOutput("fromi", ncon);
            outputParameters.AddOutput("toi", pcon);
            // and of a single new observation there, which has the residual variance as well
            double spred = Math.Sqrt(context.MS * (1.0 + (1.0 / nx + Math.Pow(context.Distance(xa), 2.0) / context.SSX)));
            pcon = ya + spred * context.PERT;
            ncon = ya - spred * context.PERT;
            outputParameters.AddOutput("s_pred", spred);
            outputParameters.AddOutput("pcp", 100 * (1.0 - context.P0));
            outputParameters.AddOutput("fromp", ncon);
            outputParameters.AddOutput("top", pcon);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Three columns for the worksheet: the fitted y of each record, and the upper and lower confidence limits of the mean of y at its x.
        /// </summary>
        public static StepOutput CalcSimpleLinearRegressionCi(ParameterBag parameters)
        {
            SimpleLinearRegressionContext context = GetSimpleLinearRegressionContextWithData(parameters);
            // The context is new, made from the data: the regression has to be fitted before its line and its limits can be worked out
            context.CalculateLeastSquaresMethod();
            // Each value goes in the row of its record, the row of a record that was left out for a missing value being left empty
            int[] rowOf = GetSimpleLinearRegressionYX(parameters, out _, out _).ValidRowsInOriginal.Select((complete, row) => complete ? row : -1).Where(row => row >= 0).ToArray();
            int rows = parameters.RowsWithData("y", "x");
            double REGGAMMA = parameters["gamma"].AsDouble;
            int nx = context.NX;
            context.CalcRcia(REGGAMMA);

            DataFrame outputFrame = new();
            DoubleVariable reg = new(rows, "Reg~" + context.YTitle);
            Array.Fill(reg.Data, Constant.MISSING);
            outputFrame.Variables.Add(reg);

            DoubleVariable uci = new(rows, "UCI~" + context.YTitle);
            Array.Fill(uci.Data, Constant.MISSING);
            outputFrame.Variables.Add(uci);

            DoubleVariable lci = new(rows, "LCI~" + context.YTitle);
            Array.Fill(lci.Data, Constant.MISSING);
            outputFrame.Variables.Add(lci);

            for (int j = 0; j < nx; j++)
            {
                // the standard error of the fitted value at the x of the record
                double sey = Math.Sqrt(context.MS * (1.0 / nx + Math.Pow(context.Distance(context.X[j]), 2.0) / context.SSX));
                double ya = context.Predicted(context.X[j]);
                double pcon = ya + sey * context.PERT;
                double ncon = ya - sey * context.PERT;
                reg.Data[rowOf[j]] = ya;
                uci.Data[rowOf[j]] = pcon;
                lci.Data[rowOf[j]] = ncon;
            }
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("data", outputFrame);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Principal components from the correlation matrix: see CalcPrincipal.
        /// </summary>
        public static StepOutput RptPrincipalComponentsRegressionCorrelation(ParameterBag parameters)
        {
            DataFrame frame = parameters["data"].AsDataFrame;
            bool correctForReversal = parameters["correctForReversal"].AsBoolean;
            return CalcPrincipal(frame, out double[,] _, out double[,] _, out double[,] _, out double[,] _, 1, out int _, out int _, correctForReversal);
        }

        /// <summary>
        /// Principal components from the covariance matrix: see CalcPrincipal.
        /// </summary>
        public static StepOutput RptPrincipalComponentsRegressionCovariance(ParameterBag parameters)
        {
            DataFrame frame = parameters["data"].AsDataFrame;
            bool correctForReversal = parameters["correctForReversal"].AsBoolean;
            return CalcPrincipal(frame, out double[,] _, out double[,] _, out double[,] _, out double[,] _, 2, out int _, out int _, correctForReversal);
        }

        ///  <summary>
        ///  The principal components of a set of variables: the eigenvalues of their correlation or covariance matrix, with the proportion of the total
        ///  that each accounts for.
        ///  </summary>
        ///  <remarks>
        ///  Records with a missing value are left out.  The data are returned in x as x[variable, record].  The analysis is made twice.  The first
        ///  shows which variables run against the rest, by the sign of their correlation with the scores on the first component (XPscore1Corr); those
        ///  variables have their signs reversed, if correctForReversal is set, and the analysis is made again on the data as they then are.
        ///  </remarks>
        /// <param name="frame"></param>
        /// <param name="x">Set to...</param>
        ///  <param name="xc">Set to...</param>
        ///  <param name="xr">Set to...</param>
        ///  <param name="v">Set to...</param>
        ///  <param name="irv">Passed in as 1 for correlation ("corral"), 2 for covariance ("covar")</param>
        ///  <param name="n">Set to the number of columns in the input</param>
        ///  <param name="nx">Set to the number of rows in the input</param>
        /// <param name="host"></param>
        /// <param name="correctForReversal"></param>
        /// <remarks></remarks>
        private static StepOutput CalcPrincipal(DataFrame frame, out double[,] x, out double[,] xc, out double[,] xr, out double[,] v, int irv, out int n, out int nx, bool correctForReversal)
        {
            int ifault = 0;
            double cum = 0; double dsum = 0;

            n = frame.VariableCount;
            nx = frame.Variables[0].Length;
            x = new double[n + 1, nx + 1];
            bool[] revx = new bool[n + 1];
            int inx = 0;
            for (int j = 1; j <= nx; j++)
            {
                bool iskip = false;
                for (int i = 1; i <= n; i++)
                {
                    if (((DoubleVariable)frame.Variables[i - 1]).Data[j - 1] == Constant.MISSING)
                        iskip = true;
                }
                if (!iskip)
                {
                    inx++;
                    for (int i = 1; i <= n; i++)
                        x[i, inx] = ((DoubleVariable)frame.Variables[i - 1]).Data[j - 1];
                }
            }
            nx = inx;

            // first do the pca to check for scale reversal like Stata alpha command without the asis subcommand
            for (int i = 1; irv == 1 && nx > 0 && i <= n; i++)
            {
                int other = 2;   // the first row whose value is not that of the first row
                while (other <= nx && x[i, other] == x[i, 1]) other++;
                if (other > nx)
                    throw new InvalidDataException(frame.Variables[i - 1].Title + " has the same value in every row, so it has no correlation with the other variables. Leave it out, or use the covariance matrix.");
            }
            XPrincipal(n, nx, x, out xc, out xr, out double[,] u, out double[] w, out v, irv, ref ifault);
            bool signrev = false;
            string revlab = string.Empty;
            // The sign of a component is arbitrary: the direction of most of the items, or of the first if they are divided equally, is taken
            // as that of the scale, and the items that run against it are reversed. (The sign as it came out was taken for it, which could name
            // every item as reversed.) An item that goes neither way, as one that does not vary, stays as it is; and so do all of them if the first
            // two components have the same variance, for there is no first component then, and rounding would choose one.
            int[] way = n > 1 && w[1] - w[2] <= 1e-12 * w[1] ? new int[n + 1] : XPscore1Corr(n, nx, x, v, irv);
            int balance = way.Sum();
            int direction = Math.Sign(balance != 0 ? balance : way.FirstOrDefault(sign => sign != 0));
            for (int i = 1; i <= n; i++)
                revx[i] = way[i] == 0 || way[i] == direction;
            for (int i = 1; i <= n; i++)
            {
                if (!revx[i])
                {
                    signrev = true;
                    break;
                }
            }
            if (signrev)
            {
                if (correctForReversal)
                {
                    for (int i = 1; i <= n; i++)
                    {
                        if (!revx[i])
                        {
                            for (int j = 1; j <= nx; j++)
                                x[i, j] = -x[i, j];
                            revlab += frame.Variables[i - 1].Title + "; ";
                        }
                    }
                    if (revlab.Length > 0)
                    {
                        revlab = revlab.Substring(0, revlab.Length - 2);
                        revlab = "Sign was reversed for: " + revlab;
                    }
                }
            }

            // do the pca with the selected covariance or correlation approach
            XPrincipal(n, nx, x, out xc, out xr, out u, out w, out v, irv, ref ifault);
            if (ifault == 0)
            {
                // A tiny element of a unit vector can be real. Check that the other
                // variables' contributions to this row of the eigenvector equation cancel.
                double[,] matrix = irv == 1 ? xr : xc;
                for (int j = 1; j <= n; j++)
                    for (int i = 1; i <= n; i++)
                    {
                        if (v[i, j] == 0 || Math.Abs(v[i, j]) > Rounding.Reach(1)) continue;
                        double sum = 0, largest = 0;
                        for (int k = 1; k <= n; k++)
                        {
                            if (k == i) continue;
                            double term = matrix[i, k] * v[k, j];
                            sum += term;
                            largest = Math.Max(largest, Math.Abs(term));
                        }
                        if (largest > 0 && Math.Abs(sum) <= n * Rounding.Reach(largest))
                            v[i, j] = 0;
                    }
            }

            ParameterBag outputParameters = new();
            if (ifault == 0)
            {
                for (int j = 1; j <= n; j++)
                    dsum += w[j];
                outputParameters.AddOutput("type", irv == 1 ? "correlation" : "covariance");
                IList<ParameterBag> warnList = null;
                if (revlab.Length > 0)
                {
                    warnList = new List<ParameterBag>();
                    ParameterBag warnParameters = new();
                    warnParameters.AddOutput("warn", revlab);
                    warnList.Add(warnParameters);
                }
                outputParameters.AddOutput("*warn", warnList);
                IList<ParameterBag> tableList = new List<ParameterBag>();
                for (int j = 1; j <= n; j++)
                {
                    ParameterBag tableParameters = new();
                    double prop = w[j] / dsum;
                    cum += prop;
                    tableParameters.AddOutput("comp", j);
                    tableParameters.AddOutput("eigen", w[j]);
                    tableParameters.AddOutput("prop", prop * 100.0);
                    tableParameters.AddOutput("cum", cum * 100.0);
                    tableList.Add(tableParameters);
                }
                outputParameters.AddOutput("*table", tableList);
            }
            MultipleLinearRegressionContext context = new() { X = x, H = xc, R2 = xr, V = v, M = irv, P = n, N = nx };
            outputParameters.AddInput("context", context.StripForOutput());
            return new StepOutput(outputParameters);
        }

        ///  <summary>
        ///  The covariance matrix xc and the correlation matrix xr of the variables, and the eigenvalues w and eigenvectors v of the one that irv chooses
        ///  (1 for the correlation matrix, otherwise the covariance matrix).
        ///  </summary>
        ///  <remarks>
        ///  The eigenvalues and eigenvectors are taken from a singular value decomposition: for a symmetric matrix with no negative eigenvalue the
        ///  singular values are the eigenvalues, and the columns of V the eigenvectors.  A value less than the rounding unit times the largest is set to
        ///  zero.  The values are then put in descending order, with their vectors.
        ///  </remarks>
        ///  <param name="n"></param>
        ///  <param name="nx"></param>
        ///  <param name="x"></param>
        ///  <param name="xc">Set to...</param>
        ///  <param name="xr">Set to...</param>
        ///  <param name="u">Set to...</param>
        ///  <param name="w">Set to...</param>
        ///  <param name="v">Set to...</param>
        ///  <param name="irv"></param>
        ///  <param name="ifault"></param>
        ///  <remarks></remarks>
        private static void XPrincipal(int n, int nx, double[,] x, out double[,] xc, out double[,] xr, out double[,] u, out double[] w, out double[,] v, int irv, ref int ifault)
        {
            xc = new double[n + 1, n + 1];
            xr = new double[n + 1, n + 1];
            u = new double[n + 1, n + 1];
            if (irv == 1)
            {
                for (int j = 1; j <= n; j++)
                {
                    for (int i = 1; i <= n; i++)
                    {
                        Regress1.X_Comat(out xc[j, i], out xr[j, i], x, nx, j, i);
                        u[j, i] = xr[j, i];
                    }
                }
            }
            else
            {
                for (int j = 1; j <= n; j++)
                {
                    for (int i = 1; i <= n; i++)
                    {
                        Regress1.X_Comat(out xc[j, i], out xr[j, i], x, nx, j, i);
                        u[j, i] = xc[j, i];
                    }
                }
            }
            w = new double[n + 1];
            v = new double[n + 1, n + 1];
            for (int i = 1; i <= n; i++)
                w[i] = 1.0;
            Regress1.X_SVDCP(u, n, n, w, v, ref ifault);
            Regress1.X_Eigsrt(w, v, n);
            // Centring nx complete records leaves at most nx - 1 independent directions.
            // Compare the variance with the scale of this component. An unrelated variable
            // measured in larger units cannot make a nonzero component vanish.
            double[,] matrix = irv == 1 ? xr : xc;
            for (int j = 1; j <= n; j++)
            {
                double scale = 0;
                for (int i = 1; i <= n; i++)
                    scale += v[i, j] * v[i, j] * matrix[i, i];
                if (j >= nx || w[j] < scale * (2 * n * Constant.EPSNEG))
                    w[j] = 0.0;
            }
        }

        /// <summary>
        /// For each variable, from element 1, the sign of its correlation with the scores on the first principal component: 0 if there is none.
        /// </summary>
        /// <remarks>
        /// The score of a record is the sum of the products of the first eigenvector with its values, which are standardised first if it was the
        /// correlation matrix that was analysed (irv 1).
        /// </remarks>
        private static int[] XPscore1Corr(int n, int nx, double[,] x, double[,] v, int irv)
        {
            int[] sign = new int[n + 1];
            double[] av = null; double[] sd = null;

            double[] ps = new double[nx + 1];
            double[] xx = new double[nx + 1];
            if (irv == 1)
            {
                av = new double[n + 1];
                sd = new double[n + 1];
                for (int j = 1; j <= n; j++)
                    Regress1.x_avsd(x, nx, j, out av[j], out sd[j]);
            }
            for (int j = 1; j <= nx; j++)
            {
                for (int i = 1; i <= 1; i++)
                {
                    ps[j] = 0.0;
                    for (int k = 1; k <= n; k++)
                    {
                        if (irv == 1)
                        {
                            //  References to av and sd in the following line are OK, because they are only referenced if irv=1 and are always set in this case.
                            Debug.Assert(null != av && null != sd);
                            ps[j] = ps[j] + v[k, i] * ((x[k, j] - av[k]) / sd[k]);
                        }
                        else
                        {
                            ps[j] = ps[j] + v[k, i] * x[k, j];
                        }
                    }
                }
            }
            for (int i = 1; i <= n; i++)
            {
                for (int j = 1; j <= nx; j++)
                    xx[j] = x[i, j];
                double r = MathDbl.corr(xx, ps, 1, nx, true);   //  not a number for a variable that does not vary
                sign[i] = r > 1e-12 ? 1 : r < -1e-12 && r != Constant.MISSING ? -1 : 0;
            }
            return sign;
        }

        /// <summary>
        /// The report of a multiple linear regression.
        /// </summary>
        /// <remarks>
        /// Reads the outcome, the predictors and the weights, if there are any; leaves out the records in which any of them is missing, with a
        /// warning, and refuses a weight that is negative; fits the model (x_glin) and lays out the coefficients (MakeMultipleRegressionOutput).
        /// The design matrix is context.X, as
        /// X[record, parameter], with a column of ones first if a constant is fitted.  What the later reports need is kept in the context.
        /// </remarks>
        public static StepOutput RptMultipleLinearRegression(ParameterBag parameters)
        {
            DataFrame outcomeFrame = parameters["outcome"].AsDataFrame;
            DoubleVariable outcomeVariable = (DoubleVariable)outcomeFrame.Variables[0];
            bool weighted = parameters.ContainsKey("weights") && parameters["weights"] != null;
            DoubleVariable weightsVariable;
            if (weighted)
            {
                DataFrame weightsFrame = parameters["weights"].AsDataFrame;
                weightsVariable = (DoubleVariable)weightsFrame.Variables[0];
            }
            else
            {
                //  Weights aren't in use, use all 1s
                double[] allOnes = new double[outcomeVariable.Length];
                for (int i = 0; i < allOnes.Length; i++)
                    allOnes[i] = 1;
                weightsVariable = new DoubleVariable(allOnes);
            }
            bool calculateIntercept = parameters["calculateIntercept"].AsBoolean;
            DataFrame predictorsFrame = parameters["predictors"].AsDataFrame;

            //  ReDim PASSX(1, 1) - note 1 for calculate intercept, 0 for not
            //  y() is outcome data, cd(0) is its title
            //  wy() is weights, cd(1) is its title
            //  x(,) is predictors, xd() is titles of predictors
            //  Then in SD2 was transferred to ARR2(0) = y, arr2(1)=wy, arr2(2...) = predictors

            //  calc_multi
            MultipleLinearRegressionContext context = new();
            int iq;
            // Arr2(0,n)=y data
            // Arr2(1,n)=weight data
            context.N = parameters.RowsWithData("outcome", "weights", "predictors");
            int ip = predictorsFrame.VariableCount;
            context.P = ip;
            context.Y = new double[context.N + 1];
            context.S = new double[context.N + 1];
            context.OutcomeTitle = outcomeVariable.Title;
            context.weightTitle = weighted ? weightsVariable.Title : string.Empty;
            if (calculateIntercept)
            {
                // intercept
                context.DoC = true;
                context.P += 1;
                context.X = new double[context.N + 1, context.P + 1];
                iq = 1;
                for (int j = 1; j <= context.N; j++)
                    context.X[j, 1] = 1;
            }
            else
            {
                // no intercept
                context.DoC = false;
                context.X = new double[context.N + 1, context.P + 1];
                iq = 0;
            }
            context.Titles = new string[predictorsFrame.VariableCount + iq + 1];
            context.OriginalColumns = Enumerable.Range(0, context.Titles.Length).ToArray();
            for (int i = 0; i < predictorsFrame.VariableCount; i++)
                context.Titles[i + 1 + iq] = predictorsFrame.Variables[i].Title;
            int cnt = 0;
            int zeroWeights = 0;
            context.Rows = context.N;
            context.RowOf = new int[context.N + 1];
            for (int j = 0; j < context.N; j++)
            {
                bool ok = outcomeVariable.Data[j] != Constant.MISSING;
                if (weightsVariable.Data[j] == Constant.MISSING)
                    ok = false;
                else if (weightsVariable.Data[j] < 0.0)
                    throw new TemplateOperationCancelledException("Weights must not be negative.", "Multiple Linear Regression");
                for (int k = 1; k <= ip; k++)
                    if (((DoubleVariable)predictorsFrame.Variables[k - 1]).Data[j] == Constant.MISSING)
                        ok = false;
                // A zero prior weight contributes neither information nor a
                // residual degree of freedom. Exclude it from the context too,
                // so the ANOVA, predictions and residual sequence use the fit's rows.
                if (ok && weightsVariable.Data[j] == 0.0)
                {
                    zeroWeights++;
                    ok = false;
                }
                if (ok)
                {
                    cnt += 1;
                    context.RowOf[cnt] = j;
                    context.Y[cnt] = outcomeVariable.Data[j];
                    context.S[cnt] = weightsVariable.Data[j];
                    for (int k = 1; k <= ip; k++)
                        context.X[cnt, k + iq] = ((DoubleVariable)predictorsFrame.Variables[k - 1]).Data[j];
                }
            }
            string dropWarning = null;
            if (context.N != cnt)
            {
                int missingRows = context.N - cnt - zeroWeights;
                if (missingRows > 0)
                    dropWarning = missingRows.ToString() + " observations dropped due to missing data. Make sure that observations with missing data are not a subgroup";
                if (zeroWeights > 0)
                    dropWarning = (dropWarning == null ? "" : dropWarning + ". ") + zeroWeights.ToString() + " observations with zero prior weight were not used";
                context.N = cnt;
            }
            if (context.N == 0)
                throw new TemplateOperationCancelledException("No complete observations with positive prior weight.", "Multiple Linear Regression");
            int modelParameters = context.P;
            (context.P, context.M) = FitRegression(context, polynomial: false);
            // A saturated refit is valid when the predictor design itself
            // contains redundant columns. Losing outcome or weight rows from
            // a higher-rank design must not manufacture such a dependency.
            if (context.N < context.P || (context.N < modelParameters && context.P == context.N &&
                context.N < PredictorDesignRank(predictorsFrame, context.DoC)))
                throw new TemplateOperationCancelledException("There are fewer complete observations with positive prior weight than parameters in the model.", "Multiple Linear Regression");
            // context.DoC, not a literal true: a model fitted without an intercept had its first slope labelled "Intercept"
            return new StepOutput(MakeMultipleRegressionOutput(context, context.Se, context.B, context.DoC, context.N, context.P, false, context.M, dropWarning));
        }

        [Serializable]
        private sealed record LocalPolynomial(double Origin, double Unit, double[] B, double[,] H)
        {
            public double Coordinate(double x) => (x - Origin) / Unit;

            public double Value(double x, int p)
            {
                double z = Coordinate(x), y = B[p];
                for (int j = p - 1; j > 0; j--) y = Math.FusedMultiplyAdd(y, z, B[j]);
                return y;
            }
        }

        // Regressions with one predictor and a constant can use powers
        // of z = (x - origin) / unit without changing the model. Form
        // them from the readings, before any power loses its low bits.
        private static (int, int) FitRegression(MultipleLinearRegressionContext context, bool polynomial)
        {
            int p = context.P;
            if (!context.DoC || p < 2 || (!polynomial && (p != 2 || context.N <= p)))
                return x_glin(context, p, context.M, polynomial);
            double origin = context.X[1, 2], span = 0;
            for (int i = 1; i <= context.N; i++)
                span = Math.Max(span, Math.Abs(context.X[i, 2] - origin));
            // A column of years, for example, can be well separated while its
            // powers already lose rank or make the residual look like zero.
            // CalcPoly sorts the pairs. Within a factor of two on either side
            // of zero, subtraction of a common midpoint preserves the spacings.
            bool localPowers = polynomial && p > 2 && span > 0 &&
                span < Math.Min(Math.Abs(origin), Math.Abs(context.X[context.N, 2]));
            if (!localPowers && !(span > 0 && span <= Math.Abs(origin) * Math.Sqrt(Constant.EPSNEG)))
                return x_glin(context, p, context.M, polynomial);

            int requested = p;
            if (localPowers)
            {
                origin += span / 2;
                // Repeated predictors identify only the first distinct-count
                // powers, starting with the constant. Keep the usual warning.
                int levels = 1;
                for (int i = 2; i <= context.N && levels < p; i++)
                    if (context.X[i, 2] != context.X[i - 1, 2]) levels++;
                p = levels;
            }

            // Nearby numbers subtract exactly. A binary unit keeps the
            // scaling exact as well, including for times recorded in days.
            double unit = Math.ScaleB(1, Math.ILogB(span));
            double[,] source = context.X;
            context.X = new double[context.N + 1, p + 1];
            for (int i = 1; i <= context.N; i++)
            {
                double z = (source[i, 2] - origin) / unit;
                for (int j = 1; j <= p; j++) context.X[i, j] = Math.Pow(z, j - 1);
            }
            var result = x_glin(context, p, context.M, polynomial);
            if (result.P != p || result.ifault != 0 || context.RInverse == null)
                throw new TemplateOperationCancelledException("The predictor values cannot distinguish all terms of this model. Check the measurements and the degree of the fitted model.", "Regression");
            if (p < requested)
                context.warn = string.Join(", ", context.Titles.Skip(p + 1).Take(requested - p)) +
                    " dropped from the model due to very high correlation with other variable(s) included.";
            context.X = source;
            context.Local = new(origin, unit, context.B, context.H);

            // Column j of T holds the coefficients of z^(j-1) in x.
            // Report T b and T H T'. Keep the original triangular factor
            // in the local coordinate for prediction and leverage.
            double[,] transform = new double[p + 1, p + 1];
            transform[1, 1] = 1;
            for (int j = 2; j <= p; j++)
                for (int k = 1; k <= j; k++)
                    transform[k, j] = (transform[k - 1, j - 1] - origin * transform[k, j - 1]) / unit;
            context.B = new double[p + 1];
            context.H = new double[p + 1, p + 1];
            double[,] factor = new double[p + 1, p + 1];
            for (int i = 1; i <= p; i++)
                for (int k = i; k <= p; k++)
                {
                    context.B[i] += transform[i, k] * context.Local.B[k];
                    for (int j = k; j <= p; j++)
                        factor[i, j] += transform[i, k] * context.RInverse[k, j];
                }
            double ms = context.ResidualSS / (context.N - p);
            for (int i = 1; i <= p; i++)
            {
                for (int j = 1; j <= p; j++)
                    for (int k = Math.Max(i, j); k <= p; k++)
                        context.H[i, j] += factor[i, k] * factor[j, k];
                // A saturated fit has coefficients but no residual degrees of freedom.
                if (context.N > p) context.Se[i] = Math.Sqrt(ms * context.H[i, i]);
                if ((context.N > p && !double.IsFinite(context.Se[i])) || !double.IsFinite(context.B[i]))
                    throw new TemplateOperationCancelledException("Centre the predictor before fitting this model. The coefficients are outside the numerical range.", "Regression");
            }
            return result;
        }

        private static int PredictorDesignRank(DataFrame predictors, bool intercept)
        {
            int columns = predictors.VariableCount;
            int rows = predictors.MaxRows;
            double[,] design = new double[rows + 1, columns + 1];
            int complete = 0;
            for (int i = 0; i < rows; i++)
            {
                bool usable = true;
                for (int j = 0; j < columns; j++)
                {
                    double value = ((DoubleVariable)predictors.Variables[j]).Data[i];
                    design[complete + 1, j + 1] = value;
                    if (value == Constant.MISSING) usable = false;
                }
                if (usable) complete++;
            }
            bool[] selected = Enumerable.Repeat(true, columns + 1).ToArray();
            return Regress1.EstimableGlmCoefficients(intercept, false, complete, design, columns, selected,
                columns + (intercept ? 1 : 0), null, null, complete, out _).Length;
        }

        // A large trend can hide real residuals just as a large intercept can.
        // Remove it only when the remainder is small and can be calculated
        // exactly or with a single rounding. Refit with the same design.
        private static double[] RemoveTrend(MultipleLinearRegressionContext context, int p, double[,] data, int response)
        {
            double scale = Rounding.Largest(context.Y, 1, context.N);
            double factor = SimpleLinearRegressionContext.TrendScale(scale, context.N,
                i => context.X[i + 1, context.DoC ? 2 : 1], i => context.Y[i + 1]);
            if (factor == 0) return null;
            double small = scale * Math.Sqrt(Constant.EPSNEG);
            return RemoveWholeTrend(context, p, data, response, small, factor)
                ?? RemoveDominantSlope(context, p, data, response, small);
        }

        private static double[] RemoveWholeTrend(MultipleLinearRegressionContext context, int p, double[,] data, int response, double small, double factor)
        {
            const double limit = 9007199254740992.0;
            double[] shift = new double[p + 1], unit = new double[p + 1];
            for (int j = 1; j <= p; j++)
            {
                // Find a common unit, including for predictors measured in
                // multiples of 3 or halves. Verify each conversion below.
                double step = 0;
                for (int i = 1; i <= context.N; i++)
                {
                    double x = Math.Abs(context.X[i, j]);
                    if (!double.IsFinite(x)) return null;
                    while (x != 0) (step, x) = (x, step % x);
                }
                if (step == 0) return null;
                unit[j] = step;
                shift[j] = Math.Round(context.B[j] * step * factor);
            }
            double[] rest = new double[context.N + 1];
            for (int i = 1; i <= context.N; i++)
            {
                double trend = 0;
                for (int j = 1; j <= p; j++)
                {
                    if (shift[j] == 0) continue;
                    double x = context.X[i, j] / unit[j], term = x * shift[j];
                    if (!double.IsInteger(x) || Math.FusedMultiplyAdd(x, unit[j], -context.X[i, j]) != 0) return null;
                    if (!double.IsInteger(term) || Math.Abs(term) > limit - Math.Abs(trend) ||
                        Math.FusedMultiplyAdd(x, shift[j], -term) != 0) return null;
                    trend += term;
                }
                trend /= factor;
                double y = context.Y[i];
                rest[i] = y - trend;
                // Recover the smaller addend (FastTwoSum) to check that no bits were lost.
                if (Math.Abs(rest[i]) > small ||
                    (Math.Abs(y) >= Math.Abs(trend) ? y - rest[i] != trend : rest[i] + trend != y)) return null;
            }
            for (int j = 1; j <= p; j++)
            {
                shift[j] = (shift[j] / factor) / unit[j];
                if (!double.IsFinite(shift[j])) return null;
            }
            for (int i = 1; i <= context.N; i++) data[i, response] = rest[i];
            return shift;
        }

        // When no exact common unit works, a single dominant slope may
        // still be removed in one operation, rounding only the remainder.
        private static double[] RemoveDominantSlope(MultipleLinearRegressionContext context, int p, double[,] data, int response, double small)
        {
            int found = 0;
            for (int j = context.DoC ? 2 : 1; j <= p; j++)
            {
                int i = 1;
                while (i <= context.N &&
                    Math.Abs(Math.FusedMultiplyAdd(-context.B[j], context.X[i, j], context.Y[i])) <= small)
                    i++;
                if (i <= context.N) continue;
                if (found != 0) return null;
                found = j;
            }
            if (found == 0) return null;
            double[] shift = new double[p + 1];
            shift[found] = context.B[found];
            for (int i = 1; i <= context.N; i++)
                data[i, response] = Math.FusedMultiplyAdd(-shift[found], context.X[i, found], context.Y[i]);
            return shift;
        }

        /// <summary>
        /// Fits the linear model that is held in the context, and leaves there what the reports need.
        /// </summary>
        /// <remarks>
        /// The fit is made by glsqr, which rotates the records into a triangle R one at a time.  If glsqr drops predictors that add nothing to the
        /// others, they are named in a warning and the fit is made again without them.  If glsqr fails, the fit is made by singular value
        /// decomposition (x_glin_svd), with a warning.
        /// Left in the context: the coefficients B and their standard errors Se; the variance inflation factors VIF; H, the inverse of X'WX; the
        /// fitted values FV and the residuals R; and the sums of squares for regression and in total, SSREG and SSY.  Returned: the number of
        /// parameters that were fitted, and the fault.
        /// </remarks>
        private static (int P, int ifault) x_glin(MultipleLinearRegressionContext context, int P, int ifault, bool polynomial = false)
        {
            context.Local = null;
            int incep; int indep; int irank = 0;
            int nrmiss = 0;
            double rdf = 0; double rss = 0;
            double s;
            context.warn = string.Empty;
            int original_p = P;
            context.Se = new double[P + 1];
            context.B = new double[P * P + 1];
            context.H = new double[P + 1, P + 1];
            context.R = new double[context.N + 1];
            context.FV = new double[context.N + 1];
            if (context.DoC)
            {
                incep = 1;
                indep = P - 1;
            }
            else
            {
                incep = 0;
                indep = P;
            }
            // Both the first fit and a refit after dropping a column use the same
            // translated response. The original data stay available for the SVD fallback.
            double origin = context.DoC ? SimpleLinearRegressionContext.ResponseOrigin(context.Y, 1, context.N) : 0;
            int iwt = 0;
            for (int i = 1; i <= context.N; i++)
                if (context.S[i] != 1.0)
                    iwt = 1;
            double[,] xx = new double[context.N + 1, indep + 1 + iwt + 1];
            double[,] r = new double[P + 1, P + 1];
            double[] D = new double[P + 1];
            double[] xMin = new double[P + 1];
            double[] xMax = new double[P + 1];
            double[] wk = new double[2 * (P + 1) + 1];
            int[] idum = new int[1 + 1];
            for (int i = 1; i <= context.N; i++)
            {
                for (int j = 1 + incep; j <= indep + incep; j++)
                    xx[i, j - incep] = context.X[i, j];
                if (iwt == 1)
                {
                    xx[i, indep + 1] = context.S[i];
                    xx[i, indep + 2] = context.Y[i] - origin;
                }
                else
                {
                    xx[i, indep + 1] = context.Y[i] - origin;
                }
            }
            int iwtcol = iwt == 0 ? 0 : indep + 1;
            Regress1.glsqr(0, incep, 0, context.N, indep + iwt + 1, xx, -indep, idum, -1, idum, 0, iwtcol, context.B, r, D, ref irank, ref rdf, ref rss, ref nrmiss, xMin, xMax, wk, ref ifault);
            // Refit whenever a predictor was dropped, in multiple regression a lone predictor too (a constant beside the intercept, or a
            // column of zeros without one): it had been kept, and counted in the degrees of freedom.
            if (irank != P && (indep > 1 || !polynomial))
            {
                int ctr = incep;
                for (int j = 1 + incep; j <= P; j++)
                {
                    if (r[j, j] == 0)
                    {
                        context.warn += context.Titles[j] + ", ";
                    }
                    else
                    {
                        ctr += 1;
                        for (int i = 1; i <= context.N; i++)
                            context.X[i, ctr] = xx[i, j - incep];

                        if (context.OriginalColumns != null) context.OriginalColumns[ctr] = context.OriginalColumns[j];
                        //  Swap the titles
                        string temp = context.Titles[ctr];
                        context.Titles[ctr] = context.Titles[j];
                        context.Titles[j] = temp;
                    }
                }
                if (context.warn.Length > 0)
                    context.warn = context.warn.Substring(0, context.warn.Length - 2) + " dropped from the model due to very high correlation with other variable(s) included.";
                P = irank;
                context.Se = new double[P + 1];
                context.B = new double[P * P + 1];
                context.H = new double[P + 1, P + 1];
                context.R = new double[context.N + 1];
                context.FV = new double[context.N + 1];
                if (context.DoC)
                {
                    incep = 1;
                    indep = P - 1;
                }
                else
                {
                    incep = 0;
                    indep = P;
                }
                iwtcol = iwt == 0 ? 0 : indep + 1;
                r = new double[P + 1, P + 1];
                D = new double[P + 1];
                xMin = new double[P + 1];
                xMax = new double[P + 1];
                wk = new double[2 * (P + 1) + 1];
                idum = new int[1 + 1];
                for (int i = 1; i <= context.N; i++)
                {
                    for (int j = 1 + incep; j <= indep + incep; j++)
                        xx[i, j - incep] = context.X[i, j];
                    if (iwt == 1)
                    {
                        xx[i, indep + 1] = context.S[i];
                        xx[i, indep + 2] = context.Y[i] - origin;
                    }
                    else
                    {
                        xx[i, indep + 1] = context.Y[i] - origin;
                    }
                }
                ifault = 0;
                Regress1.glsqr(0, incep, 0, context.N, indep + iwt + 1, xx, -indep, idum, -1, idum, 0, iwtcol, context.B, r, D, ref irank, ref rdf, ref rss, ref nrmiss, xMin, xMax, wk, ref ifault);
            }
            int responseColumn = indep + iwt + 1;
            double[] trend = ifault == 0 && origin == 0 && irank == P && rdf > 0 && indep > 0
                ? RemoveTrend(context, P, xx, responseColumn) : null;
            if (trend != null)
                Regress1.glsqr(0, incep, 0, context.N, indep + iwt + 1, xx, -indep, idum, -1, idum, 0, iwtcol, context.B, r, D, ref irank, ref rdf, ref rss, ref nrmiss, xMin, xMax, wk, ref ifault);
            // glsqr reports 12 when the fit leaves no degrees of freedom for error: as many rows as parameters.  The fit is complete
            // and exact, and is kept, for a polynomial as for multiple regression; only what needs the residual mean square is
            // undefined.  (It used to be made again by singular value decomposition, whose sums of squares are wrong with weights.)
            bool saturated = ifault == 12;
            if (saturated)
            {
                ifault = 0;
                if (context.warn.Length > 0)
                    context.warn += "\n";
                context.warn += "saturated model (all degrees of freedom used, so there are no standard errors or tests)";
            }
            if (ifault != 0)
            {
                context.warn = "QR solution failed and SVD used, extreme results may be invalid.";
                P = original_p;
                context.VIF = new double[P + 1];
                context.Se = new double[P + 1];
                context.B = new double[P + 1];
                context.H = new double[P + 1, P + 1];
                context.R = new double[context.N + 1];
                double[] sig = new double[context.N + 1];
                for (int i = 1; i <= P; i++)
                    context.VIF[i] = Constant.MISSING;
                for (int i = 1; i <= context.N; i++)
                    sig[i] = Math.Sqrt(1.0 / context.S[i]);
                (context.SSREG, context.SSY, context.FV, ifault) = x_glin_svd(context.Y, sig, context.X, context.Se, context.B, context.H, context.R, context.DoC, context.N, P);
                context.ResidualSS = 0;
                for (int i = 1; i <= context.N; i++)
                {
                    double residual = context.Y[i] - context.FV[i];
                    context.ResidualSS += context.S[i] * residual * residual;
                }
                return (P, ifault);
            }
            double[,] covb = new double[P + 1, P + 1];
            context.VIF = new double[P + 1];
            // variance inflation
            // For predictor j, the sum of squares of its column about the constant, which is the sum of the squares of column j of R below the row of
            // the constant, times element (j, j) of the inverse of X'WX.  For the constant itself, the sum of squares of its column times its element.
            if (incep == 1 && r[1, 1] > 0.0)
                context.VIF[1] = Math.Pow(r[1, 1], 2.0);
            for (int j = incep + 1; j <= P; j++)
                if (r[j, j] > 0.0)
                    for (int i = incep + 1; i <= j; i++)
                        if (r[i, i] > 0.0)
                            context.VIF[j] += Math.Pow(r[i, j], 2.0);
            for (int j = 1; j <= P; j++)
                if (r[j, j] <= 0.0)
                    context.VIF[j] = Constant.MISSING;
            Regress1.rcovarb(P, r, 1.0, covb, ref ifault);
            context.RInverse = new double[P + 1, P + 1];
            Regress1.mxinv2(P, r, null, false, false, true, context.RInverse, out int _, ref ifault);
            for (int j = 1; j <= P; j++)
                if (context.VIF[j] != Constant.MISSING)
                    context.VIF[j] *= covb[j, j];
            // The fitted values and the residuals; and, beside the sum of the squares of the residuals, that of what rounding can have made of
            // them, from the size of the outcome and of the terms that are added up to fit it.
            double leftOver = 0.0, slack = 0.0;
            double[] sizes = new double[context.N + 1];
            double zeroReach = 0;
            if (trend != null)
            {
                for (int i = 1; i <= context.N; i++)
                    zeroReach = Math.Max(zeroReach, Math.Abs(xx[i, responseColumn]));
                zeroReach = Rounding.Reach(zeroReach);
            }
            bool near = true;    // each residual is small beside its own observation too, and not only beside the largest ones
            for (int i = 1; i <= context.N; i++)
            {
                s = 0.0;
                double response = trend == null ? context.Y[i] - origin : xx[i, responseColumn];
                double size = Math.Abs(response);
                for (int j = 1; j <= P; j++)
                {
                    s += context.X[i, j] * context.B[j];
                    size += Math.Abs(context.X[i, j] * context.B[j]);
                }
                context.R[i] = response - s;
                context.FV[i] = trend == null ? origin + s : context.Y[i] - context.R[i];
                leftOver += context.S[i] * context.R[i] * context.R[i];
                slack += context.S[i] * Rounding.Reach(size) * Rounding.Reach(size);
                sizes[i] = size;
                // A zero after removing a trend has no scale of its own.
                // Allow only the rounding of the small response at that zero.
                double reach = Math.Max(1e-6 * size, Rounding.Reach(size));
                if (response == 0 && trend != null) reach = Math.Max(reach, zeroReach);
                near = near && (context.S[i] == 0.0 || Math.Abs(context.R[i]) <= reach);
            }
            // A perfect fit has no error to test anything against: standard errors of 0, no t, and no diagnostics of its residuals.  Rounding
            // left small residuals, whose standard errors made some coefficients look certain and others not, by chance.
            bool perfect = !saturated && leftOver <= slack && near;
            // A coefficient that is no more than rounding can make of 0 is 0: an outcome with one value throughout has no slopes. The fit must be the
            // same without it, which it is not where closely related predictors make up for one another.
            // Only the observations that the predictor has a part in can tell.
            for (int j = 1; j <= P; j++)
            {
                double share = 0.0, whole = 0.0, reach = 0.0;
                for (int i = 1; i <= context.N; i++)
                    if (context.X[i, j] != 0.0)
                    {
                        share += context.S[i] * Math.Pow(context.X[i, j] * context.B[j], 2.0);
                        whole += context.S[i] * sizes[i] * sizes[i];
                        reach += context.S[i] * Rounding.Reach(sizes[i]) * Rounding.Reach(sizes[i]);
                    }
                if (share <= 1e-14 * whole)
                    context.B[j] = Rounding.OrZero(context.B[j], Math.Sqrt(covb[j, j] * reach));
            }
            if (perfect)
            {
                rss = 0.0;
                for (int i = 1; i <= context.N; i++)
                {
                    context.FV[i] = context.Y[i];
                    context.R[i] = 0.0;
                }
            }
            else
            {
                // A large intercept can make the rounding allowance as large as an
                // actual residual. Bound it by the scale of the residuals in this fit.
                double residualReach = Rounding.Reach(Rounding.Largest(context.R, 1, context.N));
                for (int i = 1; i <= context.N; i++)
                    context.R[i] = Rounding.OrZero(context.R[i], Math.Min(residualReach, Rounding.Reach(sizes[i])));
            }
            if (saturated || perfect)
            {
                // No residual mean square, so no standard errors (they had been 0 or * by the sign of a rounding residual); H is the
                // inverse of X'WX itself, which otherwise is the covariance divided by the residual mean square.
                for (int i = 1; i <= P; i++)
                    context.Se[i] = perfect ? 0.0 : double.NaN;
                for (int i = 1; i <= P; i++)
                    for (int j = 1; j <= P; j++)
                        context.H[i, j] = covb[i, j];
            }
            else
            {
                double rms = rss / rdf;
                Regress1.rcovarb(P, r, rms, covb, ref ifault);
                for (int i = 1; i <= P; i++)
                    context.Se[i] = Math.Sqrt(covb[i, i]);
                for (int i = 1; i <= P; i++)
                    for (int j = 1; j <= P; j++)
                        context.H[i, j] = covb[i, j] / rms;
            }
            // Restore the fitted trend before reporting coefficients and regression SS.
            if (trend != null)
                for (int j = 1; j <= P; j++) context.B[j] += trend[j];
            // The sum of squares for regression: the squared length of R b, without the row of the constant
            context.SSREG = 0.0;
            for (int i = 1; i <= P - incep; i++)
            {
                s = 0.0;
                int j = incep + i;
                if (r[j, j] > 0.0)
                    for (int k = 0; k <= P - j; k++)
                        s += r[j, j + k] * context.B[j + k];
                context.SSREG += s * s;
            }
            context.ResidualSS = saturated ? 0 : rss;
            context.SSY = context.SSREG + context.ResidualSS;
            if (origin != 0) context.B[1] += origin;
            return (P, ifault);
        }

        /// <summary>
        /// Lays out the coefficients of a linear model, and the equation.
        /// </summary>
        /// <remarks>
        /// Each coefficient is given with t, its ratio to its standard error, the two-sided P of t on the residual degrees of freedom, and, but for
        /// the constant, the partial correlation of its predictor with the outcome, t / sqrt(t^2 + residual degrees of freedom).  The titles of the
        /// predictors and their values for a prediction (x_prep_intermr) are passed on for the reports that follow.
        /// </remarks>
        private static ParameterBag MakeMultipleRegressionOutput(MultipleLinearRegressionContext context, double[] seb, double[] bd, bool DoC, int nx, int p, bool pol, int errcode, string dropWarning)
        {
            double rdf = nx - p;
            ParameterBag outputParameters = new();
            IList<ParameterBag> warnList = new List<ParameterBag>();
            outputParameters.AddOutput("*warn", warnList);
            if (context.warn.Length > 0 || errcode != 0)
                foreach (string warning in context.warn.Split('\n'))
                    warnList.Add(new ParameterBag("warn", new FilledStringParameter(FilledParameterDirection.Output, warning)));
            if (null != dropWarning)
                warnList.Add(new ParameterBag("warn", new FilledStringParameter(FilledParameterDirection.Output, dropWarning)));
            outputParameters.AddOutput("isPoly", pol);
            if (errcode == 0)
            {
                IList<ParameterBag> rowList = new List<ParameterBag>();
                outputParameters.AddOutput("*row", rowList);
                ParameterBag rowParameters = new();
                rowList.Add(rowParameters);
                IList<ParameterBag> colList = new List<ParameterBag>();
                rowParameters.AddOutput("*col", colList);
                for (int i = 1; i <= p; i++)
                {
                    ParameterBag colParameters = new();
                    colList.Add(colParameters);
                    double prob = PDF.tvalp(Math.Abs(bd[i] / seb[i]), Convert.ToDouble(nx - p));
                    if (prob > 1.0 - prob)
                        prob = 1.0 - prob;
                    prob = 2.0 * prob;
                    if (DoC)
                    {
                        if (i == 1)
                        {
                            colParameters.AddOutput("label", "Intercept");
                            colParameters.AddOutput("b", "0");
                        }
                        else
                        {
                            colParameters.AddOutput("label", context.Titles[i]);
                            colParameters.AddOutput("b", i - 1);
                        }
                    }
                    else
                    {
                        colParameters.AddOutput("label", context.Titles[i]);
                        colParameters.AddOutput("b", i);
                    }
                    colParameters.AddOutput("val_b", bd[i]);
                    double t;
                    double rp;
                    if (seb[i] != 0.0)
                    {
                        t = bd[i] / seb[i];
                        rp = t / Math.Sqrt(t * t + rdf);
                    }
                    else
                    {
                        t = Constant.MISSING;
                        rp = Constant.MISSING;
                    }
                    if (DoC == false || i > 1)
                        colParameters.AddOutput("*r", new List<ParameterBag> { new ParameterBag("rp", new FilledDoubleParameter(FilledParameterDirection.Output, rp)) });

                    colParameters.AddOutput("t", t);
                    colParameters.AddOutput("p", prob);
                }
                if (!string.IsNullOrEmpty(context.weightTitle))
                    rowParameters.AddOutput("y", context.OutcomeTitle + " (weighted by " + context.weightTitle + ")");
                else
                    rowParameters.AddOutput("y", context.OutcomeTitle);
                IList<ParameterBag> zList = new List<ParameterBag>();
                rowParameters.AddOutput("*z", zList);
                for (int j = 1; j <= p; j++)
                {
                    ParameterBag zParameters = new();
                    if (j > 1 && bd[j] >= 0.0)
                        zParameters.AddOutput("extraSign", "+");
                    zParameters.AddOutput("z", bd[j]);
                    if (j > 1 || !DoC)
                        zParameters.AddOutput("title", " " + context.Titles[j]);
                    zList.Add(zParameters);
                }
            }
            outputParameters.AddInput("context", context.StripForOutput());
            //  For best subset code
            // the predictors are parameters 1 + iq to p: 2 to p after a constant, 1 to p without one (the first was left out)
            int firstPredictor = DoC ? 2 : 1;
            string[] predictorTitles = new string[p - firstPredictor + 1];
            for (int i = firstPredictor; i <= p; i++)
                predictorTitles[i - firstPredictor] = context.Titles[i];
            outputParameters["predictorTitles"] = FilledParameterFactory.Input(new DataFrame(new StringVariable(predictorTitles)));
            outputParameters["candidatePredictors"] = FilledParameterFactory.Input(x_prep_intermr(context));
            return outputParameters;
        }

        /// <summary>
        /// The fit of the linear model by singular value decomposition, which is used when glsqr has failed.
        /// </summary>
        /// <remarks>
        /// X_SVGO gives the coefficients, the fitted values and the residuals, and X_SVDVRD the inverse of X'WX, from which the standard errors are
        /// taken with the residual mean square.  The weight of a record is 1 / sig^2.  The sums of squares are taken about ym, the weighted mean of y,
        /// when there is a constant: as written, the total is the sum of the squares of (weight times y) less ym, and that for regression is the sum
        /// of the squares of the fitted values less ym; the residual sum of squares is the difference of the two.
        /// </remarks>
        private static (double bss, double ctss, double[] yfit, int ifault) x_glin_svd(double[] yd, double[] sig, double[,] xd, double[] SEB, double[] bd, double[,] xtxi, double[] er, bool DoC, int nx, int P)
        {
            double[] yfit = new double[nx + 1];
            double[,] ud = new double[nx + 1, P + 1];
            double[,] vd = new double[P + 1, P + 1];
            double[] wd = new double[P + 1];
            double[] cn = new double[P + 1];
            double[] hi = new double[nx + 1];
            int ifault = Regress1.X_SVGO(xd, yd, sig, nx, P, bd, ud, vd, wd, yfit, er);
            Regress1.X_SVDVRD(xd, vd, wd, nx, P, xtxi, cn, hi);
            double sy = 0.0;
            double sn = 0.0;
            for (int i = 1; i <= nx; i++)
            {
                double wt = 1.0 / (sig[i] * sig[i]);
                sn += wt;
                sy += yd[i] * wt;
            }
            double ym = sy / sn;
            double ctss = 0.0;
            double bss = 0.0;
            if (DoC)
            {
                for (int i = 1; i <= nx; i++)
                {
                    double wt = 1.0 / (sig[i] * sig[i]);
                    ctss += (yd[i] * wt - ym) * (yd[i] * wt - ym);
                    bss += (yfit[i] - ym) * (yfit[i] - ym);
                }
            }
            else
            {
                for (int i = 1; i <= nx; i++)
                {
                    double wt = 1.0 / (sig[i] * sig[i]);
                    ctss += yd[i] * wt * (yd[i] * wt);
                    bss += yfit[i] * yfit[i];
                }
            }
            double rss = ctss - bss;
            double rdf = nx - 1 - (P - 1);
            double rms = rss / rdf;
            for (int i = 1; i <= P; i++)
                SEB[i] = Math.Sqrt(xtxi[i, i] * rms);
            return (bss, ctss, yfit, ifault);
        }

        /// <summary>
        /// The analysis of variance of a multiple linear regression, with R squared and the Durbin-Watson statistic.
        /// </summary>
        /// <remarks>
        /// From the sums of squares that x_glin left in the context. With one predictor and a constant, multiple R is the magnitude of
        /// Pearson's correlation. Adjusted R squared is 1 less the ratio of the residual mean square to the mean
        /// square of y.
        /// </remarks>
        public static StepOutput RptMultipleLinearRegressionAnova(IFormatting host, ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = GetMultipleLinearRegressionContext(parameters);
            double ci = parameters["ci"].AsDouble;

            double rdf = context.N - context.P;
            // A degree of freedom for regression for each parameter but the constant: none when every predictor was dropped beside it
            // (a model of the constant alone had been given one, and the correlation below then read a slope it does not have)
            double bdf = context.DoC ? context.P - 1 : context.P;
            // Without regression degrees of freedom there is no regression mean square or F (R gives no F); without residual degrees of
            // freedom (as many rows as parameters, an exact fit) no residual mean square, root MSE, F or adjusted R squared (R gives NaN).
            double bms = bdf > 0 ? context.SSREG / bdf : Constant.MISSING;
            double rss = context.ResidualSS;
            double rms = rdf > 0 ? rss / rdf : Constant.MISSING;
            double vr = bdf > 0 && rdf > 0 ? bms / rms : Constant.MISSING;
            int tdf = context.DoC ? context.N - 1 : context.N;
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("reg_sum", context.SSREG);
            outputParameters.AddOutput("reg_df", Math.Floor(bdf));
            outputParameters.AddOutput("reg_mean", bms);
            outputParameters.AddOutput("res_sum", rss);
            outputParameters.AddOutput("res_df", Math.Floor(rdf));
            outputParameters.AddOutput("res_mean", rms);
            outputParameters.AddOutput("tot_sum", context.SSY);
            outputParameters.AddOutput("tot_df", tdf);
            outputParameters.AddOutput("tot_label", context.DoC ? "Total (corrected)" : "Total (uncorrected)");
            outputParameters.AddOutput("mse", rdf > 0 ? Math.Sqrt(rms) : Constant.MISSING);
            outputParameters.AddOutput("f", vr);
            double prob = vr == Constant.MISSING ? Constant.MISSING : PDF.fvalp(vr, bdf, rdf);
            outputParameters.AddOutput("p", prob);
            double r2 = context.SSREG / context.SSY;
            double r = Math.Sqrt(r2);
            if (context.DoC && bdf == 1 && context.N > 3 && r <= 1)
            {
                // Map the whole Fisher interval onto |rho|. It starts at zero if the signed
                // interval straddles zero. Without a constant R² uses uncentred sums of squares.
                double p0 = 1 - ci;
                double halfWidth = PDF.gauinv(1 - p0 / 2) / Math.Sqrt(context.N - 3);
                double z = Math.Atanh(r);
                double con1 = Math.Max(0, Math.Tanh(z - halfWidth));
                double con2 = Math.Tanh(z + halfWidth);
                outputParameters.AddOutput("r_extra", "  [" + Formatting.XRound(100 * (1.0 - p0), 1) + "%CI = " + host.RoundU(con1) + " to " + host.RoundU(con2) + "]");
            }
            outputParameters.AddOutput("r", r);
            outputParameters.AddOutput("r2", r2 * 100);
            // adjusted R squared can be negative, when the model explains less than its number of parameters would by chance; it is
            // reported as it is, where earlier versions showed zero. The total sum of squares has N - 1
            // degrees of freedom with an intercept and N without one (tdf), where it is not corrected for the mean.
            r2 = 1.0 - rss / Convert.ToDouble(context.N - context.P) / (context.SSY / Convert.ToDouble(tdf));
            r2 = Rounding.OrZero(r2, Rounding.Reach(1.0));
            outputParameters.AddOutput("ra2", rdf > 0 ? r2 * 100 : Constant.MISSING);
            Regress1.x_dwsd(context.R, context.N, out double dw);
            // the residuals of an exact fit are rounding errors, whose ratio means nothing
            outputParameters.AddOutput("dw", rdf > 0 ? dw : Constant.MISSING);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// For chosen values of the predictors: the fitted y, the confidence interval of its mean and the prediction interval for a new observation.
        /// </summary>
        /// <remarks>
        /// The half widths of the intervals are from x_ciyp.  The values offered at first are the means of the predictors, or a half for a predictor
        /// that takes two values only; if they are left as they are the result is marked as the least squares mean.
        /// </remarks>
        public static StepOutput RptMultipleLinearRegressionPrediction(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = GetMultipleLinearRegressionContext(parameters);
            double gamma = parameters["ci"].AsDouble;
            DataFrame candidatePredictors = parameters["candidatePredictors"].AsDataFrame;

            int iq;

            double[] newx = new double[context.P + 1];
            bool lsqmean = true;
            if (context.DoC)
            {
                iq = 1;
                newx[1] = 1.0;
            }
            else
            {
                iq = 0;
            }
            StringVariable valueVariable = (StringVariable)candidatePredictors.Variables[1];
            DoubleVariable oldValueVariable = (DoubleVariable)candidatePredictors.Variables[2];
            // A blank or non-numeric predictor arrives as MISSING (a huge negative number). Multiplied by a slope it is no longer
            // recognisable as missing, and the prediction was printed as a number like -9E+307 with infinite limits; the
            // prediction and its intervals are now missing too, as in the logistic prediction.
            bool missingPredictor = false;
            for (int i = 1 + iq; i <= context.P; i++)
            {
                newx[i] = Parsing.Cdbl_Txt(valueVariable.Data[i - 1 - iq]);
                if (newx[i] == Constant.MISSING || double.IsNaN(newx[i]) || double.IsInfinity(newx[i]))
                    missingPredictor = true;
                if (newx[i] != oldValueVariable.Data[i - 1 - iq])
                    lsqmean = false;
            }
            double newy = 0.0;
            for (int i = 1; i <= context.P; i++)
                newy += newx[i] * context.B[i];
            if (!missingPredictor && context.Local != null) newy = context.Local.Value(newx[2], context.P);

            MathDbl.civ(context.N - context.P, out double cit, gamma, out double p0);
            ParameterBag outputParameters = new();
            IList<ParameterBag> xList = new List<ParameterBag>();
            outputParameters.AddOutput("*x", xList);
            for (int i = 1 + iq; i <= context.P; i++)
            {
                ParameterBag xParameters = new();
                xList.Add(xParameters);
                // parameter i has title i, with or without a constant (Titles[i - iq + 1] ran off the end without one)
                xParameters.AddOutput("xtitle", context.Titles[i]);
                xParameters.AddOutput("x", newx[i]);
            }
            string msg = lsqmean ? "  (least squares mean)" : string.Empty;
            outputParameters.AddOutput("ytitle", context.OutcomeTitle);
            outputParameters.AddOutput("y", missingPredictor ? Constant.MISSING : newy);
            outputParameters.AddOutput("msg", msg);
            double rdf = Convert.ToDouble(context.N - 1 - (context.P - 1));
            double rss = context.ResidualSS;
            double rms = rss / rdf;
            Regress1.x_ciyp(context.VarianceAt(newx), rms, cit, out double cl, out double pl);
            outputParameters.AddOutput("ci_pc", 100 * (1.0 - p0));
            outputParameters.AddOutput("ci_from", missingPredictor ? Constant.MISSING : newy - cl);
            outputParameters.AddOutput("ci_to", missingPredictor ? Constant.MISSING : newy + cl);
            outputParameters.AddOutput("pred_pc", 100 * (1.0 - p0));
            outputParameters.AddOutput("pred_from", missingPredictor ? Constant.MISSING : newy - pl);
            outputParameters.AddOutput("pred_to", missingPredictor ? Constant.MISSING : newy + pl);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The residual plots of a multiple linear regression: the residuals against the fitted values and against each predictor, and a normal plot
        /// against van der Waerden scores.
        /// </summary>
        public static StepOutput PlotMultipleLinearRegressionResiduals(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = GetMultipleLinearRegressionContext(parameters);
            double[] r;

            ParameterBag outputParameters = new();
            IList<ParameterBag> chartList = new List<ParameterBag>();
            outputParameters.AddOutput("*chart", chartList);

            context.R[0] = Constant.MISSING;
            chartList.Add(new ParameterBag("chart", FilledParameterFactory.Output(ChartRendererFactory.PrepForLater(ChartType.Xy, new XyOptions(context.FV, context.R, "Fitted Y (y fit)", "Residual (Y - y fit)", "Residuals vs. Fitted Y [linear regression]", true, DataMinMax.XCalc_YCalc)))));

            for (int i = 1; i <= context.P; i++)
            {
                if (i > 1 || !context.DoC)
                {
                    int k = context.DoC ? i - 1 : i;
                    r = new double[context.N + 1];
                    r[0] = Constant.MISSING;
                    for (int j = 1; j <= context.N; j++)
                        r[j] = context.X[j, i];
                    chartList.Add(new ParameterBag("chart", FilledParameterFactory.Output(ChartRendererFactory.PrepForLater(ChartType.Xy, new XyOptions(r, context.R, "Predictor: " + context.Titles[i], "Residual (Y - y fit)", "Residuals vs. Predictor " + k.ToString() + " [linear regression]", true, DataMinMax.XCalc_YCalc)))));
                }
            }
            r = new double[context.N + 1];
            ExFortran.Rank(context.R, r, 1, context.N, 0, out double _);
            for (int j = 1; j <= context.N; j++)
            {
                // van der Waerden normal scores, Conover P 396
                r[j] = PDF.gauinv(r[j] / (Convert.ToDouble(context.N) + 1.0), out int ifault);
                if (ifault != 0)
                    r[j] = Constant.MISSING;
            }
            chartList.Add(new ParameterBag("chart", FilledParameterFactory.Output(ChartRendererFactory.PrepForLater(ChartType.Xy, new XyOptions(context.R, r, "Residual (Y - y fit)", "van der Waerden normal score", "Normal Plot for Residuals (linear regression)", true, DataMinMax.XCalc_YCalc)))));
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// More about the coefficients: their standard errors and confidence intervals, and the variance inflation factors of the predictors, largest
        /// first, each with its reciprocal and with an asterisk if it is above 20.  The factors are not to be had when the fit was made by singular value
        /// decomposition.
        /// </summary>
        public static StepOutput RptMultipleLinearRegressionParameterDetail(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = GetMultipleLinearRegressionContext(parameters);

            double gamma = parameters["ci"].AsDouble;
            int df = context.N - context.P;
            MathDbl.civ(df, out double cit, gamma, out double p0);
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("pc", 100 * (1.0 - p0));
            IList<ParameterBag> vList = new List<ParameterBag>();
            outputParameters.AddOutput("*v", vList);
            for (int i = 1; i <= context.P; i++)
            {
                // parameter i has title i, with or without a constant (Titles[i - iq + 1] ran off the end without one)
                string q = i == 1 && context.DoC ? "constant" : context.Titles[i];
                ParameterBag vParameters = new();
                vList.Add(vParameters);
                vParameters.AddOutput("label", q);
                vParameters.AddOutput("coef", context.B[i]);
                vParameters.AddOutput("err", context.Se[i]);
                vParameters.AddOutput("from", context.B[i] - cit * context.Se[i]);
                vParameters.AddOutput("to", context.B[i] + cit * context.Se[i]);
            }
            bool usedSvd = true;
            for (int i = 1; i <= context.P; i++)
            {
                if (context.VIF[i] != Constant.MISSING)
                {
                    usedSvd = false;
                    break;
                }
            }
            if (!usedSvd)
            {
                double[] vif2 = new double[context.P + 1];
                string[] ti = new string[context.P + 1];
                double sumv = 0.0;
                for (int i = 1; i <= context.P; i++)
                {
                    if (i == 1 && context.DoC)
                    {
                        ti[i] = "_*_";
                    }
                    else
                    {
                        ti[i] = context.Titles[i];
                        sumv += context.VIF[i];
                    }
                    vif2[i] = context.VIF[i];
                }
                int iv = context.DoC ? context.P - 1 : context.P;
                double meanv = sumv / iv;
                // TODO: bubble sort - use something else!
                bool bsorted = false;
                while (!bsorted)
                {
                    bsorted = true;
                    for (int i = context.P - 1; i >= 1; i--)
                    {
                        if (vif2[i + 1] > vif2[i])
                        {
                            bsorted = false;
                            double temp = vif2[i];
                            string tempx = ti[i];
                            vif2[i] = vif2[i + 1];
                            ti[i] = ti[i + 1];
                            vif2[i + 1] = temp;
                            ti[i + 1] = tempx;
                        }
                    }
                }
                // print for independent variables
                IList<ParameterBag> vifList = new List<ParameterBag>();
                outputParameters.AddOutput("*vif", vifList);
                for (int i = 1; i <= context.P; i++)
                {
                    if (ti[i] != "_*_")
                    {
                        ParameterBag vifParameters = new();
                        vifList.Add(vifParameters);
                        vifParameters.AddOutput("label", ti[i]);
                        vifParameters.AddOutput("vif", vif2[i]);
                        vifParameters.AddOutput("x", vif2[i] > 20.0 ? Formatting.ASTERISK : string.Empty);
                        vifParameters.AddOutput("rvif", 1.0 / vif2[i]);
                    }
                }
                outputParameters.AddOutput("meanv", meanv);
            }
            else
            {
                // not calc if SVD used cos no r matrix
                outputParameters.AddOutput("meanv", "not calculated");
            }
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Renders a 2D array ary[dim1, dim2] into a FilledParameter of list of bags of lists of bags as required by the report renderer.  In the output, dim1 varies faster (inner dimension) and dim2 more slowly (outer dimension).
        /// </summary>
        /// <typeparam name="ArrayType">The type of the array to be rendered</typeparam>
        /// <typeparam name="RenderedType">The type returned by the renderer - allows use of many different renderers</typeparam>
        /// <param name="ary"></param>
        /// <param name="outerLowerBound"></param>
        /// <param name="outerLength"></param>
        /// <param name="innerLowerBound"></param>
        /// <param name="innerLength"></param>
        /// <param name="innerName"></param>
        /// <param name="valueName"></param>
        /// <param name="renderer"></param>
        /// <returns></returns>
        public static List<ParameterBag> ToOutputParameter<ArrayType, RenderedType>(ArrayType[,] ary, int outerLowerBound, int outerLength, int innerLowerBound, int innerLength, string innerName, string valueName, Func<ArrayType, RenderedType> renderer)
        {
            List<ParameterBag> outerList = new();
            for (int i = outerLowerBound; i < outerLowerBound + outerLength; i++)
            {
                ParameterBag outerParameters = new();
                outerList.Add(outerParameters);
                List<ParameterBag> innerList = new();
                outerParameters.AddOutput(innerName, innerList);
                for (int j = innerLowerBound; j < innerLowerBound + innerLength; j++)
                {
                    ParameterBag innerParameters = new();
                    innerList.Add(innerParameters);
                    innerParameters.AddOutput(valueName, renderer(ary[j, i]));
                }
            }
            return outerList;
        }

        /// <summary>
        /// Two matrices for the worksheet: the inverse of X'WX, and the variance-covariance matrix of the coefficients, which is that inverse times the
        /// residual mean square.
        /// </summary>
        public static StepOutput RptXxi(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = GetMultipleLinearRegressionContext(parameters);

            double rdf = Convert.ToDouble(context.N - context.P);
            double rss = context.ResidualSS;
            double rms = rss / rdf;

            DataFrame frame = new();
            IList<IVariable> pendedVariables = new List<IVariable>();
            for (int i = 1; i <= context.P; i++)
            {
                DoubleVariable vxxi = new();
                frame.Variables.Add(vxxi);
                DoubleVariable vcv = new();
                pendedVariables.Add(vcv);
                vxxi.Title = "XXi " + i.ToString();
                vxxi.EnsureLength(context.P);
                vcv.Title = "Var-CoVar " + i.ToString();
                vcv.EnsureLength(context.P);
                for (int j = 1; j <= context.P; j++)
                {
                    vxxi.SetData(j - 1, context.H[i, j]);
                    vcv.SetData(j - 1, context.H[i, j] * rms);
                }
            }
            //  Spacer
            frame.Variables.Add(new DoubleVariable());
            //  Add all the cv variables
            foreach (IVariable v in pendedVariables)
                frame.Variables.Add(v);

            ParameterBag outputParameters = new();
            outputParameters.AddOutput("data", frame);

            outputParameters.AddOutput("*xxi", ToOutputParameter(context.H, 1, context.P, 1, context.P, "*col", "x", v => v));
            outputParameters.AddOutput("*covar", ToOutputParameter(context.H, 1, context.P, 1, context.P, "*col", "x", v => rms * v));

            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The residuals and the measures of influence of each record.
        /// </summary>
        /// <remarks>
        /// For each record: the leverage h = w x'(X'WX)^-1 x; the standard error of its fitted value; the studentised residual, the residual over its
        /// own standard error; the jackknife residual, which takes the residual standard deviation from the fit without the record; Cook's distance;
        /// and DFIT.  A record is marked where a measure is beyond its critical value.  The measures can be saved to the worksheet.
        /// </remarks>
        public static StepOutput RptMultipleLinearRegressionResiduals(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = GetMultipleLinearRegressionContext(parameters);
            double ci = parameters["ci"].AsDouble;
            bool shouldSaveFittedY = parameters["saveFittedY"].AsBoolean;
            bool shouldSaveStudentisedResidual = parameters["saveStudentised"].AsBoolean;
            bool shouldSaveJackknifeResidual = parameters["saveJackknife"].AsBoolean;

            // Check if we need to save the data
            double alpha = 1.0 - ci;
            // The critical values: for leverage three times its mean, p / n; for the studentised and jackknife residuals, quantiles of Student's t; for
            // Cook's distance a quantile of F; for DFIT 2 sqrt(p / n)
            double hicrit = Math.Min(3.0 * (double)context.P / context.N, 0.99);
            double srcrit = PDF.tfromp(alpha / 2.0, context.N - context.P);
            double jackcrit = PDF.tfromp(alpha / 2.0, context.N - context.P - 1);
            double cdcrit = PDF.ffromp(context.N - context.P, context.P, alpha);
            double dfcrit = 2.0 * Math.Sqrt(context.P / (double)context.N);
            double[] hi = new double[context.N + 1];
            double[] sey = new double[context.N + 1];
            double[] rstd = new double[context.N + 1];
            double[] rstudent = new double[context.N + 1];
            double[] cd = new double[context.N + 1];
            double[] dff = new double[context.N + 1];
            double rdf = Convert.ToDouble(context.N - context.P);
            //  root mean square is estimate of population variance
            double rms = context.ResidualSS / rdf;
            // double Con = ( rdf - 1.0 ) / rdf; - unused
            for (int i = 1; i <= context.N; i++)
            {
                double wt = context.S[i];
                double xcx = 0.0, terms = 0.0;
                int j;
                for (j = 1; j <= context.P; j++)
                {
                    for (int k = 1; k <= context.P; k++)
                    {
                        double term = context.H[j, k] * context.X[i, k];
                        terms += Math.Abs(term * context.X[i, j]);
                    }
                }
                double[] at = new double[context.P + 1];
                for (int k = 1; k <= context.P; k++)
                    at[k] = context.X[i, k];
                xcx = context.VarianceAt(at);
                sey[i] = Math.Sqrt(rms * xcx);
                hi[i] = wt * xcx;
                if (wt == 0.0 || hi[i] == 0.0 || IsFittedExactly(hi[i], context.Local == null ? wt * terms : 1))
                {
                    rstudent[i] = Constant.MISSING;
                    rstd[i] = Constant.MISSING;
                    cd[i] = Constant.MISSING;
                    dff[i] = Constant.MISSING;
                }
                else
                {
                    // The variance of the residual is rms (1 - h) / w.  SI is the residual standard deviation of the fit without the record, which
                    // is found from the fit with it: the residual sum of squares loses (w r)^2 / (1 - h), and a degree of freedom.
                    double varer = (1.0 - hi[i]) / wt;
                    // There is none if the fit without the record has no degree of freedom, or is perfect.
                    double all = wt * rdf * rms, without = all - Math.Pow(wt * context.R[i], 2.0) / (1.0 - hi[i]);
                    double SI = rdf > 1.0 && without > 1e-10 * all ? Math.Sqrt(without / (rdf - 1.0)) : Constant.MISSING;
                    //  jackknife (SAS calls it rstudent) - see Kleinbaum
                    rstudent[i] = SI == Constant.MISSING ? Constant.MISSING : wt * context.R[i] / (SI * Math.Sqrt(1.0 - hi[i]));
                    //  studentised residual, standardised residual is er(i)/sqr(rms)
                    rstd[i] = context.R[i] / Math.Sqrt(rms * varer);
                    cd[i] = rstd[i] * rstd[i] * (hi[i] / (1.0 - hi[i])) / context.P;
                    dff[i] = SI == Constant.MISSING ? Constant.MISSING : Math.Sqrt(hi[i] / (1.0 - hi[i])) * rstudent[i];
                }
            }
            ParameterBag outputParameters = new();
            IList<ParameterBag> yfitList = new List<ParameterBag>();
            outputParameters.AddOutput("*yfit", yfitList);
            for (int i = 1; i <= context.N; i++)
            {
                ParameterBag yfitParameters = new();
                yfitList.Add(yfitParameters);
                yfitParameters.AddOutput("index", context.RowOf[i] + 1);
                yfitParameters.AddOutput("y", context.Y[i]);
                yfitParameters.AddOutput("fit_y", context.FV[i]);
                yfitParameters.AddOutput("std_err", sey[i]);
                yfitParameters.AddOutput("res", context.R[i]);
            }
            if (shouldSaveFittedY)
            {
                DataFrame yfitFrame = new();
                DoubleVariable vYFit = context.Column("Y Fit");
                yfitFrame.Variables.Add(vYFit);
                DoubleVariable vSdYFit = context.Column("SD Y Fit");
                yfitFrame.Variables.Add(vSdYFit);
                DoubleVariable vResidual = context.Column("Residual");
                yfitFrame.Variables.Add(vResidual);
                for (int i = 1; i <= context.N; i++)
                {
                    vYFit.SetData(context.RowOf[i], context.FV[i]);
                    vSdYFit.SetData(context.RowOf[i], sey[i]);
                    vResidual.SetData(context.RowOf[i], context.R[i]);
                }
                outputParameters.AddOutput("yfit", yfitFrame);
            }
            IList<ParameterBag> studentisedList = new List<ParameterBag>();
            outputParameters.AddOutput("*studentised", studentisedList);
            for (int i = 1; i <= context.N; i++)
            {
                ParameterBag studentisedParameters = new();
                studentisedList.Add(studentisedParameters);
                studentisedParameters.AddOutput("index", context.RowOf[i] + 1);
                studentisedParameters.AddOutput("index_star", Mark(rstd[i], srcrit));
                studentisedParameters.AddOutput("stu", rstd[i]);
                studentisedParameters.AddOutput("stu_star", Mark(hi[i], hicrit));
                studentisedParameters.AddOutput("hi", hi[i]);
                studentisedParameters.AddOutput("hi_star", Mark(cd[i], cdcrit));
                studentisedParameters.AddOutput("cook", cd[i]);
            }
            if (shouldSaveStudentisedResidual)
            {
                DataFrame studentisedFrame = new();
                DoubleVariable vResidual = context.Column("Studentised Residual");
                studentisedFrame.Variables.Add(vResidual);
                DoubleVariable vLeverage = context.Column("Leverage");
                studentisedFrame.Variables.Add(vLeverage);
                DoubleVariable vCook = context.Column("Cook's Distance");
                studentisedFrame.Variables.Add(vCook);
                for (int i = 1; i <= context.N; i++)
                {
                    vResidual.SetData(context.RowOf[i], rstd[i]);
                    vLeverage.SetData(context.RowOf[i], hi[i]);
                    vCook.SetData(context.RowOf[i], cd[i]);
                }
                outputParameters.AddOutput("studentised", studentisedFrame);
            }
            IList<ParameterBag> jackknifeList = new List<ParameterBag>();
            outputParameters.AddOutput("*jackknife", jackknifeList);
            for (int i = 1; i <= context.N; i++)
            {
                ParameterBag jackknifeParameters = new();
                jackknifeList.Add(jackknifeParameters);
                jackknifeParameters.AddOutput("index", context.RowOf[i] + 1);
                jackknifeParameters.AddOutput("index_star", Mark(rstudent[i], jackcrit));
                jackknifeParameters.AddOutput("jack", rstudent[i]);
                jackknifeParameters.AddOutput("jack_star", Mark(dff[i], dfcrit));
                jackknifeParameters.AddOutput("dfit", dff[i]);
            }
            if (shouldSaveJackknifeResidual)
            {
                DataFrame jackknifeFrame = new();
                DoubleVariable vResidual = context.Column("Jackknife Residual");
                jackknifeFrame.Variables.Add(vResidual);
                DoubleVariable vDFIT = context.Column("DFIT");
                jackknifeFrame.Variables.Add(vDFIT);
                for (int i = 1; i <= context.N; i++)
                {
                    vResidual.SetData(context.RowOf[i], rstudent[i]);
                    vDFIT.SetData(context.RowOf[i], dff[i]);
                }
                outputParameters.AddOutput("jackknife", jackknifeFrame);
            }
            outputParameters.AddOutput("zhi", hicrit);
            outputParameters.AddOutput("zcook", cdcrit);
            outputParameters.AddOutput("zstu", srcrit);
            outputParameters.AddOutput("zjack", jackcrit);
            outputParameters.AddOutput("zdfit", dfcrit);
            return new StepOutput(outputParameters);
        }


        /// <summary>
        /// Chooses the best subset of the predictors, and reports the regression on it.
        /// </summary>
        /// <remarks>
        /// Every subset of the parameters that holds the constant and the predictors that were chosen to be kept is fitted, the subsets of one size
        /// before those of the next.  The best is the one with the largest variance ratio F, or the one with the least Mallows' Cp, as the selector
        /// asks.  preds holds the subset that is being tried, as the numbers of its parameters in ascending order, and is stepped on to the next
        /// subset of its size as the digits of a counter are.  The model is then fitted again with the subset that was kept.
        /// </remarks>
        public static StepOutput RptMultipleLinearRegressionBestSubset(ParameterBag parameters)
        {
            MultipleLinearRegressionContext parent = GetMultipleLinearRegressionContext(parameters);
            MultipleLinearRegressionContext context = parent.ForSubset();
            bool[] selectedPredictors = (bool[])parameters["selectedPredictors"].AsObject;
            bool shouldUseMaximumF = "maximumF".Equals(parameters["selector"].AsString);
            int errcode = 0;

            int forced = 0; int kept = 0; int[] keep = null;
            double maxf = double.NegativeInfinity; double maxr2 = 0;

            double rmsorig = context.ResidualSS / (context.N - context.P);
            double mincp = double.PositiveInfinity;
            int iq = 0;
            if (context.DoC)
                iq = 1;
            int[] force = new int[context.P + 1];
            for (int c = 0; c < selectedPredictors.Length; c++)
            {
                if (selectedPredictors[c])
                {
                    forced += 1;
                    force[forced] = c + 1 + iq;
                }
            }
            if (context.DoC)
            {
                forced += 1;
                // create temp variable for copying values 
                int[] transTemp12 = new int[forced + 1];
                Array.Copy(force, transTemp12, Math.Min(force.Length, transTemp12.Length));
                force = transTemp12;
                force[forced] = 1;
            }
            for (int j = 1; j <= context.P; j++)
            {
                int[] preds = new int[j + 1];
                for (int i = 1; i <= j; i++)
                    preds[i] = i;
                int at = j;
                do
                {
                    bool oktry = x_forceinc(forced, force, j, preds);
                    if (context.DoC)
                    {
                        if (j == 1)
                        {
                            oktry = false;
                        }
                        else
                        {
                            for (int k = 1; k <= j; k++)
                            {
                                if (preds[k] == 1 & k != 1)
                                {
                                    int temp = preds[k];
                                    preds[k] = preds[1];
                                    preds[1] = temp;
                                }
                            }
                        }
                    }
                    if (oktry)
                    {
                        double[,] tryx = new double[context.N + 1, j + 1];
                        for (int i = 1; i <= context.N; i++)
                            for (int k = 1; k <= j; k++)
                                tryx[i, k] = context.X[i, preds[k]];
                        double[,] cached = context.X;
                        context.X = tryx;
                        (j, errcode) = x_glin(context, j, errcode);
                        context.X = cached;
                        if (errcode == 0)
                        {
                            double rdf = context.N - 1 - (j - 1);
                            double bdf = j - iq;   // the constant, if there is one, has no part in the regression sum of squares
                            double bms = context.SSREG / bdf;
                            double rms = context.ResidualSS / rdf;
                            double f = bms / rms;
                            double r2 = context.SSREG / context.SSY;
                            // Mallows' Cp: the residual sum of squares over the residual mean square of the full model, less n - 2 j for the j
                            // parameters of the subset, the constant among them, so that the full model has a Cp of its number of parameters
                            double cp = rmsorig > 0 && double.IsFinite(rmsorig) ? context.ResidualSS / rmsorig - (context.N - 2 * j) : Constant.MISSING;
                            bool isBetter = shouldUseMaximumF ? f > maxf : cp != Constant.MISSING && cp <= mincp;
                            if (isBetter)
                            {
                                maxf = f;
                                mincp = cp;
                                maxr2 = r2;
                                kept = j;
                                keep = new int[kept + 1];
                                for (int k = 1; k <= j; k++)
                                    keep[k] = preds[k];
                            }
                        }
                        else
                        {
                            throw new TemplateOperationCancelledException();
                        }
                    }
                    for (int l = j; l >= 0; l--)
                    {
                        if (preds[l] < context.P - (j - l))
                        {
                            at = l;
                            break;
                        }
                    }
                    if (at == 0 || j == context.P)
                        break;
                    preds[at] = preds[at] + 1;
                    if (at != j)
                    {
                        for (int Q = at + 1; Q <= j; Q++)
                            preds[Q] = preds[at] + (Q - at);
                        at = j;
                    }
                }
                while (true);
            }

            // No subset was kept when there is nothing to choose (every predictor was dropped beside the intercept), or when the full model
            // leaves no residual degrees of freedom for Mallows' Cp: the refit of an empty subset ran off the end of its arrays.
            if (keep == null)
                throw new TemplateOperationCancelledException("No subset of the predictors can be chosen: the model has no predictors left, or no residual degrees of freedom for Mallows' Cp.", "Best subset selection");
            ParameterBag outputParameters = new();
            IList<ParameterBag> selectedList = new List<ParameterBag>();
            outputParameters.AddOutput("*selected", selectedList);
            for (int j = 1 + iq; j <= kept; j++)
            {
                ParameterBag selectedParameters = new();
                selectedList.Add(selectedParameters);
                selectedParameters.AddOutput("label", context.Titles[keep[j]]);
            }
            outputParameters.AddOutput("f", maxf);
            outputParameters.AddOutput("r2", maxr2);
            outputParameters.AddOutput("cp", mincp);

            // Refit the chosen predictors in the subset's own context.
            context.P = kept;
            double[,] newX = new double[context.N + 1, context.P + 1];
            for (int j = 1; j <= context.N; j++)
                for (int k = 1; k <= context.P; k++)
                    newX[j, k] = context.X[j, keep[k]];
            context.X = newX;
            context.OriginalColumns = (int[])parent.OriginalColumns.Clone();
            for (int j = 1 + iq; j <= kept; j++)
            {
                context.OriginalColumns[j] = parent.OriginalColumns[keep[j]];
                int ix1 = j;
                int ix2 = keep[j];
                string temp = context.Titles[ix1];
                context.Titles[ix1] = context.Titles[ix2];
                context.Titles[ix2] = temp;
            }
            // create temp variable for copying values 
            string[] transTemp13 = new string[context.P + 1];
            Array.Copy(context.Titles, transTemp13, Math.Min(context.Titles.Length, transTemp13.Length));
            context.Titles = transTemp13;
            (context.P, errcode) = FitRegression(context, polynomial: false);

            ParameterBag otherParameters = MakeMultipleRegressionOutput(context, context.Se, context.B, context.DoC, context.N, context.P, false, errcode, null);
            foreach (KeyValuePair<string, FilledParameter> pair in otherParameters.Pairs)
                outputParameters[pair.Key] = pair.Value;
            // A later Best sub-set may start from this one. Its picker refers to
            // the reduced list, while the recorded worksheet has all the columns.
            outputParameters.AddInput("subsetCandidates", parent.PredictorMask());
            outputParameters.AddInput("subsetSelection", context.PredictorMask());
            outputParameters.AddOutput("subsetApplied", true);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Whether the subset preds[1..j] holds every one of the parameters that have to be kept, force[1..forced].
        /// </summary>
        private static bool x_forceinc(int forced, int[] force, int j, int[] preds)
        {
            if (forced > 0)
            {
                int cnt = 0;
                for (int i = 1; i <= forced; i++)
                    for (int k = 1; k <= j; k++)
                        if (force[i] == preds[k])
                            cnt++;
                return cnt == forced;
            }
            return true;
        }


        /// <summary>
        /// The table of values that is offered for a prediction: for each predictor its mean, or a half if it takes no more than two values.
        /// </summary>
        private static DataFrame x_prep_intermr(MultipleLinearRegressionContext context)
        {
            int iq = context.DoC ? 1 : 0;

            DataFrame frame = new();
            StringVariable keyVariable = new() { Title = "Name" };
            frame.Variables.Add(keyVariable);
            StringVariable valueVariable = new() { Title = "Value" };
            frame.Variables.Add(valueVariable);
            DoubleVariable oldValueVariable = new() { Title = "Old value" };
            frame.Variables.Add(oldValueVariable);

            for (int j = 1 + iq; j <= context.P; j++)
            {
                double mu = 0.0;
                double a = context.X[1, j];
                double b = Constant.MISSING;
                bool bin = true;
                int i;
                for (i = 1; i <= context.N; i++)
                {
                    double z = context.X[i, j];
                    if (z != Constant.MISSING)
                    {
                        mu += z;
                        if (z != a)
                        {
                            if (z != b)
                            {
                                if (b == Constant.MISSING)
                                    b = z;
                                else
                                    bin = false;
                            }
                        }
                    }
                }
                if (bin)
                    mu = 0.5;
                else
                    mu /= context.N;
                keyVariable.SetData(j - 1 - iq, context.Titles[j]);
                valueVariable.SetData(j - 1 - iq, mu.ToString(CultureInfo.InvariantCulture));
                oldValueVariable.SetData(j - 1 - iq, Parsing.Cdbl_Txt(mu.ToString(CultureInfo.InvariantCulture)));
            }
            return frame;
        }

        /// <summary>
        /// The coefficients of the principal components: the eigenvectors, a column for each component and a row for each variable.
        /// </summary>
        public static StepOutput RptPrincipalComponentsRegressionCoefficients(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = GetMultipleLinearRegressionContext(parameters);
            DataFrame frame = parameters["data"].AsDataFrame;
            ParameterBag outputParameters = new();
            IList<ParameterBag> pcList = new List<ParameterBag>();
            outputParameters.AddOutput("*pc", pcList);
            for (int j = 1; j <= context.P; j++)
            {
                ParameterBag pcParameters = new();
                pcList.Add(pcParameters);
                pcParameters.AddOutput("pc", j);
            }
            IList<ParameterBag> varList = new List<ParameterBag>();
            outputParameters.AddOutput("*var", varList);
            for (int j = 1; j <= context.P; j++)
            {
                ParameterBag varParameters = new();
                varList.Add(varParameters);
                varParameters.AddOutput("lab", frame.Variables[j - 1].Title);
                IList<ParameterBag> resList = new List<ParameterBag>();
                varParameters.AddOutput("*res", resList);
                for (int i = 1; i <= context.P; i++)
                {
                    ParameterBag resParameters = new();
                    resList.Add(resParameters);
                    resParameters.AddOutput("res", context.V[j, i]);
                }
            }
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Cronbach's alpha, for the items as they are and for the items standardised, with alpha when each item in turn is dropped.
        /// </summary>
        /// <remarks>
        /// For the items as they are, alpha = k / (k - 1) (1 - sum of the variances of the items / variance of their total), k being the number of
        /// items.  For the items standardised, alpha = k rbar / (1 + (k - 1) rbar), rbar being the mean of the correlations between them.  The lower
        /// confidence limit is one-sided, from a quantile of F.  The data are x[item, record]; row 0 is used for the total.  An item is marked if alpha
        /// rises by more than 0.1 when it is dropped.
        /// </remarks>
        public static StepOutput RptCronbach(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = GetMultipleLinearRegressionContext(parameters);
            DataFrame frame = parameters["data"].AsDataFrame;
            int k = context.P;
            int N = context.N;
            double[,] x = context.X;
            double[,] r = context.R2;
            double totvar = 0; double alpha;
            // The coefficient of so many items, from the sum of their variances and the variance of their sum, or from their mean correlation.  There is
            // none when their sum does not vary; and 1, which rounding can miss, is 1, so that its lower limit is not taken for one out of range.
            static double Raw(int items, double parts, double whole) =>
                items < 2 || whole == 0.0 ? Constant.MISSING :
                Rounding.OrZero(whole - parts, items * Rounding.Reach(whole)) == 0 ? 0 : Settled(items / (items - 1.0) * (1.0 - parts / whole));
            static double Standard(int items, double mean) =>
                items < 2 || Math.Abs(1.0 + (items - 1.0) * mean) < 1e-12 ? Constant.MISSING :
                Rounding.OrZero(mean, Rounding.Reach(1.0)) == 0 ? 0 : Settled(items * mean / (1.0 + (items - 1.0) * mean));
            static double Settled(double value) => Math.Abs(value - 1.0) < 1e-12 ? 1.0 : value;
            static double LowerLimit(double value, double f)
            {
                if (f == Constant.MISSING || value == Constant.MISSING)
                    return Constant.MISSING;
                double limit = 1.0 - (1.0 - value) * f;
                return limit < 0.0 || limit > value ? 0.0 : limit;
            }
            double cco = parameters["ci"].AsDouble;
            if (cco <= 0.0 || cco >= 1.0)
                cco = 0.95;

            double[] qv = new double[k + 1];
            double largest = 0.0;
            for (int i = 1; i <= N; i++)
            {
                x[0, i] = 0.0;
                double size = 0.0;
                for (int j = 1; j <= k; j++)
                {
                    x[0, i] = x[0, i] + x[j, i];
                    size += Math.Abs(x[j, i]);
                }
                largest = Math.Max(largest, size);
            }
            for (int j = 0; j <= k; j++)
            {
                Regress1.x_avsd(x, N, j, out double _, out qv[j]);
                if (j == 0) qv[j] = Rounding.OrZero(qv[j], Rounding.Reach(largest));
                qv[j] = qv[j] * qv[j];
                if (j > 0)
                    totvar += qv[j];
            }
            double talpha = Raw(k, totvar, qv[0]);
            // Stata technical bulletin 56: SG 144
            double f = PDF.ffromp(Convert.ToDouble(k - 1) * Convert.ToDouble(N - 1), Convert.ToDouble(N - 1), 1.0 - cco);
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("raw_t", talpha);
            outputParameters.AddOutput("pc", cco * 100.0);
            outputParameters.AddOutput("raw_cl", LowerLimit(talpha, f));
            IList<ParameterBag> rawList = new List<ParameterBag>();
            outputParameters.AddOutput("*raw", rawList);
            for (int l = 1; l <= k; l++)
            {
                totvar = 0.0;
                for (int i = 1; i <= N; i++)
                {
                    x[0, i] = 0.0;
                    for (int j = 1; j <= k; j++)
                        if (j != l)
                            x[0, i] = x[0, i] + x[j, i];
                }
                for (int j = 0; j <= k; j++)
                {
                    if (j != l)
                    {
                        qv[j] = 0.0;
                        Regress1.x_avsd(x, N, j, out double _, out qv[j]);
                        if (j == 0) qv[j] = Rounding.OrZero(qv[j], Rounding.Reach(largest));
                        qv[j] = qv[j] * qv[j];
                        if (j > 0)
                            totvar += qv[j];
                    }
                }
                alpha = Raw(k - 1, totvar, qv[0]);
                ParameterBag rawParameters = new();
                rawList.Add(rawParameters);
                rawParameters.AddOutput("lab", frame.Variables[l - 1].Title);
                rawParameters.AddOutput("a", alpha);
                if (alpha != Constant.MISSING && talpha != Constant.MISSING && alpha - talpha > 0.1 + 1e-12)
                    rawParameters.AddOutput("x", Formatting.ASTERISK);
                rawParameters.AddOutput("a-t", alpha == Constant.MISSING || talpha == Constant.MISSING ? Constant.MISSING : alpha - talpha);
            }
            // FOR STANDARDIZED DATA (see SAS & SPSS)
            double rtot = 0.0;
            int ctr = 0;
            for (int i = 2; i <= k; i++)
            {
                for (int j = 1; j < i; j++)
                {
                    rtot += r[j, i];
                    ctr += 1;
                }
            }
            double rbar = rtot / ctr;
            talpha = Standard(k, rbar);
            // Stata technical bulletin 56: SG 144
            f = PDF.ffromp((k - 1) * (N - 1), N - 1, 1.0 - cco);
            outputParameters.AddOutput("standard_t", talpha);
            outputParameters.AddOutput("standard_cl", LowerLimit(talpha, f));
            IList<ParameterBag> standardList = new List<ParameterBag>();
            outputParameters.AddOutput("*standard", standardList);
            for (int L = 1; L <= k; L++)
            {
                rtot = 0.0;
                ctr = 0;
                for (int i = 2; i <= k; i++)
                {
                    for (int j = 1; j < i; j++)
                    {
                        if (j != L & i != L)
                        {
                            rtot += r[j, i];
                            ctr += 1;
                        }
                    }
                }
                rbar = rtot / ctr;
                alpha = Standard(k - 1, rbar);
                ParameterBag standardParameters = new();
                standardList.Add(standardParameters);
                standardParameters.AddOutput("lab", frame.Variables[L - 1].Title);
                standardParameters.AddOutput("a", alpha);
                if (alpha != Constant.MISSING && talpha != Constant.MISSING && alpha - talpha > 0.1 + 1e-12)
                    standardParameters.AddOutput("x", Formatting.ASTERISK);
                standardParameters.AddOutput("a-t", alpha == Constant.MISSING || talpha == Constant.MISSING ? Constant.MISSING : alpha - talpha);
            }
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The scores of each record on the principal components: the sums of the products of each eigenvector with the values of the record, which
        /// are standardised first if it was the correlation matrix that was analysed.
        /// </summary>
        public static StepOutput RptPrincipalComponentsRegressionScores(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = GetMultipleLinearRegressionContext(parameters);
            int n = context.P;
            int nx = context.N;
            double[,] x = context.X;
            double[,] v = context.V;
            double[] av = null; double[] sd = null;

            ParameterBag outputParameters = new();
            IList<ParameterBag> pcList = new List<ParameterBag>();
            outputParameters.AddOutput("*pc", pcList);
            for (int j = 1; j <= n; j++)
            {
                ParameterBag pcParameters = new();
                pcList.Add(pcParameters);
                pcParameters.AddOutput("pc", j);
            }
            if (context.M == 1)
            {
                av = new double[n + 1];
                sd = new double[n + 1];
                for (int j = 1; j <= n; j++)
                    Regress1.x_avsd(x, nx, j, out av[j], out sd[j]);
            }
            IList<ParameterBag> rowList = new List<ParameterBag>();
            outputParameters.AddOutput("*row", rowList);
            for (int j = 1; j <= nx; j++)
            {
                ParameterBag rowParameters = new();
                rowList.Add(rowParameters);
                rowParameters.AddOutput("row", j);
                IList<ParameterBag> resList = new List<ParameterBag>();
                rowParameters.AddOutput("*res", resList);
                for (int i = 1; i <= n; i++)
                {
                    // How far rounding can have moved the score: a standardised value is as exact as the reading and the mean it comes from.
                    double ps = 0.0, reach = 0.0;
                    for (int k = 1; k <= n; k++)
                    {
                        double value = x[k, j], size = value;
                        if (context.M == 1)
                        {
                            Debug.Assert(null != av && null != sd);
                            size = Math.Max(Math.Abs(value), Math.Abs(av[k])) / sd[k];
                            value = (value - av[k]) / sd[k];
                        }
                        ps += v[k, i] * value;
                        reach += Math.Abs(v[k, i]) * Rounding.Reach(size);
                    }
                    ParameterBag resParameters = new();
                    resList.Add(resParameters);
                    resParameters.AddOutput("res", Rounding.OrZero(ps, reach));
                }
            }
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The covariance matrix and the correlation matrix of the variables.
        /// </summary>
        public static StepOutput RptPrincipalComponentsRegressionMatrix(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = GetMultipleLinearRegressionContext(parameters);
            DataFrame frame = parameters["data"].AsDataFrame;
            int n = context.P;
            double[,] xc = context.H;
            double[,] xr = context.R2;
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("type", context.M == 1 ? "Correlation" : "Variance-Covariance");
            IList<ParameterBag> lab1List = new List<ParameterBag>();
            outputParameters.AddOutput("*lab1", lab1List);
            for (int j = 1; j <= n; j++)
            {
                ParameterBag lab1Parameters = new();
                lab1List.Add(lab1Parameters);
                lab1Parameters.AddOutput("lab", frame.Variables[j - 1].Title);
            }
            IList<ParameterBag> lab2List = new List<ParameterBag>();
            outputParameters.AddOutput("*lab2", lab2List);
            for (int j = 1; j <= n; j++)
            {
                ParameterBag lab2Parameters = new();
                lab2List.Add(lab2Parameters);
                lab2Parameters.AddOutput("lab", frame.Variables[j - 1].Title);
                IList<ParameterBag> resList = new List<ParameterBag>();
                lab2Parameters.AddOutput("*res", resList);
                for (int i = 1; i <= n; i++)
                {
                    ParameterBag resParameters = new();
                    resList.Add(resParameters);
                    resParameters.AddOutput("res", context.M == 1 ? xr[j, i] : xc[j, i]);
                }
            }
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Three curves, each fitted by simple linear regression after a transformation that makes it a straight line.
        /// </summary>
        /// <remarks>
        /// Model 0, exponential: y = a exp(g x), by log y on x.  Model 1, geometric: y = a x^g, by log y on log x.  Model 2, hyperbolic:
        /// y = x / (a + g x), by 1 / y on 1 / x, where a is the slope of the line and g its intercept.  The least squares are those of the transformed
        /// values, not of y itself.
        /// </remarks>
        public static StepOutput RptLinearizedEstimates(ParameterBag parameters)
        {
            // always from the data: each model transforms the x and y of the context in place and the fit is made once, so the context
            // that a run leaves for its follow-ons (stripped of its data, and fitted) cannot serve another model, as "Select model" asks
            SimpleLinearRegressionContext context = GetSimpleLinearRegressionContextWithData(parameters);
            int model = 0;
            if (parameters.ContainsKey("model"))
                model = Parsing.Cint_Txt(parameters["model"].AsString);

            int nx = context.NX;
            ParameterBag outputParameters = new();
            switch (model)
            {
                case 0:
                    context.ApplyToY(Math.Log);
                    outputParameters.AddOutput("modelDescription", "(Exponential)  Y = a * exp(b * x)");
                    context.CalculateLeastSquaresMethod();
                    context.A = Math.Exp(context.YIntercept);
                    context.G = context.Slope;
                    break;
                case 1:
                    context.ApplyToY(Math.Log);
                    context.ApplyToX(Math.Log);
                    outputParameters.AddOutput("modelDescription", "(Geometric / Power)  Y = a * x^b");
                    context.CalculateLeastSquaresMethod();
                    context.A = Math.Exp(context.YIntercept);
                    context.G = context.Slope;
                    break;
                case 2:
                    context.ApplyToY(a => 1.0 / a);
                    context.ApplyToX(a => 1.0 / a);
                    outputParameters.AddOutput("modelDescription", "(Hyperbolic)  Y = x / (a + b * x)");
                    context.CalculateLeastSquaresMethod();
                    context.A = context.Slope;
                    context.G = context.YIntercept;
                    break;
                default:
                    throw new Exception("Unknown model");
            }

            outputParameters.AddOutput("lab_y", context.YTitle);
            outputParameters.AddOutput("lab_x", context.XTitle);
            outputParameters.AddOutput("a", context.A);
            outputParameters.AddOutput("b", context.G);
            outputParameters.AddOutput("r", context.R);
            outputParameters.AddOutput("r2", context.R * context.R);
            outputParameters.AddOutput("ste", context.SeEst);
            outputParameters.AddInput("context", context.StripForOutput());
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The y that the fitted curve gives for a chosen x: see RptLinearizedEstimates for the three models.
        /// </summary>
        public static StepOutput RptLinearizedEstimateInterpolation(ParameterBag parameters)
        {
            SimpleLinearRegressionContext context = GetSimpleLinearRegressionContext(parameters);
            int model = 0;
            if (parameters.ContainsKey("model"))
                model = Parsing.Cint_Txt(parameters["model"].AsString);
            double newx = parameters["newx"].AsDouble;
            double newy = 0;
            switch (model)
            {
                case 0:
                    newy = Math.Exp(context.YIntercept) * Math.Exp(context.Slope * newx);
                    break;
                case 1:
                    newy = Math.Exp(context.YIntercept) * Math.Pow(newx, context.Slope);
                    break;
                case 2:
                    double denom = context.Slope + newx * context.YIntercept;
                    if (denom == 0.0)
                        denom = 0.0000001;
                    newy = newx / denom;
                    break;
            }

            ParameterBag outputParameters = new();
            outputParameters.AddOutput("lab_x", context.XTitle);
            outputParameters.AddOutput("res_x", newx);
            outputParameters.AddOutput("lab_y", context.YTitle);
            outputParameters.AddOutput("res_y", newy);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The plot of the data with the fitted curve.
        /// </summary>
        public static StepOutput RptLinearizedEstimatePlot(ParameterBag parameters)
        {
            DataFrame fY = parameters["y"].AsDataFrame;
            DoubleVariable vY = (DoubleVariable)fY.Variables[0];
            DataFrame fX = parameters["x"].AsDataFrame;
            DoubleVariable vX = (DoubleVariable)fX.Variables[0];
            SimpleLinearRegressionContext context = GetSimpleLinearRegressionContext(parameters);
            int model = 0;
            if (parameters.ContainsKey("model"))
                model = Parsing.Cint_Txt(parameters["model"].AsString);

            ParameterBag outputParameters = new();
            outputParameters.AddOutput("chart", ChartRendererFactory.PrepForLater(ChartType.LinearizedEstimation, new LinearizedEstimationOptions(string.Empty, model, context.A, context.G, vX.Title, vY.Title), new DoubleSeries(vX.Data, vX.Title), new DoubleSeries(vY.Data, vY.Title)));
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Polynomial regression of the degree chosen: the multiple linear regression of y on x, x^2 and so on, with a constant.
        /// </summary>
        /// <remarks>
        /// CalcPoly makes the design matrix, with the records in ascending order of x and without those in which x or y is missing; the fit and the
        /// report are those of multiple linear regression.  The number of records left out is passed on, so that the warning is given again when the
        /// degree is changed, by which time the records have gone from the frames.
        /// </remarks>
        public static StepOutput RptPolynomialRegression(ParameterBag parameters)
        {
            DataFrame fY = parameters["y"].AsDataFrame;
            DoubleVariable vY = (DoubleVariable)fY.Variables[0];
            int P = Parsing.Cint_Txt(parameters["degree"].AsString) + 1;
            MultipleLinearRegressionContext context = new() { N = vY.Length, P = P, DoC = true };
            int leftOut = CalcPoly(parameters, context);
            if (leftOut == 0 && parameters.ContainsKey(RecordsLeftOut))
                leftOut = parameters[RecordsLeftOut].AsInt32;
            context.Rows = context.N + leftOut;
            string dropWarning = leftOut > 0
                ? leftOut.ToString() + " observations dropped due to missing data. Make sure that observations with missing data are not a subgroup"
                : null;
            (context.P, context.M) = FitRegression(context, polynomial: true);
            ParameterBag outputParameters = MakeMultipleRegressionOutput(context, context.Se, context.B, true, context.N, context.P, true, context.M, dropWarning);
            outputParameters[RecordsLeftOut] = FilledParameterFactory.Input(leftOut);
            outputParameters[RowsOfRecords] = FilledParameterFactory.Input(context.RowOf);
            return new StepOutput(outputParameters);
        }

        /// <summary>The name under which polynomial regression passes on the number of records that it left out for a missing value.</summary>
        private const string RecordsLeftOut = "polynomialRecordsLeftOut";

        /// <summary>The name under which it passes on the row of the data of each record that was fitted, from 1.</summary>
        private const string RowsOfRecords = "polynomialRowsOfRecords";

        ///  <summary>
        ///  Fill in py, weight, px and titles given X and Y data, P and N.
        ///  </summary>
        /// <param name="parameters"></param>
        ///  <param name="context"></param>
        ///  <returns>The number of records left out because x or y is missing.</returns>
        ///  <remarks>
        ///  The two frames are changed as well as read: the records with a missing value are taken out of them, and the rest are put in ascending
        ///  order of x.  The reports that follow a polynomial regression read the same frames, and so see the records that were fitted, in that order.
        ///  </remarks>
        private static int CalcPoly(ParameterBag parameters, MultipleLinearRegressionContext context)
        {
            DataFrame fY = parameters["y"].AsDataFrame;
            DoubleVariable vY = (DoubleVariable)fY.Variables[0];
            DataFrame fX = parameters["x"].AsDataFrame;
            DoubleVariable vX = (DoubleVariable)fX.Variables[0];
            //  Records in which x or y is missing are left out
            int records = Math.Min(parameters.RowsWithData("x", "y"), Math.Min(vX.Length, vY.Length));
            int complete = 0;
            for (int i = 0; i < records; i++)
                if (vX.Data[i] != Constant.MISSING && vY.Data[i] != Constant.MISSING)
                    complete++;
            int leftOut = records - complete;
            //  A polynomial has one more coefficient than its degree.  With fewer complete pairs than coefficients there is nothing to fit, and
            //  the analysis is refused, as multiple linear regression refuses fewer observations than parameters (the titles of the powers had
            //  run off the end of their array instead, an internal error).  As many pairs as coefficients is the exact fit, which is reported.
            //  Refused before the frames are changed, so that a change of degree that is refused leaves the fitted records as they were.
            if (complete < context.P)
                throw new TemplateOperationCancelledException("There are fewer complete pairs of observations than coefficients in a polynomial of this degree.", "Polynomial regression");
            //  Sort the complete records in increasing order of X
            double[] allX = vX.Data, allY = vY.Data;
            // Durbin-Watson compares consecutive residuals. Keep worksheet
            // order among equal predictors, including after a change of degree.
            int[] record = Enumerable.Range(0, records)
                .Where(i => allX[i] != Constant.MISSING && allY[i] != Constant.MISSING)
                .OrderBy(i => allX[i]).ToArray();
            vX.Data = record.Select(i => allX[i]).ToArray();
            vY.Data = record.Select(i => allY[i]).ToArray();
            context.N = complete;
            //  After a change of degree the frames hold the records that were fitted before
            int[] before = parameters.ContainsKey(RowsOfRecords) ? (int[])parameters[RowsOfRecords].AsObject : null;
            context.RowOf = record.Select(i => before == null ? i : before[i + 1]).Prepend(0).ToArray();
            int deg = context.P - 1;
            context.Y = new double[context.N + 1];
            context.S = new double[context.N + 1];
            context.X = new double[context.N + 1, context.P + 1];
            context.Titles = new string[context.N + 1];
            context.Titles[0] = vY.Title;
            context.Titles[1] = vX.Title;
            context.OutcomeTitle = vY.Title;   //  named at the start of the equation line, as in multiple regression
            for (int j = 1; j <= context.N; j++)
                context.X[j, 1] = 1.0;
            for (int j = 1; j <= deg; j++)
                for (int i = 1; i <= context.N; i++)
                    context.X[i, j + 1] = Math.Pow(vX.Data[i - 1], Convert.ToDouble(j));
            if (context.P > deg)
            {
                context.Titles[2] = context.Titles[1];
                context.Titles[1] = context.Titles[0];
                for (int j = 3; j <= context.P; j++)
                    context.Titles[j] = context.Titles[2] + "^" + (j - 1).ToString();
            }
            else
            {
                for (int j = 2; j <= deg; j++)
                    context.Titles[j] = context.Titles[1] + "^" + j.ToString();
            }
            for (int j = 1; j <= context.N; j++)
            {
                context.Y[j] = vY.Data[j - 1];
                context.S[j] = 1.0;
            }
            return leftOut;
        }

        /// <summary>
        /// For a chosen x: the y of the fitted polynomial, with the confidence interval of its mean and the prediction interval for a new observation.
        /// </summary>
        public static StepOutput RptPolynomialRegressionInterpolation(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            double[,] xtxi = context.H;
            double[] bd = context.B;
            double rss = context.ResidualSS;
            int nx = context.N;
            int p = context.P;
            double[] newx = new double[p + 1];
            newx[1] = 1.0;
            double nwx = parameters["newx"].AsDouble;
            if (p > 1)
            {
                for (int n = 2; n <= p; n++)
                    newx[n] = Math.Pow(nwx, n - 1);
            }
            double newy = 0;
            for (int n = 1; n <= p; n++)
                newy += newx[n] * bd[n];
            if (context.Local != null) newy = context.Local.Value(nwx, p);
            double gamma = parameters["gamma"].AsDouble;
            MathDbl.civ(nx - p, out double cit, gamma, out double P0);
            ParameterBag outputParameters = new();
            IList<ParameterBag> tableList = new List<ParameterBag>();
            outputParameters.AddOutput("*table", tableList);
            for (int n = 1; n <= p; n++)
            {
                ParameterBag tableParameters = new();
                tableList.Add(tableParameters);
                tableParameters.AddOutput("lab", n == 1 ? "Intercept" : context.Titles[n]);
                tableParameters.AddOutput("res", newx[n]);
            }
            outputParameters.AddOutput("y_lab", context.Titles[0]);
            outputParameters.AddOutput("y_res", newy);
            double rdf = nx - 1 - (p - 1);
            double rms = rss / rdf;
            Regress1.x_ciyp(context.VarianceAt(newx), rms, cit, out double cl, out double pl);
            outputParameters.AddOutput("pc", 100 * (1.0 - P0));
            outputParameters.AddOutput("from_conf", newy - cl);
            outputParameters.AddOutput("to_conf", newy + cl);
            outputParameters.AddOutput("from_pred", newy - pl);
            outputParameters.AddOutput("to_pred", newy + pl);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Three plots of the fitted polynomial: alone, with the confidence interval of the fit, and with the prediction interval.
        /// </summary>
        public static StepOutput RptPolynomialRegressionPlot(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            ParameterBag outputParameters = new();
            IList<ParameterBag> chartList = new List<ParameterBag>();
            outputParameters.AddOutput("*chart", chartList);
            for (int mode = 0; mode <= 2; mode++)
            {
                ParameterBag chartParameters = new();
                chartList.Add(chartParameters);
                chartParameters.AddOutput("chart", PlotPoly(parameters, mode, context.H, context.B, context.ResidualSS, context.N, context.P, context.Local));
            }
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// One plot of the fitted polynomial: mode 0 the curve alone, 1 with the confidence interval of the fit, 2 with the prediction interval.
        /// </summary>
        private static IRenderable PlotPoly(ParameterBag parameters, int mode, double[,] xtxi, double[] bd, double rss, int nx, int P, LocalPolynomial local)
        {
            DataFrame fY = parameters["y"].AsDataFrame;
            DoubleVariable vY = (DoubleVariable)fY.Variables[0];
            DataFrame fX = parameters["x"].AsDataFrame;
            DoubleVariable vX = (DoubleVariable)fX.Variables[0];
            double gamma = parameters["gamma"].AsDouble;
            MathDbl.civ(nx - P, out double _, gamma, out double p0);
            string title = string.Empty;
            // Select the title
            switch (mode)
            {
                case 0:
                    title = string.Empty;
                    break;
                case 1:
                    title = Formatting.XRound((1.0 - p0) * 100, 1) + "% CI for the regression estimate";
                    break;
                case 2:
                    title = Formatting.XRound((1.0 - p0) * 100, 1) + "% Prediction Interval";
                    break;
            }

            return ChartRendererFactory.PrepForLater(ChartType.PolynomialRegression, new PolynomialRegressionOptions(title, mode, local?.H ?? xtxi, local?.B ?? bd, rss, nx, P, gamma, vX.Title, vY.Title) { Origin = local?.Origin ?? 0, Unit = local?.Unit ?? 1 }, new DoubleSeries(vX.Data, vX.Title), new DoubleSeries(vY.Data, vY.Title));
        }

        /// <summary>
        /// The area under the fitted polynomial, between the first x and the last, and the area under the data themselves by the trapezoidal rule.
        /// </summary>
        public static StepOutput RptAreaUnderCurve(IFormatting host, ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            double[] bd = context.B;
            int nx = context.N;
            int p = context.P;
            DataFrame fY = parameters["y"].AsDataFrame;
            DoubleVariable vY = (DoubleVariable)fY.Variables[0];
            DataFrame fX = parameters["x"].AsDataFrame;
            DoubleVariable vX = (DoubleVariable)fX.Variables[0];

            ParameterBag outputParameters = new();
            double auc = 0;
            double left = vX.Data[0], right = vX.Data[vX.Length - 1];
            if (context.Local != null)
            {
                left = context.Local.Coordinate(left);
                right = context.Local.Coordinate(right);
                bd = context.Local.B;
            }
            outputParameters.AddOutput("poly_auc",
                (vX.Data[0] == vX.Data[vX.Length - 1] || x_qromb(left, right, ref auc, bd, p))
                    ? host.RoundU(auc * (context.Local?.Unit ?? 1))
                    : Formatting.ERRR);
            double aucg = x_giabaldi(nx, vY.Data, vX.Data);
            outputParameters.AddOutput("trap_auc", aucg);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The integral of a polynomial from a to b, by Romberg's method.
        /// </summary>
        /// <remarks>
        /// The trapezoidal rule is refined a stage at a time, each stage with twice the panels of the one before (trapzd).  From the fifth stage on, the
        /// results of the last five stages are taken as points on a curve of the result against the square of the width of a panel, and the curve is
        /// read at a width of zero (polint).  h holds the squares of the widths, as multiples of the first: each is a quarter of the one before.  The
        /// integral has converged when the last correction made by polint is within 100 rounding units of the result.  Five stages are enough for a
        /// polynomial of degree 7 or less.  False is returned if 16 stages have not been enough, or polint has failed.
        /// </remarks>
        private static bool x_qromb(double a, double b, ref double ss, double[] bd, int p)
        {
            double ds = 0;
            const double eps = 100.0 * Constant.EPSNEG;
            const int jmax = 16;
            const int jmaxp = jmax + 1;
            const int k = 5;
            const int km = k - 1;
            double[] h = new double[jmaxp + 1];
            double[] s = new double[jmaxp + 1];
            h[1] = 1.0;
            int j;
            for (j = 1; j <= jmax; j++)
            {
                s[j] = Regress1.trapzd(a, b, s[j], j, bd, p);
                if (j >= k)
                {
                    int ifault = 0;
                    Regress1.polint(h, s, j - km, k, 0.0, out ss, ref ds, ref ifault);
                    if (ifault != 0)
                        return false;
                    if (Math.Abs(ds) <= eps * Math.Abs(ss))
                        return true;
                }
                s[j + 1] = s[j];
                h[j + 1] = 0.25 * h[j];
            }
            return j < jmax;
        }

        /// <summary>
        /// The area under the data by the trapezoidal rule: for each pair of neighbouring records, the mean of their y times the distance between their x.
        /// </summary>
        private static double x_giabaldi(int nx, double[] y, double[] x)
        {
            double ss = 0.0;
            for (int i = 1; i < nx; i++)
                ss += (y[i] + y[i - 1]) / 2.0 * Math.Abs(x[i] - x[i - 1]);
            return ss;
        }

        /// <summary>
        /// Four columns for the worksheet: for each record the fitted y, its standard error, and the half widths of the confidence interval and of the
        /// prediction interval.
        /// </summary>
        public static StepOutput RptPolynomialRegressionConfidence(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            int nx = context.N;
            int p = context.P;
            double[] yfit = context.FV;
            double[,] x = context.X;
            double rss = context.ResidualSS;
            double rdf = Convert.ToDouble(nx - 1 - (p - 1));
            double rms = rss / rdf;
            double GAMMA = parameters["gamma"].AsDouble;
            MathDbl.civ(nx - p, out double cit, GAMMA, out double P0);
            DoubleVariable vYFit = context.Column("Fitted Y");
            DoubleVariable vsey = context.Column("SE of Y fit");
            DoubleVariable vcl = context.Column(Formatting.XRound(100.0 * (1.0 - P0), 1) + "% Conf Limit");
            DoubleVariable vpl = context.Column(Formatting.XRound(100.0 * (1.0 - P0), 1) + "% Pred Limit");
            for (int k = 1; k <= nx; k++)
            {
                double[] at = new double[p + 1];
                for (int i = 1; i <= p; i++)
                    at[i] = x[k, i];
                double xcx = context.VarianceAt(at);
                double sey = Math.Sqrt(rms * xcx);
                double cl = cit * sey;
                double s = Math.Sqrt(rms * (1.0 + xcx));
                double pl = cit * s;
                vYFit.SetData(context.RowOf[k], yfit[k]);
                vsey.SetData(context.RowOf[k], sey);
                vcl.SetData(context.RowOf[k], cl);
                vpl.SetData(context.RowOf[k], pl);
            }
            DataFrame outputFrame = new();
            outputFrame.Variables.Add(vYFit);
            outputFrame.Variables.Add(vsey);
            outputFrame.Variables.Add(vcl);
            outputFrame.Variables.Add(vpl);
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("results", outputFrame);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The x at which the fitted polynomial takes a chosen y.
        /// </summary>
        /// <remarks>
        /// y has to lie within the range of the fitted values.  Where the curve takes the value more than once, the least x is given.
        /// </remarks>
        public static StepOutput RptPolynomialRegressionBackInterpolation(IFormatting host, ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            double[] bd = context.B;
            int nx = context.N;
            int p = context.P;
            double[] yfit = context.FV;
            DataFrame fX = parameters["x"].AsDataFrame;
            DoubleVariable vX = (DoubleVariable)fX.Variables[0];
            double y = parameters["newy"].AsDouble;
            double yMax = yfit[1];
            double yMin = yfit[1];
            double xMax = vX.Data[0];
            double xMin = xMax;
            for (int j = 1; j <= nx; j++)
            {
                if (yfit[j] > yMax)
                    yMax = yfit[j];
                if (yfit[j] < yMin)
                    yMin = yfit[j];
                double x = vX.Data[j - 1];
                if (x > xMax)
                    xMax = x;
                if (x < xMin)
                    xMin = x;
            }
            // The ends of the curve are calculated numbers: a Y that is at one of them but for rounding is on the curve. A level curve has no X
            // that belongs to a Y (it used to give one near the least X)
            double slack = 1e-9 * (yMax - yMin) + 1e-13 * Math.Max(Math.Abs(yMax), Math.Abs(yMin));
            if (yMax - yMin <= 2 * slack)
                throw new TemplateOperationCancelledException("X cannot be found from Y: the fitted curve has the same Y throughout.", "Polynomial Regression");
            if (y > yMax + slack || y < yMin - slack)
                throw new TemplateOperationCancelledException("Y must lie within the fitted curve (" + host.RoundU(yMin) + " to " + host.RoundU(yMax) + ")", "Polynomial Interpolation");

            // The least X on the curve that has this Y. (A search in steps could stop short of a Y that the curve only touches, and find none.)
            if (context.Local != null)
            {
                xMin = context.Local.Coordinate(xMin);
                xMax = context.Local.Coordinate(xMax);
                bd = context.Local.B;
            }
            double gotx = Regress1.PolynomialAt(bd, p, y, xMin, xMax);
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("y", Regress1.polyfunc(gotx, bd, p));
            outputParameters.AddOutput("x", context.Local == null ? gotx : context.Local.Origin + context.Local.Unit * gotx);
            return new StepOutput(outputParameters);
        }

        /// <summary>Rows of a logistic regression are equal if they have the same value of every predictor and the same prior weight.</summary>
        private sealed class SameCovariatePattern(double[,] predictors, double[] weight) : IEqualityComparer<int>
        {
            public bool Equals(int a, int b)
            {
                if (weight[a] != weight[b])
                    return false;
                for (int k = 0; k < predictors.GetLength(0); k++)
                    if (predictors[k, a] != predictors[k, b])
                        return false;
                return true;
            }

            public int GetHashCode(int row)
            {
                HashCode code = new();
                code.Add(weight[row]);
                for (int k = 0; k < predictors.GetLength(0); k++)
                    code.Add(predictors[k, row]);
                return code.ToHashCode();
            }
        }

        /// <summary>
        /// The words of the warning that names the coefficients that may be infinite, or null if there is none.
        /// </summary>
        /// <param name="unbounded">For each coefficient, from 1, whether it may be infinite.</param>
        /// <param name="names">The predictor of each coefficient, or null for the intercept.</param>
        /// <param name="estimated">For each coefficient whether it was estimated, and not left out of the model.</param>
        /// <param name="when">When it happens, such as "when a group has no events".</param>
        /// <param name="confirmTest">Whether the likelihood ratio test can be reported.</param>
        internal static string InfiniteCoefficientWarning(bool[] unbounded, IList<string> names, Func<int, bool> estimated, string when, bool confirmTest = true)
        {
            int[] coefficients = Enumerable.Range(1, unbounded.Length - 1).ToArray();
            string[] predictors = coefficients.Where(i => unbounded[i] && names[i] != null).Select(i => names[i]).ToArray();
            bool intercept = coefficients.Any(i => unbounded[i] && names[i] == null);
            if (predictors.Length == 0 && !intercept)
                return null;
            string which = (intercept ? "the intercept" : string.Empty) + (intercept && predictors.Length > 0 ? " and " : string.Empty)
                + (predictors.Length == 0 ? string.Empty : (predictors.Length == 1 ? "the coefficient of " : "the coefficients of ") + string.Join(", ", predictors));
            bool one = predictors.Length + (intercept ? 1 : 0) == 1;
            return which + " may be infinite, as happens " + when + ". "
                + (one ? "Its estimate, standard error, confidence interval and P value" : "Their estimates, standard errors, confidence intervals and P values")
                + " should not be relied upon"
                + (!confirmTest ? "." : coefficients.Any(i => !unbounded[i] && estimated(i))
                    ? "; the other coefficients and the likelihood ratio test stand." : "; the likelihood ratio test stands.");
        }

        private static string AddInfiniteCoefficientWarning(IList<ParameterBag> warnings, bool[] unbounded, string[] labels, double[] se, bool intercept, string when, bool confirmTest = true)
        {
            string[] names = Enumerable.Range(0, unbounded.Length).Select(i => i == 0 || intercept && i == 1 ? null : labels[i - (intercept ? 1 : 0)]).ToArray();
            string warning = InfiniteCoefficientWarning(unbounded, names, i => se[i] > 0, when, confirmTest);
            if (warning != null)
                warnings.Add(new ParameterBag("warn", new FilledStringParameter(FilledParameterDirection.Output, Formatting.WRNCOLON + warning)));
            return warning;
        }

        /// <summary>
        /// Says how many of the observations have a fitted value that cannot be told from the boundary, as an extreme value of a predictor can give.
        /// </summary>
        /// <param name="weight">The prior weights, or null.</param>
        /// <param name="total">The total of each record of a logistic regression, or null for a Poisson regression.</param>
        private static void AddBoundaryNote(IList<ParameterBag> warnings, double[] weight, int records, double[] fit, double[] total, string what)
        {
            const double limit = 1E-15;
            double at = 0, all = 0;
            for (int i = 1; i <= records; i++)
            {
                if (weight != null && !(weight[i] > 0.0))
                    continue;
                double count = total == null ? 1.0 : total[i];
                all += count;
                if (fit[i] < limit * count || total != null && count - fit[i] < limit * count)
                    at += count;
            }
            if (at > 0)
                warnings.Add(new ParameterBag("warn", new FilledStringParameter(FilledParameterDirection.Output,
                    at.ToString("0.##", CultureInfo.CurrentCulture) + " of the " + all.ToString("0.##", CultureInfo.CurrentCulture) + " observations " + (at == 1 ? "has " : "have ") + what + ", to rounding error.")));
        }

        private static void AddGlmAliasWarning(IList<ParameterBag> warnings, string[] labels, double[] se, int p, bool intercept)
        {
            int first = intercept ? 2 : 1;
            string[] aliases = Enumerable.Range(first, p - first + 1).Where(i => se[i] == 0)
                .Select(i => labels[i - (intercept ? 1 : 0)]).ToArray();
            string message = aliases.Length > 0
                ? string.Join(", ", aliases) + " dropped from the model because the predictors do not vary or are determined by other variables."
                : "The fitted model is not of full rank. Check for closely correlated predictors.";
            warnings.Add(new ParameterBag("warn", new FilledStringParameter(FilledParameterDirection.Output, Formatting.WRNCOLON + message)));
        }

        /// <summary>
        /// Whether a leverage is 1, as far as the arithmetic can tell.  The fit goes through that observation whatever its value is, for example when it alone
        /// has a category.  It has no standardised residual, nor any figure that comes from the fit without it: 1 - h is rounding error, not to be divided by.
        /// </summary>
        /// <param name="terms">The sum of the sizes of the terms that the leverage was added up from.  Its rounding error grows with them.</param>
        private static bool IsFittedExactly(double leverage, double terms = 1.0) => 1.0 - leverage < Math.Max(1e-12, 1e-14 * terms);

        /// <summary>
        /// The fall in deviance from a model to one that holds more: 0 if they fit as well as each other but for rounding, which had left a P of 1 or
        /// none by chance.
        /// </summary>
        private static double Fall(double from, double to) => Rounding.OrZero(from - to, 1e-10 * (1.0 + Math.Abs(from)));

        /// <summary>The mark of a figure beyond its critical value.  A figure that is missing has none.</summary>
        private static string Mark(double figure, double critical) => figure != Constant.MISSING && Math.Abs(figure) > critical ? Formatting.ASTERISK : string.Empty;

        /// <summary>
        /// Whether a logistic regression was given prior weights.
        /// </summary>
        private static bool HasPriorWeights(ParameterBag parameters) =>
            parameters["weights"].AsBoolean && parameters.ContainsKey("weight") && parameters["weight"] != null;

        /// <summary>The number of rows of the data of a logistic regression, without the blank rows below the last of them.</summary>
        private static int LogisticRows(ParameterBag parameters) => parameters.RowsWithData("total", "response", "weight", "predictors");

        /// <summary>
        /// The report of a logistic regression.
        /// </summary>
        /// <remarks>
        /// The data are read grouped (a total and a number responding for each record) or individual (a response of 0 or 1, with a total of 1).  Records
        /// with the same values of every predictor, and the same prior weight, are added together: the fit is of covariate patterns.  Records with a
        /// missing value are left out, with a warning.  A response of nothing, or of the whole total, is moved in by the rounding unit, so that the
        /// fit can take its logarithm.
        /// The model with a constant only is fitted first, for the deviance and the log likelihood against which the model is judged, and then the
        /// model itself (X_Logistic_Regression in Regress1.cs).  Reported: the deviance, with its P from chi-square on its degrees of freedom; the fall
        /// in deviance from the model with a constant only, likewise; and each coefficient as an odds ratio, exp(b), with a confidence interval
        /// exp(b -/+ z se) and the two-sided P of b / se.  What the later reports need is kept in the context.
        /// </remarks>
        public static StepOutput RptLogisticRegression(IFormatting host, ParameterBag parameters)
        {
            int rows = LogisticRows(parameters);
            double[] tt; double[] tr; double[] tw;

            bool grouped = "grouped".Equals(parameters["grouping"].AsString);
            bool shouldCalculateIntercept = parameters["intercept"].AsBoolean;
            //  The weight frame's prompt offers "skip for none", so the option ticked and the selection skipped means no weights
            bool hasWeights = HasPriorWeights(parameters);

            DoubleVariable responseVariable;
            if (grouped)
            {
                DataFrame totalFrame = parameters["total"].AsDataFrame;
                DoubleVariable totalVariable = (DoubleVariable)totalFrame.Variables[0];
                // Store the total Data
                tt = new double[rows + 1];
                tr = new double[rows + 1];
                tw = new double[rows + 1];
                for (int c = 1; c <= rows; c++)
                    tt[c] = totalVariable.Data[c - 1];
                DataFrame responseFrame = parameters["response"].AsDataFrame;
                responseVariable = (DoubleVariable)responseFrame.Variables[0];
                // Store the response data
                for (int c = 1; c <= rows; c++)
                    tr[c] = responseVariable.Data[c - 1];
            }
            else
            {
                DataFrame responseFrame = parameters["response"].AsDataFrame;
                responseVariable = (DoubleVariable)responseFrame.Variables[0];
                tt = new double[rows + 1];
                tr = new double[rows + 1];
                tw = new double[rows + 1];
                // Store the response data
                for (int c = 1; c <= rows; c++)
                {
                    tr[c] = responseVariable.Data[c - 1];
                    if (tr[c] > 1.0 && tr[c] != Constant.MISSING)
                        throw new TemplateOperationCancelledException("Response data must be either 0 (not responded) or 1 (responded), if you want to use grouped response data then please select this option at the start", "Logistic Regression");
                }
                // set denominator/total as 1
                for (int c = 1; c <= rows; c++)
                    tt[c] = 1.0;
            }
            if (hasWeights)
            {
                DataFrame weightsFrame = parameters["weight"].AsDataFrame;   //  the frame; "weights" is the option that asks for it
                DoubleVariable weightsVariable = (DoubleVariable)weightsFrame.Variables[0];
                // Store the weight Data
                for (int c = 1; c <= rows; c++)
                    tw[c] = weightsVariable.Data[c - 1];
            }
            else
            {
                for (int c = 1; c <= rows; c++)
                    tw[c] = 1.0;
            }
            DataFrame predictorsFrame = parameters["predictors"].AsDataFrame;
            // Store the predictors
            int prd = predictorsFrame.VariableCount;
            double[,] pt = new double[prd, rows + 1];
            for (int c = 0; c < prd; c++)
            {
                DoubleVariable v = (DoubleVariable)predictorsFrame.Variables[c];
                double[] data = v.Data;
                int r;
                for (r = 1; r <= rows; r++)
                    pt[c, r] = data[r - 1];
            }
            // stack entries with duplicate covariate patterns
            // Do not let a missing total or response consume a valid duplicate pattern
            // before the complete-case omission below.
            //  Rows are merged only when their prior weights are equal (the merged row keeps that weight); a row whose weight is blank is left alone and dropped below with the missing-data message
            bool[] merged = new bool[rows + 1];
            int usableRows = 0;
            for (int row = 1; row <= rows; row++)
            {
                if (tt[row] == Constant.MISSING || tt[row] == 0 || tr[row] == Constant.MISSING ||
                    tw[row] == Constant.MISSING || tw[row] == 0)
                    continue;
                bool complete = true;
                for (int predictor = 0; predictor < prd; predictor++)
                    if (pt[predictor, row] == Constant.MISSING) { complete = false; break; }
                if (complete) usableRows++;
            }
            if (usableRows > 0 && usableRows < prd + (shouldCalculateIntercept ? 1 : 0) &&
                usableRows < PredictorDesignRank(predictorsFrame, shouldCalculateIntercept))
                throw new TemplateOperationCancelledException("There are fewer usable observations than the rank of the predictor design.", "Logistic Regression");
            int cutrows = 0;
            Dictionary<int, int> firstWithPattern = new(new SameCovariatePattern(pt, tw));
            for (int i = 1; i <= rows; i++)
            {
                if (tt[i] == Constant.MISSING || tr[i] == Constant.MISSING || tw[i] == Constant.MISSING)
                    continue;
                // nor a row that lacks a predictor: MISSING equals itself, so rows lacking the same value were stacked, and the
                // missing-data warning then counted them as one
                bool missingPredictor = false;
                for (int k = 0; k < prd; k++)
                    if (pt[k, i] == Constant.MISSING)
                        missingPredictor = true;
                if (missingPredictor)
                    continue;
                if (firstWithPattern.TryGetValue(i, out int first))
                {
                    tt[first] += tt[i];
                    tr[first] += tr[i];
                    merged[i] = true;
                    cutrows += 1;
                }
                else
                    firstWithPattern.Add(i, i);
            }
            //  At this point we have merged rows where there are duplicate covariate patterns, and the rows merged away are flagged.  There are rows - cutrows valid rows in the arrays, but they could be anywhere!
            int newrows = rows - cutrows;
            //  Copy down the remaining observations
            //  0 = tt = total observations
            //  1 = tr = responses
            //  2 = tw = weights
            //  3+ = pt = predictors
            int targetRow = 1;
            int[] rowOf = new int[rows + 1];   //  the row of the data, from 0, of each that is left: the first with its covariate pattern
            for (int sourceRow = 1; sourceRow <= rows; sourceRow++)
            {
                if (!merged[sourceRow])
                {
                    rowOf[targetRow] = sourceRow - 1;
                    //  This row is valid; if necessary, copy it down to our current target row
                    if (sourceRow != targetRow)
                    {
                        tt[targetRow] = tt[sourceRow];
                        tr[targetRow] = tr[sourceRow];
                        tw[targetRow] = tw[sourceRow];
                        for (int pred = 0; pred < prd; pred++)
                            pt[pred, targetRow] = pt[pred, sourceRow];
                    }
                    targetRow += 1;
                }
            }
            Debug.Assert(targetRow == newrows + 1);
            //  At this point, tt, tr, tw and pt contain valid data from row 1 to row newrows inclusive

            bool useWeights = hasWeights; int rank = 0; int df = 0;   //  the weights had never reached the fit
            double devx; double llx;
            const int maxit = 200;
            int records = newrows;
            int[] rxi = new int[1 + 1];
            int predictors = predictorsFrame.VariableCount;
            int p = predictors;
            bool mean = shouldCalculateIntercept;
            if (mean)
                p++;

            string[] labels = new string[p + 1];
            labels[0] = responseVariable.Title.Trim();
            for (int j = 1; j <= predictors; j++)
                labels[j] = predictorsFrame.Variables[j - 1].Title.Trim();

            // Copy tt to t, tr yo y, tw to wt, pt to x.  Check for missing data; if any is present for a row, do not copy the row.
            int cnt = 0;
            bool anySuccess = false, anyFailure = false;
            double[] t = new double[records + 1];
            double[] y = new double[records + 1];
            double[] wt = new double[records + 1];
            double[,] x = new double[records + 1, p + 1];
            for (int j = 1; j <= records; j++)
            {
                bool ok = tt[j] != Constant.MISSING && tr[j] != Constant.MISSING;
                if (useWeights && tw[j] == Constant.MISSING)
                    ok = false;
                for (int k = 0; k < predictors; k++)
                {
                    if (pt[k, j] == Constant.MISSING)
                    {
                        ok = false;
                        break;
                    }
                }
                if (ok)
                {
                    cnt++;
                    rowOf[cnt] = rowOf[j];
                    t[cnt] = tt[j];
                    y[cnt] = tr[j];
                    // Count outcomes before moving boundary counts inwards for the iterative fit.
                    if (!useWeights || tw[j] > 0)
                    {
                        anySuccess |= tr[j] > 0;
                        anyFailure |= tr[j] < tt[j];
                    }
                    if (y[cnt] == 0.0)
                        y[cnt] = Constant.EPSNEG;
                    if (y[cnt] == t[cnt])
                        y[cnt] = y[cnt] - Constant.EPSNEG;
                    if (useWeights)
                        wt[cnt] = tw[j];
                    else
                        wt[cnt] = 1.0;
                    for (int k = 1; k <= predictors; k++)
                        x[cnt, k] = pt[k - 1, j];
                }
            }
            ParameterBag outputParameters = new();
            IList<ParameterBag> warnList = new List<ParameterBag>();
            outputParameters.AddOutput("*warn", warnList);
            if (records != cnt)
            {
                AddDropWarning(warnList, records - cnt);
                records = cnt;
            }
            int positiveWeightRecords = 0;
            for (int j = 1; j <= records; j++)
                if (!useWeights || wt[j] > 0.0)
                    positiveWeightRecords++;
            //  get intercept deviance - drop predictors
            double[,] x2 = new double[records + 1, 1 + 1];
            for (int j = 1; j <= records; j++)
            {
                x2[j, 0] = 1;
                x2[j, 1] = 1;
            }
            bool[] selectX = new bool[1 + 1];
            selectX[1] = true;
            double[] beta = new double[1 + 1];
            double[] seBeta = new double[records + 1];
            double[] covariance = new double[1 + 1];
            double[] fit = new double[records + 1];
            double[] residual = new double[records + 1];
            double[] leverage = new double[records + 1];
            double[] offset = new double[records + 1];
            string errMsg = string.Empty;
            Regress1.X_Logistic_Regression(false, false, useWeights, records, x2, 1, selectX, 1, y, t, wt, out double deviance, ref df, beta, ref rank, seBeta, covariance, Constant.CONVERGENCE, maxit, fit, residual, leverage, offset, out int fault, ref errMsg);
            int idfx = df;
            if (mean == false)
            {
                llx = Constant.MISSING;
                devx = Constant.MISSING;
            }
            else
            {
                llx = x_loglik_l(useWeights, records, wt, y, t, fit);
                devx = deviance;
            }

            //  calculate full model
            selectX = new bool[p + 1];
            for (int j = 1; j <= p; j++)
                selectX[j] = true;

            beta = new double[p + 1];
            seBeta = new double[p + 1];
            covariance = new double[(int)Math.Floor((double)p * (p + 1) / 2) + 1];
            fit = new double[records + 1];
            residual = new double[records + 1];
            leverage = new double[records + 1];
            offset = new double[records + 1];
            errMsg = string.Empty;
            Regress1.X_Logistic_Regression(mean, false, useWeights, records, x, predictors, selectX, p, y, t, wt, out deviance, ref df, beta, ref rank, seBeta, covariance, Constant.CONVERGENCE, maxit, fit, residual, leverage, offset, out fault, ref errMsg);
            if (fault != 0 && fault != 3)
                throw new TemplateOperationCancelledException(errMsg, "Logistic Regression");

            // With an intercept and only one outcome, either fit tends to the saturated likelihood.
            // A constrained model without an intercept need not fit the observations exactly.
            bool constantOutcome = anySuccess != anyFailure;
            if (mean && constantOutcome)
                deviance = devx = llx = 0.0;

            // Check apparent aliases with columns on comparable scales. Changing
            // units by powers of two cannot restore a genuinely redundant column.
            // This is a rank check only, never a replacement fit.
            bool ScalingRestoresRank()
            {
                if (rank >= p)
                    return false;
                var scaled = new double[records + 1, predictors + 1];
                int observations = 0;
                for (int i = 1; i <= records; i++)
                    if ((!useWeights || wt[i] > 0) && t[i] > 0)
                        observations++;
                for (int j = 1; j <= predictors; j++)
                {
                    double largest = 0;
                    for (int i = 1; i <= records; i++)
                        if ((!useWeights || wt[i] > 0) && t[i] > 0)
                            largest = Math.Max(largest, Math.Abs(x[i, j]));
                    if (largest == 0)
                        continue;
                    int shift = -Math.ILogB(largest);
                    for (int i = 1; i <= records; i++)
                        scaled[i, j] = Math.ScaleB(x[i, j], shift);
                }
                return Regress1.EstimableGlmCoefficients(mean, useWeights, records, scaled, predictors, selectX, p,
                    wt, t, observations, out _).Length > rank;
            }

            // A deliberately dropped column has zero SE. An overflow or
            // underflow of the covariance must not masquerade as a dropped
            // column or yield a Wald P value of 1.
            bool invalidVariance = covariance.Any(value => !double.IsFinite(value));
            for (int i = 1; i <= p; i++)
                invalidVariance |= !double.IsFinite(beta[i]) || !double.IsFinite(seBeta[i]) ||
                    (seBeta[i] == 0 && beta[i] != 0) || double.IsSubnormal(covariance[i * (i + 1) / 2]);
            bool[] unbounded = invalidVariance ? new bool[p + 1] :
                Regress1.UnboundedGlmCoefficients(mean, useWeights, records, x, predictors, selectX, p, y, t, wt, fit, covariance);
            // A saturated fit can return fault 3 without a diagnostic. A rank
            // change or iteration limit has a diagnostic even if the final rank is full.
            bool failed = fault == 3 && errMsg.Length > 0;
            bool unstable = failed || invalidVariance || rank != seBeta.Skip(1).Count(error => error != 0) || ScalingRestoresRank();
            string warning = AddInfiniteCoefficientWarning(warnList, unbounded, labels, seBeta, mean,
                "when a predictor separates those with the outcome from those without it: for example, nobody in a group has the outcome",
                !unstable && mean && idfx > df);
            if (unstable)
            {
                string diagnostic = failed
                    ? errMsg.TrimEnd('.') + ". Do not rely on these results."
                    : rank < p
                        ? "The fitted model is not of full rank. Do not rely on these results. Centre or rescale the predictors and check for closely correlated variables."
                        : "The coefficient uncertainties cannot be calculated reliably at this scale. Rescale the predictors before using this model.";
                warnList.Add(new ParameterBag().AddOutput("warn", Formatting.WRNCOLON + diagnostic));
                warning = warning == null ? diagnostic : diagnostic + " " + warning;
                Array.Fill(unbounded, true, 1, p);
            }
            else
            {
                if (warning == null)
                    AddBoundaryNote(warnList, useWeights ? wt : null, records, fit, t, "a fitted probability of 0 or 1");
                if (rank != p)
                    AddGlmAliasWarning(warnList, labels, seBeta, p, mean);
            }
            if (df <= 0)
                warnList.Add(new ParameterBag("warn", new FilledStringParameter(FilledParameterDirection.Output, Formatting.WRNCOLON + "saturated model (all degrees of freedom used, can't assess goodness of fit)")));
            outputParameters.AddOutput("dev", deviance);
            outputParameters.AddOutput("df", df);
            double prob = !unstable && df > 0 ? PDF.chivalp(deviance, df) : Constant.MISSING;
            outputParameters.AddOutput("p", prob);
            outputParameters.AddOutput("w", !unstable && df > 0 && prob < 0.05 ? Formatting.ASTERISK : string.Empty);
            double x2Dev = Fall(devx, deviance);
            if (x2Dev < 0.0)
                x2Dev = Constant.MISSING;

            outputParameters.AddOutput("x2", x2Dev);
            outputParameters.AddOutput("df_lr", idfx - df);
            outputParameters.AddOutput("p_lr",
                !unstable && idfx > 0
                    ? PDF.chivalp(x2Dev, idfx - df)
                    : Constant.MISSING);

            // IEB Dec 14 change from reporting coefficients to reporting odds ratios
            double gamma = parameters["gamma"].AsDouble;
            MathDbl.civ(0, out double cit, gamma, out double p0);
            outputParameters.AddOutput("pc", 100 * (1.0 - p0));
            int iq = 0;
            if (mean)
                iq = 1;
            IList<ParameterBag> varList = new List<ParameterBag>();
            outputParameters.AddOutput("*var", varList);
            for (int i = 1; i <= p; i++)
            {
                prob = seBeta[i] == 0
                    ? Constant.MISSING
                    : 2.0 * (1.0 - PDF.alnorm(Math.Abs(beta[i] / seBeta[i])));
                ParameterBag varParameters = new();
                varList.Add(varParameters);
                string q = i == 1 && mean ? "(intercept)" : labels[i - iq];
                varParameters.AddOutput("par", q);
                if (i > 1 || !mean)
                {
                    bool unavailable = unbounded[i] || seBeta[i] == 0;
                    double odr = unavailable ? Constant.MISSING : Formatting.SafeExp(beta[i]);
                    double lci = unavailable ? Constant.MISSING : Formatting.SafeExp(beta[i] - seBeta[i] * cit);
                    double uci = unavailable ? Constant.MISSING : Formatting.SafeExp(beta[i] + seBeta[i] * cit);
                    varParameters.AddOutput("or", odr);
                    varParameters.AddOutput("*ci",
                        new List<ParameterBag>()
                        {
                            new ParameterBag()
                                .AddOutput("lci", lci)
                                .AddOutput("uci", uci)
                        });
                }
                else
                {
                    varParameters.AddOutput("or", "n/a");
                }
                if (unbounded[i])
                {
                    varParameters.AddOutput("z", Constant.MISSING);
                    varParameters.AddOutput("p_var", Constant.MISSING);
                }
                else if (seBeta[i] == 0.0)
                {
                    double z = Constant.MISSING;
                    varParameters.AddOutput("z", z);
                    varParameters.AddOutput("p_var", "* error: drop this variable *");
                }
                else
                {
                    double z = beta[i] / seBeta[i];
                    varParameters.AddOutput("z", z);
                    varParameters.AddOutput("p_var", prob);
                }
            }

            /*
            IList<ParameterBag> varList = new List<ParameterBag>();
            outputParameters.AddOutput("*var", varList);
            for (int i = 1; i <= p; i++)
            {
                if (se_beta[i] == 0)
                    prob = Constant.MISSING;
                else
                    prob = 2.0 * (1.0 - PDF.alnorm(Math.Abs(beta[i] / se_beta[i])));
                ParameterBag varParameters = new ParameterBag();
                varList.Add(varParameters);
                if (mean)
                {
                    varParameters.AddOutput("lab", i == 1 ? "Intercept" : label[i - 1]);
                    varParameters.AddOutput("idx", (i - 1).ToString());
                }
                else
                {
                    varParameters.AddOutput("lab", label[i]);
                    varParameters.AddOutput("idx", i.ToString());
                }
                varParameters.AddOutput("res", host.RoundU(beta[i]));
                double z;
                if (se_beta[i] == 0.0)
                {
                    z = Constant.MISSING;
                    varParameters.AddOutput("z", host.RoundU(z));
                    varParameters.AddOutput("p_var", "* error: drop this variable *");
                }
                else
                {
                    z = beta[i] / se_beta[i];
                    varParameters.AddOutput("z", host.RoundU(z));
                    varParameters.AddOutput("p_var", host.pval(prob));
                }
            }
            */

            string tx = "logit ";
            if (labels[0].Length > 0)
                tx += labels[0];
            else
                tx += "Y";
            tx += " = ";
            int written = 0;
            for (int j = 1; j <= p; j++)
            {
                if (rank < p && seBeta[j] == 0) continue;
                if (written++ > 0 && beta[j] >= 0.0)
                    tx += "+";
                tx += host.RoundU(beta[j]);
                string Q = mean
                    ? (j > 1 ? labels[j - 1] : " ")
                    : labels[j];
                if (Q.Length == 0)
                    tx += " X" + j.ToString();
                else
                    tx += " " + Q + " ";
            }
            outputParameters.AddOutput("logit", warning != null ? "The fitted equation is unavailable. See the model warnings."
                : written == 0 ? tx + "0" : tx);
            MultipleLinearRegressionContext context = new() { LogisticWarning = warning, LogisticUnavailable = unbounded, LogisticUnstable = unstable };
            AddLogisticWarning(context, outputParameters, parent: true);
            outputParameters.AddInput("context", context.StripForOutput());
            context.Se = seBeta;
            context.B = beta;
            context.T = t;
            context.X = x;
            context.Y = y;
            context.FV = fit;
            context.R = residual;
            context.H1 = leverage;
            context.N = records;
            context.RowOf = rowOf;
            context.Rows = rows;
            context.DoC = mean;
            context.Labels = labels;
            context.P = p;
            context.Covariance = covariance;
            context.WT = wt;
            context.RXI = rxi;
            context.WEIGHT = useWeights;
            context.RANK = rank;
            context.DF = df;
            context.M = predictors;
            context.DEV = deviance;
            context.DEVX = devx;
            context.LLX = llx;
            context.DFX = idfx;
            context.PositiveWeightRecords = positiveWeightRecords;
            context.ConstantBinaryOutcome = constantOutcome;
            outputParameters["candidatePredictors"] = FilledParameterFactory.Input(x_prep_interlr(context));
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The log likelihood of a Poisson fit: the sum of w (y log(mu) - mu - log(y!)).
        /// </summary>
        private static double x_loglik_p(bool useWeights, int n, double[] wt, double[] y, double[] fvl)
        {
            double ll = 0;
            int i;

            for (i = 1; i <= n; i++)
            {
                double ww = useWeights ? wt[i] : 1.0;
                if (ww == 0.0 || (y[i] == 0.0 && fvl[i] == 0.0))
                    continue; // 0 * log(0) is NaN, not a likelihood contribution.
                ll += ww * y[i] * Math.Log(fvl[i]) - ww * fvl[i] - ww * PDF.alogam(y[i] + 1.0);
            }
            return ll;
        }

        /// <summary>
        /// The log likelihood of a binomial fit, without the binomial coefficients: the sum of w (y log(p) + (t - y) log(1 - p)), p being the fitted
        /// number over the total t.
        /// </summary>
        private static double x_loglik_l(bool useWeights, int n, double[] wt, double[] y, double[] t, double[] fvl)
        {
            double ll = 0;
            for (int i = 1; i <= n; i++)
            {
                double pp = fvl[i] / t[i];
                double ww = useWeights ? wt[i] : 1.0;
                if (pp != 0.0)
                    ll += ww * (y[i] * Math.Log(pp) + (t[i] - y[i]) * Math.Log(1.0 - pp));   //  each row's contribution weighted (the running total had been multiplied by the weight)
            }
            return ll;
        }

        /// <summary>
        /// Adds the warning that q records were dropped for missing data.
        /// </summary>
        private static void AddDropWarning(IList<ParameterBag> warnList, int q)
        {
            warnList.Add(new ParameterBag("warn", new FilledStringParameter(FilledParameterDirection.Output, q.ToString() + " observations dropped due to missing data. Make sure that observations with missing data are not a subgroup.")));
        }

        /// <summary>
        /// The fit and the measures of influence of each covariate pattern of a logistic regression, and the covariances of the coefficients.
        /// </summary>
        /// <remarks>
        /// With p the fitted probability, t the total, w the prior weight and h the leverage of a pattern:
        ///     Pearson residual                 r = (y - t p) sqrt(w) / sqrt(t p (1 - p))
        ///     standardised Pearson residual    rs = r / sqrt(1 - h)
        ///     delta beta                       r^2 h / (1 - h)          (cbar)
        ///     standardised delta beta          r^2 h / (1 - h)^2        (c), which is rs^2 h / (1 - h)
        ///     delta deviance                   the deviance residual squared, plus delta beta
        ///     delta chi-square                 delta beta / h, which is r^2 / (1 - h)
        /// For individual data each record is given the figures of the pattern that it belongs to, or missing values if it was left out of the
        /// regression.  The figures are also kept in a frame, for saving
        /// to the worksheet (GridLogisticRegressionFit).
        /// </remarks>
        public static StepOutput RptLogisticRegressionFit(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            RequireStableLogisticFit(context);

            double[] t = context.T;
            double[] y = context.Y;
            double[] fvl = context.FV;
            double[] dr = context.R;
            double[] hi = context.H1;
            // double[] var = context.V1; 
            int nx = context.N;
            bool DoC = context.DoC;
            string[] labels = context.Labels;
            int P = context.P;
            double[] covariance = context.Covariance;
            double[] wt = context.WT;
            bool weight = context.WEIGHT;
            double[,] x = context.X;

            double[] ry = new double[nx + 1];
            double[] fit = new double[nx + 1];
            double[] PP = new double[nx + 1];
            double[] ww = new double[nx + 1];
            double[] pxi = new double[nx + 1];
            double[] xis = new double[nx + 1];
            double[] cbar = new double[nx + 1];
            double[] c = new double[nx + 1];
            double[] d = new double[nx + 1];
            double[] dc = new double[nx + 1];
            for (int i = 1; i <= nx; i++)
            {
                // Deviance
                ry[i] = y[i] <= Constant.EPSNEG ? 0.0 : y[i];
                fit[i] = t[i] != 0.0 ? fvl[i] / t[i] : Constant.MISSING;

                // Pearson
                PP[i] = fvl[i] / t[i];
                ww[i] = weight
                    ? wt[i]
                    : 1.0;
                pxi[i] = PP[i] != 0.0
                    ? (y[i] - t[i] * PP[i]) * Math.Sqrt(ww[i]) / Math.Sqrt(t[i] * PP[i] * (1.0 - PP[i]))
                    : Constant.MISSING;
                xis[i] = !IsFittedExactly(hi[i]) && pxi[i] != Constant.MISSING
                    ? pxi[i] / Math.Sqrt(1.0 - hi[i])
                    : Constant.MISSING;

                // Delta beta et al.  IEB July 2009
                if (PP[i] * (1.0 - PP[i]) != 0.0 && !IsFittedExactly(hi[i]))
                {
                    double xi = (y[i] - t[i] * PP[i]) * Math.Sqrt(ww[i]) / Math.Sqrt(t[i] * PP[i] * (1.0 - PP[i]));
                    c[i] = Math.Pow(xi, 2.0) * hi[i] / Math.Pow(1.0 - hi[i], 2.0);
                    cbar[i] = Math.Pow(xi, 2.0) * hi[i] / (1.0 - hi[i]);
                    d[i] = Math.Pow(dr[i], 2.0) + cbar[i];
                    dc[i] = cbar[i] / hi[i];
                }
                else
                {
                    c[i] = Constant.MISSING;
                    cbar[i] = Constant.MISSING;
                    d[i] = Constant.MISSING;
                    dc[i] = Constant.MISSING;
                }
            }

            ParameterBag outputParameters = new();
            AddLogisticWarning(context, outputParameters);

            // Output is individual if the user selected individual rows in the original regression *and* chose to preserve them in this call
            bool isGrouped = !("individual".Equals(parameters["grouping"].AsString) && "individual".Equals(parameters["row_type"].AsString));

            // Make up all variables for a possible future output of a frame containing all or part of these.
            // DO NOT change this order without looking at MakeLogisticRegressionFitRow and GridLogisticRegressionFit, which assume these indices.
            // Grouped data have a row for each group; individual data that are shown in groups have a list of the groups
            bool inRows = isGrouped && "grouped".Equals(parameters["grouping"].AsString);
            int variableLength = isGrouped && !inRows ? nx : LogisticRows(parameters);
            DataFrame outputFrame = new();
            outputFrame.Variables.Add(new DoubleVariable(variableLength, "Trials"));
            outputFrame.Variables.Add(new DoubleVariable(variableLength, "Events"));
            outputFrame.Variables.Add(new DoubleVariable(variableLength, "Event Probability"));
            outputFrame.Variables.Add(new DoubleVariable(variableLength, "Deviance Residual"));
            outputFrame.Variables.Add(new DoubleVariable(variableLength, "Pearson Residual"));
            outputFrame.Variables.Add(new DoubleVariable(variableLength, "Leverage"));
            outputFrame.Variables.Add(new DoubleVariable(variableLength, "Std Pearson Residual"));
            outputFrame.Variables.Add(new DoubleVariable(variableLength, "Delta Beta"));
            outputFrame.Variables.Add(new DoubleVariable(variableLength, "Std Delta Beta"));
            outputFrame.Variables.Add(new DoubleVariable(variableLength, "Delta Deviance"));
            outputFrame.Variables.Add(new DoubleVariable(variableLength, "Delta Chi-Square"));
            outputParameters.AddOutput("fitsDump", outputFrame);
            foreach (IVariable variable in outputFrame.Variables)
                Array.Fill(((DoubleVariable)variable).Data, Constant.MISSING);

            if (isGrouped)
            {
                List<ParameterBag> groupedList = new();
                outputParameters.AddOutput("*grouped", groupedList);
                ParameterBag groupedParameters = new();
                groupedList.Add(groupedParameters);

                List<ParameterBag> predictorsList = new();
                groupedParameters.AddOutput("*predictors", predictorsList);
                for (int i = 1; i <= labels.Length - 2; i++)
                {
                    ParameterBag predictorsParameters = new();
                    predictorsList.Add(predictorsParameters);
                    predictorsParameters.AddOutput("lab", labels[i]);
                }
                List<ParameterBag> predictorValuesList = new();
                groupedParameters.AddOutput("*predictorValues", predictorValuesList);
                for (int i = 1; i <= nx; i++)
                {
                    ParameterBag bag = MakeLogisticRegressionFitRow(t, y, dr, hi, labels, x, ry, fit, pxi, xis, cbar, c, d, dc, i, true, outputFrame, inRows ? context.RowOf[i] : i - 1);
                    predictorValuesList.Add(bag);
                }
            }
            else
            {
                List<ParameterBag> individualList = new();
                outputParameters.AddOutput("*individual", individualList);
                ParameterBag individualParameters = new();
                individualList.Add(individualParameters);

                List<ParameterBag> predictorValuesList = new();
                individualParameters.AddOutput("*predictorValues", predictorValuesList);

                double[] responses = ((DoubleVariable)parameters["response"].AsDataFrame.Variables[0]).Data;
                double[] weights = HasPriorWeights(parameters) ? ((DoubleVariable)parameters["weight"].AsDataFrame.Variables[0]).Data : null;
                DataFrame predictorsFrame = parameters["predictors"].AsDataFrame;
                int vars = predictorsFrame.VariableCount;
                int rows = variableLength;
                // The first group of the fit with each pattern of predictors and, as records are grouped only with those of the same
                // prior weight, with each pattern and weight
                static string Pattern(IEnumerable<double> values) => string.Join(" ", values.Select(value => BitConverter.DoubleToInt64Bits(value + 0.0)));
                Dictionary<string, int> groupOf = new();
                for (int i = nx; i >= 1; i--)
                {
                    double[] values = Enumerable.Range(1, vars).Select(k => x[i, k]).ToArray();
                    groupOf[Pattern(values)] = i;
                    if (weights != null)
                        groupOf[Pattern(values.Append(wt[i]))] = i;
                }
                // Process each (known individual) predictor
                for (int predictorRow = 0; predictorRow < rows; predictorRow++)
                {
                    // Gather the predictor values for this row
                    double[] thisRow = new double[vars];
                    for (int v = 0; v < vars; v++)
                        thisRow[v] = ((DoubleVariable)predictorsFrame.Variables[v]).Data[predictorRow];
                    ParameterBag bag;
                    // A record with a missing predictor, response or weight was left out of the regression, so it has no group and no fit
                    if (Array.IndexOf(thisRow, Constant.MISSING) >= 0 || responses[predictorRow] == Constant.MISSING || weights?[predictorRow] == Constant.MISSING)
                    {
                        bag = MakeLogisticRegressionFitRow(null, null, null, null, null, null, null, null, null, null, null, null, null, null, 0, false, outputFrame, predictorRow);
                    }
                    else
                    {
                        // Find that predictor pattern in our grouped data and emit the matching values
                        if (!(weights != null && groupOf.TryGetValue(Pattern(thisRow.Append(weights[predictorRow])), out int i)) && !groupOf.TryGetValue(Pattern(thisRow), out i))
                            throw new Exception("Should never happen: Couldn't find an individual predictor pattern in the processed groups.");
                        bag = MakeLogisticRegressionFitRow(t, y, dr, hi, labels, x, ry, fit, pxi, xis, cbar, c, d, dc, i, false, outputFrame, predictorRow);
                    }
                    bag.AddOutput("resbool", responses[predictorRow]);
                    bag.AddOutput("resnum", predictorRow + 1);
                    predictorValuesList.Add(bag);
                }
            }

            // Covariance
            IList<ParameterBag> covarList = new List<ParameterBag>();
            outputParameters.AddOutput("*covar", covarList);
            for (int i = 1; i <= P; i++)
            {
                for (int j = i; j <= P; j++)
                {
                    ParameterBag covarParameters = new();
                    covarList.Add(covarParameters);
                    string x1 = qlbli(labels, i, DoC);
                    string x2 = qlbli(labels, j, DoC);
                    covarParameters.AddOutput("lab", x1 + " vs. " + x2);
                    covarParameters.AddOutput("cov", context.LogisticUnavailable[i] || context.LogisticUnavailable[j]
                        ? Constant.MISSING : covariance[(int)Math.Floor((double)j * (j - 1) / 2 + i)]);
                }
            }
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// One row of the table of fits and measures of influence, which is also put in row outputRow of the frame that is kept for the worksheet.
        /// Given nulls for the arrays, as it is for a record that was left out of the regression, the row holds missing values.
        /// </summary>
        private static ParameterBag MakeLogisticRegressionFitRow(double[] t, double[] y, double[] dr, double[] hi, string[] label, double[,] x, double[] ry, double[] fit, double[] pxi, double[] xis, double[] cbar, double[] c, double[] d, double[] dc, int arrayOffset, bool includePredictors, DataFrame outputFrame, int outputRow)
        {
            ParameterBag predictorValuesParameters = new();
            predictorValuesParameters.AddOutput("idx", arrayOffset);
            predictorValuesParameters.AddOutput("sub", t?[arrayOffset] ?? Constant.MISSING);
            predictorValuesParameters.AddOutput("res", ry?[arrayOffset] ?? Constant.MISSING);
            predictorValuesParameters.AddOutput("fit", fit?[arrayOffset] ?? Constant.MISSING);
            predictorValuesParameters.AddOutput("dev", dr?[arrayOffset] ?? Constant.MISSING);

            predictorValuesParameters.AddOutput("pres", pxi?[arrayOffset] ?? Constant.MISSING);
            predictorValuesParameters.AddOutput("lev", hi?[arrayOffset] ?? Constant.MISSING);
            predictorValuesParameters.AddOutput("spres", xis?[arrayOffset] ?? Constant.MISSING);

            predictorValuesParameters.AddOutput("deltac", cbar?[arrayOffset] ?? Constant.MISSING);
            predictorValuesParameters.AddOutput("deltabar", c?[arrayOffset] ?? Constant.MISSING);
            predictorValuesParameters.AddOutput("deltadev", d?[arrayOffset] ?? Constant.MISSING);
            predictorValuesParameters.AddOutput("deltachi", dc?[arrayOffset] ?? Constant.MISSING);

            ((DoubleVariable)outputFrame.Variables[0]).Data[outputRow] = t?[arrayOffset] ?? Constant.MISSING; // Trials
            ((DoubleVariable)outputFrame.Variables[1]).Data[outputRow] = y?[arrayOffset] ?? Constant.MISSING; // Events
            ((DoubleVariable)outputFrame.Variables[2]).Data[outputRow] = fit?[arrayOffset] ?? Constant.MISSING; // Event Probability
            ((DoubleVariable)outputFrame.Variables[3]).Data[outputRow] = dr?[arrayOffset] ?? Constant.MISSING; // Deviance Residual
            ((DoubleVariable)outputFrame.Variables[4]).Data[outputRow] = pxi?[arrayOffset] ?? Constant.MISSING; // Pearson Residual
            ((DoubleVariable)outputFrame.Variables[5]).Data[outputRow] = hi?[arrayOffset] ?? Constant.MISSING; // Leverage
            ((DoubleVariable)outputFrame.Variables[6]).Data[outputRow] = xis?[arrayOffset] ?? Constant.MISSING; // Std Pearson Residual
            ((DoubleVariable)outputFrame.Variables[7]).Data[outputRow] = cbar?[arrayOffset] ?? Constant.MISSING; // Delta Beta
            ((DoubleVariable)outputFrame.Variables[8]).Data[outputRow] = c?[arrayOffset] ?? Constant.MISSING; // Std Delta Beta
            ((DoubleVariable)outputFrame.Variables[9]).Data[outputRow] = d?[arrayOffset] ?? Constant.MISSING; // Delta Deviance
            ((DoubleVariable)outputFrame.Variables[10]).Data[outputRow] = dc?[arrayOffset] ?? Constant.MISSING; // Delta Chi-Square

            if (includePredictors)
            {
                List<ParameterBag> predictorsList2 = new();
                predictorValuesParameters.AddOutput("*pred", predictorsList2);
                for (int j = 1; j < label.Length - 1; j++)
                {
                    ParameterBag predictorsParameters = new();
                    predictorsList2.Add(predictorsParameters);
                    predictorsParameters.AddOutput("val", x[arrayOffset, j]);
                }
            }

            return predictorValuesParameters;
        }

        /// <summary>
        /// Saves to the worksheet those of the fits and measures of influence that were asked for, from the frame that RptLogisticRegressionFit kept.
        /// </summary>
        public static StepOutput GridLogisticRegressionFit(ParameterBag parameters)
        {
            string warning = GetMultipleLinearRegressionContext(parameters).LogisticWarning;
            if (warning != null)
                throw new TemplateOperationCancelledException(warning + " Fits and residuals were not saved.", "Logistic regression");
            bool doTrials = parameters["trials"].AsBoolean;
            bool doEvents = parameters["events"].AsBoolean;
            bool doEventProbability = parameters["eventProbability"].AsBoolean;
            bool doDevianceResidual = parameters["devianceResidual"].AsBoolean;
            bool doPearsonResidual = parameters["pearsonResidual"].AsBoolean;
            bool doLeverage = parameters["leverage"].AsBoolean;
            bool doStdPearsonResidual = parameters["stdPearsonResidual"].AsBoolean;
            bool doDeltaBeta = parameters["deltaBeta"].AsBoolean;
            bool doStdDeltaBeta = parameters["stdDeltaBeta"].AsBoolean;
            bool doDeltaDeviance = parameters["deltaDeviance"].AsBoolean;
            bool doDeltaChiSquare = parameters["deltaChiSquare"].AsBoolean;
            DataFrame fitsDump = parameters["fitsDump"].AsDataFrame;
            ParameterBag outputParameters = new();
            if (doTrials || doEvents || doEventProbability || doDevianceResidual || doPearsonResidual || doLeverage || doStdPearsonResidual || doDeltaBeta || doStdDeltaBeta || doDeltaDeviance || doDeltaChiSquare)
            {
                // Retrieve all the variables (it's fast!) then only include the ones we need
                DoubleVariable trialsVariable = fitsDump.Variables[0] as DoubleVariable;
                DoubleVariable eventsVariable = fitsDump.Variables[1] as DoubleVariable;
                DoubleVariable eventProbabilityVariable = fitsDump.Variables[2] as DoubleVariable;
                DoubleVariable devianceResidualVariable = fitsDump.Variables[3] as DoubleVariable;
                DoubleVariable pearsonResidualVariable = fitsDump.Variables[4] as DoubleVariable;
                DoubleVariable leverageVariable = fitsDump.Variables[5] as DoubleVariable;
                DoubleVariable stdPearsonResidualVariable = fitsDump.Variables[6] as DoubleVariable;
                DoubleVariable deltaBetaVariable = fitsDump.Variables[7] as DoubleVariable;
                DoubleVariable stdDeltaBetaVariable = fitsDump.Variables[8] as DoubleVariable;
                DoubleVariable deltaDevianceVariable = fitsDump.Variables[9] as DoubleVariable;
                DoubleVariable deltaChiSquareVariable = fitsDump.Variables[10] as DoubleVariable;

                DataFrame resultsFrame = new();
                if (doTrials)
                    resultsFrame.Variables.Add(trialsVariable);
                if (doEvents)
                    resultsFrame.Variables.Add(eventsVariable);
                if (doEventProbability)
                    resultsFrame.Variables.Add(eventProbabilityVariable);
                if (doDevianceResidual)
                    resultsFrame.Variables.Add(devianceResidualVariable);
                if (doPearsonResidual)
                    resultsFrame.Variables.Add(pearsonResidualVariable);
                if (doLeverage)
                    resultsFrame.Variables.Add(leverageVariable);
                if (doStdPearsonResidual)
                    resultsFrame.Variables.Add(stdPearsonResidualVariable);
                if (doDeltaBeta)
                    resultsFrame.Variables.Add(deltaBetaVariable);
                if (doStdDeltaBeta)
                    resultsFrame.Variables.Add(stdDeltaBetaVariable);
                if (doDeltaDeviance)
                    resultsFrame.Variables.Add(deltaDevianceVariable);
                if (doDeltaChiSquare)
                    resultsFrame.Variables.Add(deltaChiSquareVariable);
                outputParameters.AddOutput("results", resultsFrame);
            }
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The label of parameter i: Intercept for the constant, the title of its predictor, or b and its number if the predictor has no title.
        /// </summary>
        private static string qlbli(string[] label, int i, bool DoC)
        {
            string x = DoC
                ? i == 1
                    ? "Intercept"
                    : label[i - 1]
                : label[i];
            if (x.Length == 0)
                x = "b" + i.ToString();
            return x;
        }


        /// <summary>
        /// The diagnostic plots of a logistic regression: delta beta, standardised delta beta, delta deviance and delta chi-square, each against the
        /// event probability and against the leverage.  The measures are those of RptLogisticRegressionFit.
        /// </summary>
        public static StepOutput PlotLogisticRegressionDiagnostics(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            RequireStableLogisticFit(context);
            double[] t = context.T;
            double[] y = context.Y;
            double[] fv = context.FV;
            double[] dr = context.R;
            double[] hi = context.H1;
            int nx = context.N;
            double[] wt = context.WT;
            bool weight = context.WEIGHT;

            if (context.DF <= 0)
                throw new TemplateOperationCancelledException("Plots are not relevant for a saturated model.", "Logistic Regression");

            double[] yy1 = new double[nx + 1];
            double[] yy2 = new double[nx + 1];
            double[] yy3 = new double[nx + 1];
            double[] yy4 = new double[nx + 1];
            double[] xx = new double[nx + 1];
            // diagnostic plots
            const string ep = "Event Probability (pi)";
            const string lv = "Leverage (Hi)";
            const string db = "Delta Beta";
            const string dbs = "Delta Beta Std";
            const string dd = "Delta Deviance";
            const string dx = "Delta Chi-square";
            for (int i = 1; i <= nx; i++)
            {
                double PP = fv[i] / t[i];
                double ww = weight ? wt[i] : 1.0;
                // IEB July 2009
                double c;
                double cbar;
                double d;
                double dc;
                if (PP * (1.0 - PP) != 0.0 && !IsFittedExactly(hi[i]))
                {
                    double xi = (y[i] - t[i] * PP) * Math.Sqrt(ww) / Math.Sqrt(t[i] * PP * (1.0 - PP));
                    c = Math.Pow(xi, 2.0) * hi[i] / Math.Pow(1.0 - hi[i], 2.0);
                    cbar = Math.Pow(xi, 2.0) * hi[i] / (1.0 - hi[i]);
                    d = Math.Pow(dr[i], 2.0) + cbar;
                    dc = cbar / hi[i];
                }
                else
                {
                    c = Constant.MISSING;
                    cbar = Constant.MISSING;
                    d = Constant.MISSING;
                    dc = Constant.MISSING;
                }
                // yy1 is plotted as Delta Beta, which is cbar, and yy2 as Delta Beta Std, which is c: see RptLogisticRegressionFit
                yy1[i] = cbar;
                yy2[i] = c;
                yy3[i] = d;
                yy4[i] = dc;
                xx[i] = PP;
            }
            ParameterBag outputParameters = new();
            AddLogisticWarning(context, outputParameters);
            List<ParameterBag> chartsList = new();
            outputParameters.AddOutput("*chart", chartsList);
            //  Ensure the zeroth element isn't plotted
            xx[0] = Constant.MISSING;
            hi[0] = Constant.MISSING;

            //  delta beta vs. proportion
            chartsList.Add(new ParameterBag("chart", FilledParameterFactory.Output(ChartRendererFactory.PrepForLater(ChartType.Xy, new XyOptions(xx, yy1, ep, db, db + " vs. " + ep, false, DataMinMax.XCalc_YCalc)))));
            //  std delta beta vs. proportion
            chartsList.Add(new ParameterBag("chart", FilledParameterFactory.Output(ChartRendererFactory.PrepForLater(ChartType.Xy, new XyOptions(xx, yy2, ep, dbs, dbs + " vs. " + ep, false, DataMinMax.XCalc_YCalc)))));
            //  delta deviance vs. proportion
            chartsList.Add(new ParameterBag("chart", FilledParameterFactory.Output(ChartRendererFactory.PrepForLater(ChartType.Xy, new XyOptions(xx, yy3, ep, dd, dd + " vs. " + ep, false, DataMinMax.XCalc_YCalc)))));
            //  delta x2 vs. proportion
            chartsList.Add(new ParameterBag("chart", FilledParameterFactory.Output(ChartRendererFactory.PrepForLater(ChartType.Xyz, new XyzOptions(xx, yy4, yy1, ep, dx, dx + " (delta beta as marker size) vs. " + ep, false, DataMinMax.XCalc_YCalc)))));
            //  delta beta vs. hi
            chartsList.Add(new ParameterBag("chart", FilledParameterFactory.Output(ChartRendererFactory.PrepForLater(ChartType.Xy, new XyOptions(hi, yy1, lv, db, db + " vs. " + lv, false, DataMinMax.XCalc_YCalc)))));
            //  delta beta std vs. hi
            chartsList.Add(new ParameterBag("chart", FilledParameterFactory.Output(ChartRendererFactory.PrepForLater(ChartType.Xy, new XyOptions(hi, yy2, lv, dbs, dbs + " vs. " + lv, false, DataMinMax.XCalc_YCalc)))));
            //  delta deviance vs. hi
            chartsList.Add(new ParameterBag("chart", FilledParameterFactory.Output(ChartRendererFactory.PrepForLater(ChartType.Xy, new XyOptions(hi, yy3, lv, dd, dd + " vs. " + lv, false, DataMinMax.XCalc_YCalc)))));
            //  delta x2 vs. hi
            chartsList.Add(new ParameterBag("chart", FilledParameterFactory.Output(ChartRendererFactory.PrepForLater(ChartType.Xy, new XyOptions(hi, yy4, lv, dx, dx + " vs. " + lv, false, DataMinMax.XCalc_YCalc)))));
            return new StepOutput(outputParameters);
        }


        /// <summary>
        /// Three numbers that are kept together while a list is sorted by the first of them, D.
        /// </summary>
        private struct Tri
        {
            public double D;
            public double R;
            public double S;
        }

        private sealed class HosmerLemeshowPattern
        {
            public double[] Predictors;
            public double Observed;
            public double Total;
            public double Expected;
            public double Probability => Expected / Total;
        }

        private sealed class ExactPredictorPattern : IEqualityComparer<double[]>
        {
            public bool Equals(double[] x, double[] y) => x.AsSpan().SequenceEqual(y);

            public int GetHashCode(double[] values)
            {
                HashCode hash = new();
                foreach (double value in values)
                    hash.Add(value);
                return hash.ToHashCode();
            }
        }

        /// <summary>
        /// Groups weighted observed and fitted counts without splitting a covariate
        /// pattern. Equal predictors are one HL observation even when prior weights
        /// differ; otherwise unstable sorting could split a tie differently after a
        /// row permutation. Zero-frequency rows contribute neither a group nor df.
        /// </summary>
        private static (double Statistic, int DegreesOfFreedom) HosmerLemeshow(MultipleLinearRegressionContext context)
        {
            Dictionary<double[], HosmerLemeshowPattern> patterns = new(new ExactPredictorPattern());
            for (int i = 1; i <= context.N; i++)
            {
                double frequency = context.T[i] * (context.WEIGHT ? context.WT[i] : 1.0);
                if (frequency <= 0.0)
                    continue;
                double[] predictors = new double[context.M];
                for (int j = 0; j < predictors.Length; j++)
                    predictors[j] = context.X[i, j + 1];
                if (!patterns.TryGetValue(predictors, out HosmerLemeshowPattern pattern))
                {
                    pattern = new HosmerLemeshowPattern { Predictors = predictors };
                    patterns.Add(predictors, pattern);
                }
                double prior = context.WEIGHT ? context.WT[i] : 1.0;
                pattern.Total += frequency;
                pattern.Observed += context.Y[i] * prior;
                pattern.Expected += context.FV[i] * prior;
            }
            List<HosmerLemeshowPattern> ordered = patterns.Values.ToList();
            ordered.Sort((a, b) =>
            {
                int comparison = a.Probability.CompareTo(b.Probability);
                for (int j = 0; comparison == 0 && j < a.Predictors.Length; j++)
                    comparison = a.Predictors[j].CompareTo(b.Predictors[j]);
                return comparison;
            });
            double totalFrequency = ordered.Sum(pattern => pattern.Total);
            double tenth = totalFrequency / 10.0;
            // Cuts are decided with a tolerance of 1e-9 of the total: decimal weights whose exact sum lands on a cut could otherwise
            // fall either side of it with rounding, or with the order in which the rows were added.  The tolerance stays under 0.1,
            // however large the total: a tenth of a whole total ends in .0 to .9, so neither it nor a whole cumulative count is moved
            // across a whole number, and whole frequencies are grouped as they always were.
            double tolerance = Math.Min(1e-9 * totalFrequency, 0.05);
            double nextCut = Math.Floor(tenth + tolerance), cumulative = 0.0;
            double[] observed = new double[10], total = new double[10], expected = new double[10];
            int group = 0;
            foreach (HosmerLemeshowPattern pattern in ordered)
            {
                // Advance only after assigning observations to this group, and
                // never beyond ten groups (fractional totals used to reach 11).
                if (cumulative > 0.0 && cumulative >= nextCut - tolerance && group < 9)
                {
                    group++;
                    nextCut = Math.Floor(Math.Max(cumulative + tenth, (group + 1) * tenth) + tolerance);
                }
                total[group] += pattern.Total;
                observed[group] += pattern.Observed;
                expected[group] += pattern.Expected;
                cumulative += pattern.Total;
            }
            double statistic = 0.0;
            int occupied = 0;
            for (int i = 0; i <= group; i++)
            {
                if (total[i] <= 0.0)
                    continue;
                occupied++;
                double variance = expected[i] * (1.0 - expected[i] / total[i]);
                if (variance > 0.0)
                    statistic += Math.Pow(observed[i] - expected[i], 2.0) / variance;
                else if (observed[i] != expected[i])
                    return (Constant.MISSING, occupied - 2);
            }
            return (statistic, occupied - 2);
        }


        private class TriByDAscending : IComparer<Tri>
        {
            private static int Compare(Tri x, Tri y)
            {
                if (x.D > y.D)
                    return 1;
                if (x.D == y.D)
                    return 0;
                return -1;
            }

            // interface methods implemented by Compare
            int IComparer<Tri>.Compare(Tri x, Tri y)
            {
                return Compare(x, y);
            }
        }

        /// <summary>
        /// The goodness of fit of a Poisson regression, and its coefficients with and without allowance for overdispersion.
        /// </summary>
        /// <remarks>
        /// The deviance; the Pearson chi-square, the sum of w (y - mu)^2 / mu; the fall in deviance from the model with a constant only; and two
        /// measures of the proportion explained, that fall over the deviance of the model with a constant only, and 1 less the ratio of the log
        /// likelihoods.  The scale sp is the Pearson chi-square over n - p.  The scaled statistics are the statistics over sp, and the scaled standard
        /// errors the standard errors times the square root of sp.
        /// </remarks>
        public static StepOutput RptPoissonRegressionModel(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            double[] b = context.B;
            double[] se = context.Se;
            int p = context.P;
            string[] labels = context.Labels;
            bool DoC = context.DoC;
            double dev = context.DEV;
            int irank = context.RANK;
            int idf = context.DF;
            int m = context.M;
            int n = context.N;
            double[] fvl = context.FV;
            double[] y = context.Y;
            bool weight = context.WEIGHT;
            double[] wt = context.WT;
            double devx = context.DEVX;
            double llx = context.LLX;
            int idfx = context.DFX;
            int i; int iq = 0;
            double ll = 0; double x2 = 0;
            double r2; double r2I; double sp;
            double sX2Dev; double sX2; double sDev;
            double prob = 0;
            string q;

            // Likelihood and Pearson's statistic remain defined for saturated
            // models; only their residual goodness-of-fit test needs positive df.
            ll = x_loglik_p(weight, n, wt, y, fvl);
            for (i = 1; i <= n; i++)
            {
                double ww = weight ? wt[i] : 1.0;
                if (ww > 0.0 && fvl[i] > 0.0)
                {
                    double z = (y[i] - fvl[i]) * Math.Sqrt(ww) / Math.Sqrt(fvl[i]);
                    x2 += z * z;
                }
            }
            // A perfect fit leaves the square of what rounding makes of residuals of 0, and no dispersion to scale by
            if (x2 <= 1e-20 * Enumerable.Range(1, n).Sum(k => (weight ? wt[k] : 1.0) * y[k]))
                x2 = 0;

            ParameterBag outputParameters = new();
            AddPoissonFitWarning(parameters, outputParameters);
            if (DoC)
                iq = 1;
            outputParameters.AddOutput("ll", ll);
            outputParameters.AddOutput("dev", dev);
            outputParameters.AddOutput("df", idf);
            outputParameters.AddOutput("rank", irank);
            outputParameters.AddOutput("aka", dev + 2 * irank);
            outputParameters.AddOutput("sch", dev + irank * Math.Log(n));
            outputParameters.AddOutput("devx", devx);
            double x2Dev = Fall(devx, dev);
            if (!DoC || devx == Constant.MISSING)
            {
                x2Dev = Constant.MISSING;
                r2 = Constant.MISSING;
            }
            else
            {
                x2Dev = Math.Max(0.0, x2Dev);
                r2 = devx > 0.0 ? x2Dev / devx : Constant.MISSING;
            }
            r2I = !DoC || llx == Constant.MISSING || llx == 0.0
                ? Constant.MISSING
                : 1.0 - ll / llx;
            if (idf > 0 && x2 != 0.0)
            {
                sp = x2 / idf;
                sX2Dev = x2Dev == Constant.MISSING ? Constant.MISSING : x2Dev / sp;
                sX2 = x2 / sp;
                sDev = dev / sp;
            }
            else
            {
                sp = Constant.MISSING;
                sX2Dev = Constant.MISSING;
                sX2 = Constant.MISSING;
                sDev = Constant.MISSING;
            }
            outputParameters.AddOutput("x2dev", x2Dev);
            outputParameters.AddOutput("x2df", Math.Max(0, idfx - idf));
            // This is a comparison with a nested null model, not the residual
            // goodness-of-fit test: it is valid for a saturated full model too.
            outputParameters.AddOutput("x2p", !context.PoissonUnstable && DoC && idfx > idf ? PDF.chivalp(x2Dev, idfx - idf) : Constant.MISSING);
            outputParameters.AddOutput("r2", r2);
            outputParameters.AddOutput("r2i", r2I);
            outputParameters.AddOutput("x2_pearson", x2);
            outputParameters.AddOutput("idf", idf);
            outputParameters.AddOutput("p_pearson", !context.PoissonUnstable && idf > 0 ? PDF.chivalp(x2, idf) : Constant.MISSING);
            outputParameters.AddOutput("dev_gf", dev);
            outputParameters.AddOutput("p_dev", !context.PoissonUnstable && idf > 0 ? PDF.chivalp(dev, idf) : Constant.MISSING);
            // scaled for overdispersion
            outputParameters.AddOutput("sp", sp);
            outputParameters.AddOutput("x2dev_scaled", sX2Dev);
            outputParameters.AddOutput("x2p_scaled", !context.PoissonUnstable && DoC && idfx > idf && sX2Dev != Constant.MISSING
                ? PDF.chivalp(sX2Dev, idfx - idf) : Constant.MISSING);
            outputParameters.AddOutput("x2_scaled", sX2);
            outputParameters.AddOutput("p_p_scaled", context.PoissonUnstable ? Constant.MISSING : PDF.chivalp(sX2, idf));
            outputParameters.AddOutput("dev_scaled", sDev);
            outputParameters.AddOutput("p_dev_scaled", context.PoissonUnstable ? Constant.MISSING : PDF.chivalp(sDev, idf));

            IList<ParameterBag> unscaledList = new List<ParameterBag>();
            outputParameters.AddOutput("*unscaled", unscaledList);
            for (i = 1; i <= p; i++)
            {
                ParameterBag unscaledParameters = new();
                unscaledList.Add(unscaledParameters);
                q = i == 1 && DoC
                    ? "Constant"
                    : labels[i - iq];
                unscaledParameters.AddOutput("par", q);
                unscaledParameters.AddOutput("coef", context.PoissonUnavailable[i] ? Constant.MISSING : b[i]);
                unscaledParameters.AddOutput("err", context.PoissonUnavailable[i] ? Constant.MISSING : se[i]);
            }

            IList<ParameterBag> scaledList = new List<ParameterBag>();
            outputParameters.AddOutput("*scaled", scaledList);
            for (i = 1; i <= p; i++)
            {
                ParameterBag scaledParameters = new();
                scaledList.Add(scaledParameters);
                if (i == 1 && DoC)
                {
                    q = "Constant";
                }
                else { q = labels[i - iq]; }
                double sse = context.PoissonUnavailable[i] || sp == Constant.MISSING
                    ? Constant.MISSING
                    : Math.Sqrt(se[i] * se[i] * sp);
                double z;
                if (sse == 0.0 || sse == Constant.MISSING)
                {
                    // no z, and so no P: it had been 0, or that of the parameter before, printed as P < 0.0000001
                    z = Constant.MISSING;
                    prob = Constant.MISSING;
                }
                else
                {
                    z = b[i] / sse;
                    prob = 2.0 * (1.0 - PDF.alnorm(Math.Abs(b[i]) / sse));
                }
                scaledParameters.AddOutput("par", q);
                scaledParameters.AddOutput("err", sse);
                scaledParameters.AddOutput("z", z);
                scaledParameters.AddOutput("p", prob);
            }
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The goodness of fit of a logistic regression, with the Hosmer-Lemeshow test, and its coefficients.
        /// </summary>
        /// <remarks>
        /// The deviance; the Pearson chi-square, the sum of w (y - t p)^2 / (t p (1 - p)); the fall in deviance from the model with a constant only;
        /// and two measures of the proportion explained, as for the Poisson model.
        /// For the Hosmer-Lemeshow test the patterns are put in ascending order of fitted probability and cut into ten groups of about the same
        /// total, a pattern never being split.  The statistic is the sum over the groups of (observed - expected)^2 / (n pbar (1 - pbar)), pbar being
        /// the mean fitted probability of the group, and it is referred to chi-square on the number of groups less 2.
        /// </remarks>
        public static StepOutput RptLogisticRegressionModel(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            double[] b = context.B;
            double[] se = context.Se;
            int p = context.P;
            string[] labels = context.Labels;
            bool DoC = context.DoC;
            double dev = context.DEV;
            int irank = context.RANK;
            int idf = context.DF;
            int m = context.M;
            int n = context.N;
            double[] fvl = context.FV;
            double[] t = context.T;
            double[] y = context.Y;
            bool weight = context.WEIGHT;
            double[] wt = context.WT;
            double devx = context.DEVX;
            double llx = context.LLX;
            int idfx = context.DFX;

            int hldf = 0; int i;
            int iq = 0;
            double x2 = 0; double ll = 0;
            double chat = 0;
            double r2; double r2I;
            ll = x_loglik_l(weight, n, wt, y, t, fvl);
            for (i = 1; i <= n; i++)
            {
                double pp = fvl[i] / t[i];
                double ww = weight ? wt[i] : 1;
                if (ww > 0.0 && pp > 0.0 && pp < 1.0)
                    x2 += Math.Pow((y[i] - t[i] * pp) * Math.Sqrt(ww), 2.0) / (t[i] * pp * (1.0 - pp));
            }
            if (idf > 0)
            {
                (chat, hldf) = HosmerLemeshow(context);
            }
            if (DoC)
                iq = 1;
            ParameterBag outputParameters = new();
            AddLogisticWarning(context, outputParameters);
            List<ParameterBag> notes = new();
            if (context.ConstantBinaryOutcome)
            {
                notes.Add(new ParameterBag().AddOutput("note", "The outcome does not vary. Neither pseudo R-square can be calculated."));
                if (DoC)
                {
                    ll = x2 = 0.0;
                    if (hldf > 0) chat = 0.0;
                }
            }
            outputParameters.AddOutput("*outcomeNote", notes);
            outputParameters.AddOutput("ll", ll);
            outputParameters.AddOutput("dev", dev);
            outputParameters.AddOutput("idf", idf);
            outputParameters.AddOutput("rank", irank);
            outputParameters.AddOutput("aka", dev + 2 * irank);
            // the same p parameters as the Akaike criterion (it used to count one more), and as n the covariate patterns with a positive
            // prior weight: one with none adds nothing to the likelihood (the Poisson model and multiple regression do not count it either)
            outputParameters.AddOutput("sch", dev + irank * Math.Log(context.PositiveWeightRecords));
            outputParameters.AddOutput("devx", devx);
            double x2Dev = Fall(devx, dev);
            if (!DoC || devx == Constant.MISSING)
            {
                x2Dev = Constant.MISSING;
                r2 = Constant.MISSING;
            }
            else
            {
                x2Dev = Math.Max(0.0, x2Dev);
                r2 = devx > 0.0 ? x2Dev / devx : Constant.MISSING;
            }
            r2I = !DoC || llx == Constant.MISSING || llx == 0.0
                ? Constant.MISSING 
                : 1.0 - ll / llx;
            outputParameters.AddOutput("x2dev", x2Dev);
            outputParameters.AddOutput("x2df", idfx - idf);
            outputParameters.AddOutput("x2p",
                !context.LogisticUnstable && DoC && idfx > idf
                    ? PDF.chivalp(x2Dev, idfx - idf)
                    : Constant.MISSING);
            outputParameters.AddOutput("r2", r2);
            outputParameters.AddOutput("r2i", r2I);
            outputParameters.AddOutput("x2", x2);
            if (idf <= 0)
            {
                chat = Constant.MISSING;
                outputParameters.AddOutput("p", "* saturated model: can't assess goodness of fit");
            }
            else
            {
                outputParameters.AddOutput("p", context.LogisticUnstable ? Constant.MISSING : PDF.chivalp(x2, idf));
            }
            outputParameters.AddOutput("dev_good", dev);
            outputParameters.AddOutput("df_good", idf);
            outputParameters.AddOutput("p_good", !context.LogisticUnstable && idf > 0 ? PDF.chivalp(dev, idf) : Constant.MISSING);
            outputParameters.AddOutput("hl", chat);
            outputParameters.AddOutput("df_hl", hldf);
            double hlp = context.LogisticUnstable || hldf < 1
                ? Constant.MISSING
                : PDF.chivalp(chat, hldf);
            outputParameters.AddOutput("p_hl", hlp);
            List<ParameterBag> parametersList = new();
            outputParameters.AddOutput("*parameters", parametersList);
            for (i = 1; i <= p; i++)
            {
                double prob;
                if (se[i] == 0)
                    prob = Constant.MISSING;
                else
                    prob = 2.0 * (1.0 - PDF.alnorm(Math.Abs(b[i] / se[i])));
                ParameterBag parametersParameters = new();
                parametersList.Add(parametersParameters);
                string q = i == 1 && DoC
                    ? "(intercept)"
                    : labels[i - iq];
                parametersParameters.AddOutput("par", q);
                if (context.LogisticUnavailable[i])
                {
                    foreach (string field in new[] { "coef", "err", "z", "p_var" })
                        parametersParameters.AddOutput(field, Constant.MISSING);
                    continue;
                }
                parametersParameters.AddOutput("coef", b[i]);
                parametersParameters.AddOutput("err", se[i]);
                if (se[i] == 0.0)
                {
                    double z = Constant.MISSING;
                    parametersParameters.AddOutput("z", z);
                    parametersParameters.AddOutput("p_var", "* error: drop this variable *");
                }
                else
                {
                    double z = b[i] / se[i];
                    parametersParameters.AddOutput("z", z);
                    parametersParameters.AddOutput("p_var", prob);
                }
            }
            return new StepOutput(outputParameters);
        }


        /// <summary>
        /// The incidence rate ratios of a Poisson regression, exp(b), with their confidence intervals; and, if a predictor that is 0 or 1 is chosen,
        /// the ratios of the other predictors at each of its two levels.
        /// </summary>
        /// <remarks>
        /// At level 1 of the chosen predictor l, the ratio for predictor i is exp(b[i] + b[l]), and its interval is from the variance of that sum:
        /// var(b[i]) + var(b[l]) + 2 cov(b[i], b[l]).  At level 0 the ratios are those of the model as it stands.
        /// </remarks>
        public static StepOutput RptPoissonRegressionIrr(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            double[] b = context.B;
            double[] se = context.Se;
            int p = context.P;
            string[] labels = context.Labels;
            bool DoC = context.DoC;
            double gamma = parameters["gamma"].AsDouble;
            MathDbl.civ(0, out double cit, gamma, out double P0);
            ParameterBag outputParameters = new();
            AddPoissonFitWarning(parameters, outputParameters);

            bool WithholdRatio(ParameterBag row, int i, int other = 0)
            {
                bool unavailable = context.PoissonUnavailable[i];
                row.AddOutput("est", unavailable ? Constant.MISSING : b[i]);
                if (!unavailable && !context.PoissonUnavailable[other]) return false;
                row.AddOutput("irr", Constant.MISSING);
                row.AddOutput("lci", Constant.MISSING);
                row.AddOutput("uci", Constant.MISSING);
                return true;
            }

            //  Whole study
            IList<ParameterBag> popList = new List<ParameterBag>();
            outputParameters.AddOutput("*pop", popList);
            ParameterBag popParameters = new();
            popList.Add(popParameters);
            popParameters.AddOutput("pop", "whole study (baseline relative risk)");
            popParameters.AddOutput("pc", 100 * (1.0 - P0));
            IList<ParameterBag> parList = new List<ParameterBag>();
            popParameters.AddOutput("*par", parList);
            int iq = DoC ? 1 : 0;
            for (int i = 1; i <= p; i++)
            {
                if (i != 1 || !DoC)
                {
                    ParameterBag parParameters = new();
                    parList.Add(parParameters);
                    parParameters.AddOutput("par", labels[i - iq]);
                    if (WithholdRatio(parParameters, i)) continue;
                    if (se[i] == 0.0)
                    {
                        //  an aliased column has no ratio: its row is marked as in the main report, not shown as 1 (1 to 1)
                        parParameters.AddOutput("irr", "* error: drop this variable *");
                        parParameters.AddOutput("lci", Constant.MISSING);
                        parParameters.AddOutput("uci", Constant.MISSING);
                        continue;
                    }
                    double rr = Formatting.SafeExp(b[i]);
                    double lci;
                    double uci;
                    if (rr != Constant.MISSING)
                    {
                        lci = Formatting.SafeExp(b[i] - se[i] * cit);
                        uci = Formatting.SafeExp(b[i] + se[i] * cit);
                    }
                    else
                    {
                        lci = Constant.MISSING;
                        uci = Constant.MISSING;
                    }
                    parParameters.AddOutput("irr", rr);
                    parParameters.AddOutput("lci", lci);
                    parParameters.AddOutput("uci", uci);
                }
            }

            // relative to dichotomous covariates
            bool hasSubpopulations = parameters["hasDichotomousCovariates"].AsBoolean;
            bool[] selected = parameters.TryGetValue("cov", out FilledParameter covariate) ? covariate?.AsObject as bool[] : null;
            if (hasSubpopulations || selected != null)
            {
                DoubleVariable offsets = (DoubleVariable)parameters["dichotomousCovariates"].AsDataFrame.Variables[1];
                if (!hasSubpopulations || selected == null || selected.Length != offsets.Length || selected.Count(value => value) != 1)
                    throw new TemplateOperationCancelledException("The selected sub-population is no longer available. Choose a covariate from the current list.", "Poisson regression");
                int l = (int)offsets.Data[Array.IndexOf(selected, true)];
                double[] covariance = context.Covariance;
                static int Packed(int r, int c) => Math.Max(r, c) * (Math.Max(r, c) - 1) / 2 + Math.Min(r, c);   //  the lower triangle, row by row
                for (int j = 2; j >= 1; j--)
                {
                    double bx = Formatting.SafeExp(b[l]);
                    if (bx != Constant.MISSING || context.PoissonUnavailable[l])
                    {
                        popParameters = new ParameterBag();
                        popList.Add(popParameters);
                        popParameters.AddOutput("pop", labels[l - iq] + " = " + (j - 1).ToString());
                        popParameters.AddOutput("pc", 100 * (1.0 - P0));
                        parList = new List<ParameterBag>();
                        popParameters.AddOutput("*par", parList);
                        if (j == 1)
                            bx = 1.0;   //  the covariate's 0 level is the baseline population, so its ratios are the whole study's (they had been divided by the covariate's ratio)

                        for (int i = 1; i <= p; i++)
                        {
                            if ((i != 1 || !DoC) && i != l)
                            {
                                ParameterBag parParameters = new();
                                parList.Add(parParameters);
                                parParameters.AddOutput("par", labels[i - iq]);
                                if (WithholdRatio(parParameters, i, j == 2 ? l : 0)) continue;
                                if (se[i] == 0.0)
                                {
                                    parParameters.AddOutput("irr", "* error: drop this variable *");
                                    parParameters.AddOutput("lci", Constant.MISSING);
                                    parParameters.AddOutput("uci", Constant.MISSING);
                                    continue;
                                }
                                double rr = Formatting.SafeExp(b[i]) * bx;
                                double lci;
                                double uci;
                                if (rr != Constant.MISSING)
                                {
                                    //  In the covariate's 1 population the ratio is exp(b_i + b_l): the limits shift its log by the standard
                                    //  error of that sum (the log limits had been multiplied by the covariate's ratio, which is not an interval)
                                    double variance = j == 2 && covariance != null
                                        ? covariance[Packed(i, i)] + covariance[Packed(l, l)] + 2.0 * covariance[Packed(i, l)]
                                        : se[i] * se[i];
                                    double halfWidth = cit * Math.Sqrt(Math.Max(variance, 0.0));
                                    lci = Formatting.SafeExp(Math.Log(rr) - halfWidth);
                                    uci = Formatting.SafeExp(Math.Log(rr) + halfWidth);
                                }
                                else
                                {
                                    lci = Constant.MISSING;
                                    uci = Constant.MISSING;
                                }
                                parParameters.AddOutput("irr", rr);
                                parParameters.AddOutput("lci", lci);
                                parParameters.AddOutput("uci", uci);
                            }
                        }
                    }
                }
            }
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Lists the predictors that take no value but 0 and 1, from which one can be chosen for the rate ratios at each of its levels.
        /// </summary>
        public static StepOutput OpPoissonRegressionIrrMakeDichotomousCovariates(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            double[,] x = context.X;
            int p = context.P;
            int nx = context.N;

            ParameterBag outputParameters = new();

            int iq = context.DoC ? 1 : 0;

            // Locate dichotomous covariates so that the user can be asked which one they want
            List<double> nsel = new();
            List<string> okLabels = new();
            for (int l = 1; l <= p; l++)
            {
                if (l > 1 || !context.DoC)
                {
                    bool ok = true;
                    int k = context.DoC ? l - 1 : l;
                    for (int j = 1; j <= nx; j++)
                    {
                        if (x[j, k] != 0.0 && x[j, k] != 1.0)
                        {
                            ok = false;
                            break;
                        }
                    }
                    //  an aliased column (standard error 0) was dropped from the fit, so it defines no sub-population
                    if (ok && context.Se[l] != 0.0)
                    {
                        okLabels.Add(context.Labels[l - iq]);
                        nsel.Add(l);
                    }
                }
            }

            // We need to ask if there's at least one dichotomous covariate and at least two coefficients other than the intercept
            outputParameters.AddOutput("hasDichotomousCovariates", okLabels.Count >= 1 && p - iq > 1);
            StringVariable names = new(okLabels.ToArray(), "labels");
            DoubleVariable offsets = new(nsel.ToArray(), "offsets");
            DataFrame dcFrame = new();
            dcFrame.Variables.Add(names);
            dcFrame.Variables.Add(offsets);
            outputParameters.AddOutput("dichotomousCovariates", dcFrame);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Models of growing size, for choosing among the predictors of a logistic regression.
        /// </summary>
        /// <remarks>
        /// The model with every predictor is shown first.  Then the predictors are added one at a time: at each step every predictor that is not yet
        /// in is tried, and the one that gives the least Akaike information criterion is kept.  Each model kept is shown with its criterion, the
        /// proportion of the deviance explained, and the fall in deviance from the model with a constant only with its P.
        /// </remarks>
        public static StepOutput RptLogisticRegressionModelSelection(IPreferencesAndProgressBar host, ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            RequireStableLogisticFit(context);
            bool mean = context.DoC;
            int n = context.N;
            string[] labels = context.Labels;
            double[] y = context.Y;
            double[] t = context.T;
            double[] wt = context.WT;
            double[,] x = context.X;
            int p = context.P;
            int m = context.M;
            //intercept deviance and degrees of freedom can be used from original fit
            int dfx = context.DFX;
            double devx = context.DEVX;

            ParameterBag outputParameters = new();
            AddLogisticWarning(context, outputParameters);
            List<ParameterBag> parametersList = new();
            outputParameters.AddOutput("*parameters", parametersList);

            //first show the full model
            bool[] selectX = new bool[p + 1];
            for (int j = 1; j <= p; j++)
                selectX[j] = true;

            double[] b = new double[p + 1];
            double[] se = new double[p + 1];
            double[] cov = new double[(int)Math.Floor((double)p * (p + 1) / 2) + 1];
            double[] fv = new double[n + 1];
            double[] dr = new double[n + 1];
            double[] h = new double[n + 1];
            double[] offst = new double[n + 1];
            int df = 0;
            int rank = 0;
            bool iweight = true;
            var errMsg = string.Empty;
            // The coefficients in a subset are packed, so its indices and even
            // the terms subject to separation may differ from those of the full model.
            void ShowModel(int count, int fault, double dev)
            {
                bool[] unavailable = fault == 0 && context.LogisticWarning != null
                    ? Regress1.UnboundedGlmCoefficients(mean, iweight, n, x, m, selectX, count, y, t, wt, fv, cov)
                    : null;
                LR_ModelSelectionOutput(host, parametersList, fault, labels, b, se, mean, dev, devx, p, m, df, dfx, errMsg, selectX, unavailable);
            }
            using (IProgressBar progress = host.StartProgress("Checking significance with all predictors", false))
            {
                Regress1.X_Logistic_Regression(mean, false, iweight, n, x, m, selectX, p, y, t, wt, out double dev, ref df, b, ref rank, se, cov, Constant.CONVERGENCE, 50, fv, dr, h, offst, out int fault, ref errMsg);
                ShowModel(p, fault, dev);
            }

            // Now add predictors one at time: select the predictor that gives max Akaike information to the model on each addition, building up to the full model again
            using (IProgressBar progress = host.StartProgress("Selecting most informative predictors. Small models are tested first. Cancel will give interim results.", true))
            {
                bool[] previousSelection = new bool[p + 1]; // All blank initially; no previous selections.
                int parms = mean ? 2 : 1;
                double estimatedRegressionsToRun = m * (m + 1) / 2.0 + m;
                int regressionsRun = 0;
                while (true)
                {
                    selectX = new bool[p + 1];
                    Array.Copy(previousSelection, selectX, p + 1);
                    int bestPredictorIndexSoFar = 0;
                    double minAkaikeInformationSoFar = double.MaxValue;
                    bool abandon = false;
                    double dev;
                    int fault;
                    for (int candidate = 1; candidate <= m; candidate++)
                    {
                        // If we've already processed this one, don't do so again
                        if (previousSelection[candidate])
                            continue;

                        // Check whether it's better than our best so far this run; if so, note the fact.
                        // Lower AIC values are better - the value represents the information *lost* if this model is chosen.
                        selectX[candidate] = true;
                        Regress1.X_Logistic_Regression(mean, false, iweight, n, x, m, selectX, parms, y, t, wt, out dev, ref df, b, ref rank, se, cov, Constant.CONVERGENCE, 50, fv, dr, h, offst, out fault, ref errMsg);
                        if (progress.Update(++regressionsRun / estimatedRegressionsToRun))
                        {
                            abandon = true;
                            break;
                        }
                        double aic = dev + 2 * (1 + m);
                        if (aic < minAkaikeInformationSoFar - 1e-7 * (1.0 + Math.Abs(aic)))   //  the first of predictors that do as well as each other, but for rounding
                        {
                            bestPredictorIndexSoFar = candidate;
                            minAkaikeInformationSoFar = aic;
                        }
                        selectX[candidate] = false;
                    }

                    // Have we added all predictors (or has the user given up)?
                    if (bestPredictorIndexSoFar <= 0 || abandon)
                        break;

                    // Re-do the regression with that predictor selected along with any others we may have from previous iterations
                    selectX[bestPredictorIndexSoFar] = true;
                    Regress1.X_Logistic_Regression(mean, false, iweight, n, x, m, selectX, parms, y, t, wt, out dev, ref df, b, ref rank, se, cov, Constant.CONVERGENCE, 50, fv, dr, h, offst, out fault, ref errMsg);
                    ShowModel(parms, fault, dev);
                    if (progress.Update(++regressionsRun / estimatedRegressionsToRun))
                        break;

                    // Go round again, remembering the predictor we've chosen this time
                    previousSelection = selectX;
                    parms++;
                }
            }

            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// One model of the selection: its equation, with each coefficient marked by SignificanceString, and its statistics.
        /// </summary>
        private static void LR_ModelSelectionOutput(IFormatting host, List<ParameterBag> parametersList, int fault, string[] label, double[] b, double[] se, bool mean, double dev, double devx, int p, int m, int df, int dfx, string err_msg, bool[] selectX, bool[] unavailable)
        {
            ParameterBag parametersParameters = new();
            parametersList.Add(parametersParameters);
            if (fault != 0)
            {
                parametersParameters.AddOutput("model", err_msg);
                return;
            }

            string tx = "logit ";
            tx += label[0].Length > 0 ? label[0] : "Y";
            tx += " = ";
            int significantCoefficients = 0;
            int packed = 0;   //  the fit packs a subset model's coefficients: the intercept, then the selected predictors in order
            for (int j = 1; j <= p; j++)
            {
                bool isIntercept = mean && j == 1;
                // Only process this part of the model if it is selected
                if (!isIntercept)
                {
                    int selectXIndex = mean ? j - 1 : j;
                    if (!selectX[selectXIndex])
                        continue;
                }
                packed++;
                if (unavailable != null && unavailable[packed])
                {
                    tx += " [unavailable] " + (isIntercept ? "(intercept)" : label[mean ? j - 1 : j]) + " ";
                    continue;
                }

                if (!isIntercept && b[packed] >= 0.0)
                    tx += "+";
                tx += host.RoundU(b[packed]);
                tx += SignificanceString(b, se, out bool isSignificant, packed);
                if (isSignificant)
                    significantCoefficients++;
                string q = mean ? (j > 1 ? label[j - 1] : " ") : label[j];
                if (q.Length == 0)
                    tx += " X" + j.ToString();
                else
                    tx += " " + q + " ";
            }

            parametersParameters.AddOutput("model", tx);
            // When the intercept alone fits exactly, as it does for an outcome that does not vary, so does every other model.
            if (devx == 0.0)
                dev = 0.0;
            parametersParameters.AddOutput("aic", dev + 2 * packed); // the parameters of THIS model; the full model's count made every sub-model look worse than it is
            double x2dev = Fall(devx, dev);
            double r2;
            if (devx == Constant.MISSING)
            {
                x2dev = Constant.MISSING;
                r2 = Constant.MISSING;
            }
            else
            {
                r2 = devx == 0.0 ? Constant.MISSING : x2dev / devx;
            }
            parametersParameters.AddOutput("r2", r2);
            parametersParameters.AddOutput("scoef", significantCoefficients);
            // Withholding a Wald test does not remove its term from the fitted model or its AIC.
            parametersParameters.AddOutput("ncoef", packed);
            parametersParameters.AddOutput("x2dev", x2dev);
            parametersParameters.AddOutput("p_dev",
                dfx > 0
                    ? PDF.chivalp(x2dev, dfx - df)
                    : Constant.MISSING);
        }

        /// <summary>
        /// The mark for a coefficient, by the two-sided P of its ratio to its standard error: none if P is below 0.05, ~?NS if it is below 0.2, ~NS
        /// otherwise, and ~N/A if there is no standard error.
        /// </summary>
        private static string SignificanceString(double[] b, double[] se, out bool isSignificant, int j)
        {
            isSignificant = false;
            if (se[j] == 0.0)
                return "~N/A";
            double prob = 2.0 * (1.0 - PDF.alnorm(Math.Abs(b[j] / se[j])));
            if (prob < 0.05)
            {
                isSignificant = true;
                return string.Empty;
            }
            if (prob >= 0.05 && prob < 0.2)
                return "~?NS";
            return "~NS";
        }


        /// <summary>
        /// How well a logistic regression classifies, at a chosen cut-off of the fitted probability, with the receiver operating characteristic curve.
        /// </summary>
        /// <remarks>
        /// A pattern is called positive if its fitted probability is no less than the cut-off, which is a half unless one between 0 and 1 is given.
        /// From the two by two table of called against observed (x_lclass): the sensitivity and specificity, the predictive values, the percentage
        /// correctly classified, and the likelihood ratios of a positive and of a negative call with their confidence intervals (x_lrci).  The output
        /// called negative is the percentage of those called negative who responded; npv is 100 less that.
        /// The curve is drawn from the tables at cut-offs of 0.01 to 1 in steps of 0.01.  Its area is found by the trapezoidal rule, and the cut-off
        /// at which sensitivity plus specificity is greatest is reported.
        /// </remarks>
        public static StepOutput RptLogisticRegressionClassification(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            RequireStableLogisticFit(context);
            int n = context.N;
            double[] fvl = context.FV;
            double[] t = context.T;
            double[] y = context.Y;

            ParameterBag outputParameters = new();
            AddLogisticWarning(context, outputParameters);
            double co = parameters["cutoff"].AsDouble;
            if (co <= 0.0 || co >= 1.0)
                co = 0.5;

            double gamma = parameters["gamma"].AsDouble;
            MathDbl.civ(0, out double zc, gamma, out double zl);
            x_lclass(t, fvl, y, n, out int tp, out int fp, out int fn, out int tn, co);
            outputParameters.AddOutput("tp", tp);
            outputParameters.AddOutput("fp", fp);
            outputParameters.AddOutput("totc", tp + fp);
            outputParameters.AddOutput("fn", fn);
            outputParameters.AddOutput("tn", tn);
            outputParameters.AddOutput("totnoc", tn + fn);
            outputParameters.AddOutput("tote", tp + fn);
            outputParameters.AddOutput("totnoe", fp + tn);
            outputParameters.AddOutput("co", co);
            double a = tp;
            double b = fp;
            double c = fn;
            double d = tn;

            double sns = tp + fn > 0
                ? 100.0 * a / (a + c)
                : Constant.MISSING;
            outputParameters.AddOutput("sens", sns);
            double spe = tn + fp > 0
                ? 100.0 * d / (b + d)
                : Constant.MISSING;
            outputParameters.AddOutput("spec", spe);
            double ppv = tp + fp > 0
                ? 100.0 * a / (a + b)
                : Constant.MISSING;
            outputParameters.AddOutput("positive", ppv);
            double nnv = tn + fn > 0
                ? 100.0 * (1.0 - d / (d + c))
                : Constant.MISSING;
            outputParameters.AddOutput("npv", 100.0 - nnv);
            outputParameters.AddOutput("negative", nnv);
            outputParameters.AddOutput("cc", 100.0 * (a + d) / (a + b + c + d));
            outputParameters.AddOutput("pc", 100.0 * (1.0 - zl));
            double lrpos; double thetal; double thetau;
            if (tp + fn > 0 && fp + tn > 0 && fp > 0 && tp > 0)
            {
                lrpos = a / (a + c) / (b / (b + d));
                x_lrci(b, a, b + d, a + c, zc, out thetal, out thetau);
            }
            else
            {
                lrpos = Constant.MISSING;
                thetal = Constant.MISSING;
                thetau = Constant.MISSING;
            }
            outputParameters.AddOutput("lr_positive", lrpos);
            outputParameters.AddOutput("from_positive", thetal);
            outputParameters.AddOutput("to_positive", thetau);
            double lrneg;
            if (tp + fn > 0 && fp + tn > 0 && tn > 0 && fn > 0)
            {
                lrneg = c / (a + c) / (d / (d + b));
                x_lrci(d, c, b + d, a + c, zc, out thetal, out thetau);
            }
            else
            {
                lrneg = Constant.MISSING;
                thetal = Constant.MISSING;
                thetau = Constant.MISSING;
            }
            outputParameters.AddOutput("lr_negative", lrneg);
            outputParameters.AddOutput("from_negative", thetal);
            outputParameters.AddOutput("to_negative", thetau);
            double xMax = 0.0;
            co = 0.0;
            double cmax = co;
            const int stps = 100;
            double[] ry = new double[stps + 1];
            double[] rx = new double[stps + 1];
            for (int i = 1; i <= stps; i++)
            {
                co += 0.01;
                x_lclass(t, fvl, y, n, out tp, out fp, out fn, out tn, co);
                if (tp + fn > 0 && tn + fp > 0)
                {
                    double sens = tp / (double)(tp + fn);
                    double sec = tn / (double)(tn + fp);
                    ry[i] = sens;
                    rx[i] = 1.0 - sec;
                    if (sens + sec > xMax)
                    {
                        xMax = sens + sec;
                        cmax = co;
                    }
                }
            }
            double auc = MathDbl.trapezoid_xy_roc(rx, ry, 1, stps);
            outputParameters.AddOutput("cmax", cmax);
            outputParameters.AddOutput("area", auc);
            // Don't plot the zeroth element
            rx[0] = Constant.MISSING;
            ry[0] = Constant.MISSING;
            outputParameters.AddOutput("chart", ChartRendererFactory.PrepForLater(ChartType.Xy0To1, new XyOptions(rx, ry, "1-specificity", "sensitivity", string.Empty, false, DataMinMax.XPreset_YPreset)));
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// Bootstrap confidence intervals for the odds ratios of a logistic regression.
        /// </summary>
        /// <remarks>
        /// Each resample draws as many subjects as the data hold, with replacement: a subject falls to a covariate pattern with probability in
        /// proportion to the total of the pattern, and responds with the proportion that responded in it.  The model is fitted to each resample, and
        /// the odds ratios of the fits that succeed are kept.  The interval is the bias-corrected percentile interval: z0 is the normal deviate of
        /// the proportion of the resampled odds ratios that are no more than the one observed, and the limits are the percentiles of the resampled
        /// odds ratios at the normal probabilities of 2 z0 - z and 2 z0 + z.  The mean of the resampled odds ratios leaves out any that is 1000 times
        /// the one observed, or more.  The model is fitted to the data themselves once more at the end.
        /// </remarks>
        public static StepOutput RptLogisticRegressionBootstrap(IProgressBarHost host, ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            RequireStableLogisticFit(context);
            double[] se;
            double[] b = context.B;
            double[] t = context.T;
            double[,] x = context.X;
            double[] y = context.Y;
            double[] fv;
            double[] dr;
            double[] h;
            int n = context.N;
            bool mean = context.DoC;
            string[] labels = context.Labels;
            int p = context.P;
            double[] cov;
            double[] wt = context.WT;
            bool useWeights = context.WEIGHT;
            int rank = context.RANK;
            int df = context.DF;
            int predictors = context.M;
            double dev;

            int j; int i;
            int iq = 0;
            double[] offst;
            string errMsg;

            double gamma = parameters["gamma"].AsDouble;
            MathDbl.civ(0, out double cit, gamma, out double p0);
            bool[] isx = new bool[p + 1];
            double[] ob = new double[p + 1];
            for (j = 1; j <= p; j++)
            {
                isx[j] = true;
                ob[j] = Math.Exp(b[j]);
            }
            int gtot = 0;
            for (j = 1; j <= n; j++)
            {
                gtot += Convert.ToInt32(t[j]);
            }
            int boots = parameters["boots"].AsInt32;
            using IProgressBar progress = host.StartProgress("Bootstrapping " + boots.ToString() + " iterations", true);
            double[,] qo = new double[p + 1, boots + 1];
            double[] theta = new double[p + 1];
            int[] counted = new int[p + 1];
            double[] ql = new double[p + 1];
            double[] qu = new double[p + 1];
            int booted = 0;
            MersenneTwister rng = new();
            for (i = 1; i <= boots; i++)
            {
                if (progress.Update(i / (double)boots))
                    break;

                double[] rndy = new double[n + 1];
                double[] rndt = new double[n + 1];
                double[] rndwt = new double[n + 1];
                for (j = 1; j <= gtot; j++)
                {
                    int pick = Math.Min(gtot, (int)Math.Floor(gtot * rng.NextDouble()) + 1);
                    int pivot = 0;
                    int k;
                    for (k = 1; k <= n; k++)
                    {
                        pivot += Convert.ToInt32(t[k]);
                        if (pick <= pivot)
                        {
                            rndt[k]++;
                            if (rng.NextDouble() <= Convert.ToInt64(y[k]) / (double)Convert.ToInt64(t[k]))
                                rndy[k]++;
                            break;
                        }
                    }
                }
                for (j = 1; j <= n; j++)
                {
                    if (rndy[j] == 0.0)
                        rndy[j] = Constant.EPSNEG;
                    if (rndy[j] == rndt[j])
                        rndy[j] = rndy[j] - Constant.EPSNEG;
                    if (rndt[j] == 0.0)
                        rndwt[j] = 0.0;
                    else
                        rndwt[j] = wt[j];
                }
                b = new double[p + 1];
                se = new double[p + 1];
                cov = new double[(int)Math.Floor((double)p * (p + 1) / 2) + 1];
                fv = new double[n + 1];
                dr = new double[n + 1];
                h = new double[n + 1];
                offst = new double[n + 1];
                bool iweight = true;
                errMsg = string.Empty;
                Regress1.X_Logistic_Regression(mean, false, iweight, n, x, predictors, isx, p, rndy, rndt, rndwt, out dev, ref df, b, ref rank, se, cov, Constant.CONVERGENCE, 50, fv, dr, h, offst, out int fault, ref errMsg);
                if (fault == 0)
                {
                    booted++;
                    for (j = 1; j <= p; j++)
                    {
                        qo[j, booted] = Math.Exp(b[j]);
                        if (qo[j, booted] < 1000.0 * ob[j])
                        {
                            theta[j] += qo[j, booted];
                            counted[j]++;
                        }
                    }
                }
            }

            // In the case of the bootstrap not running to its full iterations because the user cancelled, present results as far as it's got (#669)
            boots = i - 1;
            if (booted == 0)
                throw new TemplateOperationCancelledException("No limits can be given: the model could not be fitted to any of the re-samples.", "Logistic Regression");

            ParameterBag outputParameters = new();
            AddLogisticWarning(context, outputParameters);

            for (j = 1; j <= p; j++)
                theta[j] = counted[j] == 0 ? Constant.MISSING : theta[j] / counted[j];
            for (j = 1; j <= p; j++)
            {
                if (context.LogisticUnavailable[j]) continue;
                double[] qq = new double[booted + 1];
                int ctr = 0;
                for (i = 1; i <= booted; i++)
                {
                    qq[i] = qo[j, i];
                    if (qq[i] <= ob[j] * (1.0 + 1e-7))   // a re-sample with the counts of the data has the same estimate but for the last figures
                        ctr += 1;
                }
                Array.Sort(qq, 1, booted);
                double z0 = ctr / (double)booted;
                z0 = PDF.gauinv(z0);
                double p1 = PDF.alnorm(2.0 * z0 - cit);
                double p2 = PDF.alnorm(2.0 * z0 + cit);
                ql[j] = qq[Convert.ToInt32((booted - 1) * p1) + 1];
                qu[j] = qq[Convert.ToInt32((booted - 1) * p2) + 1];
            }
            outputParameters.AddOutput("boots", booted);
            if (boots != booted)
                outputParameters.AddOutput("warn", ", warning: " + (boots - booted).ToString() + " re-samples were dropped because they caused error in the regression");
            outputParameters.AddOutput("pc", 100 * (1.0 - p0));
            if (mean)
                iq = 1;
            List<ParameterBag> parametersList = new();
            outputParameters.AddOutput("*parameters", parametersList);
            for (i = 1; i <= p; i++)
            {
                ParameterBag parametersParameters = new();
                parametersList.Add(parametersParameters);
                string q = i == 1 && mean
                    ? "Constant"
                    : labels[i - iq];
                parametersParameters.AddOutput("par", q);
                if (context.LogisticUnavailable[i])
                {
                    foreach (string field in new[] { "obs", "bias", "lci", "uci" })
                        parametersParameters.AddOutput(field, Constant.MISSING);
                    continue;
                }
                if (context.Se[i] == 0.0)
                {
                    //  an aliased column has no odds ratio: its row is marked as in the main report, not shown as 1 (1 to 1)
                    parametersParameters.AddOutput("obs", "* error: drop this variable *");
                    if (i > 1 || !mean)
                    {
                        parametersParameters.AddOutput("bias", Constant.MISSING);
                        parametersParameters.AddOutput("lci", Constant.MISSING);
                        parametersParameters.AddOutput("uci", Constant.MISSING);
                    }
                    continue;
                }
                static double Finite(double value) => double.IsFinite(value) ? value : Constant.MISSING;
                parametersParameters.AddOutput("obs", Finite(ob[i]));
                if (i > 1 || !mean)
                {
                    parametersParameters.AddOutput("bias", theta[i] == Constant.MISSING || !double.IsFinite(ob[i]) ? Constant.MISSING : theta[i] - ob[i]);
                    parametersParameters.AddOutput("lci", Finite(ql[i]));
                    parametersParameters.AddOutput("uci", Finite(qu[i]));
                }
            }
            //  recalculate full model
            b = new double[p + 1];
            se = new double[p + 1];
            cov = new double[(int)Math.Floor((double)p * (p + 1) / 2) + 1];
            fv = new double[n + 1];
            dr = new double[n + 1];
            h = new double[n + 1];
            offst = new double[n + 1];
            errMsg = string.Empty;
            Regress1.X_Logistic_Regression(mean, false, useWeights, n, x, predictors, isx, p, y, t, wt, out dev, ref df, b, ref rank, se, cov, Constant.CONVERGENCE, 50, fv, dr, h, offst, out int _, ref errMsg);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// For chosen values of the predictors: the probability of response that a logistic regression predicts, with its confidence interval.
        /// </summary>
        /// <remarks>
        /// The logit is x'b and its variance x'Cx, C being the covariance matrix of the coefficients, which is held packed: element (j, i), i no more
        /// than j, is at j(j - 1)/2 + i.  The limits are found for the logit and taken back to probabilities.  The values offered at first are those of
        /// x_prep_interlr; if they are left as they are the result is marked as the least squares mean.
        /// </remarks>
        public static StepOutput RptLogisticRegressionPrediction(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            double[] b = context.B;
            int p = context.P;
            string[] labels = context.Labels;
            double[] covariance = context.Covariance;
            bool DoC = context.DoC;

            int iq;

            ParameterBag outputParameters = new();
            AddLogisticWarning(context, outputParameters);
            double[] newx = new double[p + 1];
            bool lsqmean = true;
            if (DoC)
            {
                iq = 1;
                newx[1] = 1.0;
            }
            else
            {
                iq = 0;
            }
            DataFrame candidatePredictors = parameters["candidatePredictors"].AsDataFrame;
            //  Predictors are guaranteed to be in the same order as the labels
            StringVariable valueVariable = (StringVariable)candidatePredictors.Variables[1];
            DoubleVariable oldValueVariable = (DoubleVariable)candidatePredictors.Variables[2];
            // A blank or non-numeric predictor arrives as MISSING (a huge negative number). The prediction is then missing too:
            // PFromLogit would otherwise turn the resulting logit into a confident 0 or 1.
            bool missingPredictor = context.LogisticUnstable;
            // The ith predictor sits at i + iq: after the constant when there is one, first when there is not. It was written
            // to i + 1 whatever the model, so a model without an intercept ran off the end of newx and the prediction stopped
            // with an error.
            for (int i = 1; i <= p - iq; i++)
            {
                newx[i + iq] = Parsing.Cdbl_Txt(valueVariable.Data[i - 1]);
                if (newx[i + iq] == Constant.MISSING || double.IsNaN(newx[i + iq]) || double.IsInfinity(newx[i + iq]))
                    missingPredictor = true;
                if (newx[i + iq] != oldValueVariable.Data[i - 1])
                    lsqmean = false;
            }
            double newy = 0.0;
            for (int i = 1; i <= p; i++)
            {
                // A zero multiplier does not require the unbounded coefficient.
                if (context.LogisticUnavailable[i] && newx[i] != 0.0)
                    missingPredictor = true;
                newy += newx[i] * b[i];
            }
            double gamma = parameters["gamma"].AsDouble;
            MathDbl.civ(0, out double cit, gamma, out double P0);
            List<ParameterBag> predictorsList = new();
            outputParameters.AddOutput("*predictors", predictorsList);
            for (int i = 1; i <= p - iq; i++)
            {
                ParameterBag predictorsParameters = new();
                predictorsList.Add(predictorsParameters);
                predictorsParameters.AddOutput("xtitle", labels[i]);
                predictorsParameters.AddOutput("x", newx[i + iq]);
            }
            //  sd of Y from covariance matrix as sqr(xVx')
            double sey = 0.0;
            for (int j = 1; j <= p; j++)
            {
                double s = 0.0;
                for (int i = 1; i <= p; i++)
                {
                    // unpack the upper triangular packed form of the covariance matrix
                    int ii;
                    int jj;
                    if (j >= i)
                    {
                        jj = j;
                        ii = i;
                    }
                    else
                    {
                        jj = i;
                        ii = j;
                    }
                    s += covariance[(int)Math.Floor((double)jj * (jj - 1) / 2 + ii)] * newx[i];
                }
                sey += s * newx[j];
            }
            double lcl, ucl;
            if (sey >= 0.0)
            {
                sey = Math.Sqrt(sey);
                double cl = cit * sey;
                lcl = newy - cl;
                ucl = newy + cl;
                //  transform to outcome probability scale
                newy = PFromLogit(newy);
                lcl = PFromLogit(lcl);
                ucl = PFromLogit(ucl);
            }
            else
            {
                newy = PFromLogit(newy);
                lcl = Constant.MISSING;
                ucl = Constant.MISSING;
            }
            if (missingPredictor)
            {
                newy = Constant.MISSING;
                lcl = Constant.MISSING;
                ucl = Constant.MISSING;
            }
            outputParameters.AddOutput("y", newy);
            if (lsqmean)
                outputParameters.AddOutput("msg", "  (regression mean)");
            outputParameters.AddOutput("pc", 100 * (1.0 - P0));
            outputParameters.AddOutput("from", lcl);
            outputParameters.AddOutput("to", ucl);
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The confidence limits of the ratio of two proportions, (x1 / n1) / (x0 / n0), such as a likelihood ratio.
        /// </summary>
        /// <remarks>
        /// The limits start from those of the log of the ratio with a half added to each count.  Each is then moved, by steps of interpolation on
        /// the log of the ratio, until the score statistic for the ratio (x_lrz) is the normal deviate zc in size, to within 1e-8, or 5000 steps have
        /// been made.
        /// </remarks>
        private static void x_lrci(double fp, double tp, double column2total, double column1total, double zc, out double thetal, out double thetau)
        {
            double lastz = 0;

            double x0 = fp;
            double x1 = tp;
            double n0 = column2total;
            if (n0 == x0)
                n0 += 0.5;
            double n1 = column1total;
            if (n1 == x1)
                n1 += 0.5;
            double uhat = 1.0 / (x1 + 0.5) + 1.0 / (x0 + 0.5) - 1.0 / (n0 + 0.5) - 1.0 / (n1 + 0.5);
            double n = n0 + n1;
            double logthetahat = Math.Log((x1 + 0.5) / (n1 + 0.5)) - Math.Log((x0 + 0.5) / (n0 + 0.5));
            thetau = Math.Exp(logthetahat) * Math.Exp(zc * Math.Sqrt(uhat));
            thetal = Math.Exp(logthetahat) * Math.Exp(-zc * Math.Sqrt(uhat));
            for (int i = 1; i <= 2; i++)
            {
                double za2 = zc;
                double temptheta1 = i == 1 ? thetau : thetal;
                double temptheta2 = 0.9 * temptheta1;
                double ztemp1 = x_lrz(temptheta1, out _, out _, out _, n, n0, n1, x0, x1);
                double diff1 = Math.Abs(za2 - Math.Abs(ztemp1));
                double ztemp2 = x_lrz(temptheta2, out _, out _, out _, n, n0, n1, x0, x1);
                double diff2 = Math.Abs(za2 - Math.Abs(ztemp2));
                x_lrdiff(diff1, diff2, out double theta1, out double theta0, temptheta1, temptheta2, out double z1, out double z0, ztemp1, ztemp2, out double zcritical);
                int cnt = 0;
                double theta2;
                do
                {
                    if (i == 1)
                        za2 = -zc;
                    theta2 = Math.Exp(Math.Log(theta0) + (za2 - z0) / (z1 - z0) * Math.Log(theta1 / theta0));
                    temptheta1 = theta1;
                    temptheta2 = theta2;
                    ztemp2 = x_lrz(temptheta2, out _, out _, out _, n, n0, n1, x0, x1);
                    ztemp1 = z1;
                    diff1 = Math.Abs(za2 - ztemp1);
                    diff2 = Math.Abs(za2 - ztemp2);
                    x_lrdiff(diff1, diff2, out theta1, out theta0, temptheta1, temptheta2, out z1, out z0, ztemp1, ztemp2, out zcritical);
                    cnt += 1;
                    if (cnt > 5000)
                        break;
                    if (zcritical == lastz && zcritical < 0.001)
                        break;
                    lastz = zcritical;
                }
                while (!(zcritical < 0.00000001));
                if (i == 1)
                    thetau = theta2;
                else
                    thetal = theta2;
            }
        }

        /// <summary>
        /// For a given ratio theta of two proportions, the estimate of the second proportion that is most likely: the root of a p^2 + b p + c = 0 for
        /// which both p and theta p are proportions.
        /// </summary>
        private static double x_lrptilde(double theta, double a, double b, double C)
        {
            double pest1 = (-b + Math.Sqrt(b * b - 4.0 * a * C)) / 2.0 / a;
            double pest2 = (-b - Math.Sqrt(b * b - 4.0 * a * C)) / 2.0 / a;
            if (pest1 > 1.0 || pest1 < 0.0)
                return pest2;
            if (pest2 > 1.0 || pest2 < 0.0)
                return pest1;
            if (pest1 * theta > 1.0 || pest1 * theta < 0.0)
                return pest2;
            return pest1;
        }

        /// <summary>
        /// The score statistic for a given ratio of two proportions: how far the first count is from what the ratio would have it, over its standard
        /// error, both taken at the proportions that are most likely given the ratio (x_lrptilde).
        /// </summary>
        private static double x_lrz(double thetaHat, out double a, out double b, out double c, double n, double n0, double n1, double x0, double x1)
        {

            a = n * thetaHat;
            b = -((x0 + n1) * thetaHat + x1 + n0);
            c = x0 + x1;
            double p0tilde = x_lrptilde(thetaHat, a, b, c);
            double p1tilde = p0tilde * thetaHat;
            double q0tilde = 1.0 - p0tilde;
            double q1tilde = 1.0 - p1tilde;
            double utilde = q0tilde / (n0 * p0tilde) + q1tilde / (n1 * p1tilde);
            double vtilde = 1.0 / utilde;
            return (x1 - n1 * p1tilde) / q1tilde / Math.Sqrt(vtilde);
        }

        /// <summary>
        /// The probability that goes with a logit, 1 / (1 + exp(-x)), arranged so that the exponential is never of a large positive number.
        /// </summary>
        private static double PFromLogit(double x)
        {
            if (x == Constant.MISSING || double.IsNaN(x))
                return Constant.MISSING;
            // Each branch exponentiates a non-positive number, so neither tail overflows; a logit of exactly zero is a
            // probability of one half, which this function used to return as missing.
            if (x >= 0.0)
                return 1.0 / (1.0 + Math.Exp(-x));
            double y = Math.Exp(x);
            return y / (1.0 + y);
        }

        /// <summary>
        /// The two by two table of classification at the cut-off co.
        /// </summary>
        /// <remarks>
        /// A pattern whose fitted probability is no less than co is called positive: those in it who responded are true positives, and the others
        /// false positives.  Of a pattern that is called negative, those who did not respond are true negatives, and those who did false negatives.
        /// </remarks>
        private static void x_lclass(double[] t, double[] fvl, double[] y, int N, out int tp, out int fp, out int fn, out int tn, double co)
        {
            // updated 15 Aug 2001
            tp = 0;
            fn = 0;
            fp = 0;
            tn = 0;
            //  a=true positives TP, b=false positives FP, c=false negatives FN, d=true negatives TN
            //  sens = a/(a+c), spec = d/(b+d)
            for (int j = 1; j <= N; j++)
            {
                double P = fvl[j] / t[j];
                int obsTot = Convert.ToInt32(t[j]);
                int obsPos = Convert.ToInt32(y[j]);
                int obsNeg = obsTot - obsPos;
                if (P >= co)
                {
                    tp += obsPos;
                    fp += obsNeg;
                }
                else
                {
                    tn += obsNeg;
                    fn += obsPos;
                }
            }
        }

        /// <summary>
        /// Puts two trial values of the ratio, and their statistics, in order: theta1 and z1 are those of the trial that is nearer the target, and
        /// zcritical is how far it is from it.
        /// </summary>
        private static void x_lrdiff(double diff1, double diff2, out double theta1, out double theta0, double temptheta1, double temptheta2, out double z1, out double z0, double ztemp1, double ztemp2, out double zcritical)
        {
            if (diff1 < diff2)
            {
                theta1 = temptheta1;
                theta0 = temptheta2;
                z1 = ztemp1;
                z0 = ztemp2;
                zcritical = diff1;
            }
            else
            {
                theta0 = temptheta1;
                theta1 = temptheta2;
                z0 = ztemp1;
                z1 = ztemp2;
                zcritical = diff2;
            }
        }

        /// <summary>
        /// The table of values that is offered for a prediction from a logistic regression.
        /// </summary>
        /// <remarks>
        /// For each predictor its mean over the patterns; or, if it takes no more than two values, a half; or, if it takes no more than two values
        /// and its label has a bracket in it, as the dummy variables of a classifier have, one over a number that is one more than the number of
        /// labels that share what comes before the bracket.
        /// </remarks>
        private static DataFrame x_prep_interlr(MultipleLinearRegressionContext context)
        {
            int iq = context.DoC ? 1 : 0;

            DataFrame frame = new();
            StringVariable keyVariable = new() { Title = "Name" };
            frame.Variables.Add(keyVariable);
            StringVariable valueVariable = new() { Title = "Value" };
            frame.Variables.Add(valueVariable);
            DoubleVariable oldValueVariable = new() { Title = "Old value" };
            frame.Variables.Add(oldValueVariable);

            for (int j = 1; j <= context.P - iq; j++)
            {
                double mu = 0.0;
                double a = context.X[1, j];
                double b = Constant.MISSING;
                bool bin = true;
                for (int i = 1; i <= context.N; i++)
                {
                    double z = context.X[i, j];
                    if (z != Constant.MISSING)
                    {
                        mu += z;
                        if (z != a)
                        {
                            if (z != b)
                            {
                                if (b == Constant.MISSING)
                                    b = z;
                                else
                                    bin = false;
                            }
                        }
                    }
                }
                if (bin)
                {
                    string t = context.Labels[j];
                    int px = t.IndexOf("(", StringComparison.Ordinal) + 1;
                    if (px == 0)
                    {
                        mu = 0.5;
                    }
                    else
                    {
                        //  Deal with multiple predictors with the same name - stored as name(...
                        int k = 1;
                        t = t.Substring(0, px - 1);
                        for (int i = 1; i < context.Labels.Length; i++)
                            if (null != context.Labels[i] && context.Labels[i].Contains(t))
                                k++;
                        mu = 1.0 / k;
                    }
                }
                else
                {
                    mu /= context.N;
                }
                keyVariable.SetData(j - 1, context.Labels[j]);
                valueVariable.SetData(j - 1, mu.ToString());
                oldValueVariable.SetData(j - 1, Parsing.Cdbl_Txt(mu.ToString()));
            }
            return frame;
        }

        /// <summary>
        /// The report of a Poisson regression.
        /// </summary>
        /// <remarks>
        /// Reads the counts, the predictors, the exposure (person-time) if there is one, whose logarithm is the offset of the model, and the weights
        /// if there are any.  Records with a missing value, or with an exposure that is not positive, are left out, with a warning.  The model with a
        /// constant only is fitted first, for the deviance and the log likelihood against which the model is judged, and then the model itself
        /// (X_Poisson_Regression in Regress1.cs).  Reported: the deviance and the fall in deviance, with their P from chi-square, and each
        /// coefficient with its z and P and as an incidence rate ratio, exp(b), with a confidence interval exp(b -/+ z se).
        /// </remarks>
        public static StepOutput RptPoissonRegression(IFormatting host, ParameterBag parameters)
        {
            bool ptime = "true".Equals(parameters["has-exposure"].AsString);
            bool weighted = parameters["weights"].AsBoolean && parameters.ContainsKey("weight") && parameters["weight"] != null;
            bool intercept = parameters["intercept"].AsBoolean;

            DataFrame responseFrame = parameters["response"].AsDataFrame;
            DoubleVariable responseVariable = (DoubleVariable)responseFrame.Variables[0];
            int rows = parameters.RowsWithData("response", "exposure", "weight", "predictors");
            double[] y = new double[rows + 1];
            double[] t = new double[rows + 1];
            double[] weight = new double[rows + 1];
            for (int c = 1; c <= rows; c++)
                y[c] = responseVariable.Data[c - 1];

            string exposureTitle = "exposure";
            if (ptime)
            {
                DataFrame exposureFrame = parameters["exposure"].AsDataFrame;
                DoubleVariable exposureVariable = (DoubleVariable)exposureFrame.Variables[0];
                exposureTitle = exposureVariable.Title;
                for (int c = 1; c <= rows; c++)
                    t[c] = exposureVariable.Data[c - 1];
            }

            if (weighted)
            {
                DataFrame weightFrame = parameters["weight"].AsDataFrame;
                DoubleVariable weightVariable = (DoubleVariable)weightFrame.Variables[0];
                for (int c = 1; c <= rows; c++)
                    weight[c] = weightVariable.Data[c - 1];
            }

            DataFrame predictorsFrame = parameters["predictors"].AsDataFrame;
            // Store the predictors
            int prd = predictorsFrame.VariableCount;
            double[,] x = new double[rows + 1, prd + 1];
            for (int c = 1; c <= prd; c++)
            {
                DoubleVariable v = (DoubleVariable)predictorsFrame.Variables[c - 1];
                for (int r = 1; r <= rows; r++)
                {
                    x[r, c] = v.Data[r - 1];
                    if (x[r, c] == Constant.MISSING)
                        weight[r] = Constant.MISSING;
                }
            }

            //  Copy down the remaining observations
            int targetRow = 1;
            int zeroWeightRows = 0;
            int[] rowOf = new int[rows + 1];   //  the row of the data, from 0, of each that is left
            for (int sourceRow = 1; sourceRow <= rows; sourceRow++)
            {
                bool OK = y[sourceRow] != Constant.MISSING;
                if (t[sourceRow] == Constant.MISSING)
                    OK = false;
                if (weighted && weight[sourceRow] == Constant.MISSING)
                    OK = false;
                if (ptime && t[sourceRow] <= 0.0)
                    OK = false;
                for (int pred = 1; pred <= prd; pred++)
                {
                    if (x[sourceRow, pred] == Constant.MISSING)
                        OK = false;
                }
                if (weighted && weight[sourceRow] != Constant.MISSING && weight[sourceRow] < 0.0)
                    throw new TemplateOperationCancelledException("Weights must not be negative.", "Poisson regression");
                if (OK && weighted && weight[sourceRow] == 0.0)
                {
                    zeroWeightRows++;
                    OK = false;
                }
                if (OK)
                {
                    rowOf[targetRow] = sourceRow - 1;
                    //  This row is valid; if necessary, copy it down to our current target row
                    if (sourceRow != targetRow)
                    {
                        y[targetRow] = y[sourceRow];
                        if (ptime)
                            t[targetRow] = t[sourceRow];
                        if (weighted)
                            weight[targetRow] = weight[sourceRow];
                        for (int pred = 1; pred <= prd; pred++)
                            x[targetRow, pred] = x[sourceRow, pred];
                    }
                    targetRow++;
                }
            }
            // Without prior weights each observation has a weight of 1
            if (!weighted)
                Array.Fill(weight, 1.0);
            //  At this point, y, pt, wt and x contain valid data from row 1 to row targetrow - 1 inclusive
            // int ctr = 0; 
            string warn;
            const int maxit = 200;
            int rank = 0; int df = 0;
            double deviance = 0; double devx; double llx;
            int records = rows;
            int[] rxi = new int[1 + 1];
            int predictors = prd;
            int p = predictors;
            bool mean = intercept;
            if (mean)
                p++;
            string[] labels = new string[p + 1];
            labels[0] = responseVariable.Title;
            for (int j = 1; j <= prd; j++)
                labels[j] = predictorsFrame.Variables[j - 1].Title;
            ParameterBag outputParameters = new();
            IList<ParameterBag> warnList = new List<ParameterBag>();
            outputParameters.AddOutput("*warn", warnList);
            if (records != targetRow - 1)
            {
                int missingRows = records - (targetRow - 1) - zeroWeightRows;
                if (missingRows > 0)
                    AddDropWarning(warnList, missingRows);
                if (zeroWeightRows > 0)
                    warnList.Add(new ParameterBag("warn", new FilledStringParameter(FilledParameterDirection.Output, zeroWeightRows.ToString() + " observations with zero prior weight were not used.")));
                records = targetRow - 1;
            }
            if (records == 0)
                throw new TemplateOperationCancelledException("No complete observations with positive prior weight.", "Poisson regression");
            if (p > records)
                throw new TemplateOperationCancelledException("More parameters than complete observations with positive prior weight.", "Poisson regression");
            bool use_offset = ptime;
            // The intercept-only Poisson rate is the weighted number of
            // events divided by the weighted exposure. An iterative null fit
            // may still be far from this answer at the iteration limit.
            int idfx = records - 1;
            llx = devx = Constant.MISSING;
            double[] fit = new double[records + 1];
            double[] offset = new double[records + 1];
            if (use_offset)
                for (int j = 1; j <= records; j++)
                    offset[j] = Math.Log(t[j]);
            if (mean)
            {
                double events = 0, exposure = 0;
                for (int j = 1; j <= records; j++)
                {
                    double w = weighted ? weight[j] : 1;
                    events += w * y[j];
                    exposure += w * (use_offset ? t[j] : 1);
                }
                if (events > 0)
                {
                    double logRate = Math.Log(events) - Math.Log(exposure);
                    devx = 0;
                    for (int j = 1; j <= records; j++)
                    {
                        double flag = 0;
                        fit[j] = Math.Exp(logRate + offset[j]);
                        devx += (weighted ? weight[j] : 1) * Regress1.PoissonDeviance(fit[j], y[j], ref flag);
                        if (flag < 0 || !double.IsFinite(devx))
                            throw new TemplateOperationCancelledException("The intercept-only model is outside the numerical range.", "Poisson regression");
                    }
                    llx = x_loglik_p(weighted, records, weight, y, fit);
                }
            }
            //  calculate full model
            bool[] selectX = new bool[p + 1];
            for (int j = 1; j <= p; j++)
                selectX[j] = true;
            double[] beta = new double[p + 1];
            double[] se_beta = new double[records + 1];
            double[] covariance = new double[(int)Math.Floor((double)p * (p + 1) / 2) + 1];
            double[] residual = new double[records + 1];
            double[] leverage = new double[records + 1];
            string err_msg = string.Empty;
            int fault;
            Regress1.X_Poisson_Regression(mean, use_offset, weighted, records, x, predictors, selectX, p, y, t, weight, ref deviance, ref df, beta, ref rank, se_beta, covariance, Constant.CONVERGENCE, maxit, fit, residual, leverage, offset, out fault, ref err_msg);
            if (fault != 0 && fault != 3)
                throw new TemplateOperationCancelledException(err_msg, "Poisson regression");

            // A saturated fit also returns 3, but has no iteration or rank warning.
            bool unstable = fault == 3 && err_msg.Length > 0;
            string fitWarning = unstable ? err_msg.TrimEnd('.') + ". Do not rely on the goodness-of-fit or likelihood ratio tests." : null;
            if (unstable)
                warnList.Add(new ParameterBag("warn", new FilledStringParameter(FilledParameterDirection.Output, Formatting.WRNCOLON + fitWarning)));
            bool[] unbounded = Regress1.UnboundedGlmCoefficients(mean, weighted, records, x, predictors, selectX, p, y, null, weight, fit, covariance);
            string separation = AddInfiniteCoefficientWarning(warnList, unbounded, labels, se_beta, mean, "when a group has no events",
                !unstable && mean && idfx > df && devx != Constant.MISSING);
            if (separation != null)
                fitWarning = unstable ? fitWarning + " " + separation : separation;
            else
                AddBoundaryNote(warnList, weighted ? weight : null, records, fit, null, "a fitted count of 0");
            // A failed iteration has no final estimates. If a loss of rank is
            // confined to separated terms, keep the estimable coefficients.
            if (unstable && (err_msg != Regress1.RankChanged || separation == null))
                Array.Fill(unbounded, true, 1, p);
            if (rank != p)
                AddGlmAliasWarning(warnList, labels, se_beta, p, mean);
            if (df <= 0)
                warnList.Add(new ParameterBag("warn", new FilledStringParameter(FilledParameterDirection.Output, Formatting.WRNCOLON + "saturated model (all degrees of freedom used, can't assess goodness of fit)")));

            double GAMMA = parameters["gamma"].AsDouble;
            MathDbl.civ(0, out double cit, GAMMA, out double P0);
            outputParameters.AddOutput("pc", 100 * (1.0 - P0));

            outputParameters.AddOutput("dev", deviance);
            outputParameters.AddOutput("df_dev", df);
            double prob = !unstable && df > 0 ? PDF.chivalp(deviance, df) : Constant.MISSING;
            outputParameters.AddOutput("p_dev", prob);
            warn = !unstable && df > 0 && prob < 0.05 ? Formatting.ASTERISK : string.Empty;
            outputParameters.AddOutput("w", warn);
            double x2dev = Fall(devx, deviance);
            if (x2dev < 0.0)
                x2dev = Constant.MISSING;
            outputParameters.AddOutput("x2", x2dev);
            outputParameters.AddOutput("df_x2", Math.Max(0, idfx - df));
            outputParameters.AddOutput("p_x2",
                !unstable && mean && idfx > df && x2dev != Constant.MISSING
                    ? PDF.chivalp(x2dev, idfx - df)
                    : Constant.MISSING);
            IList<ParameterBag> predList = new List<ParameterBag>();
            outputParameters.AddOutput("*pred", predList);
            for (int i = 1; i <= p; i++)
            {
                if (se_beta[i] == 0)
                    prob = Constant.MISSING;
                else
                    prob = 2.0 * (1.0 - PDF.alnorm(Math.Abs(beta[i] / se_beta[i])));
                ParameterBag predParameters = new();
                predList.Add(predParameters);
                if (mean)
                {
                    predParameters.AddOutput("lab", i == 1 ? "Intercept" : labels[i - 1]);
                    predParameters.AddOutput("idx", i - 1);
                }
                else
                {
                    predParameters.AddOutput("lab", labels[i]);
                    predParameters.AddOutput("idx", i);
                }
                if (unbounded[i])
                {
                    foreach (string field in new[] { "res", "z", "p", "irr", "lci", "uci" })
                        predParameters.AddOutput(field, Constant.MISSING);
                    continue;
                }
                predParameters.AddOutput("res", beta[i]);
                double z;
                if (se_beta[i] == 0.0)
                {
                    z = Constant.MISSING;
                    predParameters.AddOutput("z", z);
                    predParameters.AddOutput("p", "* error: drop this variable *");
                }
                else
                {
                    z = beta[i] / se_beta[i];
                    predParameters.AddOutput("z", z);
                    predParameters.AddOutput("p", prob);
                }

                double rr = Formatting.SafeExp(beta[i]);
                double lci;
                double uci;
                if (rr != Constant.MISSING)
                {
                    lci = Formatting.SafeExp(beta[i] - se_beta[i] * cit);
                    uci = Formatting.SafeExp(beta[i] + se_beta[i] * cit);
                }
                else
                {
                    lci = Constant.MISSING;
                    uci = Constant.MISSING;
                }
                predParameters.AddOutput("irr", rr);
                predParameters.AddOutput("lci", lci);
                predParameters.AddOutput("uci", uci);
            }
            string tx = "log ";
            tx += labels[0].Length > 0
                ? labels[0]
                : "Y";
            if (use_offset)
            {
                tx += " [offset log(" + (exposureTitle.Length > 0 ? exposureTitle : "exposure") + ")]";   //  the exposure variable (the first predictor had been named here)
            }
            tx += " = ";
            int written = 0;
            for (int j = 1; j <= p; j++)
            {
                if (rank < p && se_beta[j] == 0) continue;
                if (written++ > 0 && beta[j] >= 0.0)
                    tx += "+";
                tx += host.RoundU(beta[j]);
                string Q = mean
                    ? (j > 1 ? labels[j - 1] : " ")
                    : labels[j];
                tx += Q.Length == 0
                    ? " X" + j.ToString()
                    : " " + Q + " ";
            }
            outputParameters.AddOutput("logit", fitWarning != null ? "The fitted equation is unavailable. See the model warnings."
                : written == 0 ? tx + "0" : tx);

            MultipleLinearRegressionContext context = new()
            {
                PoissonFitWarning = fitWarning,
                PoissonUnavailable = unbounded,
                PoissonUnstable = unstable,
                B = beta,
                Covariance = covariance,
                DEV = deviance,
                DEVX = devx,
                DF = df,
                DFX = idfx,
                DoC = mean,
                M = predictors,
                FV = fit,
                H1 = leverage,
                Labels = labels,
                LLX = llx,
                N = records,
                RowOf = rowOf,
                Rows = rows,
                P = p,
                R = residual,
                RANK = rank,
                RXI = rxi,
                Se = se_beta,
                T = t,
                WEIGHT = weighted,
                WT = weight,
                X = x,
                Y = y
            };
            RecordPoissonWarning(context, outputParameters);
            outputParameters.AddInput("context", context.StripForOutput());
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The fit and the residuals of each record of a Poisson regression, and the covariances of the coefficients.
        /// </summary>
        /// <remarks>
        /// With mu the fitted count, w the prior weight and h the leverage: the Freeman-Tukey residual is
        /// sqrt(w) (sqrt(y) + sqrt(y + 1) - sqrt(4 mu + 1)); the Pearson residual is (y - mu) sqrt(w) / sqrt(mu); and the standardised Pearson
        /// residual is that over sqrt(1 - h).
        /// </remarks>
        public static StepOutput RptPoissonRegressionFit(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            double[] t = context.T;
            double[] y = context.Y;
            double[] fvl = context.FV;
            double[] dr = context.R;
            double[] hi = context.H1;
            int nx = context.N;
            bool DoC = context.DoC;
            string[] labels = context.Labels;
            int P = context.P;
            double[] covariance = context.Covariance;
            double[] wt = context.WT;
            bool Weight = context.WEIGHT;
            double[,] x = context.X;

            double ww;

            ParameterBag outputParameters = new();
            AddPoissonFitWarning(parameters, outputParameters);
            List<ParameterBag> predictorsList = new();
            outputParameters.AddOutput("*predictors", predictorsList);
            for (int i = 1; i <= labels.Length - 2; i++)
            {
                ParameterBag predictorsParameters = new();
                predictorsList.Add(predictorsParameters);
                predictorsParameters.AddOutput("lab", labels[i]);
            }
            List<ParameterBag> predictorValuesList = new();
            outputParameters.AddOutput("*predictorValues", predictorValuesList);
            for (int j = 1; j <= nx; j++)
            {
                ParameterBag predictorValuesParameters = new();
                predictorValuesList.Add(predictorValuesParameters);
                predictorValuesParameters.AddOutput("idx", context.RowOf[j] + 1);
                List<ParameterBag> predictorsList2 = new();
                predictorValuesParameters.AddOutput("*pred", predictorsList2);
                for (int i = 1; i <= labels.Length - 2; i++)
                {
                    ParameterBag predictorsParameters = new();
                    predictorsList2.Add(predictorsParameters);
                    predictorsParameters.AddOutput("val", x[j, i]);
                }
            }

            IList<ParameterBag> eventsList = new List<ParameterBag>();
            outputParameters.AddOutput("*events", eventsList);
            for (int i = 1; i <= nx; i++)
            {
                ParameterBag eventsParameters = new();
                eventsList.Add(eventsParameters);
                eventsParameters.AddOutput("idx", context.RowOf[i] + 1);
                eventsParameters.AddOutput("obs", y[i]);
                eventsParameters.AddOutput("fit", fvl[i]);
                eventsParameters.AddOutput("iro", t[i] != 0.0 ? y[i] / t[i] : Constant.MISSING);
                eventsParameters.AddOutput("ire", t[i] != 0.0 ? fvl[i] / t[i] : Constant.MISSING);
            }

            IList<ParameterBag> residualsList = new List<ParameterBag>();
            outputParameters.AddOutput("*residuals", residualsList);
            for (int i = 1; i <= nx; i++)
            {
                ParameterBag residualsParameters = new();
                residualsList.Add(residualsParameters);
                residualsParameters.AddOutput("idx", context.RowOf[i] + 1);
                residualsParameters.AddOutput("yr", y[i] - fvl[i]);
                ww = Weight ? wt[i] : 1.0;
                double ftr = fvl[i] == 0 && y[i] == 0 ? 0 : fvl[i] <= 0.0
                    ? Constant.MISSING
                    : Math.Sqrt(y[i]) * Math.Sqrt(ww) + Math.Sqrt(y[i] + 1.0) * Math.Sqrt(ww) - Math.Sqrt(4.0 * fvl[i] + 1.0) * Math.Sqrt(ww);
                residualsParameters.AddOutput("ftr", ftr);
                residualsParameters.AddOutput("dev", dr[i]);
            }

            IList<ParameterBag> pearsonList = new List<ParameterBag>();
            outputParameters.AddOutput("*pearson", pearsonList);
            for (int i = 1; i <= nx; i++)
            {
                ParameterBag pearsonParameters = new();
                pearsonList.Add(pearsonParameters);
                pearsonParameters.AddOutput("idx", context.RowOf[i] + 1);
                ww = Weight ? wt[i] : 1;
                double xi = PoissonPearsonContribution(y[i], fvl[i]);
                pearsonParameters.AddOutput("res", xi);
                pearsonParameters.AddOutput("lev", hi[i]);
                // IEB July 2009
                double xis;
                if (fvl[i] == 0.0)
                {
                    xis = y[i] == 0 && !IsFittedExactly(hi[i]) ? 0 : Constant.MISSING;
                }
                else
                {
                    xi = (y[i] - fvl[i]) * Math.Sqrt(ww) / Math.Sqrt(fvl[i]);
                    xis = !IsFittedExactly(hi[i]) ? xi / Math.Sqrt(1.0 - hi[i]) : Constant.MISSING;
                }
                pearsonParameters.AddOutput("sres", xis);
            }

            IList<ParameterBag> covarList = new List<ParameterBag>();
            outputParameters.AddOutput("*covar", covarList);
            for (int i = 1; i <= P; i++)
            {
                for (int j = i; j <= P; j++)
                {
                    ParameterBag covarParameters = new();
                    covarList.Add(covarParameters);
                    covarParameters.AddOutput("labi", qlbli(labels, i, DoC));
                    covarParameters.AddOutput("labj", qlbli(labels, j, DoC));
                    covarParameters.AddOutput("cov", context.PoissonUnavailable[i] || context.PoissonUnavailable[j]
                        ? Constant.MISSING : covariance[j * (j - 1) / 2 + i]);
                }
            }
            return new StepOutput(outputParameters);
        }


        /// <summary>
        /// Saves to the worksheet those of the fits and residuals of a Poisson regression that were asked for: see RptPoissonRegressionFit.
        /// </summary>
        public static StepOutput GridPoissonRegressionFit(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            if (!string.IsNullOrEmpty(context.PoissonFitWarning))
                throw new TemplateOperationCancelledException(context.PoissonFitWarning + " Fits and residuals were not saved.", "Poisson regression");
            double[] t = context.T;
            double[] y = context.Y;
            double[] fvl = context.FV;
            double[] dr = context.R;
            double[] hi = context.H1;
            int nx = context.N;
            double[] wt = context.WT;
            bool Weight = context.WEIGHT;
            bool expectedEvents = parameters["expectedEvents"].AsBoolean;
            bool expectedIncidence = parameters["expectedIncidence"].AsBoolean;
            bool residualEvents = parameters["residualEvents"].AsBoolean;
            bool freemanTukeyResidual = parameters["freemanTukeyResidual"].AsBoolean;
            bool devianceResidual = parameters["devianceResidual"].AsBoolean;
            bool pearsonResidual = parameters["pearsonResidual"].AsBoolean;
            bool leverage = parameters["leverage"].AsBoolean;
            bool stdPearsonResidual = parameters["stdPearsonResidual"].AsBoolean;
            ParameterBag outputParameters = new();
            DataFrame resultsFrame = new();
            if (expectedEvents || expectedIncidence || residualEvents || freemanTukeyResidual || devianceResidual || pearsonResidual || leverage || stdPearsonResidual)
            {
                //  Make up all the variables (it's fast!) then only include the ones we need
                DoubleVariable expectedEventsVariable = context.Column("Expected events");
                DoubleVariable expectedIncidenceVariable = context.Column("Expected incidence");
                DoubleVariable residualEventsVariable = context.Column("Residual events");
                DoubleVariable freemanTukeyResidualVariable = context.Column("Freeman-Tukey residual");
                DoubleVariable devianceResidualVariable = context.Column("Deviance Residual");
                DoubleVariable pearsonResidualVariable = context.Column("Pearson Residual");
                DoubleVariable leverageVariable = context.Column("Leverage");
                DoubleVariable stdPearsonResidualVariable = context.Column("Std Pearson Residual");
                for (int i = 1; i <= nx; i++)
                {
                    // Check for each save option
                    if (expectedEvents)
                    { // Events

                        expectedEventsVariable.SetData(context.RowOf[i], fvl[i]);
                    }
                    if (expectedIncidence)
                    {
                        // Incidence

                        double ry = t[i] != 0.0 ? fvl[i] / t[i] : Constant.MISSING;
                        expectedIncidenceVariable.SetData(context.RowOf[i], ry);
                    }
                    if (residualEvents)
                    { // Residual

                        residualEventsVariable.SetData(context.RowOf[i], y[i] - fvl[i]);
                    }
                    double ww;
                    if (freemanTukeyResidual)
                    { // Freeman-Tukey

                        ww = Weight ? wt[i] : 1.0;
                        double ftr = fvl[i] == 0 && y[i] == 0 ? 0 : fvl[i] <= 0.0
                                         ? Constant.MISSING
                                         : Math.Sqrt(y[i]) * Math.Sqrt(ww) + Math.Sqrt(y[i] + 1.0) * Math.Sqrt(ww) -
                                           Math.Sqrt(4.0 * fvl[i] + 1.0) * Math.Sqrt(ww);
                        freemanTukeyResidualVariable.SetData(context.RowOf[i], ftr);
                    }
                    if (devianceResidual)
                    { // Deviance residuals

                        devianceResidualVariable.SetData(context.RowOf[i], dr[i]);
                    }
                    ww = Weight ? wt[i] : 1.0;
                    double xi = PoissonPearsonContribution(y[i], fvl[i]);
                    if (pearsonResidual)
                    { // Pearson chi-square residuals

                        pearsonResidualVariable.SetData(context.RowOf[i], xi);
                    }
                    if (leverage)
                    { // Leverage HI

                        leverageVariable.SetData(context.RowOf[i], hi[i]);
                    }
                    if (stdPearsonResidual)
                    { // Standardised Pearson residual

                        xi = fvl[i] == 0 && y[i] == 0 ? 0 : (y[i] - fvl[i]) * Math.Sqrt(ww) / Math.Sqrt(fvl[i]);
                        double xis = !IsFittedExactly(hi[i]) ? xi / Math.Sqrt(1.0 - hi[i]) : Constant.MISSING;
                        stdPearsonResidualVariable.SetData(context.RowOf[i], xis);
                    }
                }
                if (expectedEvents)
                    resultsFrame.Variables.Add(expectedEventsVariable);
                if (expectedIncidence)
                    resultsFrame.Variables.Add(expectedIncidenceVariable);
                if (residualEvents)
                    resultsFrame.Variables.Add(residualEventsVariable);
                if (freemanTukeyResidual)
                    resultsFrame.Variables.Add(freemanTukeyResidualVariable);
                if (devianceResidual)
                    resultsFrame.Variables.Add(devianceResidualVariable);
                if (pearsonResidual)
                    resultsFrame.Variables.Add(pearsonResidualVariable);
                if (leverage)
                {
                    // Leverage HI
                    resultsFrame.Variables.Add(leverageVariable);
                }
                if (stdPearsonResidual)
                {
                    // Standardised Pearson residual
                    resultsFrame.Variables.Add(stdPearsonResidualVariable);
                }
            }
            outputParameters.AddOutput("results", resultsFrame);
            return new StepOutput(outputParameters);
        }


        /// <summary>
        /// The residual plots of a Poisson regression: the absolute deviance residuals against the fitted values, and the deviance residuals against
        /// each predictor that takes a value other than -1, 0 and 1.
        /// </summary>
        public static StepOutput RptPoissonRegressionResiduals(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            int nx = context.N;
            double[] yfit = context.FV;
            double[] dr = context.R;
            double[,] xd = context.X;
            string[] labels = context.Labels;
            int P = context.P;
            bool Intercept = context.DoC;

            ParameterBag outputParameters = new();
            AddPoissonFitWarning(parameters, outputParameters);
            IList<ParameterBag> chartList = new List<ParameterBag>();
            outputParameters.AddOutput("*chart", chartList);

            double[] r = new double[nx + 1];
            r[0] = Constant.MISSING; //  Avoid drawing a point at (0,0)
            for (int j = 1; j <= nx; j++)
                r[j] = Math.Abs(dr[j]);

            ParameterBag chartParameters = new();
            chartList.Add(chartParameters);
            chartParameters.AddOutput("chart", ChartRendererFactory.PrepForLater(ChartType.Xy, new XyOptions(yfit, r, "Fitted Y", "Abs(Deviance residual)", "Absolute Residuals vs. Fitted Y [Poisson regression]", false, DataMinMax.XCalc_YCalc)));
            for (int i = 1; i <= P; i++)
            {
                if (i > 1 || !Intercept)
                {
                    bool ok = false;
                    int k = Intercept ? i - 1 : i;
                    r = new double[nx + 1];
                    for (int j = 1; j <= nx; j++)
                    {
                        r[j] = xd[j, k];
                        if (!ok)
                            ok = r[j] != 1.0 && r[j] != 0.0 && r[j] != -1.0;
                    }
                    if (ok)
                    {
                        chartParameters = new ParameterBag();
                        chartList.Add(chartParameters);
                        chartParameters.AddOutput("chart", ChartRendererFactory.PrepForLater(ChartType.Xy, new XyOptions(r, dr, "Predictor: " + labels[k], "Deviance residual", "Residuals vs. Predictor " + k.ToString() + " [Poisson regression]", true, DataMinMax.XCalc_YCalc)));
                    }
                }
            }
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The two curves that probit analysis can fit to the proportion responding: the normal curve, and the logistic.
        /// </summary>
        public enum ProbitModel
        {
            Probit = 1,
            Logit = 2,
        }

        /// <summary>
        /// Probit analysis: see RptProbitOrLogit.
        /// </summary>
        public static StepOutput RptProbit(ParameterBag parameters)
        {
            return RptProbitOrLogit(parameters, ProbitModel.Probit);
        }

        /// <summary>
        /// Logit analysis: see RptProbitOrLogit.
        /// </summary>
        public static StepOutput RptLogit(ParameterBag parameters)
        {
            return RptProbitOrLogit(parameters, ProbitModel.Logit);
        }

        /// <summary>
        /// Looks in the data for a control group, which is the first record with a dose of zero, and passes on its subjects and responders.
        /// </summary>
        public static StepOutput ProbitOrLogitDataHasControls(ParameterBag parameters)
        {
            DataFrame doseFrame = parameters["dose"].AsDataFrame;
            DoubleVariable doseVariable = (DoubleVariable)doseFrame.Variables[0];

            DataFrame subjectsFrame = parameters["subjects"].AsDataFrame;
            DoubleVariable subjectsVariable = (DoubleVariable)subjectsFrame.Variables[0];

            DataFrame respondersFrame = parameters["responders"].AsDataFrame;
            DoubleVariable respondersVariable = (DoubleVariable)respondersFrame.Variables[0];

            ParameterBag outputParameters = new();
            for (int n = 0; n < doseVariable.Length; n++)
            {
                if (doseVariable.Data[n] == 0.0 && subjectsVariable.Data[n] != Constant.MISSING && respondersVariable.Data[n] != Constant.MISSING)
                {
                    outputParameters.AddInput("dataHasControls", true);
                    outputParameters.AddInput("nc", Convert.ToInt32(subjectsVariable.Data[n]));
                    outputParameters.AddInput("nrc", Convert.ToInt32(respondersVariable.Data[n]));
                    break;
                }
            }
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The report of a probit or logit analysis of the response to doses.
        /// </summary>
        /// <remarks>
        /// For each dose the data give the number of subjects and the number responding.  The control group, which sets the natural rate of response,
        /// is the first record with a dose of zero, or is given as numbers.  The records are put in ascending order of dose, and the line is fitted by
        /// x_probits, to the doses or to their common logarithms.  x_qdcl then gives the median effective dose and the dose for the chosen percentage
        /// of response, with their confidence limits.  The heterogeneity of the data about the line is tested by chi-square; if its P is below 0.05
        /// the standard errors and limits that allow for heterogeneity are the ones reported.
        /// </remarks>
        private static StepOutput RptProbitOrLogit(ParameterBag parameters, ProbitModel model)
        {
            DataFrame doseFrame = parameters["dose"].AsDataFrame;
            DoubleVariable doseVariable = (DoubleVariable)doseFrame.Variables[0];
            ColumnData[] cd = new ColumnData[3];
            cd[0] = new ColumnData { Title = doseVariable.Title };

            int rows = doseVariable.Length;
            double[] dv = new double[rows + 1];
            for (int row = 1; row <= rows; row++)
                dv[row] = doseVariable.Data[row - 1];

            DataFrame subjectsFrame = parameters["subjects"].AsDataFrame;
            DoubleVariable subjectsVariable = (DoubleVariable)subjectsFrame.Variables[0];
            cd[1] = new ColumnData { Title = subjectsVariable.Title };
            double[] sv = new double[rows + 1];
            for (int row = 1; row <= rows; row++)
                sv[row] = subjectsVariable.Data[row - 1];

            DataFrame respondersFrame = parameters["responders"].AsDataFrame;
            DoubleVariable respondersVariable = (DoubleVariable)respondersFrame.Variables[0];
            cd[2] = new ColumnData { Title = respondersVariable.Title };
            // Store the Responders Data
            double[] rv = new double[rows + 1];
            for (int row = 1; row <= rows; row++)
                rv[row] = respondersVariable.Data[row - 1];

            double ici = parameters["conf"].AsDouble;
            bool clog = parameters["calc-log10-doses"].AsBoolean;

            int ifa = 0;
            int laps = 0;
            int nc = 0; int nrc = 0; int icount = 0; int ifault2 = 0;
            double t; double seh = 0; double se = 0;
            double a = 0; double b = 0; double varb = 0; double sw = 0; double S1 = 0; double S2 = 0; double s3 = 0; double cse = 0; double cseh = 0;
            double I1 = 0; double XM = 0;
            double C2 = 0;
            double dose50 = 0; double doseq = 0; double nohetllm = 0;
            double nohetulm = 0; double hetllm = 0; double hetulm = 0; double nohetllq = 0; double nohetulq = 0; double hetllq = 0; double hetulq = 0; double TM = 0; double ym = 0; double del = 0; double s4 = 0; double s6 = 0;

            ParameterBag outputParameters = new();
            outputParameters.AddInput("doseResponseModel", model == ProbitModel.Probit ? "probit" : "logit");
            int nx = 0;

            int k = rows;
            double C1 = 0.0;
            double[] d = new double[k + 1];
            double[] s = new double[k + 1];
            double[] r = new double[k + 1];
            for (int n = 1; n <= k; n++)
            {
                if (dv[n] != Constant.MISSING && sv[n] != Constant.MISSING && rv[n] != Constant.MISSING)
                {
                    if (dv[n] == 0 && C1 == 0.0)
                    {
                        nc = Convert.ToInt32(sv[n]);
                        nrc = Convert.ToInt32(rv[n]);
                        C1 = -1.0;
                    }
                    else
                    {
                        nx++;
                        d[nx] = dv[n];
                        s[nx] = sv[n];
                        r[nx] = rv[n];
                    }
                }
            }
            k = nx;
            // create temp variable for copying values 
            double[] transTemp14 = new double[k + 1];
            Array.Copy(d, transTemp14, Math.Min(d.Length, transTemp14.Length));
            d = transTemp14;
            // create temp variable for copying values 
            double[] transTemp15 = new double[k + 1];
            Array.Copy(s, transTemp15, Math.Min(s.Length, transTemp15.Length));
            s = transTemp15;
            // create temp variable for copying values 
            double[] transTemp16 = new double[k + 1];
            Array.Copy(r, transTemp16, Math.Min(r.Length, transTemp16.Length));
            r = transTemp16;
            if (C1 == 0.0)
            {
                nc = parameters["nc"].AsInt32;
                if (nc > 0)
                {
                    nrc = parameters["nrc"].AsInt32;
                    C1 = -1.0;
                }
            }
            double qld = parameters["qld"].AsDouble;
            if (qld >= 100.0 || qld <= 0.0)
                qld = 90.0;

            double[] P = new double[k + 1];
            double[] w = new double[k + 1];
            double[] y = new double[k + 1];
            double[] pob = new double[k + 1];
            double[] x = new double[k + 1];
            // The further-statistics table follows worksheet order, after the
            // same missing-row/control filtering used for the fitted data.
            double[] observedDoses = (double[])d.Clone();
            double[] observedSubjects = (double[])s.Clone();
            double[] observedResponders = (double[])r.Clone();
            x_sortbydose(d, s, r, k);
            double c = 0;
            x_probits(model, k, ref C1, ref c, ref nc, nrc, clog, qld, d, s, r, P, w, y, pob, x, ref a, ref b, ref laps, ref S1, ref S2, ref s3, ref s4, ref s6, ref del, ref TM, ref XM, ref ym, ref sw, ref icount, out int ifault);
            if (ifault != 0)
                throw new TemplateOperationCancelledException(ProbitFaultToString(ifault), "Fault in Probit Analysis");

            // Pearson goodness of fit includes each independent binomial group
            // once, including the controls when their background rate is fitted.
            double pearson = 0;
            for (int i = 1; i <= k; i++)
            {
                double fitted = c + (1 - c) * ProbitResponse(model, y[i]);
                pearson += ProbitPearsonTerm(r[i], s[i], fitted);
            }
            if (nc > 0 && c > 0)
                pearson += ProbitPearsonTerm(nrc, nc, c);
            x_qdcl(model, k, out C2, ici, clog, qld, ref dose50, ref doseq, a, b, ref nohetllm, ref nohetulm, ref hetllm, ref hetulm, ref nohetllq, ref nohetulq, ref hetllq, ref hetulq, ref c, out se, ref cse, out seh, ref cseh, ref I1, ref S1, ref S2, ref s3, s4, s6, del, TM, XM, sw, pearson, out varb, icount, out ifault2);
            if (ifault2 != 0)
                throw new TemplateOperationCancelledException(ProbitFaultToString(ifault2), "Fault in Probit Analysis");

            outputParameters.AddOutput("title", model == ProbitModel.Probit ? "probit sigmoid curve" : "logit sigmoid curve");
            outputParameters.AddOutput("a", a);
            outputParameters.AddOutput("b", b);

            double hetp = PDF.chivalp(c, I1);
            outputParameters.AddOutput("mxd", dose50);
            if (hetp < 0.05)
            {
                outputParameters.AddOutput("het", "(Heterogeneity)");
                outputParameters.AddOutput("from", hetllm);
                outputParameters.AddOutput("to", hetulm);
            }
            else
            {
                outputParameters.AddOutput("het", "(No Heterogeneity)");
                outputParameters.AddOutput("from", nohetllm);
                outputParameters.AddOutput("to", nohetulm);
            }
            outputParameters.AddOutput("centile", qld);
            outputParameters.AddOutput("doseq", doseq);
            if (hetp < 0.05)
            {
                outputParameters.AddOutput("het_cent", "(Heterogeneity)");
                outputParameters.AddOutput("from_cent", hetllq);
                outputParameters.AddOutput("to_cent", hetulq);
            }
            else
            {
                outputParameters.AddOutput("het_cent", "(No Heterogeneity)");
                outputParameters.AddOutput("from_cent", nohetllq);
                outputParameters.AddOutput("to_cent", nohetulq);
            }
            outputParameters.AddOutput("dev", c);
            outputParameters.AddOutput("df", I1);
            outputParameters.AddOutput("p", hetp);
            if (hetp < 0.05)
                t = b / seh;
            else
                t = b / se;
            outputParameters.AddOutput("t_slope", t);
            outputParameters.AddOutput("df_slope", I1);
            double tp = PDF.tvalp(t, I1);
            if (tp > 1.0 - tp)
                tp = 1.0 - tp;
            tp = 2.0 * tp;
            outputParameters.AddOutput("p_slope", tp);
            if (tp > 0.05)
                outputParameters.AddOutput("*warn", new List<ParameterBag>() { new ParameterBag() });

            MultipleLinearRegressionContext context = new() { Arg = new double[21 + 1] };

            context.Arg[1] = a;
            context.Arg[2] = b;
            context.Arg[3] = t;
            context.Arg[4] = varb;
            context.Arg[5] = sw;
            context.Arg[6] = S1;
            context.Arg[7] = S2;
            context.Arg[8] = s3;
            context.Arg[9] = seh;
            context.Arg[10] = se;
            context.Arg[11] = cse;
            context.Arg[12] = cseh;
            context.Arg[13] = hetp;
            context.Arg[14] = I1;
            context.Arg[15] = XM;
            context.Arg[16] = ici;
            context.Arg[17] = C1;
            context.Arg[18] = C2;
            ProbitCoefficientCovariance(C2, S1, s4, s6, del, TM, XM, sw,
                out double varianceA, out double covarianceAB, out double varianceB);
            double dispersion = hetp < 0.05 ? c / I1 : 1;
            context.Arg[19] = varianceA * dispersion;
            context.Arg[20] = covarianceAB * dispersion;
            context.Arg[21] = varianceB * dispersion;
            context.M = (int)model;
            context.X1 = d;
            context.Y = s;
            context.R = r;
            context.H1 = P;
            context.N = ifa;
            context.DoC = clog;
            context.P = laps;
            context.DF = k;
            context.DV = observedDoses;
            context.SV = observedSubjects;
            context.RV = observedResponders;
            context.Labels = new string[3];
            context.Labels[0] = doseVariable.Title;
            context.Labels[1] = subjectsVariable.Title;
            context.Labels[2] = respondersVariable.Title;
            outputParameters.AddInput("context", context.StripForOutput());
            return new StepOutput(outputParameters);
        }


        /// <summary>
        /// Puts the doses, with their subjects and responders, in ascending order of dose.
        /// </summary>
        private static void x_sortbydose(double[] d, double[] s, double[] r, int k)
        {
            Tri[] swp = new Tri[k + 1];
            for (int i = 1; i <= k; i++)
            {
                swp[i].D = d[i];
                swp[i].S = s[i];
                swp[i].R = r[i];
            }
            Array.Sort(swp, 1, k, new TriByDAscending());
            for (int i = 1; i <= k; i++)
            {
                d[i] = swp[i].D;
                s[i] = swp[i].S;
                r[i] = swp[i].R;
            }
        }

        /// <summary>
        /// Fits the probit or logit line to the responses at k doses, with the natural rate of response estimated as well if there are controls.
        /// </summary>
        /// <remarks>
        /// The model is that a subject responds with probability c + (1 - c) F(a + b x), where c is the natural rate, x the dose or its common
        /// logarithm, and F the normal distribution function for the probit model.  For the logit model the line is fitted to half the log of the
        /// odds, so that F(v) = exp(2 v) / (1 + exp(2 v)).  The fit is by weighted regression of the working values y2 on x, repeated with the weights
        /// and working values brought up to date until the squares of the changes in the expected values add up to less than the rounding unit, or 300
        /// cycles have been made.
        /// d, s and r are the doses, the subjects and the responders.  On return a and b are the intercept and slope, c the natural rate, p the
        /// proportions responding after the natural rate has been allowed for, w the weights and y the expected values; s1, s2 and s3 are the weighted
        /// sums of squares and products of x and the working values about their means, and sw the sum of the weights times the subjects.  The
        /// faults are those that ProbitFaultToString puts into words.
        /// </remarks>
        /// <param name="model"></param>
        /// <param name="k"></param>
        /// <param name="c1">Experimental value of natural mortality</param>
        /// <param name="c"></param>
        /// <param name="nc"></param>
        /// <param name="nrc"></param>
        /// <param name="clog"></param>
        /// <param name="qld"></param>
        /// <param name="d"></param>
        /// <param name="s"></param>
        /// <param name="r"></param>
        /// <param name="p"></param>
        /// <param name="w"></param>
        /// <param name="y"></param>
        /// <param name="pob"></param>
        /// <param name="x"></param>
        /// <param name="a"></param>
        /// <param name="b"></param>
        /// <param name="laps"></param>
        /// <param name="s1"></param>
        /// <param name="s2"></param>
        /// <param name="s3"></param>
        /// <param name="s4"></param>
        /// <param name="s6"></param>
        /// <param name="del"></param>
        /// <param name="tm"></param>
        /// <param name="xm"></param>
        /// <param name="ym"></param>
        /// <param name="sw"></param>
        /// <param name="icount"></param>
        /// <param name="ifault"></param>
        public static void x_probits(ProbitModel model, int k, ref double c1, ref double c, ref int nc, int nrc, bool clog, double qld, double[] d, double[] s, double[] r, double[] p, double[] w, double[] y, double[] pob, double[] x, ref double a, ref double b, ref int laps, ref double s1, ref double s2, ref double s3, ref double s4, ref double s6, ref double del, ref double tm, ref double xm, ref double ym, ref double sw, ref int icount, out int ifault)
        {
            int i;
            double pp;
            double s1L; double s2L; double s3L; double s4L = 0; double s6L = 0; double dell = 0;
            double s5 = 0;
            double swl;
            double dsq;

            double[] y2 = new double[k + 1];
            double[] t2 = new double[k + 1];
            //  ***  CALCULATE EXPERIMENTAL VALUE OF NATURAL MORTALITY (C1) AND RESET CPOOL
            double rc = nrc;
            double cpool = -1.0;
            if (c1 < 0.0)
            {
                c1 = rc / Convert.ToDouble(nc);
                cpool = c1;
            }
            if (c1 < 0.0)
            {
                ifault = 1;
                return;
            }
            double dc = 0.0;
            c = c1;
            for (i = 1; i <= k; i++)
            {
                x[i] = d[i];
            }
            //  ***  CHECK THAT NUMBER OF DOSE LEVELS >2
            ifault = 2;
            if (k <= 2)
            {
                return;
            }
            //  ***  A SINGLE LEVEL HAS NO SLOPE, WHICH ROUNDING COULD MAKE OF IT
            if (d.Skip(1).Take(k).Distinct().Count() < 2)
            {
                return;
            }
            //  ***  CHECK DOSE LEVELS ARE ALL POSITIVE
            ifault = 3;
            for (i = 1; i <= k; i++)
            {
                if (x[i] < 0.0)
                {
                    return;
                }
            }
            //  ***  IF LOG CONVERSION REQUIRED , CHECK DOSE LEVELS > 0 THEN CONVERT TO
            //  ***  COMMON LOGS
            if (clog)
            {
                for (i = 1; i <= k; i++)
                {
                    if (x[i] > 0.0)
                    {
                        x[i] = Math.Log(x[i]) / Math.Log(10.0);
                    }
                    else
                    {
                        ifault = 4;
                        return;
                    }
                }
            }
            //  ***  CHECK FOR RESPONDERS > SUBJECTS, AND SUBJECTS < 1,  AND CALCULATE
            //  ***  PROPORTIONS RESPONDING
            for (i = 1; i <= k; i++)
            {
                if (s[i] > 0.0)
                {
                    if (s[i] - r[i] < 0.0)
                    {
                        ifault = 1;
                        return;
                    }
                    p[i] = r[i] / s[i];
                }
            }
            //  ***  CHECK THAT NO PROPORTIONS RESPONDING (P) ARE LOWER THAN OR EQUAL
            //  ***  TO THE EXPERIMENTAL VALUE OF NATURAL MORTALITY (CPOOL) (IF THERE
            //  ***  IS NO CONTROL DATA CPOOL WILL BE -1)
            int j = 0;
            for (i = 1; i <= k; i++)
            {
                if (p[i] - cpool <= 0.0)
                {
                    j = i;
                }
            }
            if (j > 0)
            {
                int startingSubjects = nc;
                double startingResponses = rc;
                for (i = 1; i <= j; i++)
                {
                    startingSubjects += Convert.ToInt32(s[i]);
                    startingResponses += r[i];
                }
                // Pool only to obtain a starting rate. These treatment groups
                // remain in the fit and must not also count as control subjects.
                c = startingResponses / startingSubjects;
                ifault = 6;
                if (k - j <= 2)
                {
                    return;
                }
            }
            //  ***  CALCULATE INITIAL ESTIMATE OF A AND B FOR THE PROBIT EQUTION
            //  ***  CALCULATE OBSERVED PROBITS (POB), USING P ADJUSTED BY THE
            //  ***  EXPERIMENTAL VALUE OF NATURAL MORTALITY AND ADDING OR SUBTRACTING
            //  ***  -.5 IF PROPORTION RESPONDING IS 0.0 OR 1.0
            //  ***  CALCULATE EXPECTED PROBITS (Y) USING THESE INITIAL ESTIMATES
            double sm = 0.0;
            double sumxz = 0.0;
            double sumx = 0.0;
            double sumz = 0.0;
            double sumxx = 0.0;
            for (i = j + 1; i <= k; i++)
            {
                sm += 1.0;
                pp = (p[i] - c) / (1.0 - c);
                if (pp <= 0.0)
                {
                    pp = (0.5 / s[i] - c) / (1.0 - c);
                }
                else
                {
                    if (pp >= 1.0)
                    {
                        pp = ((r[i] - 0.5) / s[i] - c) / (1.0 - c);
                    }
                }
                // Less than the natural response even so: such a group had no probit, and without one there was no start to improve upon
                if (!(pp > 0.0))
                {
                    pp = 0.5 / s[i];
                }
                double z = model == ProbitModel.Probit ? PDF.gauinv(pp) : 0.5 * Math.Log(pp / (1.0 - pp));
                pob[i] = z;
                sumxz += z * x[i];
                sumx += x[i];
                sumz += z;
                sumxx += x[i] * x[i];
            }
            xm = sumx / sm;
            double zm = sumz / sm;
            // (level if the groups above the natural response have one dose)
            b = x.Skip(j + 1).Take(k - j).Distinct().Count() < 2 ? 0.0 : (sumxz - xm * sumz) / (sumxx - xm * sumx);
            a = zm - b * xm;
            for (i = 1; i <= k; i++)
            {
                y[i] = a + b * x[i];
            }
            //  ***  CALCULATE THE EXPECTED PROBITS ITERATIVELY  *******************
            //  ***  CALCULATE WEIGHTS(W) AND AUXILIARY VARIATE(T)
            double likelihood = ProbitLogLikelihood(model, k, a, b, c, x, s, r, nc, nrc), most = 1.0;   // most: of a step, that is taken
            double[] step = new double[k + 1];
            dsq = 0.0;
            do
            {
                icount = 0;
                double backgroundSubjects = 0, backgroundResponders = 0;
                for (i = 1; i <= k; i++)
                {
                    double v = y[i];
                    double dd;
                    double q;
                    if (model == ProbitModel.Probit)
                    {
                        pp = PDF.alnorm(v);
                        q = 1.0 - pp;
                        dd = 0.398942280401433 * Math.Exp(-v * v / 2.0);
                    }
                    else
                    {
                        pp = ProbitResponse(model, v);
                        q = 1.0 - pp;
                        dd = 2.0 * q * pp;
                    }
                    if (q <= 0.0 | q >= 1.0)
                    {
                        if (c > 0 && q >= 1)
                        {
                            // At the lower asymptote this row still informs c:
                            // its binomial probability is c, not zero. Retain
                            // that score/information once, and retain its df.
                            backgroundSubjects += s[i];
                            backgroundResponders += r[i];
                        }
                        else
                            icount += 1;
                        w[i] = 0.0;
                        t2[i] = 0.0;
                    }
                    else
                    {
                        w[i] = dd * dd / (q * (pp + c / (1.0 - c)));
                        t2[i] = q / dd;
                    }
                    //  ***  CALCULATE WORKING PROBITS (Y2)
                    double ap = (p[i] - c) / (1.0 - c);
                    if (y[i] <= 0.0)
                    {
                        if (dd == 0.0)
                        {
                            y2[i] = y[i] - pp + ap;
                        }
                        else
                        {
                            y2[i] = y[i] - pp / dd + ap / dd;
                        }
                    }
                    else
                    {
                        if (dd == 0.0)
                        {
                            y2[i] = y[i] + q - (1.0 - ap);
                        }
                        else
                        {
                            y2[i] = y[i] + q / dd - (1.0 - ap) / dd;
                        }
                    }
                }
                //  ***  CHECK THAT THER ARE NOT TOO MANY DOSE LEVELS WITH 0 WEIGHTS
                ifault = 7;
                if (k - icount < 2)
                {
                    return;
                }
                //  ***  CALCULATE VALUES OF COEFFICIENTS in EQUATIONS (S1 TO S7)
                //  ***  FINNEY, PROBIT ANALYSIS (1971) PAGE 130
                double swxx = 0.0;
                double swx = 0.0;
                swl = 0.0;
                double swxy = 0.0;
                double swy = 0.0;
                double swyy = 0.0;
                double swxt = 0.0;
                double swtt = 0.0;
                double swt = 0.0;
                double swty = 0.0;
                for (i = 1; i <= k; i++)
                {
                    if (w[i] <= 0)
                        continue;
                    swxt += s[i] * w[i] * x[i] * t2[i];
                    swt += s[i] * w[i] * t2[i];
                    swtt += s[i] * w[i] * t2[i] * t2[i];
                    swty += s[i] * w[i] * t2[i] * y2[i];
                    swxx += s[i] * w[i] * x[i] * x[i];
                    swx += s[i] * w[i] * x[i];
                    swl += s[i] * w[i];
                    swxy += s[i] * w[i] * x[i] * y2[i];
                    swy += s[i] * w[i] * y2[i];
                    swyy += s[i] * w[i] * y2[i] * y2[i];
                }
                s1L = swxx - swx * swx / swl;
                s2L = swxy - swx * swy / swl;
                s3L = swyy - swy * swy / swl;
                if (c > 0)
                {
                    s4L = swtt - swt * swt / swl + (nc + backgroundSubjects) * (1.0 - c) / c;
                    s5 = swty - swt * swy / swl + Convert.ToDouble(nc) * (c1 - c) / c
                        + (backgroundResponders - backgroundSubjects * c) / c;
                    s6L = swxt - swx * swt / swl;
                    double s7 = s6L * s6L;
                    dell = s1L * s4L - s7;
                }
                ym = swy / swl;
                xm = swx / swl;
                tm = swt / swl;
                //  ***  CALCULATE NEW A, B AND DC USING COEFFICIENTS
                ifault = 7;
                if (s1L == 0)
                {
                    return;
                }
                double lastA = a, lastB = b, lastC = c, lastLikelihood = likelihood;
                b = s2L / s1L;
                dc = 0.0;
                if (c > 0.0)
                {
                    b = (s4L * s2L - s6L * s5) / dell;
                    dc = (1.0 - c) * (s5 * s1L - s6L * s2L) / dell;
                }
                a = ym - b * xm - dc * tm / (1.0 - c);
                //  ***  CALCULATE NEW EXPECTED PROBITS (STORE in T TEMPORARILY) AND
                //  ***  ADD CHANGE in NATURAL MORTALITY TO ESTIMATE. COMPARE NEW EXPECTED
                //  ***  PROBITS WITH OLD AND IF CHANGE > 1D-9 RETURN TO BEGINING OF
                //  ***  ITERATIVE CYCLE
                double lastDsq = dsq, along = 0.0, longest = 0.0;
                dsq = 0.0;
                for (i = 1; i <= k; i++)
                {
                    double t = a + b * x[i] - y[i];
                    dsq += t * t;
                    along += t * step[i];
                    longest = Math.Max(longest, Math.Abs(t));
                    step[i] = t;
                }
                //  ***  A STEP AFTER WHICH THE DATA ARE LESS LIKELY IS TOO LONG, AND IS HALVED; AND SO ARE ALL THAT FOLLOW IF THEY GO BACK MOST OF
                //  ***  THE WAY OF THE LAST ONE. (WITH A NATURAL RESPONSE THE FULL STEPS COULD GO ROUND AND ROUND, OR LEAVE THE RANGE FROM 0 TO 1,
                //  ***  AND THE UNIT OF THE DOSE COULD DECIDE WHETHER THEY DID.)  NOR DOES A STEP CHANGE AN EXPECTED PROBIT BY MORE THAN 4: FROM A
                //  ***  START FAR OFF IT COULD LEAP TO WHERE THE DOSES SAY NOTHING ABOUT THE LINE
                if (along < 0.0 && dsq > 0.25 * lastDsq)
                    most /= 2.0;
                double stepA = a - lastA, stepB = b - lastB, share = longest > 4.0 ? Math.Min(most, 4.0 / longest) : most;
                for (int halved = 0; ; halved++)
                {
                    a = lastA + share * stepA;
                    b = lastB + share * stepB;
                    c = lastC + share * dc;
                    likelihood = ProbitLogLikelihood(model, k, a, b, c, x, s, r, nc, nrc);
                    if (halved == 60 || likelihood >= lastLikelihood - 1e-11 * (1.0 + Math.Abs(lastLikelihood)))
                        break;
                    share /= 2.0;
                }
                for (i = 1; i <= k; i++)
                {
                    y[i] = a + b * x[i];
                }
                laps += 1;
                if (laps > 300)
                {
                    ifault = 10;
                    return;
                }
            }
            while (!(dsq < Constant.EPSILON));
            //  ***  CHECK THAT THERE ARE NOT TOO MANY DOSE LEVELS WITH 0 WEIGHTS
            ifault = 7;
            if (k - icount <= 2)
            {
                return;
            }
            //  ***  WITHOUT A RESPONSE AMONG THE CONTROLS THE NATURAL MORTALITY CAN COME DOWN TO 0, TOWARDS WHICH THE STEPS ONLY CREEP
            if (nrc == 0 && c < 1e-8)
            {
                c = 0.0;
            }
            //  ***  ADJUST P BY THE FINAL ESTIMATE OF NATURAL MORTALITY
            for (i = 1; i <= k; i++)
            {
                p[i] = (p[i] - c) / (1.0 - c);
            }
            //  ***  FINAL ESTIMATE OF NATURAL MORTALITY
            if (c > 0.0)
            {
            }
            // The last scoring step updated a,b,c after calculating its weights.
            // Refresh information at the actual final estimates, particularly
            // important for Fieller intervals near the bounded/unbounded limit.
            if (!RefreshProbitInformation(model, k, nc, c, a, b, s, r, x,
                out s1, out s2, out s3, out s4, out s6, out del,
                out tm, out xm, out ym, out sw, out icount))
            {
                ifault = 7;
                return;
            }
            ifault = 0;
        }

        /// <summary>
        /// The logarithm of the likelihood of the responses to the doses, and of the controls, but for its constant.
        /// </summary>
        private static double ProbitLogLikelihood(ProbitModel model, int k, double a, double b, double naturalResponse, double[] doses, double[] subjects, double[] responses, int controls,
            int respondingControls)
        {
            static double Part(double count, double chance) => count <= 0.0 ? 0.0 : chance > 0.0 ? count * Math.Log(chance) : double.NegativeInfinity;
            if (!(naturalResponse >= 0.0 && naturalResponse < 1.0))
                return double.NegativeInfinity;
            double sum = Part(respondingControls, naturalResponse) + Part(controls - respondingControls, 1.0 - naturalResponse);
            for (int i = 1; i <= k; i++)
            {
                double eta = a + b * doses[i];
                sum += Part(responses[i], naturalResponse + (1.0 - naturalResponse) * ProbitResponse(model, eta))
                    + Part(subjects[i] - responses[i], (1.0 - naturalResponse) * ProbitResponse(model, -eta));
            }
            return sum;
        }

        private static bool RefreshProbitInformation(ProbitModel model, int k, int controlSubjects,
            double naturalResponse, double a, double b, double[] subjects, double[] responses, double[] doses,
            out double s1, out double s2, out double s3, out double s4, out double s6, out double determinant,
            out double meanAuxiliary, out double meanDose, out double meanWorking, out double totalWeight, out int zeroWeights)
        {
            double[] weights = new double[k + 1], auxiliary = new double[k + 1], working = new double[k + 1];
            double sumDose = 0, sumAuxiliary = 0, sumWorking = 0;
            double backgroundInformation = 0;
            totalWeight = 0;
            zeroWeights = 0;
            for (int i = 1; i <= k; i++)
            {
                double eta = a + b * doses[i];
                double excess = ProbitResponse(model, eta);
                double density = model == ProbitModel.Probit ? Math.Exp(-eta * eta / 2) / Math.Sqrt(2 * Math.PI) : 2 * excess * (1 - excess);
                if (1 - excess >= 1 || excess >= 1 || density <= 0)
                {
                    if (naturalResponse > 0 && excess < 0.5)
                        backgroundInformation += subjects[i] * (1 - naturalResponse) / naturalResponse;
                    else
                        zeroWeights++;
                    continue;
                }
                double probability = naturalResponse + (1 - naturalResponse) * excess;
                double derivative = (1 - naturalResponse) * density;
                weights[i] = subjects[i] * derivative * derivative / (probability * (1 - probability));
                auxiliary[i] = (1 - excess) / density;
                working[i] = eta + (responses[i] / subjects[i] - probability) / derivative;
                totalWeight += weights[i];
                sumDose += weights[i] * doses[i];
                sumAuxiliary += weights[i] * auxiliary[i];
                sumWorking += weights[i] * working[i];
            }
            meanDose = sumDose / totalWeight;
            meanAuxiliary = sumAuxiliary / totalWeight;
            meanWorking = sumWorking / totalWeight;
            s1 = s2 = s3 = s4 = s6 = 0;
            for (int i = 1; i <= k; i++)
            {
                if (weights[i] <= 0)
                    continue;
                double x = doses[i] - meanDose, y = working[i] - meanWorking, t = auxiliary[i] - meanAuxiliary;
                s1 += weights[i] * x * x;
                s2 += weights[i] * x * y;
                s3 += weights[i] * y * y;
                s4 += weights[i] * t * t;
                s6 += weights[i] * x * t;
            }
            if (naturalResponse > 0)
                s4 += controlSubjects * (1 - naturalResponse) / naturalResponse + backgroundInformation;
            determinant = s1 * s4 - s6 * s6;
            return totalWeight > 0 && double.IsFinite(totalWeight) && s1 > 0 && k - zeroWeights > 2
                && (naturalResponse <= 0 || determinant > 0 && double.IsFinite(determinant));
        }

        /// <summary>
        /// The faults of x_probits and x_qdcl, in words.
        /// </summary>
        private static string ProbitFaultToString(int ifault)
        {
            if (ifault == 0)
                return null;
            switch (ifault)
            {
                case 1:
                    return "Responders > Subjects";
                case 2:
                    return "Dose levels < 2";
                case 3:
                    return "Negative dose level";
                case 4:
                    return "> 1 Dose level <= 0";
                case 6:
                    return "Too few dose levels after adjusting for controls";
                case 7:
                    return "Too many dose levels with zero weights";
                case 8:
                case 9:
                    return "Slope insignificant, can not calculate confidence limits";
                case 10:
                    return "Convergent solution not reached within 300 cycles";
                default:
                    return "Unknown error";
            }
        }


        /// <summary>
        /// The fitted excess-response probability, before adding the natural response rate.
        /// </summary>
        private static double ProbitResponse(ProbitModel model, double eta)
        {
            if (model == ProbitModel.Probit)
                return PDF.alnorm(eta);
            // The two forms avoid overflow in the ordinary logistic expression.
            if (eta >= 0)
                return 1 / (1 + Math.Exp(-2 * eta));
            double e = Math.Exp(2 * eta);
            return e / (1 + e);
        }

        private static double ProbitPearsonTerm(double responses, double subjects, double probability)
        {
            double residual = responses - subjects * probability;
            if (residual == 0)
                return 0;
            double variance = subjects * probability * (1 - probability);
            // a group the model fits as all-or-none has no weight and no degree of freedom in the fit, so it adds nothing here either
            return variance > 0 ? residual * residual / variance : 0;
        }

        private static void ProbitCoefficientCovariance(double naturalResponse, double s1, double s4,
            double s6, double del, double tm, double xm, double sw,
            out double varianceA, out double covarianceAB, out double varianceB)
        {
            varianceB = 1 / s1;
            double varianceBackground = 0, covarianceSlopeBackground = 0;
            if (naturalResponse > 0)
            {
                varianceB = s4 / del;
                varianceBackground = s1 / del;
                covarianceSlopeBackground = -s6 / del;
            }
            // The centered working intercept is orthogonal to the centered
            // slope/background terms. Transform its inverse Fisher information
            // back to a,b; estimating the background must remain in this matrix.
            varianceA = 1 / sw + xm * xm * varianceB + tm * tm * varianceBackground
                + 2 * xm * tm * covarianceSlopeBackground;
            covarianceAB = -xm * varianceB - tm * covarianceSlopeBackground;
        }

        /// <summary>
        /// Effective doses and Fieller limits from the full coefficient covariance,
        /// including uncertainty in a fitted natural response rate. Significant
        /// joint Pearson heterogeneity scales the covariance and selects Student's t.
        /// </summary>
        private static void x_qdcl(ProbitModel model, int k, out double c2, double ici, bool clog, double qld, ref double dose50, ref double doseq, double a, double b, ref double nohetllm, ref double nohetulm, ref double hetllm, ref double hetulm, ref double nohetllq, ref double nohetulq, ref double hetllq, ref double hetulq, ref double c, out double se, ref double cse, out double seh, ref double cseh, ref double i1, ref double s1, ref double s2, ref double s3, double s4, double s6, double del, double tm, double xm, double sw, double pearson, out double varb, int icount, out int ifault)
        {
            double naturalResponse = c;
            c2 = naturalResponse;
            c = pearson;
            double df = k - 2 - icount;
            i1 = df;  // one extra control group and one fitted background cancel
            bool useHeterogeneity = PDF.chivalp(pearson, df) < 0.05;
            double dispersion = pearson / df;
            ProbitCoefficientCovariance(naturalResponse, s1, s4, s6, del, tm, xm, sw,
                out double varianceA, out double covarianceAB, out double varianceB);
            se = Math.Sqrt(varianceB);
            seh = se * Math.Sqrt(dispersion);
            varb = varianceB * (useHeterogeneity ? dispersion : 1);
            if (naturalResponse > 0)
            {
                cse = (1 - naturalResponse) * Math.Sqrt(s1 / del);
                cseh = cse * Math.Sqrt(dispersion);
            }
            double normalCritical = PDF.gauinv((1 + ici) / 2);
            double tCritical = Math.Abs(PDF.tfromp((1 - ici) / 2, df));

            bool Limits(double estimate, double scale, double critical, out double lower, out double upper, out int fault)
            {
                lower = upper = Constant.MISSING;
                fault = 9;
                double vb = varianceB * scale;
                double va = varianceA * scale;
                double cov = covarianceAB * scale;
                // Fieller uses the same adjusted covariance and critical value
                // in every term, including g. A finite interval requires g < 1.
                double g = critical * critical * vb / (b * b);
                if (!double.IsFinite(g) || g >= 1 || vb <= 0)
                    return false;
                double vm = va + 2 * estimate * cov + estimate * estimate * vb;
                double radicand = vm - g * (va - cov * cov / vb);
                fault = 8;
                if (!double.IsFinite(radicand) || radicand < -1e-12 * Math.Max(1, Math.Abs(vm)))
                    return false;
                double centre = estimate + g * (estimate + cov / vb) / (1 - g);
                double halfWidth = critical * Math.Sqrt(Math.Max(0, radicand)) / (Math.Abs(b) * (1 - g));
                lower = centre - halfWidth;
                upper = centre + halfWidth;
                if (clog)
                {
                    lower = Math.Pow(10, lower);
                    upper = Math.Pow(10, upper);
                }
                return true;
            }

            for (int which = 0; which < 2; which++)
            {
                double p = which == 0 ? 0.5 : qld / 100;
                double z = model == ProbitModel.Probit ? PDF.gauinv(p) : 0.5 * Math.Log(p / (1 - p));
                double estimate = (z - a) / b;
                double dose = clog ? Math.Pow(10, estimate) : estimate;
                bool normalOk = Limits(estimate, 1, normalCritical, out double normalLower, out double normalUpper, out int normalFault);
                bool heterogeneityOk = Limits(estimate, dispersion, tCritical, out double adjustedLower, out double adjustedUpper, out int adjustedFault);
                if (!useHeterogeneity && !normalOk || useHeterogeneity && !heterogeneityOk)
                {
                    ifault = useHeterogeneity ? adjustedFault : normalFault;
                    return;
                }
                // An unavailable pair for the unused convention must not cancel
                // a valid selected interval or masquerade as finite limits.
                if (which == 0)
                {
                    dose50 = dose;
                    nohetllm = normalLower; nohetulm = normalUpper;
                    hetllm = adjustedLower; hetulm = adjustedUpper;
                }
                else
                {
                    doseq = dose;
                    nohetllq = normalLower; nohetulq = normalUpper;
                    hetllq = adjustedLower; hetulq = adjustedUpper;
                }
            }
            ifault = 0;
        }

        /// <summary>
        /// The plot of the proportions responding against dose, with the fitted curve and its confidence interval.
        /// </summary>
        public static StepOutput PlotProbit(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            int model = context.M;
            double[] x = context.X1;
            double[] y = context.H1;
            double a = context.Arg[1];
            double b = context.Arg[2];
            double sw = context.Arg[5];
            double s1 = context.Arg[6];
            double ici = context.Arg[16];
            bool clog = context.DoC;
            double t = context.Arg[13] < 0.05 ? Math.Abs(PDF.tfromp((1.0 - ici) / 2.0, context.Arg[14])) : PDF.gauinv((1.0 + ici) / 2.0);

            string yAxisTitle = context.Labels[2] + " / " + context.Labels[1];
            string xAxisTitle = context.Labels[0];
            y[0] = Constant.MISSING; //  Force no point at (0,0)
            x[0] = Constant.MISSING;

            ParameterBag outputParameters = new();
            var options = new LogitOptions("Proportional Response with " + Formatting.XRound(ici * 100, 1) + "% CI", model, t, sw, s1, a, b, xAxisTitle, yAxisTitle, clog);
            if (context.Arg.Length > 21)
            {
                options.VarianceIntercept = context.Arg[19];
                options.CovarianceInterceptSlope = context.Arg[20];
                options.VarianceSlope = context.Arg[21];
            }
            outputParameters.AddOutput("chart", ChartRendererFactory.PrepForLater(ChartType.Logit, options, new DoubleSeries(x, xAxisTitle), new DoubleSeries(y, yAxisTitle)));
            return new StepOutput(outputParameters);
        }

        /// <summary>
        /// The proportion that the fitted curve expects to respond at a chosen dose, the natural rate of response included.
        /// </summary>
        public static StepOutput RptProbitInterpolateX(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            int model = context.M;
            double a = context.Arg[1];
            double b = context.Arg[2];
            bool clog = context.DoC;
            double c2 = context.Arg[18];
            string[] label = context.Labels;

            // Interpolate X value
            double xval = parameters["newx"].AsDouble;
            if (xval < 0)
                throw new TemplateOperationCancelledException();

            ParameterBag outputParameters = new();
            if (xval == 0.0)
                xval = 1.0E-30;
            if (clog)
                xval = Math.Log(xval) / Math.Log(10.0);
            double yval = a + b * xval;
            outputParameters.AddOutput("x_lab", label[0]);
            outputParameters.AddOutput("x", xval);
            if (model == 1)
                yval = PDF.alnorm(yval);
            else
                yval = ProbitResponse(ProbitModel.Logit, yval);
            outputParameters.AddOutput("resp", yval);
            List<ParameterBag> mortality = new();
            if (c2 > 0)
            {
                ParameterBag withMortality = new();
                withMortality.AddOutput("mort", c2 + yval * (1.0 - c2));
                mortality.Add(withMortality);
            }
            outputParameters.AddOutput("*mortality", mortality);
            return new StepOutput(outputParameters);
        }


        /// <summary>
        /// The dose at which the fitted curve expects a chosen proportion to respond.
        /// </summary>
        public static StepOutput RptProbitInterpolateY(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            int model = context.M;
            double a = context.Arg[1];
            double b = context.Arg[2];
            bool clog = context.DoC;
            double c2 = context.Arg[18];
            string[] label = context.Labels;
            double qdose;

            // Interpolate Y value
            double yval = parameters["newy"].AsDouble;
            if (yval <= 0 || yval >= 1)
                throw new TemplateOperationCancelledException();

            ParameterBag outputParameters = new();
            outputParameters.AddOutput("resp", yval);
            outputParameters.AddOutput("mort", c2 > 0 ? "Not considering natural mortality." : string.Empty);
            if (model == 1)
                qdose = PDF.gauinv(yval);
            else
                qdose = 0.5 * Math.Log(yval / (1.0 - yval));
            qdose = (qdose - a) / b;
            if (clog)
                qdose = Math.Exp(qdose * Math.Log(10.0));
            outputParameters.AddOutput("x_lab", label[0]);
            outputParameters.AddOutput("x", qdose);
            return new StepOutput(outputParameters);
        }


        /// <summary>
        /// More of a probit analysis: the number of cycles, the sums of squares and products, the variance and standard errors of the slope and of the
        /// natural rate of response, and the number expected to respond at each dose.
        /// </summary>
        public static StepOutput RptProbitMore(ParameterBag parameters)
        {
            MultipleLinearRegressionContext context = (MultipleLinearRegressionContext)parameters["context"].AsObject;
            int model = context.M;
            double a = context.Arg[1];
            double b = context.Arg[2];
            double varb = context.Arg[4];
            // double sw = context.ARG[ 5 ]; 
            double s1 = context.Arg[6];
            double s2 = context.Arg[7];
            double s3 = context.Arg[8];
            double seh = context.Arg[9];
            double se = context.Arg[10];
            double cse = context.Arg[11];
            double cseh = context.Arg[12];
            double hetp = context.Arg[13];
            // double ici = context.ARG[ 16 ]; 
            bool clog = context.DoC;
            // int nx = context.DF; 
            double c1 = context.Arg[17];
            double c2 = context.Arg[18];
            int laps = context.P;
            int k = context.DF;
            // string[] Label = context.Label; 
            double[] dv = context.DV;
            double[] sv = context.SV;
            double[] rv = context.RV;
            int i;

            ParameterBag outputParameters = new();
            outputParameters.AddOutput("itr", laps);
            outputParameters.AddOutput("sxx", s1);
            outputParameters.AddOutput("sxy", s2);
            outputParameters.AddOutput("syy", s3);
            outputParameters.AddOutput("var_b", varb);
            if (hetp < 0.05)
            {
                outputParameters.AddOutput("het", "with heterogeneity");
                outputParameters.AddOutput("seb", seh);
            }
            else
            {
                outputParameters.AddOutput("het", "without heterogeneity");
                outputParameters.AddOutput("seb", se);
            }
            if (c1 != 0)
            {
                IList<ParameterBag> naturalList = new List<ParameterBag>();
                outputParameters.AddOutput("*natural", naturalList);
                ParameterBag naturalParameters = new();
                naturalList.Add(naturalParameters);
                naturalParameters.AddOutput("c", c2);
                if (hetp < 0.05)
                {
                    naturalParameters.AddOutput("het_c", "with heterogeneity");
                    naturalParameters.AddOutput("seb_c", cseh);
                }
                else
                {
                    naturalParameters.AddOutput("het_c", "without heterogeneity");
                    naturalParameters.AddOutput("seb_c", cse);
                }
            }
            else
            {
                outputParameters.AddOutput("*natural", null);
            }
            IList<ParameterBag> obsList = new List<ParameterBag>();
            outputParameters.AddOutput("*obs", obsList);
            for (i = 1; i <= k; i++)
            {
                double xval = dv[i];
                if (xval == 0)
                    xval = 1.0E-30;
                if (clog)
                    xval = Math.Log(xval) / Math.Log(10.0);
                double yval = a + b * xval;
                // int ifa = 0; 
                if (model == 1)
                    yval = PDF.alnorm(yval);
                else
                    yval = ProbitResponse(ProbitModel.Logit, yval);
                yval = c2 + yval * (1.0 - c2);
                double ex = yval * sv[i];
                ParameterBag obsParameters = new();
                obsList.Add(obsParameters);
                obsParameters.AddOutput("obs", i);
                obsParameters.AddOutput("sub", sv[i]);
                obsParameters.AddOutput("res", rv[i]);
                obsParameters.AddOutput("exp", ex);
                obsParameters.AddOutput("dev", rv[i] - ex);
            }
            return new StepOutput(outputParameters);
        }
    }
}

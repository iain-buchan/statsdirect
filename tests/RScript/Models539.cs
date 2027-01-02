using System.Text.RegularExpressions;
using StatsDirect.Charting;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.R;
using StatsDirect.Templates;
using StatsDirect.Utilities;

internal static partial class Program
{
    // The regression engine and model recipes in 5.3.9. Each case is acquired from worksheet cells, run through the template processor,
    // and compared with its native output bag, with R's replay of the recorded run and, where a native figure changed, with an
    // independent fit of the literal data in R.
    private static void CheckModels539(string folder)
    {
        RRecipes.Folder = Metadata("Recipes");
        Directory.CreateDirectory(folder);
        CheckModels539FewerRows(folder);
        CheckModels539LonePredictor(folder);
        CheckModels539NoPredictorLeft(folder);
        CheckModels539ZeroResidualDf(folder);
        CheckModels539ScaledWald(folder);
        CheckModels539Schwarz(folder);
        CheckModels539HosmerLemeshowCuts(folder);
        CheckModels539ConstantPredictor(folder);
        CheckModels539CoxSplit(folder);
        CheckModels539CoxNames(folder);
        CheckModels539LoessTitles(folder);
        CheckModels539NoInterceptLrDf(folder);
        CheckModels539MissingPredictorStack(folder);
    }

    private static readonly double[] Models539Y = { 8.73, 8.83, 14.58, 9.89, 9.16, 11.35, 5.24, 7.19, 13.24, 7.65 };
    private static readonly double[] Models539X1 = { 7.55, 5.12, 7.15, 5.93, 3.56, 4.63, 2.06, 2.18, 9.42, 7.08 };
    private static readonly double[] Models539X2 = { 1, 0, 1, 1, 0, 1, 0, 1, 1, 0 };

    /// <summary>Worksheet cells, a column for each (title, values); a missing value is a blank cell. Acquired as the grid acquires a selection.</summary>
    private static Func<DataAcquisitionMode, int[], DataFrame> Models539Sheet(params (string title, double[] values)[] columns)
    {
        RecordCells cells = new(columns.Select(c => new object[] { c.title }.Concat(c.values.Select(v => v == Constant.MISSING ? null : (object)v)).ToArray()).ToArray());
        int rows = columns[0].values.Length + 1;
        return (mode, selected) =>
        {
            DataFrame frame = new();
            foreach (int column in selected)
                foreach (IVariable variable in cells.Acquire(column, 0, rows, mode).Variables)
                    frame.Variables.Add(variable);
            return frame;
        };
    }

    private static DataFrame Models539Select(Func<DataAcquisitionMode, int[], DataFrame> sheet, params int[] columns) => sheet(DataAcquisitionMode.NumericPreserveRows, columns);
    private static double Models539Number(ParameterBag bag, string key) => Convert.ToDouble(bag[key].AsObject, inv);
    private static IList<ParameterBag> Models539Block(ParameterBag bag, string key) => (IList<ParameterBag>)bag["*" + key].AsObject;
    private static string Models539Vector(IEnumerable<double> values) => RScriptWriter.Vector(values.Cast<object>().ToArray());
    private static string Models539Equal(string expression, IEnumerable<double> expected, double tolerance = 1e-8) =>
        "stopifnot(isTRUE(all.equal(unname(c(" + expression + "))," + Models539Vector(expected) + ",tolerance=" + tolerance.ToString("R", inv) + ",check.attributes=FALSE)))\n";
    private static string[] Models539Warnings(ParameterBag bag) => Models539Block(bag, "warn").Select(w => w["warn"].AsString).ToArray();

    /// <summary>R run on the replay of the recorded run, with the given checks after it: the output, which must reach the end.</summary>
    private static string Models539Verify(string folder, string label, OperationRun run, string assertions)
    {
        RScript script = RScriptWriter.Write(Record(run), null, null);
        Check(script.HasRecipe && !script.DataUnavailable, label + " exports the acquired data and settings for replay");
        string result = RunR(script.Text + "\n" + assertions + "\ncat('MODELS_539_OK\\n')\n", Path.Combine(folder, label));
        Check(result.Contains("MODELS_539_OK"), label + " replays in R and agrees with the native figures");
        return result;
    }

    private static (OperationRun run, ParameterBag model) Models539Linear(Func<DataAcquisitionMode, int[], DataFrame> sheet, int outcome, int weights, int[] predictors, bool intercept)
    {
        Dictionary<string, object> answers = new()
        {
            ["outcome"] = Models539Select(sheet, outcome), ["predictors"] = Models539Select(sheet, predictors), ["ci"] = .95,
            ["calculateIntercept"] = intercept, ["useWeights"] = weights >= 0
        };
        if (weights >= 0)
            answers["weights"] = Models539Select(sheet, weights);
        var (run, output) = Run("MultipleLinearRegression", answers);
        return (run, output.ParameterBag);
    }

    private static ParameterBag Models539Anova(ParameterBag model) => Run("MultipleLinearRegressionAnova", new() { ["ci"] = .95 }, model).output.ParameterBag;

    // Item 1: rows left out for missing values or zero weights must not leave fewer rows than parameters (a residual df of -1 and a
    // meaningless F); both routes are refused, with a message.
    private static void CheckModels539FewerRows(string folder)
    {
        double[] two = { 1, 1, 0, 0, 0, 0, 0, 0, 0, 0 }, one = { 1, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        double[] gappy = (double[])Models539Y.Clone();
        for (int i = 1; i < 9; i++) gappy[i] = Constant.MISSING;
        var sheet = Models539Sheet(("Y", Models539Y), ("Two", two), ("One", one), ("X1", Models539X1), ("X2", Models539X2), ("Gappy", gappy));
        foreach (var (label, outcome, weights, predictors) in new[] { ("zero weights", 0, 1, new[] { 3, 4 }), ("missing outcomes", 5, -1, new[] { 3, 4 }), ("one positive weight", 0, 2, new[] { 3 }) })
        {
            try
            {
                var (_, model) = Models539Linear(sheet, outcome, weights, predictors, true);
                Check(false, "multiple regression with " + label + " must refuse fewer usable rows than parameters (residual df " + (Models539Anova(model)["res_df"].AsObject) + ")");
            }
            catch (Exception ex) when (ex.GetBaseException().Message.Contains("fewer complete observations with positive prior weight than parameters"))
            {
                Check(true, "multiple regression with " + label + " refuses fewer usable rows than parameters");
            }
        }

        // Not refused: fewer rows than parameters where predictors that the others account for leave fewer parameters than rows. The
        // refit has residual df, as lm's fit has (5.3.8 fitted these as lm does; the refusal had reached them). Both routes: zero weights
        // and missing outcomes leave 5 rows for an intercept and 5 predictors of rank 3.
        double[] w5 = { 1, 2, 0, 1, 0, 3, 0, 1, 0, 0 };
        double[] gappy5 = Models539Y.Select((v, i) => w5[i] > 0 ? v : Constant.MISSING).ToArray();
        double[] a2 = Models539X1.Select(v => 2 * v).ToArray(), b3 = Models539X2.Select(v => 3 * v).ToArray();
        var aliased = Models539Sheet(("Y", Models539Y), ("W", w5), ("A", Models539X1), ("B", Models539X2), ("A2", a2), ("B3", b3), ("Acopy", (double[])Models539X1.Clone()), ("Gappy", gappy5));
        int[] used = Enumerable.Range(0, 10).Where(i => w5[i] > 0).ToArray();
        foreach (var (label, outcome, weighted) in new[] { ("zero-weights", 0, true), ("missing-outcomes", 7, false) })
        {
            var (run, model) = Models539Linear(aliased, outcome, weighted ? 1 : -1, new[] { 2, 3, 4, 5, 6 }, true);
            Check(Models539Warnings(model).Any(w => w.StartsWith("A2, B3, Acopy dropped from the model", StringComparison.Ordinal)),
                "aliased predictors with " + label + ": fewer rows than parameters, but the three aliased predictors are dropped and the model refitted");
            var coefficients = Models539Block(Models539Block(model, "row")[0], "col");
            ParameterBag anova = Models539Anova(model);
            string data = "Y <- " + Models539Vector(used.Select(i => Models539Y[i])) + "\nA <- " + Models539Vector(used.Select(i => Models539X1[i])) +
                "\nB <- " + Models539Vector(used.Select(i => Models539X2[i])) + "\nA2 <- 2 * A\nB3 <- 3 * B\nAcopy <- A\nW <- " + Models539Vector(used.Select(i => weighted ? w5[i] : 1.0)) + "\n";
            string oracle = data + "m <- lm(Y ~ A + B + A2 + B3 + Acopy, weights = W)\nms <- summary(m)\nstopifnot(m$rank == 3L, m$df.residual == 2L)\n" +
                Models539Equal("coef(m)[1:3]", coefficients.Select(c => Models539Number(c, "val_b")), 1e-9) +
                Models539Equal("m$df.residual, ms$sigma, 100 * ms$r.squared, 100 * ms$adj.r.squared", new[] { "res_df", "mse", "r2", "ra2" }.Select(key => Models539Number(anova, key)), 1e-9) +
                "stopifnot(fit$rank == 3L)\n";
            Check(coefficients.Count == 3 && Models539Number(anova, "res_df") == 2, "aliased predictors with " + label + ": three parameters on five rows, with 2 residual df");
            Models539Verify(folder, "aliased-fewer-rows-" + label, run, oracle);
        }
    }

    // Item 2: a lone aliased predictor (a constant beside the intercept, a column of zeros without one) is dropped and refitted, so that
    // the residual df, root MSE and adjusted R squared are those of the model without it, as lm gives them.
    private static void CheckModels539LonePredictor(string folder)
    {
        double[] weights = { 1, 2, 1, 3, 2, 1, 2, 3, 1, 2 };
        var sheet = Models539Sheet(("Y", Models539Y), ("W", weights), ("C", Enumerable.Repeat(3.0, 10).ToArray()), ("Z", new double[10]));
        foreach (var (label, weighted, predictor, intercept) in new[] { ("constant", false, 2, true), ("weighted-constant", true, 2, true), ("zeros-no-intercept", false, 3, false) })
        {
            var (run, model) = Models539Linear(sheet, 0, weighted ? 1 : -1, new[] { predictor }, intercept);
            string title = predictor == 2 ? "C" : "Z";
            Check(Models539Warnings(model).Any(w => w.StartsWith(title + " dropped from the model", StringComparison.Ordinal)), label + ": the aliased predictor is dropped with a warning");
            var coefficients = Models539Block(Models539Block(model, "row")[0], "col");
            Check(coefficients.Count == (intercept ? 1 : 0), label + ": the refit has the intercept alone, or nothing without one");
            ParameterBag anova = Models539Anova(model);
            Check(Models539Number(anova, "reg_df") == 0 && Models539Number(anova, "f") == Constant.MISSING && Models539Number(anova, "p") == Constant.MISSING && Models539Number(anova, "reg_mean") == Constant.MISSING,
                label + ": no regression df, so no regression mean square, F or P");
            string data = "Y <- " + Models539Vector(Models539Y) + "\nW <- " + Models539Vector(weighted ? weights : Enumerable.Repeat(1.0, 10)) + "\n";
            string oracle = data + "m <- lm(Y ~ " + (intercept ? "1" : "0") + ", weights = W)\nms <- summary(m)\n" +
                Models539Equal("m$df.residual, ms$sigma, 100 * ms$r.squared, 100 * ms$adj.r.squared, sum(W * residuals(m)^2), m$df.residual",
                    new[] { "res_df", "mse", "r2", "ra2", "res_sum", "tot_df" }.Select(key => Models539Number(anova, key)), 1e-10) +
                (intercept ? Models539Equal("coef(m)", new[] { Models539Number(coefficients[0], "val_b") }, 1e-12) : "");
            string output = Models539Verify(folder, "lone-" + label, run, oracle);
            Check(Regex.IsMatch(output, @"^Residual +" + Regex.Escape(Models539R(anova, "res_sum")) + " +" + Models539Number(anova, "res_df").ToString(inv) + " ", RegexOptions.Multiline) &&
                Regex.IsMatch(output, @"^Root MSE = " + Regex.Escape(Models539R(anova, "mse")) + @"\s*$", RegexOptions.Multiline),
                label + ": the replay prints the native residual line and root MSE");
        }
    }

    /// <summary>A figure as the replay prints it: to 6 places with trailing zeros dropped.</summary>
    private static string Models539R(ParameterBag bag, string key) => Math.Round(Models539Number(bag, key), 6).ToString("0.######", inv);

    // Item 3: with every predictor dropped beside the intercept the ANOVA has no regression df (it had one, and read a slope that is not
    // there); its follow-ons run, and best subset selection says there is nothing to choose.
    private static void CheckModels539NoPredictorLeft(string folder)
    {
        foreach (int rows in new[] { 10, 3 })
        {
            double[] y = Models539Y.Take(rows).ToArray();
            var sheet = Models539Sheet(("Y", y), ("C1", Enumerable.Repeat(3.0, rows).ToArray()), ("C2", Enumerable.Repeat(5.0, rows).ToArray()));
            var (run, model) = Models539Linear(sheet, 0, -1, new[] { 1, 2 }, true);
            Check(Models539Warnings(model).Any(w => w.StartsWith("C1, C2 dropped from the model", StringComparison.Ordinal)), rows + " rows: both constants are dropped beside the intercept");
            ParameterBag anova = Models539Anova(model);
            Check(Models539Number(anova, "reg_df") == 0 && Models539Number(anova, "res_df") == rows - 1 && Models539Number(anova, "f") == Constant.MISSING && Models539Number(anova, "r2") == 0,
                rows + " rows: the ANOVA of the intercept alone has no regression df and no F");
            string oracle = "Y <- " + Models539Vector(y) + "\nm <- lm(Y ~ 1)\nms <- summary(m)\n" +
                Models539Equal("ms$sigma, 100 * ms$adj.r.squared, deviance(m), sum((Y - mean(Y))^2)", new[] { "mse", "ra2", "res_sum", "tot_sum" }.Select(key => Models539Number(anova, key)), 1e-10);
            Models539Verify(folder, "no-predictor-left-" + rows, run, oracle);
            if (rows != 10)
                continue;
            foreach (var (name, answers) in new (string, Dictionary<string, object>)[]
            {
                ("MultipleLinearRegressionParameterDetail", new()), ("MultipleLinearRegressionPrediction", new() { ["candidatePredictors"] = model["candidatePredictors"].AsDataFrame }),
                ("MultipleLinearRegressionResiduals", new() { ["options"] = new Dictionary<string, bool>() }), ("PlotMultipleLinearRegressionResiduals", new()), ("Xxi", new() { ["outputToGrid"] = false })
            })
            {
                Run(name, answers, model);
                Check(true, "the intercept-only model's " + name + " follow-on runs");
            }
            try
            {
                Run("MultipleLinearRegressionBestSubset", new() { ["selectedPredictors"] = new bool[0], ["selector"] = "minimumMallows" }, model);
                Check(false, "best subset selection must refuse a model with no predictors left");
            }
            catch (Exception ex) when (ex.GetBaseException().Message.Contains("No subset of the predictors can be chosen"))
            {
                Check(true, "best subset selection says a model with no predictors left has no subset to choose");
            }
        }
    }

    // Items 14 and 10: as many usable rows as parameters, reached through zero weights or missing values, is an exact fit. Native t, P, F,
    // residual mean square, root MSE, adjusted R squared and Durbin-Watson are unavailable (R gives NaN), the residual sum of squares is
    // 0 and R squared 100%; the replay completes and prints *. (With these weights the singular value fallback had given t and F of 0,
    // adjusted R squared of minus infinity, and a residual sum of squares of 53.02 on 0 df with R squared 30.34%.)
    private static void CheckModels539ZeroResidualDf(string folder)
    {
        double[] y = Models539Y.Take(7).ToArray(), x1 = Models539X1.Take(7).ToArray(), x2 = Models539X2.Take(7).ToArray();
        double[] weights = { 1, 2, 1, 0, 0, 0, 0 };
        double[] gappy = (double[])y.Clone();
        gappy[1] = gappy[3] = gappy[4] = gappy[5] = Constant.MISSING;
        var sheet = Models539Sheet(("Y", y), ("W", weights), ("X1", x1), ("X2", x2), ("Gappy", gappy));
        foreach (var (label, outcome, weighted, used) in new[] { ("zero-weights", 0, true, new[] { 0, 1, 2 }), ("missing-values", 4, false, new[] { 0, 2, 6 }) })
        {
            var (run, model) = Models539Linear(sheet, outcome, weighted ? 1 : -1, new[] { 2, 3 }, true);
            Check(Models539Warnings(model).Any(w => w.StartsWith("saturated model", StringComparison.Ordinal)) && !Models539Warnings(model).Any(w => w.Contains("SVD")),
                label + ": the exact fit is kept, with a warning that it is saturated");
            var coefficients = Models539Block(Models539Block(model, "row")[0], "col");
            Check(coefficients.All(c => double.IsNaN(Models539Number(c, "t")) && !double.IsFinite(Models539Number(c, "p"))) &&
                coefficients.Skip(1).All(c => double.IsNaN(Models539Number(Models539Block(c, "r")[0], "rp"))),
                label + ": no t, P or partial correlation without residual df");
            ParameterBag anova = Models539Anova(model);
            Check(new[] { "res_mean", "mse", "f", "p", "ra2", "dw" }.All(key => Models539Number(anova, key) == Constant.MISSING) && Models539Number(anova, "res_df") == 0,
                label + ": no residual mean square, root MSE, F, P, adjusted R squared or Durbin-Watson without residual df");
            Check(Math.Abs(Models539Number(anova, "res_sum")) <= 1e-9 * Models539Number(anova, "tot_sum") && Math.Abs(Models539Number(anova, "r2") - 100) <= 1e-7,
                label + ": the exact fit has no residual sum of squares and R squared of 100%");
            string data = "Y <- " + Models539Vector(used.Select(i => y[i])) + "\nX1 <- " + Models539Vector(used.Select(i => x1[i])) + "\nX2 <- " + Models539Vector(used.Select(i => x2[i])) +
                "\nW <- " + Models539Vector(used.Select(i => weighted ? weights[i] : 1.0)) + "\n";
            string oracle = data + "m <- lm(Y ~ X1 + X2, weights = W)\n" +
                Models539Equal("coef(m)", coefficients.Select(c => Models539Number(c, "val_b")), 1e-9) +
                Models539Equal("sum((W * (fitted(m) - weighted.mean(Y, W)))^2 / W), m$df.residual", new[] { Models539Number(anova, "reg_sum"), 0 }, 1e-9);
            string output = Models539Verify(folder, "zero-df-" + label, run, oracle);
            Check(UnavailableRegressionTests(output, 2) && output.Contains("Root MSE = *") && Regex.IsMatch(output, @"F = \* +P = \*") && output.Contains("Ra2 = *%"),
                label + ": the replay prints * for each statistic that needs residual df");
        }
    }

    private static Dictionary<string, object> Models539PoissonAnswers(Func<DataAcquisitionMode, int[], DataFrame> sheet, int[] predictors, bool intercept, bool exposed, bool weighted) => new()
    {
        ["response"] = Models539Select(sheet, 0), ["weight"] = weighted ? Models539Select(sheet, 1) : null, ["exposure"] = exposed ? Models539Select(sheet, 2) : null,
        ["predictors"] = Models539Select(sheet, predictors), ["gamma"] = .95, ["grouping"] = "individual", 
        ["intercept"] = intercept, ["weights"] = weighted, ["has-exposure"] = exposed ? "true" : "false"
    };

    private static readonly double[] Models539Counts = { 2, 5, 9, 14, 20, 11, 6, 4, 8, 7, 12, 16 };
    private static readonly double[] Models539Exposures = { 100, 120, 140, 160, 180, 150, 110, 90, 130, 120, 150, 170 };
    private static readonly double[] Models539Dose = Enumerable.Range(0, 12).Select(i => 1.5 + i).ToArray();

    // Item 4: a scaled Wald z that cannot be had (no scale at zero residual df, or a standard error of 0) has no P; it had been 0, or
    // the P of the parameter before, printed as P < 0.0000001.
    private static void CheckModels539ScaledWald(string folder)
    {
        var saturated = Models539Sheet(("Outcome", new[] { 2d, 5, 8, 13, 7, 11 }), ("Prior", new[] { 1d, 1, 1, 1, 0, 0 }), ("Exposure", Enumerable.Repeat(1d, 6).ToArray()),
            ("X1", new[] { 0d, 1, 0, 0, 1, 1 }), ("X2", new[] { 0d, 0, 1, 0, 1, 1 }), ("X3", new[] { 0d, 0, 0, 1, 1, 1 }));
        var (_, output) = Run("PoissonRegression", Models539PoissonAnswers(saturated, new[] { 3, 4, 5 }, true, false, true));
        var (run, analysis) = Run("PoissonRegressionModel", new(), output.ParameterBag);
        ParameterBag model = analysis.ParameterBag;
        Check(Models539Number(model, "idf") == 0 && Models539Number(model, "sp") == Constant.MISSING &&
            Models539Block(model, "scaled").All(row => Models539Number(row, "z") == Constant.MISSING && Models539Number(row, "p") == Constant.MISSING),
            "saturated Poisson: no scale, so no scaled Wald z or P");
        string rendered = Models539Verify(folder, "scaled-wald-saturated", run,
            "stopifnot(fit$df.residual == 0L, is.na(scale), all(is.na(scaled_se)), all(is.na(scaled_z)))\n");
        Check(Regex.IsMatch(rendered, @"(?m)^Parameter +Scaled Standard Error +Scaled Wald z +P *\r?$") &&
              Regex.Matches(rendered, @"(?m)^(Intercept|X\d) +\* +\* +\* *\r?$").Select(m => m.Groups[1].Value)
                  .SequenceEqual(new[] { "Intercept", "X1", "X2", "X3" }),
              "saturated Poisson: the replay prints unavailable scaled standard error, Wald z and P for each parameter");

        var aliased = Models539Sheet(("Outcome", Models539Counts), ("Prior", Enumerable.Repeat(1d, 12).ToArray()), ("Exposure", Models539Exposures), ("Dose", Models539Dose), ("Zero", new double[12]));
        (_, output) = Run("PoissonRegression", Models539PoissonAnswers(aliased, new[] { 3, 4 }, true, true, false));
        (run, analysis) = Run("PoissonRegressionModel", new(), output.ParameterBag);
        model = analysis.ParameterBag;
        var scaled = Models539Block(model, "scaled");
        Check(Models539Number(model, "idf") == 10 && Models539Number(scaled[2], "z") == Constant.MISSING && Models539Number(scaled[2], "p") == Constant.MISSING &&
            scaled.Take(2).All(row => Models539Number(row, "p") >= 0 && Models539Number(row, "p") <= 1),
            "Poisson with a column of zeros: its scaled Wald z and P are unavailable, not the P of the predictor before");
        rendered = Models539Verify(folder, "scaled-wald-aliased", run,
            Models539Equal("2 * pnorm(-abs(s[1:2, 1] / (s[1:2, 2] * sqrt(scale))))", scaled.Take(2).Select(row => Models539Number(row, "p")), 1e-7) +
            "stopifnot(is.na(coef(fit)[3]), is.na(scaled_se[3]), is.na(scaled_z[3]))\n");
        Check(Regex.IsMatch(rendered, @"(?m)^Zero +\* +\* +\* *\r?$"),
            "Poisson model analysis keeps the aliased predictor in the scaled table without an estimate");
    }

    private static Dictionary<string, object> Models539LogisticAnswers(Func<DataAcquisitionMode, int[], DataFrame> sheet, int[] predictors, bool intercept = true, bool grouped = true) => grouped
        ? new()
        {
            ["response"] = Models539Select(sheet, 0), ["total"] = Models539Select(sheet, 1), ["weight"] = Models539Select(sheet, 2), ["predictors"] = Models539Select(sheet, predictors),
            ["gamma"] = .95, ["grouping"] = "grouped", ["intercept"] = intercept, ["weights"] = true
        }
        : new()
        {
            ["response"] = Models539Select(sheet, 0), ["weight"] = Models539Select(sheet, 1), ["predictors"] = Models539Select(sheet, predictors),
            ["gamma"] = .95, ["grouping"] = "individual", ["intercept"] = intercept, ["weights"] = true
        };

    // Item 5: the logistic Schwarz criterion counts the covariate patterns that have a positive prior weight, so that zero weights give
    // what deleting those rows gives (it had counted them: dev + 4 ln 13 where deletion gives dev + 4 ln 10).
    private static void CheckModels539Schwarz(string folder)
    {
        double[] total = { 41, 14, 17, 54, 15, 46, 25, 45, 43, 30, 57, 9, 38 }, responders = { 7, 6, 13, 30, 7, 28, 23, 28, 23, 16, 32, 1, 11 };
        double[] weight = { 3, 2, 4, 2, 0, 1, 2, 0, 2, 4, 0, 4, 3 };
        double[] dose = { 0.7, 1.5, 6, 4.6, 1.3, 4.4, 2.6, 0.9, 3.9, 3.9, 4.1, 2.1, 2.3 }, male = { 0, 0, 1, 0, 1, 1, 1, 1, 0, 1, 1, 0, 0 };
        double[] age = { 51.5, 41.5, 52.5, 21.5, 44.5, 35.5, 58.5, 58.5, 28.5, 30.5, 54.5, 23.5, 46.5 };
        int[] kept = Enumerable.Range(0, 13).Where(i => weight[i] > 0).ToArray();
        double[] Kept(double[] v) => kept.Select(i => v[i]).ToArray();
        var withZeros = Models539Sheet(("Responders", responders), ("Total", total), ("Prior weight", weight), ("Dose", dose), ("Male", male), ("Age", age));
        var deleted = Models539Sheet(("Responders", Kept(responders)), ("Total", Kept(total)), ("Prior weight", Kept(weight)), ("Dose", Kept(dose)), ("Male", Kept(male)), ("Age", Kept(age)));
        var (run, output) = Run("LogisticRegression", Models539LogisticAnswers(withZeros, new[] { 3, 4, 5 }));
        ParameterBag zero = Run("LogisticRegressionModel", new(), output.ParameterBag).output.ParameterBag;
        ParameterBag removed = Run("LogisticRegressionModel", new(), Run("LogisticRegression", Models539LogisticAnswers(deleted, new[] { 3, 4, 5 })).output.ParameterBag).output.ParameterBag;
        Check(Close(Models539Number(zero, "sch"), Models539Number(removed, "sch"), 1e-12) && Close(Models539Number(zero, "aka"), Models539Number(removed, "aka"), 1e-12),
            "logistic zero prior weights: the Schwarz criterion is that of the run without those rows (" + Models539Number(zero, "sch").ToString("R", inv) + ")");
        string oracle = "r <- " + Models539Vector(Kept(responders)) + "\nn <- " + Models539Vector(Kept(total)) + "\nw <- " + Models539Vector(Kept(weight)) +
            "\nd <- " + Models539Vector(Kept(dose)) + "\nm <- " + Models539Vector(Kept(male)) + "\na <- " + Models539Vector(Kept(age)) + "\n" +
            "g <- glm(cbind(r, n - r) ~ d + m + a, family = binomial, weights = w, control = glm.control(epsilon = 1e-12, maxit = 100))\n" +
            Models539Equal("deviance(g) + length(coef(g)) * log(nobs(g))", new[] { Models539Number(zero, "sch") }, 1e-8);
        string rendered = Models539Verify(folder, "schwarz-zero-weights", run, oracle);
        Check(rendered.Contains("Schwarz information criterion = " + Models539R(zero, "sch")), "logistic zero prior weights: the replay prints the native Schwarz criterion");
    }

    // Item 6: Hosmer-Lemeshow cuts are decided within 1e-9 of the total. Forty records whose decimal weights total exactly 1 for each of
    // ten doses give ten groups and 8 df in any row order (in one order the sums came to 0.9999999999999999 and gave 7 df).
    private static void CheckModels539HosmerLemeshowCuts(string folder)
    {
        double[] firstResponse = { 0, 1, 0, 1, 0, 0, 1, 1, 1, 1, 0, 1, 1, 1, 1, 0, 0, 0, 1, 0, 0, 0, 0, 1, 1, 0, 1, 0, 1, 1, 0, 1, 0, 1, 1, 0, 0, 0, 1, 0 };
        double[] firstDose = { 2.5, 4.5, 1.5, 7.5, 4.5, 5.5, 6.5, 9.5, 7.5, 8.5, 4.5, 8.5, 5.5, 7.5, 9.5, 1.5, 2.5, 6.5, 2.5, 6.5, 2.5, 8.5, 1.5, 6.5, 5.5, 1.5, 7.5, 3.5, 10.5, 10.5, 8.5, 3.5, 3.5, 9.5, 10.5, 3.5, 5.5, 4.5, 10.5, 9.5 };
        double[] firstWeight = { 0.2, 0.4, 0.3, 0.2, 0.2, 0.3, 0.1, 0.1, 0.3, 0.3, 0.1, 0.2, 0.4, 0.1, 0.3, 0.1, 0.3, 0.2, 0.4, 0.4, 0.1, 0.4, 0.4, 0.3, 0.1, 0.2, 0.4, 0.1, 0.2, 0.4, 0.1, 0.3, 0.2, 0.4, 0.3, 0.4, 0.2, 0.3, 0.1, 0.2 };
        double[] secondResponse = { 1, 1, 1, 0, 1, 1, 1, 0, 1, 0, 0, 0, 0, 1, 0, 0, 1, 0, 1, 0, 1, 0, 1, 0, 0, 0, 0, 1, 1, 0, 0, 1, 1, 1, 1, 1, 0, 0, 1, 0 };
        double[] secondDose = { 6.5, 9.5, 7.5, 6.5, 10.5, 10.5, 5.5, 1.5, 2.5, 4.5, 4.5, 9.5, 3.5, 9.5, 1.5, 1.5, 9.5, 3.5, 8.5, 1.5, 6.5, 5.5, 4.5, 2.5, 8.5, 6.5, 3.5, 7.5, 7.5, 8.5, 2.5, 10.5, 3.5, 8.5, 7.5, 10.5, 4.5, 2.5, 5.5, 5.5 };
        double[] secondWeight = { 0.1, 0.4, 0.1, 0.4, 0.3, 0.2, 0.4, 0.3, 0.4, 0.2, 0.1, 0.2, 0.2, 0.1, 0.4, 0.2, 0.3, 0.1, 0.3, 0.1, 0.3, 0.2, 0.4, 0.3, 0.4, 0.2, 0.4, 0.3, 0.2, 0.1, 0.2, 0.1, 0.3, 0.2, 0.4, 0.4, 0.3, 0.1, 0.1, 0.3 };
        string Records(double[] r, double[] d, double[] w) => string.Join(";", Enumerable.Range(0, 40).Select(i => (r[i], d[i], w[i]).ToString()).OrderBy(s => s, StringComparer.Ordinal));
        Check(Records(firstResponse, firstDose, firstWeight) == Records(secondResponse, secondDose, secondWeight), "the two Hosmer-Lemeshow fixtures hold the same forty records");
        double? firstHl = null;
        foreach (var (label, response, dose, weight) in new[] { ("first", firstResponse, firstDose, firstWeight), ("second", secondResponse, secondDose, secondWeight) })
        {
            var sheet = Models539Sheet(("Outcome", response), ("Prior weight", weight), ("Dose", dose));
            var (run, output) = Run("LogisticRegression", Models539LogisticAnswers(sheet, new[] { 2 }, grouped: false));
            ParameterBag model = Run("LogisticRegressionModel", new(), output.ParameterBag).output.ParameterBag;
            double hl = Models539Number(model, "hl");
            Check(Models539Number(model, "df_hl") == 8 && (firstHl == null || Close(hl, firstHl.Value, 1e-9)), "Hosmer-Lemeshow in the " + label + " row order has ten groups and 8 df, whatever the order of the rows");
            firstHl ??= hl;
            // Each dose totals exactly 1 of the 10: the documented rule puts each in a group of its own.
            string oracle = "oracle <- rowsum(cbind(observed = responders * weight, expected = fitted(fit) * total * weight, total = total * weight), predictors[[1]])\n" +
                "stopifnot(isTRUE(all.equal(unname(oracle[, 'total']), rep(1, 10))))\n" +
                "oracle_hl <- sum((oracle[, 'observed'] - oracle[, 'expected'])^2 / (oracle[, 'expected'] * (1 - oracle[, 'expected'] / oracle[, 'total'])))\n" +
                Models539Equal("oracle_hl, hl, hldf", new[] { hl, hl, 8 }, 1e-9);
            string rendered = Models539Verify(folder, "hl-cuts-" + label, run, oracle);
            Check(rendered.Contains("Hosmer-Lemeshow test = " + Models539R(model, "hl") + "  df = 8 "), "the " + label + " order's replay prints the native Hosmer-Lemeshow test");
        }
    }

    // Item 7: with an intercept, a nonzero constant predictor is aliased: rank 1 and n - 1 residual df, the fit of the intercept alone,
    // with a coefficient of 0 for it (it had stopped the singular value decomposition, or left rank 2, 10 df and coefficients of 1e14).
    // The logistic fit shares the routine.
    private static void CheckModels539ConstantPredictor(string folder)
    {
        foreach (double c in new[] { 0.7, 1.3, 2, 3 })
            foreach (bool exposed in new[] { false, true })
            {
                var sheet = Models539Sheet(("Outcome", Models539Counts), ("Prior", Enumerable.Repeat(1d, 12).ToArray()), ("Exposure", Models539Exposures), ("Constant", Enumerable.Repeat(c, 12).ToArray()));
                string label = "poisson-constant-" + c.ToString(inv) + (exposed ? "-exposed" : "");
                var (run, output) = Run("PoissonRegression", Models539PoissonAnswers(sheet, new[] { 3 }, true, exposed, false));
                ParameterBag model = Run("PoissonRegressionModel", new(), output.ParameterBag).output.ParameterBag;
                var unscaled = Models539Block(model, "unscaled");
                double intercept = Math.Log(Models539Counts.Sum() / (exposed ? Models539Exposures.Sum() : 12.0));
                Check(Models539Number(model, "rank") == 1 && Models539Number(model, "idf") == 11 && Close(Models539Number(unscaled[0], "coef"), intercept, 1e-9) &&
                    Models539Number(unscaled[1], "coef") == 0 && Models539Number(unscaled[1], "err") == 0,
                    label + ": rank 1, 11 residual df and the intercept log(sum y / sum t), with no coefficient for the constant");
                string oracle = "y <- " + Models539Vector(Models539Counts) + "\nt <- " + Models539Vector(exposed ? Models539Exposures : Enumerable.Repeat(1.0, 12)) + "\n" +
                    "g <- glm(y ~ 1, offset = log(t), family = poisson, control = glm.control(epsilon = 1e-14, maxit = 100))\n" +
                    Models539Equal("deviance(g), g$df.residual, coef(g), sqrt(vcov(g)[1, 1])", new[] { Models539Number(model, "dev"), Models539Number(model, "idf"), Models539Number(unscaled[0], "coef"), Models539Number(unscaled[0], "err") }, 1e-8) +
                    Models539Equal("fit$rank, fit$df.residual, coef(fit)[1]", new[] { 1, 11, Models539Number(unscaled[0], "coef") }, 1e-8) + "stopifnot(is.na(coef(fit)[2]))\n";
                Models539Verify(folder, label, run, oracle);
            }
        double[] response = { 2, 3, 4, 5, 6, 8, 10, 11, 12, 14, 15, 17 }, weights = { 1, 2, 3, 1, 2, 3, 1, 2, 3, 1, 2, 3 };
        foreach (double c in new[] { 0.7, 2 })
        {
            var sheet = Models539Sheet(("Outcome", response), ("Total", Enumerable.Repeat(20d, 12).ToArray()), ("Prior", weights), ("Constant", Enumerable.Repeat(c, 12).ToArray()));
            string label = "logistic-constant-" + c.ToString(inv);
            var (run, output) = Run("LogisticRegression", Models539LogisticAnswers(sheet, new[] { 3 }));
            ParameterBag model = Run("LogisticRegressionModel", new(), output.ParameterBag).output.ParameterBag;
            var parameters = Models539Block(model, "parameters");
            Check(Models539Number(model, "rank") == 1 && Models539Number(model, "idf") == 2 && Models539Number(parameters[1], "coef") == 0,
                label + ": the three weight patterns give rank 1 and 2 residual df, with no coefficient for the constant");
            // the records stacked into their three patterns of prior weight, as the native analysis stacks them
            double[] r = Enumerable.Range(1, 3).Select(w => response.Where((_, i) => weights[i] == w).Sum()).ToArray(), n = Enumerable.Repeat(80.0, 3).ToArray();
            string oracle = "r <- " + Models539Vector(r) + "\nn <- " + Models539Vector(n) + "\nw <- c(1, 2, 3)\n" +
                "g <- glm(cbind(r, n - r) ~ 1, family = binomial, weights = w, control = glm.control(epsilon = 1e-14, maxit = 100))\n" +
                Models539Equal("deviance(g), g$df.residual, coef(g)", new[] { Models539Number(model, "dev"), Models539Number(model, "idf"), Models539Number(parameters[0], "coef") }, 1e-8) +
                "stopifnot(fit$rank == 1L, is.na(coef(fit)[2]))\n";
            Models539Verify(folder, label, run, oracle);
        }
    }

    private static Dictionary<string, object> Models539CoxAnswers(Func<DataAcquisitionMode, int[], DataFrame> sheet, int[] predictors) => new()
    {
        ["times"] = Models539Select(sheet, 0), ["events"] = Models539Select(sheet, 1), ["predictors"] = Models539Select(sheet, predictors), ["strata"] = null,
        ["centre-continuous-covariates"] = true, ["useTimesAdjustment"] = false
    };

    // Item 8: the survival plots are split by the choice in its place in the list, so that a predictor titled "None" or "Strata" is split
    // by, and of two predictors with one title the one chosen; natively and in the replay.
    private static void CheckModels539CoxSplit(string folder)
    {
        double[] times = { 6, 7, 10, 15, 19, 25, 2, 4, 8, 12, 14, 20, 23, 30 }, events = { 1, 1, 1, 1, 0, 1, 1, 1, 1, 0, 1, 1, 1, 0 };
        double[] treated = { 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1 }, female = { 1, 1, 0, 0, 1, 0, 1, 1, 0, 0, 0, 1, 1, 0 };
        double[] age = { 51, 63, 47, 58, 66, 49, 71, 55, 60, 44, 68, 52, 57, 62 };
        var cases = new (string label, (string, double[])[] predictors, int choice, int expectedGroup)[]
        {
            ("none-title-split", new[] { ("None", treated), ("Age", age) }, 0, 1),
            ("none-title-no-split", new[] { ("None", treated), ("Age", age) }, 1, 0),
            ("strata-title-split", new[] { ("Age", age), ("Strata", treated) }, 0, 2),
            ("duplicate-title-second", new[] { ("Z", treated), ("Z", female), ("Age", age) }, 1, 2),
        };
        foreach (var (label, predictors, choice, expectedGroup) in cases)
        {
            var sheet = Models539Sheet(new[] { ("Time", times), ("Event", events) }.Concat(predictors).ToArray());
            int[] columns = Enumerable.Range(2, predictors.Length).ToArray();
            var (run, output) = Run("CoxRegression", Models539CoxAnswers(sheet, columns));
            ParameterBag fit = output.ParameterBag;
            int choices = ((StringVariable)fit["subgroups"].AsDataFrame.Variables[0]).Length;
            bool[] split = new bool[choices];
            split[choice] = true;
            var (plotRun, plots) = Run("CoxHazardPlots", new() { ["use-tics"] = true, ["use-markers"] = true, ["group"] = split }, fit);
            var charts = Models539Block(plots.ParameterBag, "chart").Select(row => ((ChartDefinition)row["chart"].AsObject).ChartOptions).ToList();
            var survival = (CoxSurvivalOrHazardOptions)charts[0];
            Check(charts.Count == (expectedGroup > 0 ? 3 : 2) && survival.grouped == expectedGroup > 0 && !survival.stratified && (expectedGroup == 0 || survival.groupid == expectedGroup &&
                ((Cox2Options)charts[2]).groupid == expectedGroup), label + ": the native plots are split by choice " + choice + " of " + choices + (expectedGroup > 0 ? ", predictor " + expectedGroup : ", not at all"));
            string assertions = expectedGroup > 0
                ? "stopifnot(grouped, curve_count == 2L, identical(unname(baseline_rows[[" + expectedGroup + "]]), sort(unique(predictor_frame[[" + expectedGroup + "]]))), all(unlist(baseline_rows[-" + expectedGroup + "]) == 0))\n"
                : "stopifnot(!grouped, curve_count == 1L)\n";
            Models539Verify(folder, "cox-split-" + label, plotRun, assertions);
        }

        // A record that the fit leaves out (here one without a time) can hold a third value of a predictor that is binary in the records
        // the fit uses. The replay judges the predictors binary by those records, as the report does, so that the choices are the same and
        // it splits by the one chosen (it had counted the third value, and split by the next binary predictor, Female, instead).
        var incomplete = Models539Sheet(("Time", times.Append(Constant.MISSING).ToArray()), ("Event", events.Append(1d).ToArray()),
            ("Treated", treated.Append(2d).ToArray()), ("Female", female.Append(1d).ToArray()), ("Age", age.Append(50d).ToArray()));
        var (_, incompleteOutput) = Run("CoxRegression", Models539CoxAnswers(incomplete, new[] { 2, 3, 4 }));
        var offered = (StringVariable)incompleteOutput.ParameterBag["subgroups"].AsDataFrame.Variables[0];
        Check(offered.Length == 3 && offered.Data[0] == "Treated" && offered.Data[1] == "Female" && offered.Data[2] == "None",
            "Cox with an incomplete record: Treated and Female are binary in the records the fit uses");
        var (incompletePlotRun, incompletePlots) = Run("CoxHazardPlots", new() { ["use-tics"] = true, ["use-markers"] = true, ["group"] = new[] { true, false, false } }, incompleteOutput.ParameterBag);
        var incompleteSurvival = (CoxSurvivalOrHazardOptions)((ChartDefinition)Models539Block(incompletePlots.ParameterBag, "chart")[0]["chart"].AsObject).ChartOptions;
        Check(incompleteSurvival.grouped && incompleteSurvival.groupid == 1, "Cox with an incomplete record: the native plots are split by Treated");
        Models539Verify(folder, "cox-split-incomplete-record", incompletePlotRun,
            "stopifnot(identical(split_choices, c('Treated', 'Female', 'None')), grouped, split_by == 'Treated', curve_count == 2L, identical(unname(baseline_rows[[1]]), c(0, 1)), all(unlist(baseline_rows[-1]) == 0))\n");
    }

    // Item 12: the replay's unique predictor names, beyond linear regression, for Cox regression and its hazard ratio follow-on, from each
    // of the record's paths: values held in the record, a reread of the worksheet (above the 5,000 values a record holds), and values
    // entered without a worksheet. Held values had unique keys already; the other two paths gave both predictors the name Z.
    private static void CheckModels539CoxNames(string folder)
    {
        foreach (var (path, n) in new[] { ("held", 14), ("reread", 1100), ("entered", 14) })
        {
            Random random = new(539);
            double[] time = new double[n], events = new double[n], treated = new double[n], female = new double[n], age = new double[n];
            for (int i = 0; i < n; i++)
            {
                treated[i] = i % 2;
                female[i] = i / 3 % 2;
                age[i] = 40 + i * 7 % 35;
                time[i] = Math.Ceiling(-Math.Log(1 - random.NextDouble()) / Math.Exp(.6 * treated[i] - .4 * female[i] + .02 * (age[i] - 57)) * 20);
                events[i] = random.NextDouble() < .75 ? 1 : 0;
            }
            var columns = new[] { ("Time", time), ("Event", events), ("Z", treated), ("Z", female), ("Age", age) };
            RecordCells cells = new(columns.Select(c => new object[] { c.Item1 }.Concat(c.Item2.Cast<object>()).ToArray()).ToArray());
            DataFrame Frame(params int[] selected)
            {
                DataFrame frame = new();
                foreach (int c in selected)
                    frame.Variables.Add(path == "entered" ? Column(columns[c].Item1, (double[])columns[c].Item2.Clone()) : cells.Acquire(c, 0, n + 1, DataAcquisitionMode.NumericPreserveRows).Variables[0]);
                return frame;
            }
            var (run, output) = Run("CoxRegression", new()
            {
                ["times"] = Frame(0), ["events"] = Frame(1), ["predictors"] = Frame(2, 3, 4), ["strata"] = null,
                ["centre-continuous-covariates"] = true, ["useTimesAdjustment"] = false
            });
            ParameterBag fit = output.ParameterBag;
            var (ratioRun, ratios) = Run("CoxHazardRatios", new() { ["gamma"] = .9 }, fit);
            foreach (var (label, record) in new[] { ("model", Record(run)), ("ratios", Record(ratioRun)) })
            {
                var predictors = record.GetProperty("inputs").EnumerateArray().First(input => input.GetProperty("name").GetString() == "predictors");
                bool held = record.TryGetProperty("data", out _);
                Check(predictors.GetProperty("kind").GetString() == (path == "entered" ? "entered" : "frame") && held == (path == "held"),
                    "Cox " + label + " record keeps its predictors as " + path + " values");
                RScript script = RScriptWriter.Write(record, null, path == "reread" ? cells.Read : null);
                Check(script.HasRecipe && !script.DataUnavailable, "Cox " + label + " from " + path + " values exports its data for replay");
                string assertions = "stopifnot(identical(names(predictors), c('Z', 'Z_2', 'Age')))\n" + (label == "model"
                    ? Models539Equal("coef(fit)", Models539Block(fit, "pred").Select(row => Models539Number(row, "b")), 1e-7)
                    : Models539Equal("exp(coef(fit)), exp(coef(fit) - qnorm(0.95) * sqrt(diag(vcov(fit)))), exp(coef(fit) + qnorm(0.95) * sqrt(diag(vcov(fit))))",
                        new[] { "ec", "ell", "eul" }.SelectMany(key => Models539Block(ratios.ParameterBag, "hazard").Select(row => Models539Number(row, key))), 1e-7));
                string result = RunR(script.Text + "\n" + assertions + "cat('MODELS_539_OK\\n')\n", Path.Combine(folder, "cox-names-" + path + "-" + label));
                Check(result.Contains("MODELS_539_OK"), "Cox " + label + " from " + path + " values replays Z and Z_2 as two predictors, with the native figures");
            }
        }
    }

    // Item 9: two LOESS predictors with the same title are both fitted. The default formula and the data the program writes for R give
    // them distinct names (x and x_2, as the record keys them); the formula had named one column twice, and the program's R took the
    // second column where the replay's data frame took the first.
    private static void CheckModels539LoessTitles(string folder)
    {
        double[] lx = Enumerable.Range(1, 60).Select(i => i / 5d).ToArray(), lz = lx.Select(v => Math.Sin(v * .7)).ToArray();
        double[] ly = lx.Select((v, i) => 10 + v + 2 * lz[i] + Math.Cos(i)).ToArray();
        var sheet = Models539Sheet(("Y", ly), ("X", lx), ("X", lz));
        // the formula offered, as the dialog offers it, from the acquired frames
        Func<ITemplateProcessor, Parameter, ParameterBag, ITemplateHost, ParameterBag> byDefault =
            (processor, parameter, context, host) => new ParameterBag(parameter.Name, FilledParameterFactory.Input(((StringParameter)parameter).DefaultValue(processor, context)));
        var (run, output) = Run("LOESS", new()
        {
            ["outcome"] = sheet(DataAcquisitionMode.NumericReplaceMissing, new[] { 0 }), ["predictors"] = sheet(DataAcquisitionMode.NumericReplaceMissing, new[] { 1, 2 }),
            ["model"] = byDefault, ["title"] = "Y vs. X + X", ["span"] = .8, ["degree"] = "2", ["saveFitsAndSe"] = false, ["saveRScript"] = true
        });
        ParameterBag bag = output.ParameterBag;
        Check(bag["model"].AsString == "y~x+x_2", "the default LOESS formula names the two X columns x and x_2, as the record keys them (" + bag["model"].AsString + ")");
        Check(bag["formattedRScript"].AsString.Contains("x_2 <- c("), "the program writes the second X column for R under its own name");
        string oracle = "dd <- data.frame(y = " + Models539Vector(ly) + ", a = " + Models539Vector(lx) + ", b = " + Models539Vector(lz) + ")\n" +
            "mm <- loess(y ~ a + b, data = dd, span = 0.8, degree = 2)\n" +
            Models539Equal("mm$n, mm$enp, mm$s", new[] { Models539Number(bag, "observations"), Models539Number(bag, "parameters"), Models539Number(bag, "residualse") }, 1e-7) +
            Models539Equal("m$n, m$enp, m$s, ncol(m$x)", new[] { Models539Number(bag, "observations"), Models539Number(bag, "parameters"), Models539Number(bag, "residualse"), 2 }, 1e-7);
        Models539Verify(folder, "loess-duplicate-titles", run, "plot <- function(...) stop('two predictors have no one-dimensional chart')\n" + oracle);
    }

    // Item 11: without an intercept the likelihood ratio df is the report's, counted from the intercept-only model (R's null model is
    // then the zero model, one df more).
    private static void CheckModels539NoInterceptLrDf(string folder)
    {
        double[] response = { 2, 3, 4, 5, 6, 8, 10, 11, 12, 14, 15, 17 }, weights = { 1, 2, 1, 2, 1, 2, 1, 2, 1, 2, 1, 2 };
        double[] square = Models539Dose.Select(v => v * v / 10).ToArray();
        var logistic = Models539Sheet(("Outcome", response), ("Total", Enumerable.Repeat(20d, 12).ToArray()), ("Prior", weights), ("Dose", Models539Dose), ("Square", square));
        var (run, output) = Run("LogisticRegression", Models539LogisticAnswers(logistic, new[] { 3, 4 }, intercept: false));
        ParameterBag model = Run("LogisticRegressionModel", new(), output.ParameterBag).output.ParameterBag;
        Check(Models539Number(output.ParameterBag, "df_lr") == 1 && Models539Number(model, "x2df") == 1 && Models539Number(model, "rank") == 2, "logistic without intercept: native LR df is rank - 1");
        string rendered = Models539Verify(folder, "lr-df-logistic-no-intercept", run, Models539Equal("df_lr", new[] { 1.0 }));
        Check(Regex.IsMatch(rendered, @"Deviance \(likelihood ratio\) chi-square = \* +df = 1 +P = \*"), "logistic without intercept: the replay prints the native LR df");

        var poisson = Models539Sheet(("Outcome", Models539Counts), ("Prior", weights), ("Exposure", Models539Exposures), ("Dose", Models539Dose), ("Square", square));
        (run, output) = Run("PoissonRegression", Models539PoissonAnswers(poisson, new[] { 3, 4 }, false, true, true));
        var (analysisRun, analysis) = Run("PoissonRegressionModel", new(), output.ParameterBag);
        model = analysis.ParameterBag;
        Check(Models539Number(output.ParameterBag, "df_x2") == 1 && Models539Number(model, "x2df") == 1 && Models539Number(model, "rank") == 2, "Poisson without intercept: native LR df is rank - 1");
        rendered = Models539Verify(folder, "lr-df-poisson-no-intercept", run, Models539Equal("df_lr", new[] { 1.0 }));
        Check(Regex.IsMatch(rendered, @"(?m)^Likelihood ratio +\* +1 +\* *\r?$"),
            "Poisson without intercept: the regression table gives the native LR df and no statistic or P");
        rendered = Models539Verify(folder, "lr-df-poisson-model-no-intercept", analysisRun, Models539Equal("df_lr", new[] { 1.0 }));
        Check(Regex.IsMatch(rendered, @"Deviance \(likelihood ratio\) chi-square = \* +df = 1 +P = \*") && Regex.IsMatch(rendered, @"Scaled G2 = \* +df = 1 +P = \*"),
            "Poisson without intercept: the replay prints the native LR df in both lines");
    }

    // Item 13: logistic rows that lack the same predictor value are not stacked before the rows with missing values are left out, so
    // that the warning counts each of them; the fit is that of the complete rows.
    private static void CheckModels539MissingPredictorStack(string folder)
    {
        double[] response = { 2, 3, 4, 5, 6, 8, 6, 10, 11, 12, 14, 6, 15, 17 }, total = Enumerable.Repeat(20d, 14).ToArray(), weights = Enumerable.Repeat(1d, 14).ToArray();
        double[] dose = { 1.5, 2.5, 3.5, 4.5, 5.5, 6.5, Constant.MISSING, 7.5, 8.5, 9.5, 10.5, Constant.MISSING, 11.5, 12.5 };
        int[] complete = Enumerable.Range(0, 14).Where(i => dose[i] != Constant.MISSING).ToArray();
        double[] Complete(double[] v) => complete.Select(i => v[i]).ToArray();
        var sheet = Models539Sheet(("Outcome", response), ("Total", total), ("Prior", weights), ("Dose", dose));
        var (run, output) = Run("LogisticRegression", Models539LogisticAnswers(sheet, new[] { 3 }));
        Check(Models539Warnings(output.ParameterBag).Any(w => w.StartsWith("2 observations dropped due to missing data", StringComparison.Ordinal)), "logistic: two rows lacking the same dose are both counted as dropped");
        var fewer = Models539Sheet(("Outcome", Complete(response)), ("Total", Complete(total)), ("Prior", Complete(weights)), ("Dose", Complete(dose)));
        ParameterBag expected = Run("LogisticRegression", Models539LogisticAnswers(fewer, new[] { 3 })).output.ParameterBag;
        double[] Coefficients(ParameterBag bag) => Models539Block(bag, "var").Select(row => row.ContainsKey("or") && row["or"].AsObject is double or ? Math.Log(or) : double.NaN).ToArray();
        Check(Models539Number(output.ParameterBag, "dev") == Models539Number(expected, "dev") && Models539Number(output.ParameterBag, "df") == Models539Number(expected, "df") &&
            Coefficients(output.ParameterBag).Skip(1).SequenceEqual(Coefficients(expected).Skip(1)), "logistic: the fit is that of the complete rows");
        ParameterBag model = Run("LogisticRegressionModel", new(), output.ParameterBag).output.ParameterBag;
        Models539Verify(folder, "logistic-missing-predictor", run, Models539Equal("coef(fit), fit$df.residual", Models539Block(model, "parameters").Select(row => Models539Number(row, "coef")).Append(Models539Number(model, "idf")), 1e-8) +
            "stopifnot(length(responders) == 12L)\n");
    }
}

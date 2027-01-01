using StatsDirect.Builtins;
using StatsDirect.Charting;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;

/// <summary>Zero differences at the source of the report, and nearby differences that must survive.</summary>
internal static class RegressionZeros
{
    private static DataFrame Frame(params double[][] columns)
    {
        DataFrame frame = new();
        foreach (double[] values in columns)
            frame.Variables.Add(new DoubleVariable(values, "v" + frame.VariableCount));
        return frame;
    }

    private static ParameterBag Inputs(params (string Name, object Value)[] values)
    {
        ParameterBag bag = new();
        foreach (var (name, value) in values) bag.AddInput(name, value);
        return bag;
    }

    // A very large fitted term is not a reason to discard small residuals.
    // At x = 5 the diagonal of the projection is 17/165 for a line,
    // 37/165 for a quadratic. Moving just that outcome by d leaves
    // d² times one minus this diagonal as the residual sum of squares.
    private static void LargeTrends(Action<bool, string> check, Host host)
    {
        foreach (double unit in new[] { 1.0, .5, 1e9, 3e9, 1e15, Math.ScaleB(1, 30), Math.ScaleB(1, -30) })
        foreach (double level in new[] { 1e13, 1e14, -1e14 })
        foreach (double delta in new[] { 0.0, .5, 1.0, 2.0 })
        foreach (bool polynomial in new[] { false, true })
        {
            double[] x = Enumerable.Range(1, 10).Select(i => i * unit).ToArray();
            double[] y = x.Select(value => level * (value / unit)).ToArray();
            y[4] += delta;
            ParameterBag fit = polynomial
                ? Regress.RptPolynomialRegression(Inputs(("degree", "2"), ("x", Frame(x)), ("y", Frame(y)))).ParameterBag
                : Regress.RptMultipleLinearRegression(Inputs(("calculateIntercept", true),
                    ("outcome", Frame(y)), ("predictors", Frame(x)))).ParameterBag;
            fit.AddInput("ci", .95);
            ParameterBag analysis = Regress.RptMultipleLinearRegressionAnova(host, fit).ParameterBag;
            var row = ((IList<ParameterBag>)fit["*row"].AsObject).Single();
            var slope = ((IList<ParameterBag>)row["*col"].AsObject)[1];
            double rss = analysis["res_sum"].AsDouble, t = slope["t"].AsDouble;
            double exact = delta * delta * (polynomial ? 128 : 148) / 165;
            check((delta == 0 ? rss == 0 && t == Constant.MISSING
                              : Math.Abs(rss - exact) < 1e-12 && t != Constant.MISSING && double.IsFinite(t)) &&
                  Math.Abs(slope["val_b"].AsDouble / (level / unit) - 1) < 1e-12 &&
                  Math.Abs(analysis["tot_sum"].AsDouble / (82.5 * level * level) - 1) < 1e-12,
                  $"Large trend {level}, x unit {unit}, departure {delta}, quadratic {polynomial}: RSS {rss}, t {t}");
        }

        // Exact rational least squares on the stored doubles. The spacing
        // in these predictors is not constant in binary floating point.
        foreach ((double unit, double line, double curve) in new[] {
            (1e-6, .2618610047455942, .2398758281279697),
            (1e-9, .26079097002188817, .23862608332693172) })
        foreach (bool polynomial in new[] { false, true })
        {
            double[] x = Enumerable.Range(1, 10).Select(i => i * unit).ToArray();
            double[] y = Enumerable.Range(1, 10).Select(i => 1e14 * i + (i == 5 ? .5 : 0)).ToArray();
            ParameterBag fit = polynomial
                ? Regress.RptPolynomialRegression(Inputs(("degree", "2"), ("x", Frame(x)), ("y", Frame(y)))).ParameterBag
                : Regress.RptMultipleLinearRegression(Inputs(("calculateIntercept", true),
                    ("outcome", Frame(y)), ("predictors", Frame(x)))).ParameterBag;
            fit.AddInput("ci", .95);
            double rss = Regress.RptMultipleLinearRegressionAnova(host, fit).ParameterBag["res_sum"].AsDouble;
            check(Math.Abs(rss - (polynomial ? curve : line)) < 1e-12,
                  $"Fractional predictor {unit}, quadratic {polynomial}: RSS {rss}");
        }

        // Twice the weight at x = 0, where the trend contributes nothing.
        // Adding one more copy of that row gives twice the former residual SS
        // divided by 1 + 17/165, or 148/91.
        double[] centred = Enumerable.Range(-4, 10).Select(i => (double)i).ToArray();
        double[] response = centred.Select(x => 1e14 * x).ToArray();
        response[4] = 1;
        ParameterBag weighted = Regress.RptMultipleLinearRegression(Inputs(("calculateIntercept", true),
            ("outcome", Frame(response)), ("predictors", Frame(centred)), ("weights", Frame([1,1,1,1,2,1,1,1,1,1])))).ParameterBag;
        weighted.AddInput("ci", .95);
        double residual = Regress.RptMultipleLinearRegressionAnova(host, weighted).ParameterBag["res_sum"].AsDouble;
        check(Math.Abs(residual - 148.0 / 91) < 1e-12, $"Large trend crossing zero, weighted RSS {residual}");

        // Removing the large term must not create a spurious lack of fit
        // at the observation where the predictor and shifted outcome are zero.
        double[] index = Enumerable.Range(0, 10).Select(i => (double)i).ToArray();
        ParameterBag exactLine = Regress.RptMultipleLinearRegression(Inputs(("calculateIntercept", true),
            ("outcome", Frame(index.Select(i => 100 + 1e10 * i).ToArray())),
            ("predictors", Frame(index.Select(i => 3 * i).ToArray())))).ParameterBag;
        exactLine.AddInput("ci", .95);
        check(Regress.RptMultipleLinearRegressionAnova(host, exactLine).ParameterBag["res_sum"].AsDouble == 0,
              "Exact trend with a nonzero intercept at the origin");
    }

    private static void SimpleTrends(Action<bool, string> check, Host host)
    {
        foreach (double level in new[] { 1e13, 1e14, -1e14 })
        foreach (double d in new[] { 0d, .5, 1, 2 })
        {
            double[] x = Enumerable.Range(1, 10).Select(i => (double)i).ToArray();
            double[] y = x.Select(i => level * i).ToArray();
            y[4] += d;
            ParameterBag data = Inputs(("x", Frame(x)), ("y", Frame(y)), ("gamma", .95));
            ParameterBag fit = Regress.RptSimpleLinearRegression(data).ParameterBag;
            ParameterBag anova = Regress.RptRanv(fit).ParameterBag;
            double exact = d * d * 148 / 165;
            string label = $"Simple regression slope {level} with departure {d}";
            check(Math.Abs(anova["res_sum"].AsDouble - exact) < 1e-12 &&
                Math.Abs(fit["abs_yintercept"].AsDouble - 2 * d / 15) < 1e-12, label + " ANOVA and intercept");
            var context = (SimpleLinearRegressionContext)fit["context"].AsObject;
            check(context.IsPerfectCorrelation == (d == 0), label + " exact line");
            if (d == 0) continue;
            var plot = (ChartDefinition)Regress.PlotResidualsSimple(data).ParameterBag["residualsVsPredictor"].AsObject;
            var points = ((XyOptions)plot.ChartOptions).Y;
            check(Math.Abs(points[4] - d * 148 / 165) < 1e-12 &&
                Math.Abs(points.Sum(r => r * r) - exact) < 1e-12, label + " plotted residuals");
            if (!context.IsPerfectCorrelation)
            {
                var se = ((IList<ParameterBag>)fit["*se"].AsObject).Single();
                var ci = ((IList<ParameterBag>)se["*ci"].AsObject).Single();
                double t = ci["tdf"].AsDouble;
                check(Math.Abs(se["slope_err"].AsDouble - Math.Sqrt(exact / 8 / 82.5)) < 1e-12 &&
                    double.IsFinite(ci["ci_from"].AsDouble) && double.IsFinite(ci["ci_to"].AsDouble) &&
                    Math.Sign(t) == Math.Sign(level) && Math.Abs(t * t / anova["f"].AsDouble - 1) < 1e-12,
                    label + " slope uncertainty and t squared");
            }
        }

        // A large trend with a substantial departure uses the original fit.
        // A rejected trial line must not contribute its intercept to a prediction.
        foreach (double scale in new[] { 1e14, -1e14 })
        {
            double[] x = Enumerable.Range(1, 10).Select(i => 1e14 + i).ToArray();
            double[] y = Enumerable.Range(1, 10).Select(i => i * scale + (i == 5 ? 1e10 : 0)).ToArray();
            var fit = Regress.RptSimpleLinearRegression(Inputs(("x", Frame(x)), ("y", Frame(y)), ("gamma", .95))).ParameterBag;
            fit.AddInput("xa", x[4]);
            fit.AddInput("reggamma", .95);
            var ci = Regress.RptCiMeanY(fit).ParameterBag;
            check(Math.Abs(ci["var_y"].AsDouble - (5 * scale + 1e10 * 17 / 165)) < 1,
                $"No retained level after declining to remove a trend, slope {scale}");
        }

        // The same line translated along either axis or both. A small
        // departure is still real where the trend passes through zero.
        foreach (int shiftX in new[] { -5, 0, 4 })
        foreach (int shiftY in new[] { -5, 0, 4 })
        foreach (double slope in new[] { 1e14, -1e14 })
        foreach (double d in new[] { 0d, .5, 1, 2 })
        {
            double[] x = Enumerable.Range(1, 10).Select(i => i + (double)shiftX).ToArray();
            double[] y = Enumerable.Range(1, 10).Select(i => (i + shiftY) * slope).ToArray();
            y[4] += d;
            if (slope < 0) { Array.Reverse(x); Array.Reverse(y); }
            ParameterBag data = Inputs(("x", Frame(x)), ("y", Frame(y)), ("gamma", .95));
            var fit = Regress.RptSimpleLinearRegression(data).ParameterBag;
            double rss = Regress.RptRanv(fit).ParameterBag["res_sum"].AsDouble;
            double exact = d * d * 148 / 165;
            fit.AddInput("xa", 5d + shiftX);
            fit.AddInput("reggamma", .95);
            var ci = Regress.RptCiMeanY(fit).ParameterBag;
            double expected = (5 + shiftY) * slope + d * 17 / 165;
            check(Math.Abs(rss - exact) < 1e-12 &&
                Math.Abs(ci["ci_y"].AsDouble - Math.Sqrt(exact / 8 * 17 / 165)) < 1e-12 &&
                Math.Abs(ci["var_y"].AsDouble - expected) < 1e-12,
                $"Translated fit {shiftX}, {shiftY}, {slope}, {d}: RSS {rss}, prediction {ci["var_y"].AsDouble}");
        }

        // Eight steps at the fifth reading remain eight steps after
        // binary rescaling. This also exercises a crossing at y = 0.
        foreach (int exponent in new[] { 0, -30, -48 })
        foreach (int shift in new[] { -5, 0 })
        {
            double[] x = Enumerable.Range(1, 10).Select(i => (double)i).ToArray();
            double[] y = x.Select(i => Math.ScaleB(1e14 * (i + shift) + (i == 5 ? .5 : 0), exponent)).ToArray();
            var fit = Regress.RptSimpleLinearRegression(Inputs(("x", Frame(x)), ("y", Frame(y)), ("gamma", .95))).ParameterBag;
            double rss = Regress.RptRanv(fit).ParameterBag["res_sum"].AsDouble;
            check(Math.Abs(Math.ScaleB(rss, -2 * exponent) - 37d / 165) < 1e-12,
                $"Rescaled simple line {exponent}, offset {shift}: RSS {rss}");
            foreach (bool curve in new[] { false, true })
            {
                var model = curve
                    ? Regress.RptPolynomialRegression(Inputs(("degree", "2"), ("x", Frame(x)), ("y", Frame(y)))).ParameterBag
                    : Regress.RptMultipleLinearRegression(Inputs(("calculateIntercept", true), ("outcome", Frame(y)), ("predictors", Frame(x)))).ParameterBag;
                model.AddInput("ci", .95);
                double residual = Regress.RptMultipleLinearRegressionAnova(host, model).ParameterBag["res_sum"].AsDouble;
                check(Math.Abs(Math.ScaleB(residual, -2 * exponent) - (curve ? 32d : 37d) / 165) < 1e-12,
                    $"Rescaled regression {exponent}, offset {shift}, quadratic {curve}: RSS {residual}");
            }
        }

        // Translation must not change which side of .05 the test is on.
        foreach (var (slope, jump, probability) in new[] {
            (12, 132, .05034604722274077), (24, 262, .04888811831874923) })
        {
            var x = Enumerable.Range(1, 10).Select(i => (double)i).ToArray();
            var y = x.Select(i => 1e14 + (slope * i + (i == 5 ? jump : 0)) / 64).ToArray();
            var fit = Regress.RptSimpleLinearRegression(Inputs(("x", Frame(x)), ("y", Frame(y)), ("gamma", .95))).ParameterBag;
            var se = ((IList<ParameterBag>)fit["*se"].AsObject).Single();
            var ci = ((IList<ParameterBag>)se["*ci"].AsObject).Single();
            var analysis = Regress.RptRanv(fit).ParameterBag;
            check(Math.Abs(ci["p"].AsDouble - probability) < 1e-11 && Math.Abs(analysis["p"].AsDouble - probability) < 1e-11,
                $"Simple regression on a translated response, slope {slope}, P {ci["p"].AsDouble} and {analysis["p"].AsDouble}");
        }

        // Exact least squares on the stored binary readings. The last
        // predictor has uneven spacing after conversion to serial days.
        foreach ((double origin, double step, double level, double d, double line, double quadratic) in new[] {
            (1e14, 1d, 1d, .5, 37d / 165, 32d / 165),
            (1e15, 1d, 1d, .5, 37d / 165, 32d / 165),
            (1e14, 1d, 1e14, .5, 37d / 165, 32d / 165),
            (46000d, Math.ScaleB(1, -24), 1d, Math.ScaleB(1, -15), 8.353681275338838e-10, 7.224805427320076e-10),
            (46000d, 1d / 86400000, 1d, Math.ScaleB(1, -15), 3.411204914639008e-7, 3.410075863547678e-7) })
        {
            double[] x = Enumerable.Range(1, 10).Select(i => origin + i * step).ToArray();
            double[] y = Enumerable.Range(1, 10).Select(i => i * level).ToArray();
            y[4] += d;
            string label = $"Regression at {origin}, spacing {step}, slope {level}";
            ParameterBag data = Inputs(("x", Frame(x)), ("y", Frame(y)), ("gamma", .95));
            var simple = Regress.RptSimpleLinearRegression(data).ParameterBag;
            double rss = Regress.RptRanv(simple).ParameterBag["res_sum"].AsDouble;
            check(Math.Abs(rss / line - 1) < 1e-9, $"{label} simple RSS {rss}");
            simple.AddInput("xa", x[4]);
            simple.AddInput("reggamma", .95);
            simple.AddInput("newx", x[4]);
            var ci = Regress.RptCiMeanY(simple).ParameterBag;
            double at = ci["var_y"].AsDouble;
            var saved = Regress.CalcSimpleLinearRegressionCi(data).ParameterBag["data"].AsDataFrame;
            check(ci["ci_y"].AsDouble > 0 && Regress.RptInterpolateXY(simple).ParameterBag["v2"].AsDouble == at &&
                ((DoubleVariable)saved.Variables[0]).Data[4] == at &&
                (step != 1 || Math.Abs(at - (level * 5 + .5 * 17 / 165)) < 1e-12), $"{label} predicted {at}");
            simple.AddInput("newy", at);
            check(Regress.RptInterpolateYX(simple).ParameterBag["v2"].AsDouble == x[4], label + " inverse");
            foreach (bool poly in new[] { false, true })
            {
                ParameterBag fit = poly
                    ? Regress.RptPolynomialRegression(Inputs(("degree", "2"), ("x", Frame(x)), ("y", Frame(y)))).ParameterBag
                    : Regress.RptMultipleLinearRegression(Inputs(("calculateIntercept", true), ("outcome", Frame(y)), ("predictors", Frame(x)))).ParameterBag;
                fit.AddInput("ci", .95);
                double actual = Regress.RptMultipleLinearRegressionAnova(host, fit).ParameterBag["res_sum"].AsDouble;
                check(Math.Abs(actual / (poly ? quadratic : line) - 1) < 1e-9, $"{label} quadratic {poly} RSS {actual}");
                if (!poly)
                {
                    var fields = fit["candidatePredictors"].AsDataFrame;
                    ((StringVariable)fields.Variables[1]).Data[0] = x[4].ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                    var result = Regress.RptMultipleLinearRegressionPrediction(fit).ParameterBag;
                    check(Math.Abs(result["y"].AsDouble - at) <= Math.Max(1e-10, Rounding.Reach(at)),
                        $"{label} multiple prediction {result["y"].AsDouble}, simple {at}");
                }
                else
                {
                    fit.AddInput("newx", x[4]);
                    fit.AddInput("gamma", .95);
                    double predicted = Regress.RptPolynomialRegressionInterpolation(fit).ParameterBag["y_res"].AsDouble;
                    var values = Regress.RptPolynomialRegressionConfidence(fit).ParameterBag["results"].AsDataFrame;
                    double stored = ((DoubleVariable)values.Variables[0]).Data[4];
                    check(((DoubleVariable)values.Variables[1]).Data[4] > 0 &&
                        Math.Abs(stored - predicted) <= Rounding.Reach(stored) &&
                        (step != 1 || Math.Abs(stored - (level * 5 + .5 * 37 / 165)) < 1e-12),
                        $"{label} interpolated {predicted} and saved {stored}");
                }
            }
        }
    }

    public static void Run(Action<bool, string> check)
    {
        Host host = new(1, 0, false, false);
        LargeTrends(check, host);
        SimpleTrends(check, host);
        // 2m. Four observations, one predictor. The residual and total mean squares are equal.
        foreach (double shift in new[] { 0.0, 1e-8, -1e-8 })
        {
            ParameterBag fit = Regress.RptMultipleLinearRegression(Inputs(("ci", 0.95), ("calculateIntercept", true),
                ("outcome", Frame([.01 + shift, .02, .01, .02])), ("predictors", Frame([.01, .02, .02, .02])))).ParameterBag;
            fit.AddInput("ci", 0.95);
            double adjusted = Regress.RptMultipleLinearRegressionAnova(host, fit).ParameterBag["ra2"].AsDouble;
            check(Math.Sign(adjusted) == -Math.Sign(shift), $"2m adjusted R squared at {shift}: {adjusted}");
        }

        // 2p. One coefficient, no constant. exp(76 b) = 11 in every record.
        foreach (bool perfect in new[] { true, false })
        {
            double[] y = Enumerable.Repeat(11.0, 16).ToArray();
            if (!perfect) y[^1]++;
            ParameterBag input = Inputs(("response", Frame(y)), ("predictors", Frame(Enumerable.Repeat(76.0, 16).ToArray())),
                ("weights", true), ("weight", Frame(Enumerable.Repeat(38.0, 16).ToArray())),
                ("has-exposure", "false"), ("intercept", false), ("gamma", 0.95));
            ParameterBag fit = Regress.RptPoissonRegression(host, input).ParameterBag;
            double dev = fit["dev"].AsDouble;
            check((perfect ? dev == 0.0 && fit["p_dev"].AsDouble == 1.0 : dev > 0.0) &&
                  Regress.RptPoissonRegressionModel(fit).ParameterBag["dev"].AsDouble == dev, $"2p Poisson deviance, perfect {perfect}: {dev}");
        }
        // The funnel plot can only follow an unweighted model. Compute the expected counts afresh from its slope.
        foreach (bool perfect in new[] { true, false })
        {
            double[] y = Enumerable.Repeat(11.0, 16).ToArray();
            if (!perfect) y[^1]++;
            ClassifierVariable unit = new() { Title = "Unit", Data = Enumerable.Range(0, 16).Select(i => (double)(i % 4)).ToArray() };
            for (int j = 0; j < 4; j++) unit.Groups.Add(new StatsDirect.Data.Group("Unit" + j, j) { NBin = 4 });
            ParameterBag input = Inputs(("response", Frame(y)), ("predictors", Frame(Enumerable.Repeat(76.0, 16).ToArray())),
                ("weights", false), ("has-exposure", "false"), ("intercept", false), ("gamma", 0.95));
            input["context"] = Regress.RptPoissonRegression(host, input).ParameterBag["context"];
            input.AddInput("unit", new DataFrame(unit));
            input.AddInput("overdispersion", true);
            ParameterBag funnel = Regress.RptPoissonRegressionFunnelPlot(input).ParameterBag;
            double phi = ((IList<ParameterBag>)funnel["*od"].AsObject).Single()["phi"].AsDouble;
            check(perfect ? phi == 0.0 : phi > 0, $"2p funnel dispersion, perfect {perfect}: {phi}");
        }

        // 2s. Only the third slope is estimable and zero; the fourth predictor is aliased.
        ParameterBag cox = Coxreg.RptCoxRegression(Inputs(("times", Frame([1, 1, 1, 1, 1, 2, 2])),
            ("events", Frame([0, 1, 1, 0, 1, 1, 1])),
            ("predictors", Frame([2, 1, 1, 2, 1, 2, 2], [2, 1, 2, 2, 2, 1, 1], [1, 2, 1, 1, 2, 1, 1], [3, 2, 3, 3, 3, 2, 2])),
            ("strata", new DataFrame(new ClassifierVariable { Title = "Group", Data = [0, 1, 2, 0, 2, 2, 1] })),
            ("centre-continuous-covariates", true))).ParameterBag;
        var slopes = (IList<ParameterBag>)cox["*pred"].AsObject;
        check(slopes[2]["b"].AsDouble == 0 && slopes[2]["z"].AsDouble == 0 && slopes[2]["p"].AsDouble == 1 &&
              slopes[3]["b"].AsDouble == Constant.MISSING, $"2s Cox slope: {slopes[2]["b"].AsDouble}");

        // 2t. 1/y = 1.5/x + b. 2u. The middle pair of slopes is -2 and 2.
        foreach (double offset in new[] { 0.0, 1e-9 })
        {
            double[] x = Enumerable.Range(1, 10).Select(i => 3 * i / 10.0).ToArray();
            double[] y = Enumerable.Range(1, 10).Select(i => i / (5.0 + i * offset)).ToArray();
            double b = Regress.RptLinearizedEstimates(Inputs(("y", Frame(y)), ("x", Frame(x)), ("model", "2"))).ParameterBag["b"].AsDouble;
            check(offset == 0 ? b == 0.0 : Math.Abs(b - offset) < 1e-14, $"2t hyperbolic b, offset {offset}: {b}");
            double slope = Nonparametric.RptNpRegression(host, Inputs(("gamma", 0.95),
                ("outcome", Frame([.01, .03, .05, .07, .09 + offset, .11])), ("predictor", Frame([.02, .02, .01, .01, .02, .02])))).ParameterBag["mdnValue"].AsDouble;
            check(offset == 0 ? slope == 0.0 : Math.Abs(slope - offset * 50) < 1e-13, $"2u median slope, offset {offset}: {slope}");
        }

        // 4. Both directions of the constant outcome and a varying response with the same weights.
        double[] total = [4, 2, 5, 5, 5, 5, 3, 2, 5, 1, 1, 3, 2, 2, 1];
        foreach (int kind in new[] { 0, 1, 2 })
        {
            double[] responses = kind == 0 ? new double[total.Length] : (double[])total.Clone();
            if (kind == 2) responses[7]--;
            ParameterBag fit = Regress.RptLogisticRegression(host, Inputs(("total", Frame(total)), ("response", Frame(responses)),
                ("predictors", Frame(Enumerable.Range(0, total.Length).Select(i => (2 * i + 1) / 10.0).ToArray())),
                ("grouping", "grouped"), ("intercept", true), ("weights", true),
                ("weight", Frame([1, 4, 1, 1, 5, 1, 1, 1, 2, 4, 4, 2, 3, 3, 3])), ("gamma", 0.95))).ParameterBag;
            ParameterBag model = Regress.RptLogisticRegressionModel(fit).ParameterBag;
            check(kind == 2
                ? model["dev"].AsDouble > 0 && model["r2"].AsDouble != Constant.MISSING && model["r2i"].AsDouble != Constant.MISSING
                : fit["dev"].AsDouble == 0 && model["dev"].AsDouble == 0 && model["devx"].AsDouble == 0 &&
                  model["dev_good"].AsDouble == 0 && model["r2"].AsDouble == Constant.MISSING && model["r2i"].AsDouble == Constant.MISSING &&
                  ((IList<ParameterBag>)model["*outcomeNote"].AsObject).Single()["note"].AsString.Contains("does not vary"),
                  $"4 logistic outcome {kind}: {model["dev"].AsDouble}, {model["r2i"].AsDouble}");
        }
    }
}

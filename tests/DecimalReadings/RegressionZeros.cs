using StatsDirect.Builtins;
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

    public static void Run(Action<bool, string> check)
    {
        Host host = new(1, 0, false, false);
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

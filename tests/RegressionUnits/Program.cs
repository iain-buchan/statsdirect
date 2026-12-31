// The regressions, the test of linearity, conditional logistic regression and ROC curves in other units and from other origins: a large number added
// to a variable, or another unit, must not change a slope, an F or a P value. Figures that do not exist, as with one observation in an arm, are missing.
using System.Globalization;
using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Templates;
using StatsDirect.Utilities;
using StatsDirect.Charting;
using StatsDirect.TemplateProcessing;
using System.Reflection;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
int pass = 0, fail = 0;
var host = DispatchProxy.Create<ITemplateHost, Host>();
string Report(string template, ParameterBag data)
{
    string text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Template", template + ".creole"));
    return new CreoleHtmlReportRenderer().Render(host, text.Replace("@{chart:chart}", ""), data);
}
void Check(bool ok, string label)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + label);
    if (ok) pass++;
    else fail++;
}
void Near(double actual, double expected, string label, double tolerance = 1e-8)
{
    Check(Math.Abs(actual - expected) <= tolerance * Math.Max(1, Math.Abs(expected)), $"{label}: {actual:G12}, expected {expected:G12}");
}
void Case(string label, Action test)
{
    try { test(); }
    catch (Exception ex) { Check(false, $"{label}: {ex.Message}"); }
}
DataFrame Numbers(params double[][] data)
{
    DataFrame f = new();
    foreach (var col in data) f.Variables.Add(new DoubleVariable(col, "v" + (f.VariableCount + 1)));
    return f;
}
ParameterBag Pairs(double[] stratum, double[] outcome, params double[][] columns)
{
    ClassifierVariable groups = new() { Title = "Pair" };
    groups.EnsureLength(stratum.Length);
    groups.EnsureGroups((int)stratum.Max() + 1);
    for (int i = 0; i < groups.GroupCount; i++) groups.Groups[i] = new StatsDirect.Data.Group($"pair{i}", i);
    for (int i = 0; i < stratum.Length; i++)
    {
        groups.Data[i] = stratum[i];
        groups.Groups[(int)stratum[i]].NBin++;
    }
    ParameterBag args = new();
    args.AddInput("gamma", 0.95);
    args.AddInput("stratum", new DataFrame(groups));
    args.AddInput("case-control", Numbers(outcome));
    args.AddInput("predictors", Numbers(columns));
    args.AddInput("show-counts", false);
    return RegressRpt.RptConditionalLogisticRegression(args).ParameterBag;
}
ParameterBag Logit(double[] dose, double[] subjects, double[] responders, int controls, int responding, bool log)
{
    ParameterBag args = new();
    args.AddInput("dose", Numbers(dose));
    args.AddInput("subjects", Numbers(subjects));
    args.AddInput("responders", Numbers(responders));
    args.AddInput("nc", controls);
    args.AddInput("nrc", responding);
    args.AddInput("calc-log10-doses", log);
    args.AddInput("conf", 0.5);   // the slope of one of the sets is not significant enough for 95% limits
    args.AddInput("qld", 90.0);
    return Regress.RptLogit(args).ParameterBag;
}
ParameterBag Line(double[] x, params double[][] y)
{
    ParameterBag args = new();
    args.AddInput("predictor", Numbers(x));
    args.AddInput("outcomes", Numbers(y));
    return RegressRpt.RptGroupedLinearity(args).ParameterBag;
}

double[] ids = [0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5];
double[] cases = [1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0];
double[] x = [1, 0, 1, 0, 1, 0, 1, 0, 0, 1, 0, 1];
// Four concordant directions, two reversed. Conditional odds = 4 / 2.
foreach (var offset in new[] { 0.0, 1e13, -1e14 })
    Case("conditional " + offset, () =>
    {
        double[] shifted = x.Select(v => v + offset).ToArray();
        var result = Pairs(ids, cases, ids, shifted, x);
        var rows = (IList<ParameterBag>)result["*est"].AsObject;
        Check(rows[0]["b"].AsDouble == double.MinValue, "stratum constant excluded");
        Near(rows[1]["b"].AsDouble, Math.Log(2), $"first varying coefficient, offset {offset}");
        Near(rows[1]["se"].AsDouble, Math.Sqrt(0.75), "coefficient SE");
        Check(rows[2]["b"].AsDouble == double.MinValue, "duplicate after shift excluded");
        var single = Pairs(ids, cases, shifted);
        Near(single["x2"].AsDouble, 2 * (4 * Math.Log(4.0/3) + 2 * Math.Log(2.0/3)), "likelihood ratio");
    });
// Level means 1, 3 and 8. The straight line passes through (1,4), slope 3.5.
// Pure error = 6. Departure from the line = 2*(0.25+1+0.25) = 3.
foreach (var (dx,dy) in new[] { (0d,0d), (1e10,0d), (0d,1e10), (-1e13,1e13) })
    Case("linearity", () =>
    {
        var result = Line([dx,dx+1,dx+2], [dy,dy+2], [dy+2,dy+4], [dy+7,dy+9]);
        string key = $"linearity x+{dx} y+{dy}";
        Near(result["reg_ssq"].AsDouble,49,key + " regression SS");
        Near(result["dev_ssq"].AsDouble,3,key + " deviation SS");
        Near(result["res_ssq"].AsDouble,6,key + " residual SS");
        Near(result["tot_ssq"].AsDouble,58,key + " total SS");
        Near(result["reg_vr"].AsDouble,24.5,key + " regression F");
        Near(result["dev_vr"].AsDouble,1.5,key + " deviation F");
    });
Case("constant replicates", () =>
{
    var flat = Line([1,2,3], [3,3], [3,3], [3,3]);
    string rendered = Report("grprep", flat);
    Check(rendered.Contains("replicates do not vary") && !rendered.Contains("significant") && !rendered.Contains("NaN"),
        "constant outcome report explains why it cannot test linearity");
    Check(flat["reg_p"].AsDouble == double.MinValue && flat["dev_p"].AsDouble == double.MinValue,
        $"constant responses have no tests (reg_p={flat["reg_p"].AsDouble}, dev_p={flat["dev_p"].AsDouble})");
    Check(((IList<ParameterBag>)flat["*tested"].AsObject).Count == 0, "constant responses have no verdict");
});
Case("repeated levels", () =>
{
    var pooled = Line([0,1,1], [0,2], [2,4], [7,9]);
    Near(pooled["res_ssq"].AsDouble, 31, "pooling two columns at the same level");
    Near(pooled["dev_df"].AsDouble, 0, "only two distinct levels");
    Check(Report("grprep", pooled).Contains("always fits two levels"), "report recognises two distinct levels");
});
Case("informative sets only", () =>
{
    double[] shift = ids.Select((g,i) => g * 1e13 + x[i]).ToArray();
    var result = Pairs(ids, cases, shift);
    Near(((IList<ParameterBag>)result["*est"].AsObject)[0]["b"].AsDouble, Math.Log(2), "independent stratum shifts");
    Check(!Report("clogit", result).Contains("drop this variable"), "report retains the estimable predictor");
    try
    {
        Pairs(ids, ids.Select(v => v % 2).ToArray(), x);
        Check(false, "no comparison if every set has only cases or only controls");
    }
    catch (TemplateOperationCancelledException ex)
    {
        Check(ex.Message.Contains("case and a control"), "no informative stratum explained");
    }
});
foreach (double scale in new[] { 1e-170, 1e170 })
    Case("scale", () =>
    {
        var line = Line([0,scale,2*scale], [0,2], [2,4], [7,9]);
        Near(line["reg_ssq"].AsDouble, 49, "rescaled x");
        var cond = Pairs(ids, cases, x.Select(t => t*scale).ToArray());
        var estimate = ((IList<ParameterBag>)cond["*est"].AsObject)[0];
        Near(estimate["b"].AsDouble * scale, Math.Log(2), "rescaled coefficient");
        Near(estimate["se"].AsDouble * scale, Math.Sqrt(.75), "rescaled SE");
    });
// Two orthogonal balanced predictors and noise orthogonal to both. The full model
// fits the signal and leaves eight units of residual variation.
foreach (bool intercept in new[] { true, false })
foreach (double signal in new[] { 10.0, 1e10 })
foreach (string selector in new[] { "minimumMallows", "maximumF" })
    Case($"best subset {intercept} {signal} {selector}", () =>
    {
        double[] u = [-1,-1,-1,-1,1,1,1,1], v = [-1,-1,1,1,-1,-1,1,1];
        var outcome = u.Select((a,i) => (intercept ? 50 : 0) + signal * a + 2 * v[i] + (i % 2 == 0 ? -1 : 1)).ToArray();
        ParameterBag input = new();
        input.AddInput("outcome", Numbers(outcome));
        input.AddInput("predictors", Numbers(u,v));
        input.AddInput("calculateIntercept", intercept);
        var full = Regress.RptMultipleLinearRegression(input).ParameterBag;
        ParameterBag request = new();
        request.AddInput("context", full["context"].AsObject);
        request.AddInput("ci",0.95);
        var anova = Regress.RptMultipleLinearRegressionAnova(host,request).ParameterBag;
        // At 1e10 the spacing of representable observations is 1.91e-6.
        // The residual is of order one. Allow two such units in its square.
        double tolerance = Math.Max(1e-8, 2 * (Math.BitIncrement(signal) - signal));
        Near(anova["res_sum"].AsDouble, 8, "full model residual SS", tolerance);
        request.AddInput("selector", selector);
        request.AddInput("selectedPredictors", new[] { false, false });
        var best = Regress.RptMultipleLinearRegressionBestSubset(request).ParameterBag;
        int p = intercept ? 3 : 2;
        string key = $"best subset {intercept} {signal} {selector}";
        Near(best["cp"].AsDouble, p, key + " Cp");
        Near(best["f"].AsDouble, (signal*signal+4)*(8-p)/2, key + " F", tolerance);
        Check(((IList<ParameterBag>)best["*selected"].AsObject).Count == 2, key + " retains both predictors");
    });
Case("prior weights", () =>
{
    // The same pattern occurs with different numbers of events at different weights.
    double missing = double.MinValue;
    ParameterBag input = new();
    input.AddInput("response", Numbers([0,0,1,1,1,0,0,1,0,1,missing,1,1]));
    input.AddInput("predictors", Numbers([0,0,0,0,0,1,1,1,1,1,0,missing,0]));
    input.AddInput("grouping","individual");
    input.AddInput("intercept",true);
    input.AddInput("weights",true);
    input.AddInput("weight",Numbers([1,1,1,2,2,1,1,1,2,2,1,1,missing]));
    input.AddInput("gamma",.95);
    var log = Regress.RptLogisticRegression(host,input).ParameterBag;
    input.AddInput("context", log["context"].AsObject);
    try
    {
        Regress.RptLogisticRegressionFunnelPlot(input);
        Check(false, "weighted funnel plot must be refused");
    }
    catch (TemplateOperationCancelledException ex)
    {
        Check(ex.Message.Contains("prior weights"), "weighted funnel plot refused");
    }
    input.AddInput("row_type","individual");
    var fits = Regress.RptLogisticRegressionFit(input).ParameterBag;
    var rows = (IList<ParameterBag>)((IList<ParameterBag>)fits["*individual"].AsObject)[0]["*predictorValues"].AsObject;
    Check(rows.Count == 13, "preserved 13 worksheet rows");
    for (int i = 0; i < 10; i++)
    {
        Near(rows[i]["sub"].AsDouble, (i%5 < 3) ? 3 : 2, "pattern count at row " + i);
        Near(rows[i]["res"].AsDouble, (i == 3 || i == 4) ? 2 : 1, "pattern events at row " + i);
        Near(rows[i]["fit"].AsDouble, (i < 5 ? 5.0 : 3.0)/7.0, "weighted probability at row " + i);
    }
    for (int i = 10; i < 13; i++)
        Check(rows[i]["fit"].AsDouble == missing, "no fit when a selected value is missing");
});
ParameterBag Roc(double[] present, double[] absent, Comparison comparison)
{
    ChartDefinition d = new() { ChartType = ChartType.ROC };
    d.AddXSeries(present,"Present");
    d.AddYSeries(absent,"Absent");
    d.ChartOptions = new ROCOptions(d.XSeries)
    {
        Title = "ROC", SeriesTitles = ["Series"], GAMMA = .95, Weight = 1,
        Comparison = comparison, ShowOptimumCutOff = true, ShowCutOffCalculator = false
    };
    Type type = typeof(ChartDefinition).Assembly.GetType("StatsDirect.Charting.SvgCanvasFactory", true);
    var factory = (ICanvasFactory)Activator.CreateInstance(type,true);
    using var renderer = ChartRendererFactory.ChartRendererFor(d, factory);
    return renderer.Plot(host, true);
}
foreach (var comparison in Enum.GetValues<Comparison>())
    Case("ROC " + comparison, () =>
    {
        var roc = Roc([2,3,4,4,6], [1,2,2,5,7,8,9], comparison);
        var data = ((IList<ParameterBag>)roc["*datasets"].AsObject)[0];
        var text = Report("roc",roc);
        double a = data["a"].AsDouble, b = data["b"].AsDouble, c = data["c"].AsDouble, d = data["d"].AsDouble;
        if (c+d > 0)
        {
            Near(data["likely_despite_from"].AsDouble, 1-data["likely_negative_to"].AsDouble, "lower complement");
            Near(data["likely_despite_to"].AsDouble, 1-data["likely_negative_from"].AsDouble, "upper complement");
            Near(data["likely_despite_pc"].AsDouble, 100*c/(c+d), "percentage despite a negative result");
        }
        foreach (var (name,expected) in new[] {
            ("likely_change",100*(a/(a+b)-5.0/12)),
            ("likely_negative_change",100*(d/(c+d)-7.0/12)),
            ("likely_despite_change",100*(c/(c+d)-5.0/12)) })
        {
            if (double.IsNaN(expected)) Check(data[name].AsDouble==double.MinValue,"missing ROC prediction");
            else
            {
                Near(data[name].AsDouble, expected, "ROC " + name);
                string number = Math.Round(expected,2).ToString("0.##",CultureInfo.InvariantCulture);
                Check(text.Contains("change = " + number + "%"),"rounded ROC text " + number);
            }
        }
    });
// The product of the two sizes is beyond a 32 bit whole number. Readings 1 to 10 against 0 to 9, all equally frequent: P(higher) = 0.55, P(equal) = 0.09.
Case("ROC of large groups", () =>
{
    var clock = System.Diagnostics.Stopwatch.StartNew();
    double[] Readings(int from) => Enumerable.Range(0, 50000).Select(i => (double)(from + i % 10)).ToArray();
    var data = ((IList<ParameterBag>)Roc(Readings(1), Readings(0), Comparison.GreaterEqual)["*datasets"].AsObject)[0];
    Near(data["theta"].AsDouble, 0.595, "area under the curve with 50,000 readings in each group");
    // the standard error that comparing every pair of readings gave, which took more than a minute
    Check(data["se"].AsDouble == 0.0017689156512541882, $"its standard error is the same number as from every pair of readings ({data["se"].AsDouble:R})");
    Check(clock.Elapsed.TotalSeconds < 20, $"in {clock.Elapsed.TotalSeconds:F1} seconds");
    // Every reading another one, so that there are 100,000 cut-offs: i + 0.5 is above i + 1 of the 50,000 readings 0, 1, 2 and so on
    clock.Restart();
    data = ((IList<ParameterBag>)Roc(Enumerable.Range(0, 50000).Select(i => i + 0.5).ToArray(), Enumerable.Range(0, 50000).Select(i => (double)i).ToArray(), Comparison.GreaterEqual)["*datasets"].AsObject)[0];
    Near(data["theta"].AsDouble, 0.50001, "area under the curve with 100,000 different readings");
    Near(data["auc"].AsDouble, 0.50001, "its area by trapezoids");
    Check(clock.Elapsed.TotalSeconds < 60, $"with 100,000 cut-offs in {clock.Elapsed.TotalSeconds:F1} seconds");
});
foreach (bool singlePresent in new[] { true,false })
    Case("ROC single", () =>
    {
        var roc = singlePresent ? Roc([2], [1,3,4], Comparison.GreaterEqual) : Roc([1,3,4], [2], Comparison.GreaterEqual);
        var data = ((IList<ParameterBag>)roc["*datasets"].AsObject)[0];
        Check(new[] { "se","ll","ul" }.All(k => data[k].AsDouble == double.MinValue),
              $"single reading cannot give DeLong SE or limits ({data["se"].AsDouble},{data["ll"].AsDouble},{data["ul"].AsDouble})");
    });
foreach (var comparison in new[] { Comparison.GreaterEqual, Comparison.GreaterThan })
    Case("ROC all tied", () =>
    {
        var roc = Roc([3,3,3], [3,3], comparison);
        var data = ((IList<ParameterBag>)roc["*datasets"].AsObject)[0];
        string[] absent = comparison == Comparison.GreaterEqual ? ["likely_negative","likely_despite"] : ["likely"];
        foreach (var key in absent)
        {
            Check(new[] { "", "_from", "_to", "_from_pc", "_to_pc", "_change" }.All(s => data[key+s].AsDouble == double.MinValue),
                $"{key} and its interval unavailable for an empty denominator. Limits {data[key+"_from"].AsDouble}, {data[key+"_to"].AsDouble}");
            Check(string.IsNullOrEmpty(data[key+"_warn"].AsString),"no one-sided interval message for an empty denominator");
        }
        Near(data["theta"].AsDouble,.5,"all ties have area one half");
        var text = Report("roc", roc);
        Check(text.Split("(* to *)").Length - 1 == absent.Length, "rendered missing intervals at a tied cutoff");
    });
Case("probit and logit analysis with controls", () =>
{
    // The controls respond as often as doses that kill, or more often than the lowest doses: each of these fits was refused, or was in one unit of the
    // dose and not in another, because a step of the search went too far. a, b and the natural response are the maximum of the likelihood, found with
    // a program apart from this one; the other figures follow from them.
    foreach (var (log, dose, subjects, responders, controls, responding, a, b, natural) in new (bool, double[], double[], double[], int, int, double, double, double)[]
    {
        (false, [5, 8, 3, 3, 3, 3, 9, 3, 1], [13, 11, 6, 10, 5, 6, 11, 19, 4], [9, 11, 3, 4, 1, 1, 11, 4, 0], 5, 1, -2.71595246928, 0.61976771674, 0.13791896389),
        (false, [7, 9, 7, 3, 8], [20, 9, 12, 20, 13], [17, 9, 12, 5, 12], 5, 2, -3.60145987508, 0.63757014556, 0.26491302399),
        (true, [8, 2, 2, 4, 8, 9, 5], [15, 20, 5, 16, 19, 12, 16], [15, 4, 3, 5, 18, 11, 9], 6, 4, -6.01001269150, 8.02530679077, 0.33006667634),
        (false, [7, 4, 2, 7, 4, 6, 4, 2], [18, 7, 13, 20, 6, 6, 13, 13], [14, 3, 2, 17, 2, 6, 7, 2], 3, 2, -2.11247017312, 0.41027797827, 0.19567738372),
    })
        foreach (int unit in new[] { 1, 10, 100 })
        {
            string label = $"logit analysis of {dose.Length} doses in 1/{unit}, {responding} of {controls} controls responding";
            var fit = Logit(dose.Select(d => d / unit).ToArray(), subjects, responders, controls, responding, log);
            Near(fit["b"].AsDouble / (log ? 1 : unit), b, label + ": slope", 1e-7);
            Near(fit["a"].AsDouble - (log ? b * Math.Log10(unit) : 0), a, label + ": intercept", 1e-7);
            object context = fit["context"].AsObject;
            Near(((double[])context.GetType().GetProperty("Arg").GetValue(context))[18], natural, label + ": natural response", 1e-7);
        }
    try { Logit([0.6, 0.6, 0.6], [19, 13, 14], [15, 11, 11], 0, 0, true); Check(false, "a single dose has no slope"); }
    catch (TemplateOperationCancelledException ex) { Check(ex.Message.Contains("Dose levels < 2"), "a single dose has no slope: " + ex.Message); }
});
Case("coefficients that may be infinite", () => InfiniteCoefficients.Check(DispatchProxy.Create<IFormatting, Host>(), Check));
Console.WriteLine($"Regression in other units: {pass} passed, {fail} failed");
return fail == 0 ? 0 : 1;

public class Host : DispatchProxy
{
    protected override object Invoke(MethodInfo method, object[] args)
    {
        if (method.Name is "RoundU" or "pval" or "pval_half")
        {
            double v = (double)args[0];
            return v == double.MinValue ? "*" : v.ToString(CultureInfo.InvariantCulture);
        }
        return method.ReturnType.IsValueType && method.ReturnType != typeof(void) ? Activator.CreateInstance(method.ReturnType) : null;
    }
}

using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.R;
using StatsDirect.TemplateProcessing;
using StatsDirect.Templates;

internal static partial class Program
{
    private static void CheckCoxSeparation()
    {
        RRecipes.Folder = Metadata("Recipes");
        static Dictionary<string, object> Inputs(double[] days, double[] events, DataFrame predictors) => new()
        {
            ["times"] = Models539Frame(("Days", days)), ["events"] = Models539Frame(("Event", events)),
            ["predictors"] = predictors, ["strata"] = null, ["centre-continuous-covariates"] = false, ["useTimesAdjustment"] = false
        };
        static Dictionary<string, object> Plot() => new()
        {
            ["use-tics"] = true, ["use-markers"] = true, ["group"] = new[] { true, false }
        };
        static void Separated(string label, Dictionary<string, object> answers, string mask, string heading)
        {
            ParameterBag Report(string operation, Dictionary<string, object> settings, ParameterBag context = null)
            {
                Host host = new(settings, null);
                ITemplateProcessor processor = new TemplateProcessor(host);
                var result = processor.Execute(Load(operation), context ?? new ParameterBag()).ParameterBag;
                string name = label + " " + operation;
                CheckReportText(operation, host);
                var record = Record(host.LastRun);
                var values = record.GetProperty("values");
                string warning = values.GetProperty("regressionWarning").GetString();
                Check(warning.Contains(heading) && warning.Contains("may be infinite") &&
                    ReportText(host).Contains("may be infinite") && Models539Warnings(result).Count(w => w == warning) == 1,
                    name + " shows and records one named warning");
                var script = RScriptWriter.Write(record, null, null);
                Check(values.GetProperty("regressionUnavailable").GetString() == mask &&
                    script.Text.Contains("sd_unavailable <- \"" + mask + "\"") && script.Text.Contains(warning),
                    name + " replays the warning and original predictor positions");
                if ((label, operation) is ("binary", "CoxRegression") or ("continuous", "CoxModelAnalysis")
                    or ("reversed", "CoxHazardRatios") or ("two", "CoxHazardRatios"))
                {
                    string printed = RunR(script.Text + "\n" + """
                        check <- strsplit(sd_unavailable, "", fixed=TRUE)[[1]] == "1"
                        stopifnot(inherits(fit, "coxph"), all(is.na(s[check,,drop=FALSE])),
                                  all(is.finite(s[!check,,drop=FALSE])), !exists("base", inherits=FALSE),
                                  is.finite(dev), length(coef(fit))==length(check))
                        """, Path.Combine(TemporaryRoot, "cox-" + label));
                    Check(printed.Contains(warning) && !printed.Contains("First baseline rows") &&
                        !printed.Contains("Concordance=") && printed.Contains("Baseline survival and hazard estimates are unavailable"),
                        name + " R keeps the fit and masks estimates, including the initial summary and baseline rows");
                }
                return result;
            }

            var fit = Report("CoxRegression", answers);
            var hr = Report("CoxHazardRatios", new() { ["gamma"] = .95 }, fit);
            var model = Report("CoxModelAnalysis", new(), fit);
            Check(Models539Number(model, "x2") == Models539Number(fit, "x2") &&
                Models539Number(model, "p") == Models539Number(fit, "p_dev") &&
                Models539Number(model, "p") is >= 0 and <= 1, label + " preserves likelihood ratio inference");
            for (int i = 0; i < mask.Length; i++)
            {
                var pred = Models539Block(fit, "pred")[i];
                var coef = Models539Block(hr, "parameter")[i];
                var hazard = Models539Block(hr, "hazard")[i];
                double[] numbers = [pred["b"].AsDouble, pred["z"].AsDouble, pred["p"].AsDouble, coef["coef"].AsDouble,
                    coef["se"].AsDouble, hazard["ec"].AsDouble, hazard["ell"].AsDouble, hazard["eul"].AsDouble];
                Check(mask[i] == '1' ? numbers.All(n => n == Constant.MISSING) :
                    numbers.All(n => n != Constant.MISSING && double.IsFinite(n)) &&
                    coef["coef"].AsDouble == pred["b"].AsDouble &&
                    Math.Abs(Math.Exp(pred["b"].AsDouble) - hazard["ec"].AsDouble) < 1e-9,
                    label + " coefficient " + (i + 1) + " including hazard ratio and limits");
            }
            void Blocked(string operation, Dictionary<string, object> settings)
            {
                string message = Models5310Refused(() => Run(operation, settings, fit));
                Check(message != null && message.Contains(heading) && message.Contains("may be infinite"),
                    label + " refuses " + operation + " with the reason");
            }
            Blocked("CoxBaselineToReport", new());
            Blocked("CoxBaselineToWorksheet", new());
            Blocked("CoxResiduals", new() { ["save"] = true });
            Blocked("CoxResiduals", new() { ["save"] = false });
            Blocked("CoxHazardPlots", label == "continuous"
                ? new(Plot()) { ["group"] = new[] { true } } : Plot());
        }

        // Only group 0 has events. Reversing the coding reverses the divergence.
        // With increasing time as predictor, the earliest case always fails first.
        double[] times = Enumerable.Range(1, 12).Select(i => (double)i).ToArray();
        double[] group = times.Select(t => 1 - t % 2).ToArray();
        double[] deaths = times.Select(t => t % 2).ToArray();
        Separated("binary", Inputs(times, deaths, Models539Frame(("Group", group))), "1", "Group");
        Separated("continuous", Inputs(times, times.Select(t => 1d).ToArray(), Models539Frame(("TimeOrder", times))), "1", "TimeOrder");

        // InfiniteReports' partly separated data. Repeat with the finite term first
        // and the same heading on both predictors so title matching cannot work.
        double[] days = { 9,7,8,14,3,10,2,5,6,9,11,4,15,1,8,3,12,6,13,9,7,16,5,10 };
        double[] ill = { 0,1,0,0,1,0,1,1,1,0,0,1,0,1,1,1,0,0,0,0,0,0,0,0 };
        double[] dose = { 1.2,2.5,3.1,.4,4.4,2.2,5,3.6,1.9,4.1,2.8,3.3,.9,5.4,2,4.7,1.5,3.9,2.6,4.9,.7,3.5,2.1,4.3 };
        double[] vaccine = days.Select((d, i) => i < 16 ? 0d : 1d).ToArray();
        Separated("two", Inputs(days, ill, Models539Frame(("Vaccine", vaccine), ("Dose", dose))), "10", "Vaccine");
        Separated("reversed", Inputs(days, ill, Models539Frame(("Z", dose), ("Z", vaccine.Select(v => 1 - v).ToArray()))), "01", "Z");

        // A failure in the other group reopens the finite fit and both exports.
        var events = (double[])deaths.Clone();
        events[1] = 1;
        var (_, ordinary) = Run("CoxRegression", Inputs(times, events, Models539Frame(("Group", group))));
        var fit = ordinary.ParameterBag;
        var hr = Run("CoxHazardRatios", new() { ["gamma"] = .95 }, fit).output.ParameterBag;
        Check(!fit.ContainsKey("regressionUnavailable") && !hr.ContainsKey("regressionWarning") &&
            Models539Block(hr, "hazard")[0]["ec"].AsDouble > 0 &&
            Run("CoxBaselineToWorksheet", new(), fit).output.ParameterBag["results"].AsDataFrame.Variables.Count == 3 &&
            Run("CoxResiduals", new() { ["save"] = true }, fit).output.ParameterBag["results"].AsDataFrame.Variables.Count == 6,
            "Cox finite estimate and both ordinary worksheet exports remain available");

        // A sole event at the last time has survival at a boundary everywhere.
        // A grouped log-log panel has no finite points, but the other plots work.
        var last = new double[12];
        last[^1] = 1;
        var (_, edge) = Run("CoxRegression", Inputs(times, last, Models539Frame(("Group", group))));
        var (plots, _) = Run("CoxHazardPlots", Plot(), edge.ParameterBag);
        var code = RScriptWriter.Write(Record(plots), null, null).Text;
        string text = RunR("pdf(NULL)\n" + code + "\nstopifnot(grouped, !any(keep))\n", Path.Combine(TemporaryRoot, "cox-empty-loglog"));
        Check(text.Contains("Log-log plot unavailable"), "Cox plots omit only the empty log-log panel");

        // Everyone fails at one time. Iterative direct survival can stop just
        // above zero, which would create a finite point on the log-log plot.
        foreach (bool all in new[] { true, false })
        {
            double[] eventsAtEnd = Enumerable.Repeat(1.0, 12).ToArray();
            if (!all) eventsAtEnd[0] = eventsAtEnd[1] = 0;
            var (_, tied) = Run("CoxRegression", Inputs(Enumerable.Repeat(3d, 12).ToArray(), eventsAtEnd,
                Models539Frame(("Group", group))));
            var (chart, _) = Run("CoxHazardPlots", Plot(), tied.ParameterBag);
            string recipe = RScriptWriter.Write(Record(chart), null, null).Text;
            string test = all ? "stopifnot(all(base$surv == 0), all(curves$surv == 0), !any(keep))"
                : "stopifnot(all(base$surv > 0), all(curves$surv > 0), all(keep))";
            string printed = RunR("pdf(NULL)\n" + recipe + "\n" + test + "\ncat('ENDPOINT_CHECKED\\n')\n",
                Path.Combine(TemporaryRoot, "cox-tied-end-" + all));
            Check(printed.Contains("ENDPOINT_CHECKED") && printed.Contains("Log-log plot unavailable") == all,
                "Direct Cox survival reaches zero only when the full risk set has the event");
        }
    }
}

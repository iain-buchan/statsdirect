using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using StatsDirect.R;

internal static partial class Program
{
    static void CheckPoissonTables()
    {
        RRecipes.Folder = Metadata("Recipes");
        var folder = Path.Combine(TemporaryRoot, "poisson-tables");
        string Demo(string operation, bool includeExposure = false, double level = 0.95, string extra = "", string variant = "")
        {
            JsonObject example = JsonNode.Parse(File.ReadAllText(Path.Combine(Metadata("Examples"), "PoissonRegressionFunnelPlot.json"))).AsObject();
            example["operation"] = operation;
            var inputs = example["inputs"].AsArray();
            if (includeExposure)
                inputs[2]["columns"].AsArray().Insert(0, inputs[1]["columns"][0].DeepClone());
            var settings = example["settings"];
            if (variant == "no-exposure")
            {
                settings["has-exposure"] = "false";
                inputs[1]["columns"] = new JsonArray();
            }
            if (variant == "collision") inputs[1]["columns"][0]["title"] = "Risk-adjusted rate per 1,000";
            if (variant == "small") inputs[2]["columns"][0]["title"] = "Dose\tA\nB";
            settings["gamma"] = level;
            if (operation == "PoissonRegressionIRR" && variant != "missing") settings["cov"] = new JsonArray(true, false);
            if (operation == "PoissonRegressionFitToWorksheet" && variant != "missing")
            {
                settings["expectedEvents"] = variant != "none";
                settings["expectedIncidence"] = false;
                settings["leverage"] = variant != "none";
            }
            if (operation != "PoissonRegressionFunnelPlot") inputs.RemoveAt(3);
            var record = RecordOf(JsonSerializer.SerializeToElement(example));
            var script = RScriptWriter.Write(JsonDocument.Parse(record).RootElement, null, null);
            string key = $"{operation}-{includeExposure}-{level.ToString(inv)}{variant}";
            string program = "options(width=72)\npdf(NULL)\n" + script.Text + "\nstopifnot(getOption('width')==72)\n" + extra;
            return RunR(program, Path.Combine(folder, key)).Replace("\r", "");
        }

        string ordinary = Demo("PoissonRegression");
        Check(Regex.IsMatch(ordinary, @"(?m)^Parameter +Coefficient +IRR +95% CI +z +P *$"),
            "Poisson report has labelled estimates, actual level, z and P in one table");
        Check(Regex.IsMatch(ordinary, @"(?m)^Goodness of fit +58\.281523 +27 +") &&
            Regex.IsMatch(ordinary, @"(?m)^Likelihood ratio +[\d.]+ +2 +"), "both deviance rows and df");
        Check(ordinary.Contains("Infections") && ordinary.Contains("Bed-days") && !ordinary.Contains(" = 1:"),
            "named outcome and exposure, no invented selection");
        Check(Regex.IsMatch(ordinary, @"(?m)^Surgical +b1 = [^ ]+ +1\.595175 +") &&
            Regex.IsMatch(ordinary, @"(?m)^Intensive care +b2 = [^ ]+ +5\.391644 +"), "both exposure-adjusted ratios");
        string again = Demo("PoissonRegression", true);
        Check(Regex.IsMatch(again, @"(?m)^Goodness of fit +56\.224368 +26 +") &&
            Regex.IsMatch(again, @"(?m)^Bed-days +b1 = 0\.000012 +1\.000012 +") &&
            again.Contains("1.761474") && again.Contains("6.661161"), "exposure can also be a predictor");
        string high = Demo("PoissonRegression", false, .99);
        Check(high.Contains("99% CI") && high.Contains("1.224261 to 2.078465") &&
            high.Contains("3.985843 to 7.293268") && !high.Contains("95% CI"), "99% labels and endpoints");
        string conditional = Demo("PoissonRegressionIRR", true, .975);
        Check(conditional.Contains("97.5% CI") && conditional.Contains("whole study") &&
            conditional.Contains("Surgical = 1") && conditional.Contains("Surgical = 0") &&
            conditional.Contains("1.761495"), "conditional estimates labelled separately");
        string model = Demo("PoissonRegressionModel", true);
        Check(model.Contains("Scaled Standard Error") && model.Contains("Scaled Wald z") &&
            model.Contains("0.998655") && model.Contains("0.318"), "scaled errors, tests and P values");
        string fits = Demo("PoissonRegressionFitToReport", extra:
            "stopifnot(all.equal(unname(sd_fit$expectedEvents),unname(fitted(fit))), all.equal(unname(sd_fit$leverage),unname(hatvalues(fit))))");
        Check(fits.Contains("Expected Incidence") && fits.Contains("Freeman-Tukey") && fits.Contains("Covariance"), "fit report blocks");
        string selected = Demo("PoissonRegressionFitToWorksheet");
        Check(Regex.IsMatch(selected, @"(?m)^Index +Expected Events +Leverage *$") && !selected.Contains("Expected Incidence"), "worksheet fields reflect recorded choices");
        string residuals = Demo("PoissonRegressionResiduals");
        Check(residuals.Contains("Deviance Residual"), "residual follow-on is labelled");
        string legacy = Demo("PoissonRegressionFitToWorksheet", variant: "missing");
        Check(legacy.Contains("Showing all diagnostics.") && legacy.Contains("Std Pearson Residual"),
            "legacy worksheet replay states that the saved choices are unavailable");
        string none = Demo("PoissonRegressionFitToWorksheet", variant: "none");
        Check(none.Contains("No diagnostics selected.") && !none.Contains("Expected Events"), "explicit empty selection stays empty");
        Check(Demo("PoissonRegressionIRR", variant: "missing").Contains("whole-study estimates only"),
            "no unrecorded subgroup inferred");
        string untimed = Demo("PoissonRegressionFitToReport", variant: "no-exposure",
            extra: "stopifnot(is.null(exposure), all(is.na(sd_fit$expectedIncidence)), all(is.finite(sd_fit$expectedEvents)))");
        Check(Regex.IsMatch(untimed, @"(?m)^1 +[0-9.]+ +[0-9.]+ +\* +\* *$"), "no exposure means no incidence");
        string named = Demo("PoissonRegressionFunnelPlot", variant: "collision");
        Check(Regex.IsMatch(named, @"(?m)^Unit +Exposure - Risk-adjusted rate per 1,000 +Observed .*Risk-adjusted rate per 1,000 +95% limits"),
            "an exposure named after the calculated rate does not replace the rate column");
        string sensitive = Demo("PoissonRegression", variant: "small", extra: """
            endpoints <- strsplit(sd_interval(1-1e-10,1+1e-10), " to ")[[1]]
            stopifnot(as.numeric(six(1e-25)) == 1e-25, as.numeric(six(5e-7)) > 0, as.numeric(endpoints[1]) < 1, as.numeric(endpoints[2]) > 1)
            """);
        Check(sensitive.Contains(@"Dose\tA\nB") && !sensitive.Contains("Dose\tA\nB"), "tabs and newlines stay inside their column");
        string funnel = Demo("PoissonRegressionFunnelPlot");
        Check(Regex.IsMatch(funnel, @"(?m)^Unit +Bed-days +Observed +Expected +Observed/expected +Risk-adjusted rate per 1,000 +95% limits +99\.8% limits +") &&
            funnel.Contains("target ="), "funnel plot table and target");
    }
}

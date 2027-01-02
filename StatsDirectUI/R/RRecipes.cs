using StatsDirect.Configuration;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace StatsDirect.R
{
    /// <summary>A recipe of the manifest: the R file that reproduces an analysis, and what it says of itself.</summary>
    public sealed class RRecipe
    {
        public string File { get; set; }
        public string Detail { get; set; }
        public Dictionary<string, string> ParentFiles { get; set; }
        /// <summary>A chart follow-on's plots section, appended after the recipe: the plots the program draws after its parent's analysis.</summary>
        public string After { get; set; }
    }

    /// <summary>
    /// The R recipes shared with the Mac version (the R folder of the program: analysis-recipes.json maps engine operation names to
    /// recipe files under recipes/).  A recipe is the analysis as the help's R code shows it, with a header naming the variables it
    /// takes; the script writer puts the run's data and settings before it under those names.
    /// </summary>
    public static class RRecipes
    {
        private static string folder;
        private static Dictionary<string, RRecipe> manifest;

        /// <summary>The program's R folder; the checks point it at the repository.</summary>
        public static string Folder
        {
            get => folder ?? Path.Combine(SDConfiguration.InstallationDirectory, "R");
            set { folder = value; manifest = null; }
        }

        private static Dictionary<string, RRecipe> Manifest
        {
            get
            {
                if (manifest == null)
                {
                    string path = Path.Combine(Folder, "analysis-recipes.json");
                    manifest = System.IO.File.Exists(path)
                        ? JsonSerializer.Deserialize<Dictionary<string, RRecipe>>(System.IO.File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new()
                        : new();
                }
                return manifest;
            }
        }

        public static IEnumerable<string> Operations => Manifest.Keys;
        public static bool Has(string operation) => Find(operation) != null;
        public static RRecipe Find(string operation)
        {
            if (string.IsNullOrEmpty(operation)) return null;
            if (Manifest.TryGetValue(operation, out RRecipe recipe)) return recipe;
            // The recorded operation uses Lifetable. The recipe and earlier examples use LifeTable.
            return operation == "FollowUpLifetable" && Manifest.TryGetValue("FollowUpLifeTable", out recipe) ? recipe : null;
        }

        /// <summary>Shared follow-ons select the recipe of the analysis actually continued, rather than their first possible prerequisite.</summary>
        public static RRecipe Find(JsonElement record)
        {
            string operation = RScriptWriter.Text(record, "operation") ?? "";
            if (operation == UI.PropensityRecord.Operation)
                return new RRecipe { File = "Propensity.analysis.R", Detail = "Propensity score matching or weighting, balance checks and optional outcome comparison." };
            RRecipe recipe = Find(operation);
            if (recipe != null && operation == "BoxWhiskerPlot" &&
                record.TryGetProperty("parameters", out JsonElement boxParameters) &&
                boxParameters.TryGetProperty("boxWhisker", out JsonElement box) && box.ValueKind == JsonValueKind.Object &&
                box.TryGetProperty("method", out JsonElement method) && method.ValueKind == JsonValueKind.Number && method.TryGetInt32(out int selected) && selected == 7)
                return new RRecipe { File = "box-whisker-tukey-plot.R", Detail = "Tukey hinges box plot using R's standard boxplot()." };
            // Kappa with more than two raters is another analysis (Fleiss-Cuzick, or Landis-Koch with the Fleiss-Nee-Landis test): its own recipe.
            if (recipe != null && operation == "Kappa" && InputColumns(record, "responses") > 2)
                return new RRecipe { File = "kappa-raters.R", Detail = "Kappa agreement of more than two raters from their responses." };
            // Crosstabs with a third classifier: the tables of its strata, and after them the analysis that the report makes of such tables.
            if (recipe != null && operation == "Crosstabs" && record.TryGetProperty("parameters", out JsonElement tables) &&
                tables.TryGetProperty("strat", out JsonElement strata) && strata.ValueKind == JsonValueKind.True)
            {
                bool twoByTwo = Whole(tables, "xcats") == 2 && Whole(tables, "ycats") == 2;
                (string after, string detail) = !twoByTwo ? ("crosstabs-cmh.R", ", then the generalised Cochran-Mantel-Haenszel tests")
                    : RScriptWriter.Text(tables, "study_type") switch
                    {
                        "casecontrol" => ("mantel.R", ", then their odds ratios pooled (Mantel-Haenszel)"),
                        "cohort" => ("relative-risk-meta.R", ", then their relative risks pooled"),
                        _ => ((string)null, "")
                    };
                return new RRecipe { File = "crosstabs-strata.R", After = after, Detail = "Crosstabs of two classifiers in the strata of a third" + detail + "." };
            }
            if (recipe?.ParentFiles == null || recipe.ParentFiles.Count == 0) return recipe;
            string parent = RScriptWriter.Text(record, "rootOperation");
            if (string.IsNullOrEmpty(parent) && record.TryGetProperty("parameters", out JsonElement parameters))
            {
                // Legacy records already retain the explicit linearized model choice, while simple regression has none.
                if (operation == "Ranv") parent = parameters.TryGetProperty("model", out _) ? "LinearizedEstimates" : "SimpleLinearRegression";
                // The regression analysis of variance names the frames of the fit it continues: a polynomial regression's y and x.
                else if (operation == "MultipleLinearRegressionAnova")
                    parent = HasInput(record, "y") && HasInput(record, "x") ? "PolynomialRegression" : HasInput(record, "outcome") ? "MultipleLinearRegression" : null;
                // The simulated exact P of kappa names the frame of the analysis it continues: the raters' columns or the typed table.
                else if (operation == "KappaSimulateExactP")
                    parent = HasInput(record, "responsesCrosstab") ? "KappaScreen" : HasInput(record, "responses") ? "Kappa" : null;
                else if (parameters.TryGetProperty("doseResponseModel", out JsonElement model) && model.ValueKind == JsonValueKind.String)
                    parent = model.GetString() == "probit" ? "Probit" : model.GetString() == "logit" ? "Logit" : null;
            }
            return parent != null && recipe.ParentFiles.TryGetValue(parent, out string file)
                ? new RRecipe { File = file, Detail = recipe.Detail, After = recipe.After } : null;
        }

        private static bool HasInput(JsonElement record, string name)
        {
            if (!record.TryGetProperty("inputs", out JsonElement inputs) || inputs.ValueKind != JsonValueKind.Array) return false;
            foreach (JsonElement input in inputs.EnumerateArray())
                if (RScriptWriter.Text(input, "name") == name) return true;
            return false;
        }

        private static int Whole(JsonElement parameters, string name) =>
            parameters.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : 0;

        private static int InputColumns(JsonElement record, string name)
        {
            if (!record.TryGetProperty("inputs", out JsonElement inputs) || inputs.ValueKind != JsonValueKind.Array) return 0;
            foreach (JsonElement input in inputs.EnumerateArray())
                if (RScriptWriter.Text(input, "name") == name)
                    return input.TryGetProperty("columns", out JsonElement columns) && columns.ValueKind == JsonValueKind.Array ? columns.GetArrayLength() : 0;
            return 0;
        }

        /// <summary>A recipe file: a header naming the variables it takes, then the analysis as the help shows it in R.</summary>
        public static string Recipe(string file)
        {
            // The propensity recipe is part of the program itself, beside the page whose calculation it repeats.
            if (file == "Propensity.analysis.R")
            {
                using var resource = typeof(RRecipes).Assembly.GetManifestResourceStream(file)
                    ?? throw new InvalidDataException("The propensity analysis recipe is missing.");
                using var reader = new StreamReader(resource);
                return reader.ReadToEnd().Replace("\r\n", "\n");
            }
            if (string.IsNullOrEmpty(file) || file.Contains('/') || file.Contains('\\') || !file.EndsWith(".R", StringComparison.Ordinal))
                throw new ArgumentException("Not a recipe file: " + file);
            return Read(file);
        }

        private static string Read(string file)
        {
            string path = Path.Combine(Folder, "recipes", file);
            return System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path).Replace("\r\n", "\n") : "# (" + file + " is not in the program's R folder)\n";
        }
    }
}

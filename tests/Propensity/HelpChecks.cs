using System.Text.Json.Nodes;
using StatsDirect.Configuration;
using StatsDirect.UI.HtmlHelp;
using StatsDirect.UI.Learning;

// The chapter in the packaged Help as the program and the assistants find it.  No window is opened.
internal static partial class Program
{
    private const string Topic = "regression_and_correlation/propensity_scores.htm";

    private static void Help()
    {
        string directory = SDConfiguration.HelpDirectory;
        var catalog = new HelpCatalog(directory);
        Check(catalog.Resolve(HelpTopic.ToString())?.AbsoluteUri == Chapter && catalog.Resolve("PROPENSITY_SCORES")?.AbsoluteUri == Chapter,
            "the Help topic number and its name open the chapter");
        Check(catalog.Resolve("1407")?.AbsoluteUri.EndsWith("/graphics/graphical_models.htm") == true, "the topic number before it still opens Graphical models");
        string page = File.ReadAllText(Path.Combine(directory, Topic.Replace('/', Path.DirectorySeparatorChar)));
        Check(page.Contains("<h1") && page.Contains("Propensity Scores and Regression") && page.Contains("Earnings 1978") && page.Contains("propensitybalance."),
            "the packaged chapter has its title, the worked example and its figure");
        foreach (string image in new[] { "propensitybalance.png", "propensitybalance.svg" })
            Check(File.Exists(Path.Combine(directory, "resources", "images", image)), "the figure " + image + " is packaged");
        // The assistants find the chapter with their Help search and read where the command is.
        foreach (string question in new[] { "propensity score matching", "How do I weight controls by propensity score?", "Can StatsDirect balance two groups of an observational study?" })
        {
            var found = WorksheetAIHelp.Search(directory, question);
            Check(found.Count > 0 && found[0] is JsonObject first && first["topic"]?.GetValue<string>() == Topic,
                "the assistants' Help search puts the chapter first for: " + question +
                (found.Count > 0 && found[0]?["topic"]?.GetValue<string>() != Topic ? " (first was " + found[0]?["topic"] + ")" : ""));
        }
        var read = WorksheetAIHelp.ReadTopic(directory, Topic);
        string text = read["text"]!.GetValue<string>();
        Check(read["title"]!.GetValue<string>().Contains("Propensity Scores and Regression") &&
            text.Contains("Analysis_Regression and Correlation_Propensity Scores and Regression") && text.Contains("It uses no AI and it needs no R"),
            "the first part that an assistant reads gives the menu location and says that the calculation is local");
        Check(read["url"]!.GetValue<string>() == "https://www.statsdirect.com/help/" + Topic, "the assistants cite the chapter's public address");
    }
}

using StatsDirect.Data;
using StatsDirect.Templates;
using StatsDirect.UI;
using StatsDirect.Utilities;

// Whether the first cell of a category selection is its title (CellArrayProcessor.PreprocessCellArrayGroupsOrText), read by the
// ordinary acquisition path from a stand-in for the grid. A date in a worksheet cell is a number (here 46027 is 5 January 2026).
// A selection of dates or of numbers made without its title keeps its first row: it used to be read as one value fewer, labelled
// by the first. The cases after those are of what must stay as it was. None of them reaches the question about titles.
internal static class CategoryTitleChecks
{
    static int checks, failures;
    const DataAcquisitionMode perColumn = DataAcquisitionMode.CategoryReplaceMissing;

    static void Check(bool ok, string message)
    {
        checks++; if (!ok) failures++;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")}  category titles: {message}");
    }

    static object[] Dates(int count, int from = 0) => Enumerable.Range(from, count).Select(i => (object)(46027.0 + i)).ToArray();
    static object[] DateTexts(int count) => Enumerable.Range(0, count).Select(i => (object)new DateTime(2026, 1, 5).AddDays(i).ToString("yyyy-MM-dd")).ToArray();
    static object[] Under(object title, object[] values) => new[] { title }.Concat(values).ToArray();

    // The columns as they are read with nothing known of their length: "title/values/titled" of each, with bars between them.
    static string Read(DataAcquisitionMode mode, int hint, int[] hidden, params object[][] columns)
    {
        var cells = new MatchedCells(columns, hidden);
        var frame = MatchedSelectionChecks.Read(cells.Selection(columns.Select((c, i) => (i, 0, c.Length)).ToArray()), mode, hint, 30);
        return string.Join(" | ", frame.Variables.Select(v => $"{v.Title}/{v.Length}/{(((WorksheetOrigin)v.Origin).HasTitle ? "titled" : "untitled")}"));
    }
    static void Reads(string expected, string what, params object[][] columns) => Reads(expected, what, perColumn, 0, columns);
    static void Reads(string expected, string what, DataAcquisitionMode mode, int hint, params object[][] columns)
    {
        string got = Read(mode, hint, Array.Empty<int>(), columns);
        Check(got == expected, $"{what} [{got}]" + (got == expected ? "" : $" (expected {expected})"));
    }

    internal static int Run()
    {
        // The stand-in names its columns Before and After where a selection has no title.
        Reads("Before/10/untitled", "ten dates selected without their title are ten values", Dates(10));
        Reads("Visit/10/titled", "ten dates under their title", Under("Visit", Dates(10)));
        Reads("Before/10/untitled", "ten dates typed as text, without their title", DateTexts(10));
        Reads("Visit/10/titled", "ten dates typed as text, under their title", Under("Visit", DateTexts(10)));
        Reads("Before/10/untitled", "ten different numbers", Enumerable.Range(101, 10).Select(i => (object)(double)i).ToArray());
        Reads("Before/10/untitled", "ten different numbers typed as text", Enumerable.Range(101, 10).Select(i => (object)i.ToString()).ToArray());
        Reads("Before/10/untitled | After/10/untitled", "two columns of dates", Dates(10), Dates(10, 40));
        Reads("Before/10/untitled", "dates combined as identifiers", DataAcquisitionMode.CategoryCombineAllColumns, 0, Dates(10));
        Reads("Before/10/untitled", "ten different numbers read as text labels", DataAcquisitionMode.Text, 0, Enumerable.Range(101, 10).Select(i => (object)(double)i).ToArray());
        string hidden = Read(perColumn, 0, new[] { 0 }, Dates(10));
        Check(hidden == "Before/9/untitled", $"with the first row hidden the nine dates in view are nine values [{hidden}]");

        // Unchanged: a number or a date above values of another kind can be a title, and so can any other text.
        Reads("2024/5/titled", "a year above category names is still a title", Under(2024.0, new object[] { "yes", "no", "yes", "no", "yes" }));
        Reads("Jan 2024/4/titled", "a month above category codes is still a title", Under("Jan 2024", new object[] { 1.0, 2.0, 1.0, 2.0 }));
        Reads("Group/5/titled | 2024/5/titled", "a row with a title in one column is still a row of titles",
            Under("Group", new object[] { "a", "b", "a", "b", "a" }), Under(2024.0, new object[] { 1.0, 2.0, 1.0, 2.0, 1.0 }));
        Reads("P001/4/titled", "a first text that is not repeated below is still read as the title", new object[] { "P001", "P002", "P003", "P004", "P005" });
        Reads("Before/5/untitled", "a first text that is repeated below is still a value", new object[] { "yes", "no", "yes", "no", "yes" });
        // Unchanged: where the number of values is known, it decides.
        Reads("46027/6/titled", "seven dates where six values are expected: the first is still the title", perColumn, 6, Dates(7));
        Reads("Before/6/untitled", "six dates where six values are expected", perColumn, 6, Dates(6));

        Console.WriteLine($"{(failures == 0 ? "ok  " : "FAIL")}  category titles: {checks} checks, {failures} failed");
        return failures;
    }
}

using StatsDirect.Data;
using StatsDirect.UI;
using StatsDirect.Utilities;

// Whether the first cell of a selection of dates is its title (CellColumnSelection, for DateReplaceMissing: Date and Time
// Intervals), read by the ordinary acquisition path from a stand-in for the grid. A date in a worksheet cell is a number (here
// 46027 is 5 January 2026) and was never taken for a title. A date typed as text was: ten of them selected without their title
// were read as nine, titled by the first. The cases after those are of what must stay as it was.
internal static class DateTitleChecks
{
    static int checks, failures;
    const DataAcquisitionMode dates = DataAcquisitionMode.DateReplaceMissing;

    static void Check(bool ok, string message)
    {
        checks++; if (!ok) failures++;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")}  date titles: {message}");
    }

    static object[] Numbers(int count) => Enumerable.Range(0, count).Select(i => (object)(46027.0 + i)).ToArray();
    static object[] Texts(int count) => Enumerable.Range(0, count).Select(i => (object)new DateTime(2026, 1, 5).AddDays(i).ToString("yyyy-MM-dd")).ToArray();
    static object[] Column(params object[][] parts) => parts.SelectMany(p => p).ToArray();
    static object[] One(object cell) => new[] { cell };

    // "title/number of dates/first date" of the column as it is read from the rows first to first + count - 1.
    static void Reads(string expected, string what, object[] column, int first, int count, params int[] hidden)
    {
        var cells = new MatchedCells(new[] { column }, hidden);
        var frame = MatchedSelectionChecks.Read(cells.Selection(new[] { (0, first, count) }), dates, 0, 30);
        var variable = (GenericVariable<DateTime>)frame.Variables[0];
        string got = $"{variable.Title}/{variable.Length}/{(variable.Length > 0 ? variable.Data[0].ToString("yyyy-MM-dd") : "none")}";
        Check(got == expected, $"{what} [{got}]" + (got == expected ? "" : $" (expected {expected})"));
    }

    internal static int Run()
    {
        // The stand-in names its column Before where a selection has no title.
        Reads("Before/10/2026-01-05", "ten dates typed as text, selected without a title, are ten dates", Texts(10), 0, 10);
        Reads("Visit/10/2026-01-05", "ten dates typed as text take their title from the cell above", Column(One("Visit"), Texts(10)), 1, 10);
        Reads("Before/10/2026-01-05", "a number above ten dates typed as text is not their title", Column(One(9008.0), Texts(10)), 1, 10);
        Reads("Visit/10/2026-01-05", "the title may be two cells above", Column(One("Visit"), One(null), Texts(10)), 2, 10);
        Reads("Before/10/2026-01-07", "ten of twelve dates typed as text: the dates above them are no title", Texts(12), 2, 10);
        Reads("Before/9/2026-01-06", "with the first row hidden the nine dates in view are nine dates", Texts(10), 0, 10, 0);

        // Unchanged: a selected title, dates that are numbers, and text above values of another kind.
        Reads("Visit/10/2026-01-05", "ten dates typed as text under their selected title", Column(One("Visit"), Texts(10)), 0, 11);
        Reads("Before/10/2026-01-05", "ten dates that are numbers, selected without a title", Numbers(10), 0, 10);
        Reads("Visit/10/2026-01-05", "ten dates that are numbers take their title from the cell above", Column(One("Visit"), Numbers(10)), 1, 10);
        Reads("Visit/10/2026-01-05", "ten dates that are numbers under their selected title", Column(One("Visit"), Numbers(10)), 0, 11);
        Reads("2026-01-04/10/2026-01-05", "a date typed as text above dates that are numbers is still their title", Column(One("2026-01-04"), Numbers(10)), 0, 11);
        Reads("2026-01-05/0/none", "a date typed as text above text that is no date is still a title", new object[] { "2026-01-05", "not known", "none" }, 0, 3);

        Console.WriteLine($"{(failures == 0 ? "ok  " : "FAIL")}  date titles: {checks} checks, {failures} failed");
        return failures;
    }
}

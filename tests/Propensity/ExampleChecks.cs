using System.Globalization;
using StatsDirect.UI;

// The teaching data of the worked example in the bundled Example workbook, read with a reader that is not the program's own
// (ExcelDataReader), so that the file is also shown to open elsewhere.  No window and no licence are needed.
internal static partial class Program
{
    private static void Example()
    {
        string path = DistributedExample.BundledPath;
        Check(File.Exists(path) && DistributedExample.Matches(path), "the bundled Example workbook is the one that the program expects (length and SHA-256)");
        var people = People();
        // ExcelDataReader asks for the Windows code pages, which .NET provides on request.
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        const int ci = 86, cr = 95;   // zero-based columns CI and CR, the first and last of the training data
        var rows = new List<object[]>();
        int width = 0;
        var names = new List<string>();
        using (var stream = File.OpenRead(path))
        using (var reader = ExcelDataReader.ExcelReaderFactory.CreateOpenXmlReader(stream))
        {
            do
            {
                names.Add(reader.Name);
                if (reader.Name != "Regression") continue;
                while (reader.Read())
                {
                    var row = new object[reader.FieldCount];
                    for (int c = 0; c < row.Length; c++) row[c] = reader.GetValue(c);
                    rows.Add(row);
                }
            } while (reader.NextResult());
        }
        Check(names.Count(n => n == "Regression") == 1, "an independent reader opens the workbook and finds one Regression worksheet among " + names.Count);
        object At(int r, int c) => r < rows.Count && c < rows[r].Length ? rows[r][c] : null;
        static bool Empty(object v) => v == null || v is string s && s.Length == 0;
        int last = rows.FindLastIndex(row => row.Any(v => !Empty(v)));
        width = rows.Max(row => Array.FindLastIndex(row, v => !Empty(v))) + 1;
        Check(last == 614 && width == cr + 6 && Enumerable.Range(cr + 1, 5).Select(c => At(0, c) as string).SequenceEqual(new[] { "Hospital", "Infections", "Bed-days", "Surgical", "Intensive care" }),
            "the worksheet's data end at row 615 and column CW, with the hospitals of the funnel plot after the teaching data");
        Check(Enumerable.Range(ci, 10).Select(c => At(0, c) as string).SequenceEqual(Headings), "row 1 of CI to CR holds the ten headings of the worked example");
        Check(Headings.All(h => Enumerable.Range(0, width).Count(c => At(0, c) as string == h) == 1), "each of the ten headings stands once on the worksheet: the guide finds the example's columns by heading");
        Check(Enumerable.Range(0, width).All(c => !Empty(At(0, c)) && !Empty(At(1, c))), "every column has a heading and data: no empty column separates the teaching data from the earlier data");
        // The regression data that were there before are untouched in extent: they end at row 283 and column CH.
        Check(Enumerable.Range(0, ci).Count(c => !Empty(At(0, c))) > 20 && Enumerable.Range(0, ci).Any(c => !Empty(At(282, c))) &&
            Enumerable.Range(283, 332).All(r => Enumerable.Range(0, ci).All(c => Empty(At(r, c)))), "the earlier regression data still end at row 283");
        int differences = 0, treated = 0;
        string first = null;
        for (int i = 0; i < people.Length; i++)
        {
            var person = people[i];
            for (int c = 0; c < 10; c++)
            {
                object cell = At(i + 1, ci + c);
                bool text = c is 0 or 4;
                bool same = text ? cell is string s && s == person[c]
                    : cell is double d && d == double.Parse(person[c], CultureInfo.InvariantCulture);
                if (!same) { differences++; first ??= "row " + (i + 2) + ", field " + Headings[c] + ": " + cell + " for " + person[c]; }
            }
            if (At(i + 1, ci + 1) is double t && t == 1) treated++;
        }
        Check(differences == 0, "all 6,140 values of CI2 to CR615 are those of the public teaching data, row for row" + (first == null ? "" : " (first difference: " + first + ")"));
        Check(treated == 185 && people.Length - treated == 429 && At(1, ci) as string == "NSW1" && At(614, ci) as string == "PSID429",
            "185 people who were trained come first and 429 controls follow, from NSW1 to PSID429");
    }
}

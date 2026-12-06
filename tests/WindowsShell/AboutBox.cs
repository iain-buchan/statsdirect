using StatsDirect.UI;

internal static partial class Program
{
    /// <summary>
    /// Help > About StatsDirect: the licence box opens on the short statement of what the licence is. The installed licence and
    /// the other suppliers' notices follow it whole, and the heading of the licence's exclusion of liability is below the box's
    /// first view at the form's own size.
    /// </summary>
    static void CheckAboutBox()
    {
        const string heading = "NO LIABILITY FOR RELIANCE ON RESULTS";
        static string Lines(string text) => text.Replace("\r\n", "\n").TrimEnd();
        string licence = Lines(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "LICENSE.txt")));
        string notices = Lines(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt")));
        Check(licence.Contains(heading) && !notices.Contains(heading), "the installed licence still holds its exclusion of liability for reliance on results");

        using var about = new frmAbout { StartPosition = FormStartPosition.Manual, Location = new Point(-16000, -16000), ShowInTaskbar = false };
        about.Show();
        Application.DoEvents();   // Shown fills the box
        var box = (TextBox)about.Controls.Find("txtLicense", true).Single();
        string shown = Lines(box.Text);
        const string opening = "StatsDirect's own code is released under the MIT License, and its source code is published at https://github.com/iain-buchan/statsdirect.";
        Check(shown.StartsWith(opening, StringComparison.Ordinal), "the About box's licence text opens with the short statement of the licence");
        int licenceAt = shown.IndexOf(licence, StringComparison.Ordinal), noticesAt = shown.IndexOf(notices, StringComparison.Ordinal);
        Check(licenceAt > opening.Length && noticesAt == licenceAt + licence.Length + 3 && shown.Length == noticesAt + notices.Length,
            "the About box then shows the installed licence and the other suppliers' notices whole and unchanged");
        Check(shown.IndexOf(heading, StringComparison.Ordinal) == shown.LastIndexOf(heading, StringComparison.Ordinal), "the exclusion's heading appears once in the About box");

        int firstVisible = box.GetLineFromCharIndex(box.GetCharIndexFromPosition(new Point(1, 1)));
        int lastVisible = box.GetLineFromCharIndex(box.GetCharIndexFromPosition(new Point(1, box.ClientSize.Height - 1)));
        int headingLine = box.GetLineFromCharIndex(box.Text.IndexOf(heading, StringComparison.Ordinal));
        Console.WriteLine($"About box: lines {firstVisible} to {lastVisible} are in view; the exclusion's heading is on line {headingLine}");
        Check(firstVisible == 0 && lastVisible >= 8, "the About box's licence text is shown from its start");
        Check(headingLine > lastVisible, "the exclusion's heading is below the first view of the About box's licence text");
        // Set STATSDIRECT_ABOUT_CAPTURE to a .png path to keep a picture of the box as it opens.
        if (Environment.GetEnvironmentVariable("STATSDIRECT_ABOUT_CAPTURE") is { Length: > 0 } capture)
        {
            using var picture = new Bitmap(about.Width, about.Height);
            about.DrawToBitmap(picture, new Rectangle(Point.Empty, about.Size));
            picture.Save(capture, System.Drawing.Imaging.ImageFormat.Png);
        }
        about.Close();
    }
}

using System.Text;
using System.Text.RegularExpressions;
using StatsDirect.UI;

internal static partial class Program
{
    /// <summary>
    /// Help > About StatsDirect: the licence box opens on the short statement of what the licence is. The installed licence and
    /// the other suppliers' notices follow it whole, and the heading of the licence's exclusion of liability is below the box's
    /// first view at the form's own size. The files' wrapped paragraphs are shown as single lines, for the box to wrap at its own
    /// width; their words, their blank lines and the line breaks that were meant stay as they are.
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

        // Each block of lines as its words, and each blank line as an empty entry: what must not change when paragraphs are unwrapped.
        static List<string> Paragraphs(string text)
        {
            var paragraphs = new List<string>();
            var block = new StringBuilder();
            void Close()
            {
                if (block.Length > 0)
                    paragraphs.Add(Regex.Replace(block.ToString(), @"\s+", " ").Trim());
                block.Clear();
            }
            foreach (string line in text.Split('\n'))
            {
                if (line.Trim().Length == 0)
                {
                    Close();
                    paragraphs.Add("");
                }
                else
                {
                    block.Append(' ').Append(line);
                }
            }
            Close();
            return paragraphs;
        }
        var expected = new List<string> { "Both files are shown in full below.", "", "" };
        expected.AddRange(Paragraphs(licence));
        expected.AddRange(new[] { "", "" });
        expected.AddRange(Paragraphs(notices));
        List<string> shownParagraphs = Paragraphs(shown);
        Check(shownParagraphs.Count > expected.Count && shownParagraphs.Skip(shownParagraphs.Count - expected.Count).SequenceEqual(expected),
            "the About box then shows the installed licence and the other suppliers' notices whole: every paragraph's words and every blank line as in the files");
        Check(shown.IndexOf(heading, StringComparison.Ordinal) == shown.LastIndexOf(heading, StringComparison.Ordinal), "the exclusion's heading appears once in the About box");

        // The wrapping. The files are wrapped at about 80 characters and the box is narrower, so a wrapped line would break twice.
        string[] shownLines = shown.Split('\n');
        string[] licenceLines = frmAbout.UnwrapParagraphs(licence).Split('\n');
        Check(licenceLines.Length < licence.Split('\n').Length && !licenceLines.Zip(licenceLines.Skip(1), (a, b) => a.Trim().Length > 0 && b.Trim().Length > 0).Any(both => both),
            "each paragraph of the licence is one line in the About box, for the box to wrap at its own width");
        Check(shownLines.Any(line => line.StartsWith("This licence covers StatsDirect's own code only:", StringComparison.Ordinal) && line.EndsWith("https://github.com/iain-buchan/statsdirect", StringComparison.Ordinal))
            && shownLines.Contains(heading) && shownLines.Contains("MIT License"),
            "the licence's first paragraph is one line and its headings stay on lines of their own");
        Check(shownLines.Contains("   Copyright (c) 2013 Sam Harwell") && shownLines.Contains("   Copyright (c) 2013 Terence Parr") && shownLines.Contains("   All rights reserved.")
            && shownLines.Contains("   https://github.com/tunnelvisionlabs/antlr4cs") && shownLines.Contains("1. SpreadsheetGear") && shownLines.Contains("   Copyright SpreadsheetGear LLC."),
            "copyright lines, web addresses and component names in the notices stay on lines of their own");
        Check(shownLines.Contains("   1. Redistributions of source code must retain the above copyright notice, this list of conditions and the following disclaimer.")
            && shownLines.Any(line => line.StartsWith("   2. Redistributions in binary form must reproduce the above copyright notice,", StringComparison.Ordinal))
            && shownLines.Any(line => line.StartsWith("   THIS SOFTWARE IS PROVIDED BY THE AUTHOR ``AS IS'' AND ANY EXPRESS OR IMPLIED WARRANTIES,", StringComparison.Ordinal)),
            "each numbered condition in the notices is one line, and the paragraph after a list starts a line of its own");
        Console.WriteLine($"About box: the licence is {licence.Split('\n').Length} lines in its file and {licenceLines.Length} in the box; the notices {notices.Split('\n').Length} and {frmAbout.UnwrapParagraphs(notices).Split('\n').Length}");

        // The rule itself, on small texts.
        const string wrapped = "Permission is hereby granted, free of charge, to any person obtaining a copy\nof this software and associated documentation files (the \"Software\"), to deal\nin the Software without restriction.";
        Check(frmAbout.UnwrapParagraphs(wrapped) == wrapped.Replace('\n', ' ') && frmAbout.UnwrapParagraphs(wrapped.Replace("\n", "\r\n")) == wrapped.Replace('\n', ' '),
            "a wrapped paragraph becomes one line, with either kind of line ending");
        const string shortLines = "   [The \"BSD license\"]\n   Copyright (c) 2013 Sam Harwell\n   Copyright (c) 2013 Terence Parr\n   All rights reserved.";
        Check(frmAbout.UnwrapParagraphs(shortLines) == shortLines, "a block of short lines is left as it is");
        const string entry = "2. Windows SDK projection for .NET (Microsoft.Windows.SDK.NET.dll)\n   Copyright (c) Microsoft Corporation. Microsoft Software License Terms for the\n   Windows Software Development Kit: https://aka.ms/WinSDKLicenseURL";
        Check(frmAbout.UnwrapParagraphs(entry) == "2. Windows SDK projection for .NET (Microsoft.Windows.SDK.NET.dll)\n   Copyright (c) Microsoft Corporation. Microsoft Software License Terms for the Windows Software Development Kit: https://aka.ms/WinSDKLicenseURL",
            "a copyright line starts a line of its own after a long line, and its own wrapped text is joined");
        const string list = "   3. The name of the author may not be used to endorse or promote products\n      derived from this software without specific prior written permission.\n   THIS SOFTWARE IS PROVIDED BY THE AUTHOR ``AS IS'' AND ANY EXPRESS OR\n   IMPLIED WARRANTIES ARE DISCLAIMED.\n\n\n   After two blank lines.";
        Check(frmAbout.UnwrapParagraphs(list) == "   3. The name of the author may not be used to endorse or promote products derived from this software without specific prior written permission.\n   THIS SOFTWARE IS PROVIDED BY THE AUTHOR ``AS IS'' AND ANY EXPRESS OR IMPLIED WARRANTIES ARE DISCLAIMED.\n\n\n   After two blank lines.",
            "a line indented less than the one before starts a line of its own, and blank lines are kept");
        const string address = "The source code is available from the project's own site, at the address\nhttps://github.com/openmcdf/openmcdf\nUsed, unmodified, under the Mozilla Public License 2.0, the text of which is";
        Check(frmAbout.UnwrapParagraphs(address) == "The source code is available from the project's own site, at the address https://github.com/openmcdf/openmcdf\nUsed, unmodified, under the Mozilla Public License 2.0, the text of which is",
            "a web address alone on its line keeps the break after it");
        Check(frmAbout.UnwrapParagraphs("") == "", "an empty text stays empty");

        int firstVisible = box.GetLineFromCharIndex(box.GetCharIndexFromPosition(new Point(1, 1)));
        int lastVisible = box.GetLineFromCharIndex(box.GetCharIndexFromPosition(new Point(1, box.ClientSize.Height - 1)));
        int headingLine = box.GetLineFromCharIndex(box.Text.IndexOf(heading, StringComparison.Ordinal));
        Console.WriteLine($"About box: lines {firstVisible} to {lastVisible} are in view; the exclusion's heading is on line {headingLine}");
        Check(firstVisible == 0 && lastVisible >= 8, "the About box's licence text is shown from its start");
        Check(headingLine > lastVisible, "the exclusion's heading is below the first view of the About box's licence text");
        // Set STATSDIRECT_ABOUT_CAPTURE to a .png path to keep a picture of the box as it opens. STATSDIRECT_ABOUT_SCROLL scrolls
        // the licence text down by that many lines first, to picture a later part of it.
        if (Environment.GetEnvironmentVariable("STATSDIRECT_ABOUT_CAPTURE") is { Length: > 0 } capture)
        {
            if (int.TryParse(Environment.GetEnvironmentVariable("STATSDIRECT_ABOUT_SCROLL"), out int scroll) && scroll > 0)
            {
                box.SelectionStart = box.GetFirstCharIndexFromLine(Math.Min(scroll + lastVisible, box.GetLineFromCharIndex(box.TextLength)));
                box.ScrollToCaret();
                box.SelectionLength = 0;
                Application.DoEvents();
            }
            using var picture = new Bitmap(about.Width, about.Height);
            about.DrawToBitmap(picture, new Rectangle(Point.Empty, about.Size));
            picture.Save(capture, System.Drawing.Imaging.ImageFormat.Png);
        }
        about.Close();
    }
}

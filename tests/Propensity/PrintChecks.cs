using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using StatsDirect.UI;

internal static partial class Program
{
    /// <summary>
    /// A page printed with the browser's header and footer shows no internal address (about:blank, or a name that ends in
    /// .invalid): two prints that differ only in the address of the browser's footer are the same on paper. A PDF saved
    /// after a print is as it was before it. Help and lessons leave Ctrl+P to the browser: they have the footer from the start.
    /// </summary>
    private static async Task PrintedFooter(CoreWebView2 page, string name, Func<string, Task> savePdf = null, bool fromTheStart = false)
    {
        async Task<string> Printed(bool headerAndFooter, string address = "")
        {
            var settings = page.Environment.CreatePrintSettings();
            settings.ShouldPrintHeaderAndFooter = headerAndFooter;
            settings.FooterUri = address;
            using var stream = await page.PrintToPdfStreamAsync(settings);
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            return Drawing(copy.ToArray());
        }
        // The browser's header holds the time in minutes, so a pair of prints is made again if the minute changed between them.
        async Task<bool> AddressPrints()
        {
            for (int attempt = 0; attempt < 3; attempt++)
                if (await Printed(true, page.Source) == await Printed(true, "https://another.example/page")) return false;
            return true;
        }
        if (fromTheStart)
        {
            Check(!await AddressPrints(), name + " prints no internal address by the browser's own command (Ctrl+P)");
            await PagePrinting.RemoveFooterAsync(page);
        }
        string saved = await Printed(false);
        Check(saved.Length > 0 && await AddressPrints(), "without a footer of its own, " + name + " prints its internal address");
        await PagePrinting.AddFooterAsync(page);
        await PagePrinting.AddFooterAsync(page);
        Check(!await AddressPrints() && await Printed(false) != saved, name + " prints page numbers and no internal address");
        if (savePdf != null)
        {
            string file = Path.Combine(Path.GetTempPath(), "printed-" + Guid.NewGuid().ToString("N") + ".pdf");
            try
            {
                await savePdf(file);
                Check(Drawing(File.ReadAllBytes(file)) == saved, name + " saved as PDF after a print has no header or footer");
            }
            finally { File.Delete(file); }
        }
        await PagePrinting.RemoveFooterAsync(page);
        Check(await Printed(false) == saved, name + " is as it was before the print");
    }

    // The drawing instructions of a PDF's pages. The file's dates and numbers, its fonts and its pictures are left out.
    private static string Drawing(byte[] pdf)
    {
        string text = Encoding.Latin1.GetString(pdf);
        var drawing = new StringBuilder();
        foreach (Match start in Regex.Matches(text, "(?<!end)stream\r?\n"))
        {
            int from = start.Index + start.Length, to = text.IndexOf("endstream", from, StringComparison.Ordinal);
            if (to < 0) break;
            try
            {
                using var plain = new ZLibStream(new MemoryStream(pdf, from, to - from), CompressionMode.Decompress);
                using var copy = new MemoryStream();
                plain.CopyTo(copy);
                string part = Encoding.Latin1.GetString(copy.ToArray());
                if (part.Contains(" Tf")) drawing.Append(part);
            }
            catch (System.IO.InvalidDataException) { }   // not compressed text, such as a picture
        }
        return drawing.ToString();
    }
}

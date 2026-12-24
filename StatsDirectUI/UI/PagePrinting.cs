using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace StatsDirect.UI;

/// <summary>
/// The browser's print dialog for the program's own pages. The browser's footer names the address of the page, and these
/// addresses are internal (about:blank, or a name that ends in .invalid): they mean nothing on paper. A page with a footer of
/// its own replaces the browser's, so each page is given one that holds the page number alone. The browser's header, with the
/// date and the title, stays, and the layout of the page does not change.
/// </summary>
internal static class PagePrinting
{
    internal static async Task ShowAsync(CoreWebView2 browser)
    {
        if (browser == null) return;
        await AddFooterAsync(browser);
        browser.ShowPrintUI();
    }

    internal static Task AddFooterAsync(CoreWebView2 browser) => browser.ExecuteScriptAsync(Footer);

    /// <summary>Help and lessons leave Ctrl+P and the menu of the page to the browser: each page has the footer from the start.</summary>
    internal static Task AddFooterToEveryPageAsync(CoreWebView2 browser) => browser.AddScriptToExecuteOnDocumentCreatedAsync(Footer);

    // An adopted style sheet is no part of the document: a page that is saved or exported after a print is as it was.
    private const string Footer = """
        (() => {
          if (globalThis.statsDirectPrintFooter) return;
          const sheet = new CSSStyleSheet();
          sheet.replaceSync('@page { @bottom-right { content: counter(page) " / " counter(pages); font: 8pt "Segoe UI", sans-serif; } }');
          document.adoptedStyleSheets = [...document.adoptedStyleSheets, sheet];
          globalThis.statsDirectPrintFooter = sheet;
        })()
        """;

    /// <summary>A report saved as PDF has no header or footer: the one that a print added is taken out first.</summary>
    internal static Task RemoveFooterAsync(CoreWebView2 browser) => browser.ExecuteScriptAsync("""
        (() => {
          const sheet = globalThis.statsDirectPrintFooter;
          if (!sheet) return;
          document.adoptedStyleSheets = document.adoptedStyleSheets.filter(s => s !== sheet);
          delete globalThis.statsDirectPrintFooter;
        })()
        """);
}

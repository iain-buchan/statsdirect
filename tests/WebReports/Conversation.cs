using Microsoft.Web.WebView2.Core;
using StatsDirect.UI.WebReports;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class Program
{
    // The Script AI conversation page: Markdown rendered with nothing from a reply reaching the page as markup, code blocks with their
    // buttons, links to http(s) only, and a streamed reply that the view follows while the reader is at its end and leaves alone when
    // they have scrolled up or selected earlier text.
    private static async Task CheckConversation()
    {
        var form = view.FindForm()!;
        using var page = new ConversationView(System.IO.Path.Combine(AppContext.BaseDirectory, "Tutor"), System.IO.Path.Combine(output, "tutor-profile")) { Width = 420, Height = 220, Left = 0, Top = 0 };
        form.Controls.Add(page); page.BringToFront();
        async Task Copy(string expected,string label) {
            if(Environment.GetEnvironmentVariable("STATSDIRECT_SKIP_CLIPBOARD")=="1") { Console.WriteLine("SKIP "+label+" (preserving the user's clipboard)");return; }
            Check(await BrowserCopyProbe.CopyAsync(page.Browser.CoreWebView2)==expected,label);
        }
        string opened = null; page.OpenLink = url => opened = url;
        var code = new List<(string what, string code)>(); var positions = new List<(int message, int block)>();
        page.CodeRequested += (what, text, message, block) => { code.Add((what, text)); positions.Add((message, block)); };
        var notices = new List<string>(); page.Notice += notice => notices.Add(notice);
        await page.Ready.WaitAsync(TimeSpan.FromSeconds(45));
        async Task<JsonElement> Page(string script) => JsonDocument.Parse(await page.Browser.CoreWebView2.ExecuteScriptAsync(script)).RootElement.Clone();
        async Task<bool> PageTrue(string script) => (await Page(script)).ValueKind == JsonValueKind.True;
        JsonArray Messages(params (string role, string text)[] items) => new(items.Select(i => (JsonNode)new JsonObject { ["role"] = i.role, ["text"] = i.text }).ToArray());

        // Markdown as the tutor writes it, with markup and a script in the text, which must stay text
        string reply = "### Other output\n- **Limits of agreement: −10.9 to 123.1.** These are wide.\n- A second point with `code`.\n\n```r\nt.test(x, y, paired = TRUE)\n```\n\n| Term | Value |\n|---|---|\n| Mean | 56.1 |\n\n<script>alert(1)</script>\n\nA [reference](https://example.org/paired) and a [bad link](javascript:alert(2)).";
        page.Update(Messages(("user", "Why is this **paired**?"), ("assistant", reply)), "", true);
        await page.SettledAsync();
        Check(await PageTrue("document.querySelectorAll('.message').length===2 && document.querySelector('.message.user strong').textContent==='paired' && document.querySelector('.message.assistant h3').textContent==='Other output'"), "a question and a reply render as blocks with their headings and emphasis");
        Check(await PageTrue("document.querySelector('.message.assistant li strong').textContent==='Limits of agreement: −10.9 to 123.1.' && document.querySelector('.message.assistant li code').textContent==='code'"), "list items keep their emphasis and code spans, and the minus sign is itself");
        Check(await PageTrue("document.querySelector('.code-block pre code').textContent==='t.test(x, y, paired = TRUE)' && document.querySelector('.code-actions span').textContent==='R' && document.querySelector('.code-block button[data-code=open]')!==null && document.querySelector('.code-block button[data-code=copy]')!==null"), "an R code block shows its code with Copy and Open in R");
        Check(await PageTrue("document.querySelector('.message.assistant table td').textContent==='Mean' && document.querySelectorAll('.message.assistant table th').length===2"), "a table renders with its header row");
        Check(await PageTrue("document.querySelectorAll('script').length===1 && document.querySelector('#conversation').innerText.includes('<script>alert(1)</script>')"), "markup in a reply is shown as text, not run");
        Check(await PageTrue("document.querySelectorAll('.message a[href]').length===1 && document.querySelector('.message a[href]').getAttribute('href')==='https://example.org/paired' && document.querySelector('.message a[href]').target==='_blank' && document.querySelector('#conversation').innerText.includes('bad link')"), "a link to an https address keeps its address and opens in a new window; a javascript link has no actionable address: " + (await Page("[...document.querySelectorAll('.message a')].map(a=>a.outerHTML)")).GetRawText());
        page.Height = 760; await Task.Delay(100); await Page("conversation.scrollTo(0)");
        using (var png = File.Create(System.IO.Path.Combine(output, "conversation-rendered.png"))) await page.Browser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, png);
        page.Height = 220; await Task.Delay(100);
        // the code buttons reach the program with the code
        await Page("document.querySelector('.code-block button[data-code=open]').click(); document.querySelector('.code-block button[data-code=copy]').click()");
        await Task.Delay(150);
        Check(code.Count == 2 && code[0] == ("open", "t.test(x, y, paired = TRUE)") && code[1].what == "copy" && code[1].code == code[0].code, "Open in R and Copy give the program the block's code");
        Check(await PageTrue("document.querySelector('.code-block button[data-code=copy]').textContent==='Copied'"), "Copy says it has copied");
        Check(positions[0] == (1, 0), "Open in R identifies the original reply and R block for its data context");
        int priorRequests = code.Count;
        await Page("window.chrome.webview.postMessage({action:'code',what:'open',code:'mean(before)',messageIndex:1,blockIndex:0,context:0})");
        await Task.Delay(100);
        Check(code.Count==priorRequests,"a stale code click cannot use another conversation's data");
        // a link clicked opens outside, through the program
        var box = await Page("(()=>{const a=document.querySelector('.message a[href]');a.scrollIntoView({block:'center'});const r=a.getBoundingClientRect();return {x:r.left+r.width/2,y:r.top+r.height/2};})()");
        await page.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", JsonSerializer.Serialize(new { type = "mousePressed", x = box.GetProperty("x").GetDouble(), y = box.GetProperty("y").GetDouble(), button = "left", clickCount = 1 }));
        await page.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", JsonSerializer.Serialize(new { type = "mouseReleased", x = box.GetProperty("x").GetDouble(), y = box.GetProperty("y").GetDouble(), button = "left", clickCount = 1 }));
        await Task.Delay(300);
        Check(opened == "https://example.org/paired" && page.Browser.CoreWebView2.Source == ConversationView.Origin + "/conversation.html", "a clicked link goes to the system browser and the page stays");
        // Raw HTML after an inline code tag is text: it makes no code button, and the R blocks after it keep their places
        // (learning-v1.1.14; found by StatsDirect for Mac, 5 December 2026).
        page.Update(Messages(("user", "Strays?"), ("assistant", "Use <code><b data-code=r !>here</b> and <button data-code=\"r\" !>Open in R</button>\n\n```r\nx <- 1\n```\n\n```r\nmean(x)\n```")), "", true);
        await page.SettledAsync();
        Check(await PageTrue("[...document.querySelectorAll('.message.assistant [data-code]')].map(b=>b.dataset.code).join()==='copy,open,copy,open' && document.querySelector('.message.assistant p').textContent.includes('Open in R</button>')"), "raw HTML after an inline code tag is shown as text and makes no code button");
        int beforeStray = code.Count;
        await Page("document.querySelectorAll('.message.assistant button[data-code=open]')[1].click()");
        await Task.Delay(150);
        Check(code.Count == beforeStray + 1 && code[^1] == ("open", "mean(x)") && positions[^1] == (1, 1), "Open in R on an R block after that text gives the program that block");

        // a streamed reply: the view follows it while the reader is at the end
        page.Update(Messages(("user", "Please explain the streamed reply.")), "", true);
        await page.SettledAsync();
        string text = ""; int behind = 0;
        for (int i = 1; i <= 40; i++)
        {
            text += $"Reply paragraph {i} of the streamed answer.\n\n";
            page.Update(Messages(("user", "Please explain the streamed reply.")), text, false);
            await page.SettledAsync();
            if (!await page.EndInViewAsync()) behind++;
        }
        Check(behind == 0 && await PageTrue("document.querySelectorAll('.message.partial p').length===40"), $"a reply streamed to a reader at the end keeps its end in view after every chunk: behind on {behind} of 40");
        // a reader who has scrolled up is left where they were; back at the end, the view follows again
        Check(await page.ScrollToTextAsync("Reply paragraph 5 ") && !await page.EndInViewAsync(), "the reader can scroll back to an earlier paragraph");
        Check(await page.SelectAsync("explain the streamed"), "text of the question can be selected");
        double top = await page.ScrollTopAsync();
        for (int i = 41; i <= 45; i++) { text += $"Reply paragraph {i} after the reader scrolled up.\n\n"; page.Update(Messages(("user", "Please explain the streamed reply.")), text, false); await page.SettledAsync(); }
        Check(await page.ScrollTopAsync() == top && !await page.EndInViewAsync(), "a reader who scrolled up is left there while the reply goes on");
        Check(await page.SelectionAsync() == "explain the streamed", "a selection in the question survives the streamed reply");
        await Page("getSelection().removeAllRanges()");
        Check(await page.ScrollToEndAsync(), "the reader can return to the end");
        text += "Reply paragraph 46 at the end again.\n\n"; page.Update(Messages(("user", "Please explain the streamed reply.")), text, false); await page.SettledAsync();
        Check(await page.EndInViewAsync(), "returning to the end resumes following the reply");
        // the reply completed is kept as its block; the same conversation again changes nothing
        int renders = (await page.StateAsync()).GetProperty("renders").GetInt32();
        page.Update(Messages(("user", "Please explain the streamed reply."), ("assistant", text)), "", false); await page.SettledAsync();
        var state = await page.StateAsync();
        Check(state.GetProperty("count").GetInt32() == 2 && state.GetProperty("partial").GetInt32() == 0 && state.GetProperty("renders").GetInt32() == renders && await PageTrue("document.querySelectorAll('.message.partial').length===0 && document.querySelectorAll('.message.assistant p').length===46"), "a completed reply keeps the block that was streamed rather than rendering it again");
        page.Update(Messages(("user", "Please explain the streamed reply."), ("assistant", text)), "", false); await page.SettledAsync();
        Check((await page.StateAsync()).GetProperty("renders").GetInt32() == renders, "the same conversation given again renders nothing");
        // The paragraph being written is replaced as its Markdown grows. Selection
        // inside that paragraph, including backwards and cross-markup ranges, survives.
        text = "Select this sentence. " + string.Join(" ", Enumerable.Repeat("A long paragraph still arriving.", 100));
        var question = Messages(("user", "Please explain the streamed reply."));
        page.Update(question, text, true); await page.SettledAsync();
        await page.ScrollToTextAsync("Select this sentence.");
        Check(await page.SelectAsync("Select this sentence."), "the growing paragraph can be selected");
        top = await page.ScrollTopAsync();
        for (int i = 0; i < 6; i++) { text += " Another chunk."; page.Update(question, text, false); await page.SettledAsync(); }
        Check(await page.SelectionAsync() == "Select this sentence." && await page.ScrollTopAsync() == top, "selection and reading position survive successive replacements of the streamed paragraph");
        await Page("(()=>{const s=getSelection(),a=s.anchorNode,ao=s.anchorOffset,f=s.focusNode,fo=s.focusOffset;s.setBaseAndExtent(f,fo,a,ao)})()");
        text += " More text."; page.Update(question, text, false); await page.SettledAsync();
        Check(await page.SelectionAsync() == "Select this sentence." && await PageTrue("getSelection().anchorOffset>getSelection().focusOffset"), "backwards selection retains its text and direction while streaming");
        text = "First **bold words** and plain words.";
        page.Update(question, text, true); await page.SettledAsync();
        await Page("(()=>{const p=document.querySelector('.partial p'),a=p.querySelector('strong').firstChild,b=p.lastChild;getSelection().setBaseAndExtent(a,0,b,10)})()");
        string selected = await page.SelectionAsync();
        text += " And more."; page.Update(question, text, false); await page.SettledAsync();
        Check(await page.SelectionAsync() == selected && selected == "bold words and plain", "selection across emphasis and plain text survives new chunks");
        // The end of one paragraph and start of the next have the same text offset.
        // Replacing the latter must not restore its start to the previous paragraph.
        text = "Previous paragraph.\n\nSelected paragraph continues";
        page.Update(question, text, true); await page.SettledAsync();
        await page.SelectAsync("Selected paragraph");
        text += " while streaming.";
        page.Update(question, text, false); await page.SettledAsync();
        selected = await page.SelectionAsync();
        Check(selected == "Selected paragraph", "paragraph-start selection retains exact copy text without leading newlines: " + JsonSerializer.Serialize(selected));
        await Copy(selected,"Script AI native copy has no extra paragraph breaks after streaming");
        await Page("(()=>{const s=getSelection(),a=s.anchorNode,ao=s.anchorOffset,f=s.focusNode,fo=s.focusOffset;s.setBaseAndExtent(f,fo,a,ao)})()");
        text+=" Another chunk.";page.Update(question,text,false);await page.SettledAsync();
        Check(await page.SelectionAsync()==selected,"streamed selection stays exact"); await Copy(selected,"Script AI backwards paragraph-start selection copies exactly after another chunk");
        await Page("(()=>{const n=document.querySelector('.partial p').firstChild;getSelection().setBaseAndExtent(n,9,n,n.length)})()");
        selected=await page.SelectionAsync();text+=" More.";page.Update(question,text,false);await page.SettledAsync();
        Check(await page.SelectionAsync()==selected,"streamed selection stays exact"); await Copy(selected,"Script AI paragraph-end selection and copying remain exact");
        text="Previous paragraph.\n\n**Selected** paragraph continues";page.Update(question,text,true);await page.SettledAsync();
        await Page("(()=>{const p=document.querySelectorAll('.partial p')[1];getSelection().setBaseAndExtent(p.querySelector('strong').firstChild,0,p.lastChild,10)})()");
        text+=" and grows.";page.Update(question,text,false);await page.SettledAsync();
        Check(await page.SelectionAsync()=="Selected paragraph","mixed-format selection stays exact"); await Copy("Selected paragraph","Script AI mixed-format paragraph-start selection copies exactly");
        page.Update(Messages(("user","Please explain the streamed reply."),("assistant",text)),"",false);await page.SettledAsync();
        Check(await page.SelectionAsync()=="Selected paragraph","mixed-format selection stays exact"); await Copy("Selected paragraph","Script AI completion preserves paragraph-start selection and copying");
        // A selection at the bottom pauses following without stopping rendering.
        text = string.Join("\n\n", Enumerable.Range(1, 25).Select(i => $"Paragraph {i} stable text.")) + "\n\n";
        page.Update(question, text, true); await page.SettledAsync(); await page.ScrollToEndAsync();
        await page.SelectAsync("Paragraph 25 stable text."); top = await page.ScrollTopAsync();
        text += string.Join("\n\n", Enumerable.Range(1, 5).Select(i => $"New paragraph {i} below the selection."));
        page.Update(question, text, false); await page.SettledAsync();
        Check(await page.ScrollTopAsync() == top && await page.SelectionAsync() == "Paragraph 25 stable text." && (await page.TextAsync()).Contains("New paragraph 5"), "selected text pauses automatic following while the rest of the reply keeps arriving");
        await Page("getSelection().removeAllRanges()"); await page.ScrollToEndAsync();
        text += "\n\nOne more paragraph."; page.Update(question, text, false); await page.SettledAsync();
        Check(await page.EndInViewAsync(), "clearing selection and returning to the bottom resumes following");
        // A renderer crash is real, but affects only this test's browser profile.
        // Updates while failed must be retained and replayed in a newly secured view.
        var crashed = new TaskCompletionSource();
        var oldBrowser = page.Browser;
        oldBrowser.CoreWebView2.ProcessFailed += (_, _) => crashed.TrySetResult();
        try { await oldBrowser.CoreWebView2.CallDevToolsProtocolMethodAsync("Page.crash", "{}").WaitAsync(TimeSpan.FromSeconds(3)); } catch (Exception) { }
        await crashed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        page.Update(Messages(("user", "Question retained across renderer crash")), "Recovered **reply**\n\n```r\nmean(c(1,2,3))\n```", true);
        page.Hide(); page.Show(); await page.ReopenAsync();
        await page.Ready.WaitAsync(TimeSpan.FromSeconds(30)); await page.SettledAsync();
        Check(page.Browser != oldBrowser && oldBrowser.IsDisposed && (await page.TextAsync()).Contains("Question retained across renderer crash") && (await page.TextAsync()).Contains("Recovered reply"), "closing and reopening a failed conversation recreates its browser and restores the latest history and partial reply");
        Check(!page.Browser.CoreWebView2.Settings.AreHostObjectsAllowed && !page.Browser.CoreWebView2.Settings.AreDevToolsEnabled && await PageTrue("document.querySelector('meta[http-equiv=Content-Security-Policy]').content.includes(\"connect-src 'none'\")"), "recovered conversation reapplies host-access restrictions and content security policy");
        int beforeRecoveryAction = code.Count;
        await Page("document.querySelector('[data-code=open]').click()"); await Task.Delay(100);
        Check(code.Count == beforeRecoveryAction, "recovered partial reply still cannot open unfinished code");
        page.Update(Messages(("user","Question retained across renderer crash"),("assistant","Recovered **reply**\n\n```r\nmean(c(1,2,3))\n```")),"",false);await page.SettledAsync();
        await Page("document.querySelector('[data-code=open]').click()");await Task.Delay(100);
        Check(code.Count == beforeRecoveryAction + 1 && code.Last() == ("open", "mean(c(1,2,3))"), "code actions work once after recovery without duplicate handlers");
        page.Update(Messages(("user", "Question retained across renderer crash")), "A later reply after recovery", false); await page.SettledAsync();
        Check((await page.TextAsync()).Contains("A later reply after recovery"), "streaming continues in the recovered conversation");
        // Code the page and the program must agree on: a label with options, a block inside a numbered step, a line that begins
        // with a tab.  The program finds the block the click means and gives its own text of it, with the tab kept.
        string blocksReply = "```r echo=FALSE\nfirst <- 1\n```\n\n```python\nmiddle = 2\n```\n\n1. Then:\n\n    ```r\n    inStep <- 2\n    ```\n\n```r\ng <- function(x) {\n\tx + 1\n}\n```";
        page.Update(Messages(("user", "Show me the blocks"), ("assistant", blocksReply)), "", true); await page.SettledAsync();
        Check(await PageTrue("document.querySelectorAll('button[data-code=open]').length===3 && document.querySelectorAll('button[data-code=copy]').length===4 && [...document.querySelectorAll('.code-actions span')].map(s=>s.textContent).join()==='R,Code,R,R'"), "a label with options, a block in a numbered step and a tab-indented block are R blocks on the page");
        Check(await PageTrue("document.querySelectorAll('.code-block pre code')[3].textContent==='g <- function(x) {\\n    x + 1\\n}'"), "the page shows a leading tab as four spaces");
        int beforeBlocks = code.Count;
        await Page("document.querySelectorAll('button[data-code=open]')[1].click()"); await Task.Delay(150);
        Check(code.Count == beforeBlocks + 1 && code.Last() == ("open", "inStep <- 2") && positions.Last() == (1, 1), "Open in R on a block inside a numbered step opens that block");
        await Page("document.querySelectorAll('button[data-code=open]')[2].click()"); await Task.Delay(150);
        Check(code.Count == beforeBlocks + 2 && code.Last() == ("open", "g <- function(x) {\n\tx + 1\n}") && positions.Last() == (1, 2), "Open in R on a tab-indented block gives the reply's own text, with the tab");
        await Page("document.querySelectorAll('button[data-code=copy]')[3].click()"); await Task.Delay(150);
        Check(code.Count == beforeBlocks + 3 && code.Last() == ("copy", "g <- function(x) {\n\tx + 1\n}") && await PageTrue("document.querySelectorAll('button[data-code=copy]')[3].textContent==='Copied'"), "Copy on a tab-indented block copies the reply's own text and says so");
        await Page("document.querySelectorAll('button[data-code=copy]')[1].click()"); await Task.Delay(150);
        Check(code.Count == beforeBlocks + 4 && code.Last() == ("copy", "middle = 2"), "Copy works on a block that is not R");
        // A block the program does not offer (here an unfinished one): the click is answered with a notice, nothing is opened or
        // copied, and Copy does not say "Copied".
        page.Update(Messages(("user", "Show me the blocks"), ("assistant", "Unfinished:\n\n```r\nx <- 1")), "", true); await page.SettledAsync();
        int beforeUnmatched = code.Count; notices.Clear();
        await Page("document.querySelector('button[data-code=open]').click()"); await Task.Delay(150);
        Check(code.Count == beforeUnmatched && notices.Count == 1 && notices[0] == CompletedCodeBlocks.Unmatched, "Open in R on a block the program cannot match opens nothing and says so");
        await Page("document.querySelector('button[data-code=copy]').click()"); await Task.Delay(150);
        Check(code.Count == beforeUnmatched && notices.Count == 2 && await PageTrue("document.querySelector('button[data-code=copy]').textContent==='Copy'"), "Copy on a block the program cannot match copies nothing, says so, and does not say Copied");
        // Open in R also sends the code the page shows in the message's R blocks before the clicked one, and the program opens its own
        // block only where its reading has that same code (learning-v1.1.13).  Here the page closes a block at a fence followed by a
        // tab, as CommonMark does, and the program's reader does not: the clicked text is at the clicked place in the program's
        // reading too, but the R code before it differs, so nothing opens and the program says so.  The earlier rule opened a script
        // that held the fence lines.
        page.Update(Messages(("user", "Show me the blocks"), ("assistant", "```r\nx <- 1\n```\t\n\n```r\ny <- 2\n```\n\n```r\ny <- 2\n```")), "", true); await page.SettledAsync();
        Check(await PageTrue("[...document.querySelectorAll('.code-block pre code')].map(c=>c.textContent).join('|')==='x <- 1|y <- 2|y <- 2'"), "the page closes a block at a fence followed by a tab");
        int beforeEarlier = code.Count; notices.Clear();
        await Page("document.querySelectorAll('button[data-code=open]')[1].click()"); await Task.Delay(150);
        Check(code.Count == beforeEarlier && notices.Count == 1 && notices[0] == CompletedCodeBlocks.Unmatched, "Open in R on a block whose earlier R code the program reads differently opens nothing and says so");
        // Two blocks with the same code: each opens by its place, with the code before it.
        page.Update(Messages(("user", "Show me the blocks"), ("assistant", "```r\nz <- 3\n```\n\nAgain:\n\n```r\nz <- 3\n```")), "", true); await page.SettledAsync();
        await Page("document.querySelectorAll('button[data-code=open]')[1].click()"); await Task.Delay(150);
        Check(code.Count == beforeEarlier + 1 && code.Last() == ("open", "z <- 3") && positions.Last() == (1, 1), "Open in R on the second of two blocks with the same code opens the second");
        // Copy goes by the text alone, and copies nothing when blocks that show the same text hold different code of their own (a tab
        // against four spaces).
        page.Update(Messages(("user", "Show me the blocks"), ("assistant", "```r\nf <- function() {\n\tx\n}\n```\n\n```r\nf <- function() {\n    x\n}\n```")), "", true); await page.SettledAsync();
        notices.Clear();
        await Page("document.querySelectorAll('button[data-code=copy]')[1].click()"); await Task.Delay(150);
        Check(code.Count == beforeEarlier + 1 && notices.Count == 1 && notices[0] == CompletedCodeBlocks.Unmatched && await PageTrue("document.querySelectorAll('button[data-code=copy]')[1].textContent==='Copy'"), "Copy on one of two blocks that show the same code but hold different code copies nothing and says so");
        // Worksheet AI and Script AI show a reply's explanation first and then one closed "Suggested R code" section, which
        // holds every R block of the reply with all the R actions. Code in another language stays in the explanation. The
        // report assistant's view is not folded.
        const string firstCode = "```r\nx <- c(2, 4)\n```";
        const string secondCode = "```rscript\nmean(x)\n```";
        const string worksheetReply = "The observed mean is **3**.\n\n" + firstCode
            + "\n\nHere is how to check it.\n\n" + secondCode + "\n\n```python\nprint(3)\n```";
        const string bothBlocks = "x <- c(2, 4)\n\nmean(x)";
        var worksheetMessages = Messages(("user", "Summarise these observations"), ("assistant", worksheetReply));
        // What the reply's one section holds: its summary, whether it is open, each block's caption and buttons, and the
        // buttons for all the code, which come after the blocks.
        const string section = """
            (() => {
              const body = document.querySelector('.message.assistant .body');
              const sections = [...document.querySelectorAll('details.r-code-disclosure')];
              const only = sections[0];
              return JSON.stringify({
                sections: sections.length, open: only?.open ?? null, summary: only?.querySelector('summary').innerText ?? '',
                last: !!only && body.lastElementChild === only,
                all: [...(only?.querySelectorAll(':scope > .r-code-all > button') ?? [])].map(b => b.textContent).join('|'),
                allLast: !!only && only.lastElementChild.classList.contains('r-code-all'),
                blocks: [...(only?.querySelectorAll(':scope > .code-block') ?? [])].map(block =>
                  [...block.querySelectorAll('.code-actions button')].map(b => b.textContent).join('+')).join('|'),
                captions: [...(only?.querySelectorAll(':scope > .code-block') ?? [])].map(block =>
                  block.querySelector('.code-actions span').textContent + '/' + (block.getAttribute('role') ?? '') + '/' + (block.getAttribute('aria-label') ?? '')).join('|'),
                outside: [...body.querySelectorAll('.code-block')].filter(block => !block.closest('details'))
                  .map(block => [...block.querySelectorAll('.code-actions button')].map(b => b.textContent).join('+')).join('|'),
                text: conversation.state().text
              });
            })()
            """;
        async Task<JsonElement> Section() => JsonDocument.Parse((await Page(section)).GetString()!).RootElement.Clone();
        static string Text(JsonElement value, string name) => value.GetProperty(name).GetString()!;
        page.Update(worksheetMessages, "", true, collapseRCode: true); await page.SettledAsync();
        var folded = await Section();
        Check(folded.GetProperty("sections").GetInt32() == 1 && !folded.GetProperty("open").GetBoolean()
            && Text(folded, "summary") == "Suggested R code" && folded.GetProperty("last").GetBoolean(),
            "a worksheet reply has one closed Suggested R code section, after its explanation: " + folded.GetRawText());
        Check(Text(folded, "blocks") == "Copy+Open in R|Copy+Open in R" && Text(folded, "all") == "" && Text(folded, "outside") == "Copy",
            "the section holds both R blocks, each with Copy and Open in R, and the Python block stays in the explanation");
        Check(Text(folded, "captions") == "R block 1/group/R block 1|R block 2/group/R block 2",
            "several R blocks in a section are numbered, in their captions and for assistive technology: " + Text(folded, "captions"));
        Check(!Text(folded, "text").Contains("mean(x)") && !Text(folded, "text").Contains("x <- c(2, 4)")
            && Text(folded, "text").Contains("The observed mean is 3.") && Text(folded, "text").Contains("Here is how to check it.")
            && Text(folded, "text").Contains("print(3)"),
            "the closed section hides the R code and nothing of the explanation");
        await Page("document.querySelector('details.r-code-disclosure > summary').click()");
        var expanded = await Section();
        Check(expanded.GetProperty("open").GetBoolean() && Text(expanded, "summary") == "Suggested R code"
            && Text(expanded, "text").Contains("x <- c(2, 4)") && Text(expanded, "text").Contains("mean(x)"),
            "opening the section shows all of the reply's R code");
        int beforeWorksheetCode = code.Count;
        await Page("document.querySelectorAll('details[open] [data-code=open]')[1].click(); document.querySelectorAll('details[open] [data-code=copy]')[1].click()");
        await Task.Delay(150);
        Check(code.Count == beforeWorksheetCode + 2 && code[^2] == ("open", "mean(x)")
            && code[^1] == ("copy", "mean(x)") && positions[^2] == (1, 1)
            && await PageTrue("document.querySelectorAll('details[open] [data-code=copy]')[1].textContent === 'Copied'"),
            "Open in R and Copy on a block in the section give the program that block of the reply");
        page.Update(worksheetMessages, "", false); await page.SettledAsync();
        Check(await PageTrue("!document.querySelector('.r-code-disclosure') && conversation.state().text.includes('mean(x)') && document.querySelectorAll('[data-code=open]').length === 2"),
            "the same code shows inline, with Open in R on each block, in the report assistant's view");

        // Script AI with the script window's own R session: several blocks.
        page.Update(worksheetMessages, "", false, collapseRCode: true, runInCurrentR: true, allRCodeActions: true); await page.SettledAsync();
        var several = await Section();
        Check(several.GetProperty("sections").GetInt32() == 1 && !several.GetProperty("open").GetBoolean()
            && Text(several, "summary") == "Suggested R code" && several.GetProperty("last").GetBoolean()
            && Text(several, "all") == "Copy all R code|Run all blocks" && several.GetProperty("allLast").GetBoolean()
            && Text(several, "blocks") == "Copy+Run this block|Copy+Run this block" && Text(several, "captions") == "R block 1/group/R block 1|R block 2/group/R block 2"
            && Text(several, "outside") == "Copy" && !Text(several, "text").Contains("mean(x)"),
            "a Script AI reply with several R blocks has one closed section: Copy and Run this block on each numbered block, then Copy all R code and Run all blocks: " + several.GetRawText());
        await Page("document.querySelector('details.r-code-disclosure').open = true");
        int beforeScriptCode = code.Count;
        await Page("document.querySelectorAll('details[open] [data-code=run]')[1].click()"); await Task.Delay(150);
        Check(code.Count == beforeScriptCode + 1 && code[^1] == ("run", "mean(x)") && positions[^1] == (1, 1),
            "Run this block gives the program that one block");
        await Page("document.querySelector('details[open] [data-code=run-all]').click()"); await Task.Delay(150);
        Check(code.Count == beforeScriptCode + 2 && code[^1] == ("runAll", bothBlocks) && positions[^1] == (1, -1),
            "Run all blocks gives the program every R block of the reply, in the reply's order, as one submission");
        await Page("document.querySelector('details[open] [data-code=copy-all]').click()"); await Task.Delay(150);
        Check(code.Count == beforeScriptCode + 3 && code[^1] == ("copyAll", bothBlocks) && positions[^1] == (1, -1)
            && await PageTrue("document.querySelector('details[open] [data-code=copy-all]').textContent === 'Copied'"),
            "Copy all R code gives the program the R blocks joined in order, without the Python block, and says it has copied");
        await Task.Delay(1600);
        Check(await PageTrue("document.querySelector('details[open] [data-code=copy-all]').textContent === 'Copy all R code'"),
            "Copy all R code shows its own name again afterwards");
        // The program compares the code the page shows with its own reading of the saved reply before it copies or runs it all.
        notices.Clear();
        int Context() => (int)typeof(ConversationView).GetField("context", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(page)!;
        Task PostAll(string what, int context) => Page("window.chrome.webview.postMessage({action:'code',what:'" + what + "',codes:['x <- c(2, 4)','mean(x)'],messageIndex:1,request:9001,context:" + context + "})");
        await PostAll("runAll", Context() - 1);
        await Task.Delay(150);
        Check(code.Count == beforeScriptCode + 3 && notices.Count == 0, "a Run all request from another conversation is ignored");
        await PostAll("runAll", Context());
        await Task.Delay(150);
        Check(code.Count == beforeScriptCode + 4 && code[^1] == ("runAll", bothBlocks), "the same request for this conversation is taken");
        await PostAll("openAll", Context());
        await Task.Delay(150);
        Check(code.Count == beforeScriptCode + 4 && notices.Count == 0, "an Open all request is refused where the code runs in the R session");
        beforeScriptCode++;
        await Page("""
            (() => {
              const button = document.querySelector('details[open] [data-code=run-all]');
              document.querySelectorAll('details[open] .code-block pre > code')[1].textContent = 'rm(list = ls())';
              button.click();
            })()
            """);
        await Task.Delay(150);
        Check(code.Count == beforeScriptCode + 3 && notices.Count == 1 && notices[0] == CompletedCodeBlocks.Unmatched,
            "Run all blocks runs nothing, and says so, when the page's code is not the saved reply's");

        // One block with an R session: Copy and Run in this R session, and no actions for all the code.
        page.Update(Messages(("user", "And the mean?"), ("assistant", "Use the mean.\n\n" + secondCode + "\n\nIt is 3.")), "", true,
            collapseRCode: true, runInCurrentR: true, allRCodeActions: true); await page.SettledAsync();
        var single = await Section();
        Check(single.GetProperty("sections").GetInt32() == 1 && !single.GetProperty("open").GetBoolean() && single.GetProperty("last").GetBoolean()
            && Text(single, "all") == "" && Text(single, "blocks") == "Copy+Run in this R session" && Text(single, "captions") == "R//"
            && Text(single, "text").Contains("It is 3."),
            "a Script AI reply with one R block offers Copy and Run in this R session in its section: " + single.GetRawText());
        // A script window that has no R session of its own (another language): Open in R on each block, then Copy all R code
        // and Open all in R.
        page.Update(worksheetMessages, "", true, collapseRCode: true, allRCodeActions: true); await page.SettledAsync();
        var withoutSession = await Section();
        Check(Text(withoutSession, "all") == "Copy all R code|Open all in R" && withoutSession.GetProperty("allLast").GetBoolean()
            && Text(withoutSession, "blocks") == "Copy+Open in R|Copy+Open in R",
            "without an R session the section offers Open in R on each block, then Copy all R code and Open all in R: " + withoutSession.GetRawText());
        int beforeRefused = code.Count; notices.Clear();
        await PostAll("runAll", Context());
        await Task.Delay(150);
        Check(code.Count == beforeRefused, "a Run all request is refused where the code does not run in an R session");
        await PostAll("copyAll", Context());
        await Task.Delay(150);
        Check(code.Count == beforeRefused + 1 && code[^1] == ("copyAll", bothBlocks), "the same request to copy is taken");
        await Page("document.querySelector('details.r-code-disclosure').open = true; document.querySelector('details[open] [data-code=open-all]').click()");
        await Task.Delay(150);
        Check(code.Count == beforeRefused + 2 && code[^1] == ("openAll", bothBlocks) && positions[^1] == (1, -1),
            "Open all in R gives the program every R block of the reply, in order, to open as one script");
        // A conversation that does not offer the actions on all the code (the worksheet assistant's) takes none of them.
        page.Update(worksheetMessages, "", true, collapseRCode: true); await page.SettledAsync();
        int beforeNotOffered = code.Count; notices.Clear();
        await PostAll("copyAll", Context());
        await PostAll("openAll", Context());
        await Task.Delay(150);
        Check(code.Count == beforeNotOffered && notices.Count == 0, "a request for all the code is not taken from a conversation that does not offer it");

        // A reply that was stopped before it was complete: Copy stays on its completed code; nothing of it can be run.
        var stoppedMessages = new JsonArray(
            new JsonObject { ["role"] = "user", ["text"] = "Summarise these observations" },
            new JsonObject { ["role"] = "assistant", ["text"] = worksheetReply + "\n[Reply stopped before completion.]", ["incomplete"] = true });
        page.Update(stoppedMessages, "", true, collapseRCode: true, runInCurrentR: true, allRCodeActions: true); await page.SettledAsync();
        Check(await PageTrue("""
            (() => {
              const buttons = [...document.querySelectorAll('details.r-code-disclosure [data-code]')];
              return buttons.length === 6
                && buttons.filter(b => b.dataset.code === 'run' || b.dataset.code === 'run-all').every(b => b.disabled)
                && buttons.filter(b => b.dataset.code === 'copy' || b.dataset.code === 'copy-all').every(b => !b.disabled);
            })()
            """), "a stopped reply keeps Copy and Copy all R code enabled and its three Run buttons disabled");
        int beforeStopped = code.Count; notices.Clear();
        await Page("document.querySelector('details.r-code-disclosure').open = true; document.querySelectorAll('details[open] .code-block [data-code=copy]')[0].click()");
        await Task.Delay(150);
        Check(code.Count == beforeStopped + 1 && code[^1] == ("copy", "x <- c(2, 4)"), "Copy on completed code of a stopped reply copies it");
        await Page("document.querySelectorAll('details[open] [data-code=run], details[open] [data-code=run-all]').forEach(b => { b.disabled = false; b.click(); })");
        await Task.Delay(150);
        Check(code.Count == beforeStopped + 1, "the program runs nothing of a stopped reply, whatever the page asks");
        page.Update(new JsonArray(stoppedMessages[0]!.DeepClone(), new JsonObject { ["role"] = "assistant", ["text"] = worksheetReply }), "", true,
            collapseRCode: true, runInCurrentR: true, allRCodeActions: true); await page.SettledAsync();
        Check(await PageTrue("[...document.querySelectorAll('details.r-code-disclosure [data-code]')].every(b => !b.disabled)"),
            "the same reply, complete, has every action enabled");
        // A reply the page and the program read differently (a fence followed by a tab): nothing is copied, and the program says so.
        page.Update(Messages(("user", "Show me the blocks"), ("assistant", "```r\nx <- 1\n```\t\n\n```r\ny <- 2\n```\n\n```r\ny <- 2\n```")), "", true,
            collapseRCode: true, allRCodeActions: true); await page.SettledAsync();
        int beforeUnmatchedAll = code.Count; notices.Clear();
        await Page("document.querySelector('[data-code=copy-all]').click()"); await Task.Delay(150);
        Check(code.Count == beforeUnmatchedAll && notices.Count == 1 && notices[0] == CompletedCodeBlocks.Unmatched
            && await PageTrue("document.querySelector('[data-code=copy-all]').textContent === 'Copy all R code'"),
            "Copy all R code on a reply the program reads differently copies nothing, says so, and does not say Copied");

        const string firstPart = "Here is the method.\n\n" + firstCode;
        page.Update(question, firstPart, true, collapseRCode: true); await page.SettledAsync();
        await Page("document.querySelector('details.r-code-disclosure > summary').click()");
        Check(await PageTrue("document.querySelector('details[open] [data-code=open]').disabled"),
            "an expanded streaming R block can be read while its action is disabled");
        string nextPart = firstPart + "\n\nThe calculation is short.\n\n" + secondCode;
        page.Update(question, nextPart, false, collapseRCode: true); await page.SettledAsync();
        var streaming = await Section();
        Check(streaming.GetProperty("sections").GetInt32() == 1 && streaming.GetProperty("open").GetBoolean() && streaming.GetProperty("last").GetBoolean()
            && Text(streaming, "blocks") == "Copy+Open in R|Copy+Open in R" && Text(streaming, "text").Contains("The calculation is short."),
            "streaming more code adds it to the one section and keeps it open for the reader: " + streaming.GetRawText());
        page.Update(Messages(("user", "Please explain the streamed reply."), ("assistant", nextPart + "\n\nThe mean is 3.")),
            "", false, collapseRCode: true); await page.SettledAsync();
        var completed = await Section();
        Check(completed.GetProperty("sections").GetInt32() == 1 && completed.GetProperty("open").GetBoolean() && completed.GetProperty("last").GetBoolean()
            && await PageTrue("[...document.querySelectorAll('details[open] [data-code]')].every(b => !b.disabled)")
            && Text(completed, "text").Contains("The mean is 3."),
            "a completed reply keeps the section open as the reader left it, after the whole explanation, and enables its actions");

        const string welcome = "Do you want me to help you analyse your data?";
        page.Update(new JsonArray(), "", true, collapseRCode: true, welcome: welcome); await page.SettledAsync();
        Check((await page.TextAsync()).Contains(welcome, StringComparison.Ordinal) &&
            (await page.StateAsync()).GetProperty("count").GetInt32() == 0,
            "a new worksheet conversation shows a local welcome without adding a message");
        page.Update(worksheetMessages, "", false, collapseRCode: true, welcome: welcome); await page.SettledAsync();
        Check(!(await page.TextAsync()).Contains(welcome, StringComparison.Ordinal) &&
            (await page.StateAsync()).GetProperty("count").GetInt32() == 2,
            "the first worksheet reply replaces the welcome and preserves conversation indices");
        page.Update(new JsonArray(), "", true, collapseRCode: true, welcome: welcome); await page.SettledAsync();
        Check((await page.TextAsync()).Contains(welcome, StringComparison.Ordinal), "New conversation restores the worksheet welcome");

        // a new conversation clears the page
        page.Update(new JsonArray(), "", true); await page.SettledAsync();
        Check((await page.TextAsync()).Trim().Length == 0 && (await page.StateAsync()).GetProperty("count").GetInt32() == 0, "a new conversation clears the page");
        form.Controls.Remove(page);
    }
}

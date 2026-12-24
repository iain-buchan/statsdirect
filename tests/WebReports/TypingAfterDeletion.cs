using System.Text.Json;

internal static partial class Program
{
    /// <summary>
    /// What is typed where a whole result was lands in the report, in the order typed and with its spaces, however the result was taken out, and after Undo. Until
    /// 5.4.20 it could come out backwards or without its spaces: each letter was put into a result by itself, which left the caret outside every result. The keys are
    /// real key events, sent as fast as the page takes them and then one by one.
    /// </summary>
    private static async Task CheckTypingAfterDeletion()
    {
        const string words = "one two three";
        const string chart = "<svg xmlns='http://www.w3.org/2000/svg' width='120' height='60' viewBox='0 0 120 60'><rect width='120' height='60' fill='#ddd'/></svg>";
        const string table = "<table><tbody><tr><td>Mean</td><td>12.5</td></tr></tbody></table>";
        string[] results = { "<h1>First result</h1><p>First finding</p>", "<h1>Second result</h1><p>Second finding</p>", "<h1>Third result</h1><p>Third finding</p>" };
        List<string> wrong = new();
        view.Browser.ZoomFactor = 1;

        async Task Load(params string[] bodies)
        {
            await view.CallAsync("load", new { entries = bodies.Select((html, i) => new { html, title = "Result " + (i + 1), operation = "Description", helpContextId = 42 }).ToArray() });
            await Js("StatsDirectReportEditor.setEditing(true);window.scrollTo(0,0);document.getElementById('results').focus()");
        }
        Task Send(string type, string key, string code, int number, string text, int modifiers) => view.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",
            text == null || type == "keyUp" ? JsonSerializer.Serialize(new { type = type == "keyDown" ? "rawKeyDown" : type, key, code, windowsVirtualKeyCode = number, modifiers })
                                            : JsonSerializer.Serialize(new { type, key, code, windowsVirtualKeyCode = number, text, unmodifiedText = text, modifiers }));
        async Task Press(string keys, bool quick)
        {
            List<Task> sent = new();
            foreach (char k in keys)
            {
                var (key, code, number, text, modifiers) = k switch
                {
                    '\r' => ("Enter", "Enter", 13, "\r", 0),
                    '\u007f' => ("Delete", "Delete", 46, null, 0),
                    '\b' => ("Backspace", "Backspace", 8, null, 0),
                    '\u001a' => ("z", "KeyZ", 90, null, 2),
                    ' ' => (" ", "Space", 32, " ", 0),
                    _ => (k.ToString(), "Key" + char.ToUpperInvariant(k), char.ToUpperInvariant(k), k.ToString(), 0)
                };
                foreach (string type in new[] { "keyDown", "keyUp" }) sent.Add(Send(type, key, code, number, text, modifiers));
                if (!quick) { await Task.WhenAll(sent); sent.Clear(); await Task.Delay(15); }
            }
            await Task.WhenAll(sent);
        }
        // Every result with its paragraphs. Whatever lies outside a result is named.
        const string shown = "[...document.getElementById('results').childNodes].map(n=>n.nodeType!==1||!n.matches('.report-entry')?(n.textContent.trim()?'OUTSIDE '+n.textContent:null)" +
            ":[...n.childNodes].filter(c=>c.nodeType===1||c.textContent.trim()).map(c=>c.nodeType===3?'LOOSE '+c.textContent:c.querySelector('svg')||c.matches('svg')?'chart':c.textContent).join(' | '))" +
            ".filter(t=>t!==null).join(' / ').replaceAll('\\u00a0',' ')";
        async Task Expect(string what, string expected, string typed = words)
        {
            string seen = "", held = "";
            for (int attempt = 0; attempt < 12; attempt++)
            {
                seen = (await Js(shown)).GetString();
                held = string.Join(" / ", (await view.CallAsync("snapshot")).GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("html").GetString().Replace("&nbsp;", " ").Replace("\u00a0", " ")));
                if (seen == expected && held.Contains(typed)) { checks++; Console.WriteLine("PASS " + what); return; }
                await Task.Delay(25);
            }
            wrong.Add(what); Console.WriteLine($"OBSERVED {what}: {seen}   expected: {expected}{(held.Contains(typed) ? "" : "   (not in what is saved)")}");
        }

        foreach (bool quick in new[] { true, false })
        {
            string pace = quick ? ", typed fast" : ", typed slowly";
            foreach (var (name, first) in new[] { ("Return", "\r"), ("Delete", "\u007f"), ("a letter", ""), ("a space", " ") })
            {
                // What is typed over a selected result by itself is the browser's: it takes the place of the text of that result.
                bool over = name is "a letter" or "a space";
                // Delete leaves the caret at the start of the next result, and after the last one at the end of the result before it.
                string text = over ? first + words : words, joined = name == "Delete" ? words : words + " | ";
                await Load(results[0], results[1]); await ClickReport(".report-entry:nth-child(1) h1"); await Press(first + words, quick);
                await Expect(name + " over the first of two results" + pace, over ? text + " / Second result | Second finding" : joined + "Second result | Second finding");
                await Load(results); await ClickReport(".report-entry:nth-child(2) h1"); await Press(first + words, quick);
                await Expect(name + " over the middle one of three results" + pace, over ? "First result | First finding / " + text + " / Third result | Third finding"
                    : name == "Delete" ? "First result | First finding / " + words + "Third result | Third finding" : "First result | First finding | " + words + " / Third result | Third finding");
                await Load(results[0], results[1]); await ClickReport(".report-entry:nth-child(2) h1"); await Press(first + words, quick);
                await Expect(name + " over the last of two results" + pace, over ? "First result | First finding / " + text : "First result | First finding" + (name == "Delete" ? "" : " | ") + words);
                await Load(results[0]); await ClickReport(".report-entry:nth-child(1) h1"); await Press(first + words, quick);
                await Expect(name + " over the only result" + pace, text);
                await Load(results); await Js("StatsDirectReportEditor.command('selectAll')"); await Press(first + words, quick);
                await Expect(name + " over every result" + pace, text);
            }
            await Load(results[0], results[1]); await ClickReport(".report-entry:nth-child(1) h1"); await Press("\u007f\u001a" + words, quick);
            await Expect("Delete, Undo and typing at once" + pace, "First result | First finding / " + words + "Second result | Second finding");
            foreach (var (name, first) in new[] { ("Return", "\r"), ("Delete", "\u007f") })
            foreach (var (ending, body, kept) in new[] { ("a table", "<h1>Kept result</h1>" + table, "Kept result | Mean12.5"), ("a chart", "<h1>Kept result</h1>" + chart, "Kept result | chart"), ("a chart alone", chart, "chart") })
            {
                await Load(body, results[0]); await ClickReport(".report-entry:nth-child(2) h1"); await Press(first + words, quick);
                await Expect($"{name} over a result after {ending}{pace}", kept + (name == "Delete" && ending == "a table" ? " | LOOSE " : " | ") + words);
                await Load(results[0], body); await ClickReport(".report-entry:nth-child(1) h1"); await Press(first + words, quick);
                await Expect($"{name} over a result before {ending}{pace}", words + (name == "Delete" && kept.StartsWith("Kept") ? "" : " | ") + kept);
            }
        }
        // An empty report takes what is typed as a section of text, whether it is new or was emptied
        foreach (var (what, keys, expected, clicked) in new[] { ("typing in a new, empty report", words, words, true), ("typing in an empty report that was not clicked", words, words, false),
            ("typing, taking it all away and typing again", "ab\b\b\b" + words, words, true), ("two new lines first", "\r\r" + words, " |  | " + words, true) })
        {
            await Load(); if (!clicked) await Js("document.activeElement.blur()");
            await Press(keys, true); await Expect(what, expected);
        }
        await Load(results); await ClickReport(".report-entry:nth-child(2) h1"); await Press("\r", false);
        await Expect("Return over a result leaves an empty line in its place", "First result | First finding |  / Third result | Third finding", "");
        await Press("\u001a", false);
        await Expect("one Undo brings that result back", "First result | First finding / Second result | Second finding / Third result | Third finding", "Second finding");
        await Press("\u007f", false); await ClickReport(".report-entry:nth-child(1) p"); await Press(words, true);
        Check(await True("document.querySelector('.report-entry p').textContent.replaceAll('\\u00a0',' ').includes('one two three')"), "after a deletion, a click elsewhere is where typing goes");
        // A click in the room below a report that ends with a chart: the words go below the chart
        await Load(results[0], "<h1>Kept result</h1>" + chart); await Js("StatsDirectReportEditor.reveal(document.querySelectorAll('.report-entry')[1].dataset.resultId)");
        JsonElement below = await Js("(()=>{const r=document.querySelectorAll('.report-entry')[1].getBoundingClientRect(),y=r.bottom+30;return {x:r.left+60,y,inside:document.elementFromPoint(r.left+60,y)?.id==='results'}})()");
        if (below.GetProperty("inside").GetBoolean())
        {
            foreach (string type in new[] { "mousePressed", "mouseReleased" })
                await view.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", JsonSerializer.Serialize(new { type, x = below.GetProperty("x").GetDouble(), y = below.GetProperty("y").GetDouble(), button = "left", buttons = type == "mousePressed" ? 1 : 0, clickCount = 1 }));
            await Press(words, true); await Expect("a click below a chart that ends the report, then typing", "First result | First finding / Kept result | chart | " + words);
        }
        else Console.WriteLine("NOTE there is no room below the last result here");
        Check(wrong.Count == 0, $"typing where whole results were keeps the order, the spaces and the place ({wrong.Count} wrong)");
    }
}

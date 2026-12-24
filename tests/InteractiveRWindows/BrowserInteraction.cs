using StatsDirect.UI;
using System.Diagnostics;
using System.Text.Json;

internal static partial class Program
{
    /// <summary>
    /// A page that does not have the keyboard must not take it when R becomes ready: the user may be typing in AI
    /// Assist's question box beside the script while the page loads or a command ends. With the keyboard in the page,
    /// the same event returns it to the Console's input.
    /// </summary>
    static async Task CheckKeyboardStaysWhereItIs(ConsoleHost host)
    {
        await host.TwoFrames();
        await host.JS("""
            (()=>{
              const input=document.getElementById('console-input');
              const state=window.__keyboardCheck={calls:0,original:input.focus};
              input.focus=function(...a){state.calls++;return state.original.apply(this,a)};
              document.hasFocus=()=>false;
            })()
            """);
        try
        {
            await host.Run("cat('KEYBOARD_ELSEWHERE\\n')", "KEYBOARD_ELSEWHERE");
            await host.TwoFrames();
            string elsewhere = await host.JS("window.__keyboardCheck.calls");
            await host.JS("(()=>{document.hasFocus=()=>true;document.activeElement?.blur?.();window.__keyboardCheck.calls=0})()");
            await host.Run("cat('KEYBOARD_HERE\\n')", "KEYBOARD_HERE");
            await host.TwoFrames();
            string here = await host.JS("window.__keyboardCheck.calls");
            // Each submission of this harness selects the Console itself, as a click on its tab does: that is one call both times.
            Check(elsewhere == "1" && here == "2",
                $"the page leaves the keyboard where it is when R becomes ready, and takes it only when the page already has it (elsewhere {elsewhere}, here {here})");
        }
        finally
        {
            await host.JS("(()=>{const s=window.__keyboardCheck;if(!s)return;delete document.hasFocus;document.getElementById('console-input').focus=s.original;delete window.__keyboardCheck})()");
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetFocus();

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    /// <summary>A click on the window's own tab, or on it from another document, gives the Windows keyboard to the page: to the Console's input or the Script.</summary>
    static async Task CheckTabGivesKeyboardToThePage(frmMain main, ConsoleHost host)
    {
        var tabs = (TabControl)Get(main, "tabWindows")!;
        async Task ClickTab(Form child)
        {
            // The whole suite has many windows open by now: the row is scrolled to the tab first, as its arrows do.
            int index = tabs.TabPages.IndexOf((TabPage)Get(child.Tag!, "TabPage")!);
            SendMessage(tabs.Handle, 0x0114, (IntPtr)(4 | index << 16), IntPtr.Zero);
            var box = tabs.GetTabRect(index);
            if (!tabs.ClientRectangle.Contains(box.Left + box.Width / 2, box.Top + box.Height / 2)) throw new InvalidOperationException($"The tab is not in view: {box} in {tabs.ClientSize}");
            var at = (IntPtr)((box.Top + box.Height / 2) << 16 | (box.Left + box.Width / 2));
            PostMessage(tabs.Handle, 0x0201, 1, at); PostMessage(tabs.Handle, 0x0202, 0, at);
            await Task.Delay(500);
        }
        var other = (Form)Call(main, "CreateReport")!;
        try
        {
            foreach (var (mode, field) in new[] { ("console", "console-input"), ("script", "script-source") })
            {
                await ClickTab(host.Document);
                await (Task)Call(host.View, "SetModeAsync", mode)!;
                await host.TwoFrames();
                await ClickTab(host.Document);
                string own = await host.JS("document.hasFocus()+' '+(document.activeElement?.id||'')");
                bool ownKept = host.Browser.ContainsFocus && !tabs.Focused;
                await ClickTab(other); await ClickTab(host.Document);
                string back = await host.JS("document.hasFocus()+' '+(document.activeElement?.id||'')");
                bool backKept = host.Browser.ContainsFocus && !tabs.Focused && main.ActiveMdiChild == host.Document;
                Check(ownKept && backKept && own == back && own == $"\"true {field}\"",
                    $"a click on the R window's own tab, or on it from a report, gives its {mode} the keyboard (own tab {ownKept} {own}, back {backKept} {back}, wanted {field})"
                    + ((bool)Get(main, "waitingForModalMessage")! ? "; the program is asking: " + ((Control)Get(main, "lblModalMessageText")!).Text : ""));
            }
            await (Task)Call(host.View, "SetModeAsync", "console")!;
        }
        finally { other.Close(); host.Document.Activate(); await host.TwoFrames(); }
    }

    /// <summary>
    /// The same question for the Windows keyboard itself. A box of the main window beside the documents, as AI Assist's
    /// question box is, holds the keyboard while the page is told to show the Script, to show the Console and to load
    /// a script, and while R ends a command: the things that happen when a script page that was opened a moment ago
    /// finishes loading. The page may move its own caret. The keyboard has to stay in the box.
    /// </summary>
    static async Task CheckKeyboardStaysInABoxBesideThePage(frmMain main, ConsoleHost host)
    {
        using var box = new TextBox { Dock = DockStyle.Bottom, Name = "keyboardCheck" };
        main.Controls.Add(box);
        try
        {
            main.Activate();
            box.Select();
            await host.TwoFrames();
            bool held = box.Focused && GetFocus() == box.Handle;
            var kept = new List<string>();
            async Task Step(string name, Func<Task> act)
            {
                await act();
                await host.TwoFrames();
                Application.DoEvents();
                kept.Add(name + (GetFocus() == box.Handle ? " kept" : " LOST"));
            }
            await Step("Script shown", () => (Task)Call(host.View, "SetModeAsync", "script")!);
            await Step("Console shown", () => (Task)Call(host.View, "SetModeAsync", "console")!);
            await Step("command ended", async () => await host.Run("cat('KEYBOARD_BOX\\n')", "KEYBOARD_BOX"));
            await Step("page asked to take its caret", () => { Call(host.View, "FocusInput"); return Task.CompletedTask; });
            string page = await host.JS("document.activeElement?.id||''");
            Check(held && kept.All(step => step.EndsWith(" kept", StringComparison.Ordinal)),
                $"a box beside the documents keeps the Windows keyboard while the R page changes its own caret (held at start {held}; {string.Join(", ", kept)}; the page's own caret is in {page})");
        }
        finally
        {
            main.Controls.Remove(box);
            host.Document.Activate();
        }
    }

    static async Task CheckDomAndWheel(ConsoleHost host)
    {
        const string focusedNotice = "A host update arrived while a chart action had keyboard focus.";
        const string pointerNotice = "A host update arrived during a chart pointer press.";
        // The preceding command can complete before its last transcript paint.
        await host.TwoFrames();
        try
        {
            await host.JS("""
                (()=>{
                  const figure=document.querySelector('.plot');
                  const buttons=[...figure.querySelectorAll('.plot-actions button')];
                  const open=buttons.find(b=>b.textContent.startsWith('Open')),copy=buttons.find(b=>b.textContent==='Copy chart');
                  if(!open||!copy)throw new Error('Original plot actions were not found');
                  const bridge=window.chrome.webview,original=bridge.postMessage;
                  const state=window.__plotInteraction={open,copy,original,actions:[],plotId:figure.dataset.plotId,revision:Number(figure.dataset.revision)};
                  bridge.postMessage=message=>{
                    if(['openPlot','copyPlot'].includes(message.action))state.actions.push(message);
                    else original.call(bridge,message);
                  };
                  open.focus();window.getSelection().removeAllRanges();document.dispatchEvent(new Event('selectionchange'));
                })()
                """);
            await host.TwoFrames();
            const string focusedActionsRemain = "(()=>{const r=window.__plotInteraction;return r.open.isConnected&&r.copy.isConnected&&document.activeElement===r.open})()";
            Check(await host.JS(focusedActionsRemain) == "true",
                "focusing a chart action retains the original Open and Copy DOM controls");
            Call(host.Session, "PublishNotice", focusedNotice);
            await WaitForNotice(focusedNotice, rendered: true);
            Check(await host.JS(focusedActionsRemain) == "true",
                "rendering new console output keeps the original chart actions and keyboard focus");
            await host.JS("""
                (()=>{
                  const r=window.__plotInteraction;r.open.click();
                  r.copy.dispatchEvent(new PointerEvent('pointerdown',{bubbles:true,pointerId:17,pointerType:'mouse',isPrimary:true,button:0,buttons:1}));
                  r.copy.dispatchEvent(new MouseEvent('mousedown',{bubbles:true,button:0,buttons:1}));
                  r.copy.focus();window.getSelection().removeAllRanges();document.dispatchEvent(new Event('selectionchange'));
                })()
                """);
            Call(host.Session, "PublishState");
            Call(host.Session, "PublishNotice", pointerNotice);
            await WaitForNotice(pointerNotice, rendered: false);
            await host.TwoFrames();
            Check(await host.JS($$"""
                window.__plotInteraction.copy.isConnected && !({{RenderedNotice(pointerNotice)}})
                """) == "true", "host output waits for the chart pointer release before repainting");
            await host.JS("""
                (()=>{
                  const r=window.__plotInteraction;
                  r.copy.dispatchEvent(new PointerEvent('pointerup',{bubbles:true,pointerId:17,pointerType:'mouse',isPrimary:true,button:0,buttons:0}));
                  r.copy.dispatchEvent(new MouseEvent('mouseup',{bubbles:true,button:0,buttons:0}));r.copy.click();
                })()
                """);
            await WaitForNotice(pointerNotice, rendered: true);
            var interaction = JsonSerializer.Deserialize<JsonElement>(await host.JS("""
                (()=>{const {actions,plotId,revision}=window.__plotInteraction;return {actions,plotId,revision}})()
                """));
            var actions = interaction.GetProperty("actions");
            Check(actions.GetArrayLength() == 2 && Text(actions[0], "action") == "openPlot" && Text(actions[1], "action") == "copyPlot"
                && actions.EnumerateArray().All(e => Text(e, "plotId") == Text(interaction, "plotId") && Number(e, "revision") == Number(interaction, "revision")),
                "the retained chart controls dispatch their exact original plot revision after pointer release");
        }
        finally
        {
            await host.JS("(()=>{const r=window.__plotInteraction;if(r?.original)window.chrome.webview.postMessage=r.original;delete window.__plotInteraction})()");
        }

        await host.Run("writeLines(sprintf('wheel line %03d',1:150))", "wheel line 150");
        var wheel = JsonSerializer.Deserialize<JsonElement>(await host.JS("""
            (()=>{
              const input=document.getElementById('console-input'),pane=document.getElementById('transcript'),row=input.parentElement,label=document.getElementById('prompt'),api=window.StatsDirectRConsole;
              api.setMode('console');
              const original={value:input.value,start:input.selectionStart,end:input.selectionEnd,top:input.scrollTop,focus:document.activeElement};
              const script=api.snapshot().script,history=JSON.stringify(api.snapshot().history);
              const close=(a,b)=>Math.abs(a-b)<1;
              const send=(target,fields)=>{pane.scrollTop=200;const before=pane.scrollTop,event=new WheelEvent('wheel',{bubbles:true,cancelable:true,...fields});target.dispatchEvent(event);return {prevented:event.defaultPrevented,delta:pane.scrollTop-before}};
              try{
                input.value='Unsent wheel draft';input.dispatchEvent(new Event('input',{bubbles:true}));input.focus();input.setSelectionRange(2,7);
                const lineHeight=parseFloat(getComputedStyle(input).lineHeight),pageHeight=pane.clientHeight;
                if(pane.scrollHeight-pane.clientHeight<pageHeight+400)throw new Error('Transcript is too short for wheel regression');
                const pixel=send(row,{deltaY:40,deltaMode:0}),line=send(label,{deltaY:3,deltaMode:1}),page=send(row,{deltaY:1,deltaMode:2}),up=send(label,{deltaY:-30});
                const shortInput=send(input,{deltaY:40}),ignored=[send(row,{deltaY:40,ctrlKey:true}),send(label,{deltaY:40,metaKey:true}),send(row,{deltaY:40,shiftKey:true}),send(row,{deltaX:60,deltaY:0}),send(label,{deltaX:80,deltaY:15})];
                const shortPreserved=input.value==='Unsent wheel draft'&&input.selectionStart===2&&input.selectionEnd===7&&document.activeElement===input;
                const long=Array.from({length:60},(_,i)=>'Long line '+i).join('\n');input.value=long;input.dispatchEvent(new Event('input',{bubbles:true}));input.setSelectionRange(3,8);
                const limit=input.scrollHeight-input.clientHeight;if(limit<100)throw new Error('Input did not become scrollable');
                input.scrollTop=limit/2;const nativeDown=send(input,{deltaY:40}),nativeUp=send(input,{deltaY:-40});
                input.scrollTop=0;const top=send(input,{deltaY:-40});input.scrollTop=limit;const bottom=send(input,{deltaY:40});
                return {
                  forwarded:pixel.prevented&&up.prevented&&shortInput.prevented&&close(up.delta,-30),
                  normalized:close(pixel.delta,40)&&line.prevented&&close(line.delta,3*lineHeight)&&page.prevented&&close(page.delta,pageHeight),
                  modifiers:ignored.every(e=>!e.prevented&&e.delta===0),
                  native:!nativeDown.prevented&&nativeDown.delta===0&&!nativeUp.prevented&&nativeUp.delta===0,
                  boundary:top.prevented&&close(top.delta,-40)&&bottom.prevented&&close(bottom.delta,40),
                  preserved:shortPreserved&&input.value===long&&input.selectionStart===3&&input.selectionEnd===8&&document.activeElement===input&&api.snapshot().script===script&&JSON.stringify(api.snapshot().history)===history
                };
              }finally{input.value=original.value;input.dispatchEvent(new Event('input',{bubbles:true}));input.setSelectionRange(original.start,original.end);input.scrollTop=original.top;if(original.focus?.isConnected)original.focus.focus({preventScroll:true})}
            })()
            """));
        Check(wheel.GetProperty("forwarded").GetBoolean(), "wheel over the prompt row, label and short input scrolls console history");
        Check(wheel.GetProperty("normalized").GetBoolean(), "prompt wheel normalizes pixel, line and page scrolling");
        Check(wheel.GetProperty("modifiers").GetBoolean(), "Ctrl, Meta, Shift and horizontal wheel gestures remain unprevented");
        Check(wheel.GetProperty("native").GetBoolean() && wheel.GetProperty("boundary").GetBoolean(), "multiline input keeps native scrolling until its directional boundary, then scrolls history");
        Check(wheel.GetProperty("preserved").GetBoolean(), "prompt scrolling preserves draft text, caret, focus, script and command history");
        await CheckBrowserEditing(host);

        static string RenderedNotice(string notice) =>
            $"[...document.querySelectorAll('#transcript .notice')].some(row=>row.textContent==={JsonSerializer.Serialize(notice)})";

        async Task WaitForNotice(string notice, bool rendered)
        {
            string predicate = rendered ? RenderedNotice(notice)
                : $"window.StatsDirectRConsole.snapshot().transcript.some(entry=>entry.kind==='notice'&&entry.text==={JsonSerializer.Serialize(notice)})";
            var watch = Stopwatch.StartNew();
            while (await host.JS(predicate) != "true")
            {
                if (watch.ElapsedMilliseconds > 15000)
                    throw new TimeoutException("The console notice did not reach the " + (rendered ? "transcript paint" : "model") + ": " + notice);
                await Task.Delay(30);
            }
        }
    }

    static async Task CheckBrowserEditing(ConsoleHost host)
    {
        await host.JS("""
            (()=>{
              window.StatsDirectRConsole.setMode('script');
              window.StatsDirectRHost.setScript('alpha beta alpha');
              const s=document.getElementById('script-source');s.focus();s.setSelectionRange(6,10);s.dispatchEvent(new Event('select',{bubbles:true}));
              window.StatsDirectRHost.refresh();
            })()
            """);
        // A native menu owns focus while dispatching its edit command. The web
        // editor must still remember the textarea, selection and undo target.
        host.Document.MdiParent!.MainMenuStrip!.Focus();
        Check(await host.JS("window.StatsDirectRHost.edit('paste','replacement')") == "true"
            && await host.JS("document.getElementById('script-source').value==='alpha replacement alpha'") == "true",
            "a native-menu paste targets the retained Script selection after the menu takes focus");
        Check(await host.JS("window.StatsDirectRHost.edit('undo')") == "true"
            && await host.JS("document.getElementById('script-source').value==='alpha beta alpha'") == "true",
            "Script paste remains one browser undo step");
        Check(await host.JS("window.StatsDirectRHost.edit('redo')") == "true"
            && await host.JS("document.getElementById('script-source').value==='alpha replacement alpha'") == "true",
            "Script paste supports redo through the same retained editor target");
        await host.JS("window.StatsDirectRHost.setScript('alpha beta alpha');document.getElementById('script-source').focus()");
        var replaced = JsonSerializer.Deserialize<int>(await host.JS("window.StatsDirectRHost.replaceAll('alpha','gamma',false)"));
        Check(replaced == 2 && await host.JS("document.getElementById('script-source').value==='gamma beta gamma'") == "true", "Replace All changes each matching Script occurrence");
        Check(await host.JS("window.StatsDirectRHost.edit('undo')") == "true"
            && await host.JS("document.getElementById('script-source').value==='alpha beta alpha'") == "true",
            "Replace All is a single undoable browser edit");
        Check(await host.JS("window.StatsDirectRHost.findNext('beta',false)") == "true"
            && await host.JS("window.StatsDirectRHost.selectedText()==='beta'") == "true",
            "Find selects the intended Script text");
        host.Document.MdiParent!.MainMenuStrip!.Focus();
        Check(JsonSerializer.Deserialize<string>(await host.JS("window.StatsDirectRHost.edit('copy')")) == "beta",
            "Copy reads the retained selection after native menu focus without changing the system clipboard");
        Check(await host.JS("window.StatsDirectRHost.edit('cut')") == "true"
            && await host.JS("document.getElementById('script-source').value==='alpha  alpha'") == "true",
            "Cut edits the retained Script selection");
        Check(await host.JS("window.StatsDirectRHost.edit('undo')") == "true"
            && await host.JS("document.getElementById('script-source').value==='alpha beta alpha'") == "true",
            "Script Cut remains undoable after native menu focus");
    }
}

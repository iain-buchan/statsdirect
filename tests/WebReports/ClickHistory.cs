using StatsDirect.UI.WebReports;
using System.Text.Json;

internal static partial class Program
{
    // Exercise the selection saved for Chromium when there is no editable text in a report.
    // A real mouse click sets the selection. No script sets, clears or restores any range here.
    private static async Task CheckClickHistory()
    {
        await view.Ready.WaitAsync(TimeSpan.FromSeconds(45));
        var originalZoom = view.Browser.ZoomFactor;
        var window=view.FindForm();
        var originalSize=window.ClientSize;
        var failures = new List<string>();
        const string chart = "<svg xmlns='http://www.w3.org/2000/svg' width='120' height='50' viewBox='0 0 120 50'><rect width='120' height='50' fill='navy'/></svg>";
        const string note = "<p>Needle</p>";
        const string two = "A:*|B:*";
        var root = view;
        bool emulated=false;
        async Task<JsonElement> Eval(string code) =>
            JsonDocument.Parse(await root.Browser.CoreWebView2.ExecuteScriptAsync(code)).RootElement.Clone();
        async Task Input(string name, object args) =>
            await root.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input." + name, JsonSerializer.Serialize(args));
        async Task Key(string key, string code, int windowsVirtualKeyCode, string text=null, int modifiers=0)
        {
            await Input("dispatchKeyEvent", text == null
                ? new { type="rawKeyDown", key, code, windowsVirtualKeyCode, modifiers }
                : new { type="keyDown", key, code, windowsVirtualKeyCode, modifiers, text, unmodifiedText=text });
            await Input("dispatchKeyEvent", new { type="keyUp", key, code, windowsVirtualKeyCode, modifiers });
        }
        Task X() => Key("x","KeyX",88,"x");
        Task Delete() => Key("Delete","Delete",46);
        Task Undo() => root.CallAsync("command",new {name="undo"});
        Task Redo() => root.CallAsync("command",new {name="redo"});
        async Task Setup()
        {
            root.Browser.ZoomFactor=1;
            await Eval("""
                window.pickHistory={
                  all(){return [...document.querySelectorAll('#results .report-entry')]},
                  label(n){
                    const e=n?.nodeType===1?n:n?.parentElement;
                    return e?.closest('.report-entry') ? this.all().indexOf(e.closest('.report-entry')) : e?.id||e?.tagName||'-'
                  },
                  where(){const s=getSelection();return [this.label(document.activeElement),s.rangeCount,this.label(s.anchorNode),s.anchorOffset,this.label(s.focusNode),s.focusOffset]},
                  keys:[], log(e){pickHistory.keys.push([e.key,...pickHistory.where()])},
                  mark(e){
                    const d=e.cloneNode(true);
                    for(const n of d.querySelectorAll('.report-controls'))n.remove();
                    for(const n of d.querySelectorAll('svg,img'))n.replaceWith('*');
                    return d.textContent.replace(/\s+/g,'');
                  },
                  saved(es){return es.map(e=>{const d=document.createElement('div');d.innerHTML=e.html;return e.title+':'+this.mark(d)}).join('|')}
                };
                document.addEventListener('keydown',pickHistory.log,true);
                """);
        }
        async Task Load(params string[] html)
        {
            var entries=html.Select((s,i)=>new {html=s,title=((char)('A'+i)).ToString(),operation="Example",helpContextId=700+i});
            await root.CallAsync("load",new {entries});
            await Eval("pickHistory.keys=[];document.body.classList.remove('chart-preview');window.scrollTo(0,0)");
        }
        async Task Click(int index,string selector="svg",bool quick=false)
        {
            var point=await Eval($$"""
                (()=>{const n=pickHistory.all()[{{index}}]?.querySelector('{{selector}}');
                 if(!n)return null;
                 const b=n.getBoundingClientRect(),x=b.left+Math.min(38,b.width/2),y=b.top+b.height/2;
                 const el=document.elementFromPoint(x,y);return {x,y,hit:n.contains(el)||!!n.closest('.report-media')?.contains(el),target:el?.nodeName,css:el?.className?.toString(),viewport:[innerWidth,innerHeight]};})()
                """);
            if(point.ValueKind!=JsonValueKind.Object||!point.GetProperty("hit").GetBoolean())
                throw new Exception($"Missing hit target {index} {selector} {point}");
            foreach(var type in new[]{"mousePressed","mouseReleased"})
                await Input("dispatchMouseEvent",new {type,x=point.GetProperty("x").GetDouble(),y=point.GetProperty("y").GetDouble(),
                    button="left",buttons=type=="mousePressed"?1:0,clickCount=1});
            if(!quick) await Task.Delay(50);
        }
        async Task Test(bool ok,string name)
        {
            if(ok){Check(true,name);return;}
            failures.Add(name);
            Console.WriteLine("OBSERVED "+name+" "+(await Eval("({at:pickHistory.where(),keys:pickHistory.keys.slice(-8),page:document.getElementById('results').innerHTML.slice(0,700)})")).GetRawText());
        }
        async Task Expect(string name,string expected)
        {
            var state=await root.CallAsync("snapshot");
            var saved=(await Eval("pickHistory.saved("+state.GetProperty("entries").GetRawText()+")")).GetString();
            var live=(await Eval("pickHistory.all().map(e=>pickHistory.mark(e)).join('|')")).GetString();
            var expectedLive=string.Join("|",expected.Split('|').Select(item=>item[(item.IndexOf(':')+1)..]));
            await Test(saved==expected&&live==expectedLive,name+$" ({saved}, live {live}, expected {expected})");
        }
        async Task Same(string name,JsonElement state)
        {
            await Test((await root.CallAsync("snapshot")).GetRawText()==state.GetRawText(),name);
        }
        try
        {
            // Leave a real hit target below the toolbar at high desktop scaling.
            window.ClientSize=new Size(2040,1560);
            await Setup();
            await Load(chart,chart);
            await Click(0);
            await Key("Control","ControlLeft",17,null,2);
            await Delete();
            await Expect("Control released, Delete still takes the selected first chart","B:*");
            await Undo();await Expect("Undo brings both sections back",two);
            await Redo();await Expect("Redo deletes the same chart","B:*");
            await Undo();await Click(1);await X();
            await Expect("after Undo the next click owns the typing","A:*|B:*x");
            await Undo();await Expect("undoing typing does not restore a deleted range",two);

            // The last click wins even if the next key arrives before a frame has been drawn.
            for(int attempt=0;attempt<6;attempt++)
            foreach(bool first in new[]{true,false})
            {
                await Load(chart,chart);await Click(first?1:0);await Click(first?0:1,quick:true);
                await Delete();
                await Expect("Delete immediately after changing chart",first?"B:*":"A:*");
                await Load(chart,chart);await Click(first?1:0);await Click(first?0:1,quick:true);
                await X();
                await Expect("typing immediately after changing chart",first?"A:*x|B:*":"A:*|B:*x");
            }

            await Load(chart,note,chart);
            await Click(2);
            await Test(await root.FindNextAsync("Needle",true),"Find succeeds after selecting a chart");
            await X();await Expect("typing replaces Find's selection, not the previous chart","A:*|B:x|C:*");
            await Undo();await Expect("Undo after Find","A:*|B:Needle|C:*");
            await Click(0);await Key("End","End",35,null,2);
            await Test(await root.FindNextAsync("Needle",true),"Find after Ctrl+End on a chart");
            await X();await Expect("Find moves away from a temporary insertion line","A:*|B:x|C:*");
            await Click(0);await Key("End","End",35,null,2);await X();
            await Expect("Ctrl+End clears the earlier chart selection","A:*|B:x|C:*x");

            await Load(chart,"<h1>Remove</h1><p>Second</p>",chart);
            await Click(0);await Click(1,"h1");await Delete();
            await Expect("whole-result deletion after chart selection","A:*|C:*");
            await X();await Expect("typing replaces the removed section before the next chart","A:*|C:x*");
            await Undo();await Undo();await Expect("Undo restores the removed section","A:*|B:RemoveSecond|C:*");
            await Click(2);await Delete();await Expect("new deletion after Undo targets the clicked chart","A:*|B:RemoveSecond");

            foreach(bool focused in new[]{false,true})
            {
                await Load(chart,chart);await Click(1);
                await root.AppendAsync(focused?note:chart,"C","Example",702,focusResult:focused);
                await Task.Delay(50);
                await X();
                await Expect(focused?"the new focused result receives the letter":"a background chart leaves typing with the selected chart",
                    focused?"A:*|B:*|C:xNeedle":"A:*|B:*x|C:*");
                await Undo();
                await Expect("Undo typing leaves the appended result",focused?"A:*|B:*|C:Needle":"A:*|B:*|C:*");
            }
            await Load(chart,chart);await Click(0);
            await root.AppendAsync(chart,"C","Example",702);
            await Task.Delay(50);await Delete();
            await Expect("an unfocused arrival preserves the chosen target of Delete","B:*|C:*");
            await Load(chart,chart);await Click(0);
            string id=(await Eval("pickHistory.all()[1].dataset.resultId")).GetString();
            await root.ExtendAsync(id,chart);await Task.Delay(50);await X();
            await Expect("extending a different result preserves the chosen target","A:*x|B:**");

            await Load(chart,chart,chart);await Click(1);await Delete();
            await Expect("an undoable deletion before opening a different report","A:*|C:*");
            await Click(1);
            await root.OpenHtmlAsync("<p>Open</p>","New");
            var opened=await root.CallAsync("snapshot");
            await Key("Control","ControlLeft",17,null,2);
            await Undo();
            await Same("opening HTML clears the previous report and edit history",opened);
            await Click(0,"p");await Key("End","End",35,null,2);await X();
            await Expect("after an HTML load only the new report can be edited","New:Openx");

            // Focus the real overflow menu and its font-size input without opening an OS menu.
            await InputEmulation(420);
            await Load(chart,chart);await Click(1);
            var stable=await root.CallAsync("snapshot");
            await Eval("document.getElementById('report-more-toggle').focus()");
            await Key("ArrowDown","ArrowDown",40);
            await Test((await Eval("document.getElementById('report-more-tools').contains(document.activeElement)")).GetBoolean(),"keyboard enters the More menu");
            await Delete();
            await Same("Delete in the menu cannot remove the last chart selected",stable);
            await Eval("document.querySelector('[data-format=fontSize]').focus()");
            await Test((await Eval("document.activeElement.dataset.format==='fontSize'")).GetBoolean(),"the size field owns focus");
            await Key("a","KeyA",65,null,2);await Delete();
            await Same("Select All and Delete in the size field stay in that field",stable);
            await Key("Escape","Escape",27);
            await Delete();await X();
            await Same("the closed menu still owns the keys until focus changes",stable);
            await ClearEmulation();
            await Click(0);await X();await Expect("a fresh location takes typing after menu focus","A:*x|B:*");

            // Keyboard focus on B's sizing control must never delete chart A.
            await Load(chart,chart);await Click(0);
            var stableForResize=await root.CallAsync("snapshot");
            await Eval("pickHistory.all()[1].querySelector('.report-chart-resize').focus()");
            await Test((await Eval("pickHistory.all()[1].contains(document.activeElement)")).GetBoolean(),"the second sizing control owns focus");
            await Delete();
            await Test((await Eval("pickHistory.all().some(e=>e.getAttribute('aria-label')==='A'&&!!e.querySelector('svg'))")).GetBoolean(),
                "Delete at a different sizing control leaves the earlier chart alone");

            await Same("Delete in a resize control edits neither chart",stableForResize);
            foreach(string key in new[]{"Delete","Backspace","Enter"})
            {
                await Load("<p>Needle</p>",chart,chart);
                await Test(await root.FindNextAsync("Needle",true),"Find before resize "+key);
                stable=await root.CallAsync("snapshot");
                await Eval("pickHistory.all()[2].querySelector('.report-chart-resize').focus()");
                await Key(key,key,key=="Delete"?46:key=="Backspace"?8:13);
                await Same("focus on a resize control leaves found text alone on "+key,stable);
            }
            await Load(chart,chart);await Click(0);stable=await root.CallAsync("snapshot");
            bool reached=false;
            for(int i=0;i<6;i++)
            {
                await Key("Tab","Tab",9);
                await Task.Delay(20);
                Console.WriteLine("FOCUS "+(await Eval("[document.activeElement.className,pickHistory.where()]")).GetRawText());
                if((await Eval("pickHistory.all()[1].contains(document.activeElement)")).GetBoolean()){
                    reached=true;
                    await Delete();
                    await Test((await Eval("pickHistory.all().some(e=>e.getAttribute('aria-label')==='A'&&!!e.querySelector('svg'))")).GetBoolean(),
                        "Tab to second picture then Delete cannot delete the first");
                    break;
                }
            }
            await Test(reached,"Tab reaches the second picture");
            // Two report panes in the existing offscreen form, including disposal of the second with a chart selected.
            await Load(chart,chart);await Click(0);
            stable=await root.CallAsync("snapshot");
            using(var pane=new ReportView(Path.Combine(AppContext.BaseDirectory,"ReportEditor"),Path.Combine(output,"history-pane")) { Dock=DockStyle.Fill })
            {
                view.Parent.Controls.Add(pane);
                pane.BringToFront();
                await pane.Ready.WaitAsync(TimeSpan.FromSeconds(45));
                root=pane;
                await Setup();await Load(note,chart);await Click(1);await X();
                await Expect("the second pane receives its own input","A:Needle|B:*x");
                await Click(1);
                root=view;
                await Same("editing in another report leaves this report untouched",stable);
            }
            view.BringToFront();
            await Same("closing another report leaves this report untouched",stable);
            await Click(1);await Delete();await Expect("after closing a report the new click targets this pane","A:*");
        }
        finally
        {
            root=view;
            if(emulated)await ClearEmulation();
            window.ClientSize=originalSize;
            view.Browser.ZoomFactor=originalZoom;
            await Eval("if(window.pickHistory){document.removeEventListener('keydown',pickHistory.log,true);delete window.pickHistory;}");
        }
        Check(failures.Count==0,$"selection after history and focus changes ({failures.Count} wrong)");

        async Task InputEmulation(int width)
        {
            await view.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride",
                JsonSerializer.Serialize(new {width,height=760,deviceScaleFactor=1,mobile=false}));
            emulated=true;await Task.Delay(120);
        }
        async Task ClearEmulation()
        {
            await view.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride","{}");
            emulated=false;await Task.Delay(120);
        }
    }
}

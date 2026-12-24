using System.Text.Json;

internal static partial class Program
{
    private static async Task CheckTypingBoundaries()
    {
        await view.Ready.WaitAsync(TimeSpan.FromSeconds(45));
        view.Browser.ZoomFactor=1;
        var errors=new List<string>();
        const string chart="<svg xmlns='http://www.w3.org/2000/svg' width='100' height='50' viewBox='0 0 100 50'><rect width='100' height='50' fill='blue'/></svg>";
        const string gone="<h1>Delete me</h1><p>Gone</p>";
        const string kept="<p>Start</p>";
        await Js("""
            window.qa={
              root:document.getElementById('results'),all(){return Array.from(this.root.querySelectorAll('.report-entry'))},
              place(sel,i,j=i,k=0) {
                this.root.focus();const node=this.all()[k].querySelector(sel).firstChild;
                getSelection().setBaseAndExtent(node,i,node,j);
              },
              contents(nodes) {
                return nodes.map(node=>{
                  const copy=node.cloneNode(true);
                  for(const n of copy.querySelectorAll('.report-controls'))n.remove();
                  for(const n of copy.querySelectorAll('svg,img'))n.replaceWith('[chart]');
                  return copy.textContent.replaceAll('\u00a0',' ').replace(/[\r\n]+/g,'');
                }).join(' / ');
              }
            }
            """);
        async Task Load(params string[] bodies)
        {
            await view.CallAsync("load",new {entries=bodies.Select((html,i)=>new {html,title="Section "+i,operation="Test"+i,helpContextId=40+i}).ToArray()});
            await Js("StatsDirectReportEditor.setEditing(true);window.scrollTo(0,0);qa.root.focus();getSelection().collapse(qa.root,0)");
        }
        async Task Input(string name,object args) => await view.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input."+name,JsonSerializer.Serialize(args));
        async Task Key(string key,string code,int number,string text=null,int modifiers=0)
        {
            await Input("dispatchKeyEvent", text==null ? new {type="rawKeyDown",key,code,windowsVirtualKeyCode=number,modifiers}
                : new {type="keyDown",key,code,windowsVirtualKeyCode=number,modifiers,text,unmodifiedText=text});
            await Input("dispatchKeyEvent",new {type="keyUp",key,code,windowsVirtualKeyCode=number,modifiers});
        }
        Task Letter()=>Key("x","KeyX",88,"x");
        Task Return(bool soft=false)=>Key("Enter","Enter",13,"\r",soft?8:0);
        Task Dead()=>Key("Dead","Quote",222);
        Task Euro()=>Key("€","KeyE",69,"€",3);
        Task Commit(string text)=>Input("insertText",new {text});
        Task Compose(string text)=>Input("imeSetComposition",new {text, selectionStart=text.Length,selectionEnd=text.Length});
        Task Command(string name)=>view.CallAsync("command",new {name});
        Task Undo()=>Command("undo");
        Task Redo()=>Command("redo");
        async Task Paste(string text)
        {
            var ready=await view.CallAsync("preparePaste");
            if(ready.ValueKind==JsonValueKind.Object && ready.TryGetProperty("token",out var t))
                await view.CallAsync("paste",new {token=t.GetString(),payload=new {html="",text}});
        }
        async Task RemoveLast(string body)
        {
            await Load(body,gone);
            await ClickReport(".report-entry:nth-child(2) h1");
            await Key("Delete","Delete",46);
        }
        async Task Expect(string name,string expected,string extra="true")
        {
            string result=await TextNow();
            var snap=await view.CallAsync("snapshot");
            string saved=(await Js("qa.contents("+snap.GetProperty("entries").GetRawText()+".map(e=>{const d=document.createElement('div');d.innerHTML=e.html;return d;}))")).GetString();
            if(result==expected && saved==expected && await True(extra)) { checks++; Console.WriteLine("PASS "+name);return; }
            errors.Add(name);
            Console.WriteLine($"OBSERVED {name}: {result}, saved {saved}, expected {expected}, {snap.GetProperty("revision")} changes, "+(await Js("qa.root.innerHTML.slice(0,850)")).GetString());
        }
        async Task<string> TextNow() => (await Js("qa.contents(qa.all())")).GetString();
        async Task Unchanged(string name, JsonElement before)
        {
            var after=await view.CallAsync("snapshot");
            if(before.GetRawText()==after.GetRawText()){checks++;Console.WriteLine("PASS "+name);}
            else {errors.Add(name);Console.WriteLine("OBSERVED "+name+" changed the snapshot to "+after.GetRawText().Substring(0,Math.Min(400,after.GetRawText().Length)));}
        }
        async Task ClickBelow()
        {
            await Js("StatsDirectReportEditor.reveal(qa.all().at(-1).dataset.resultId)");
            await Js("qa.root.style.setProperty('padding-bottom','100px','important');window.scrollTo(0,0)");
            var xy=await Js("(()=>{const r=qa.all().at(-1).getBoundingClientRect(), x=r.left+70, y=r.bottom+24;return {x,y,inside:document.elementFromPoint(x,y)===qa.root,other:document.elementFromPoint(x,y)?.outerHTML.slice(0,100)}})()");
            if(!xy.GetProperty("inside").GetBoolean()) throw new Exception("Missing report surface below chart "+xy.ToString());
            foreach(string type in new[]{"mousePressed","mouseReleased"})
                await Input("dispatchMouseEvent",new {type,x=xy.GetProperty("x").GetDouble(),y=xy.GetProperty("y").GetDouble(),button="left",buttons=type=="mousePressed"?1:0,clickCount=1});
        }

        foreach(var test in new[]{"dead","accent","altgr","ime","cancel","insert","paste","enter","shortcut"})
        {
            await Load();
            var blank=await view.CallAsync("snapshot");
            switch(test)
            {
                case "dead": await Dead();await Key("Escape","Escape",27);await Unchanged("dead key then Escape in empty report",blank);break;
                case "accent": await Dead();await Key("é","KeyE",69,"é");await Letter();await Expect("accent at start","éx");break;
                case "altgr": await Euro();await Letter();await Expect("AltGr character at start","€x");break;
                case "ime": await Compose("ni");await Compose("你");await Commit("你好");await Letter();await Expect("IME starts a report","你好x");break;
                case "cancel": await Key("Process","KeyA",229);await Compose("ni");await Compose("");await Unchanged("cancel first composition",blank);break;
                case "insert": await Commit("αβ");await Letter();await Expect("text service at start","αβx");break;
                case "paste": await Paste("Café");await Letter();await Expect("empty paste and type","Caféx");break;
                case "enter": await Letter();await Undo();await Expect("first Undo leaves no section","","qa.all().length===0");await Redo();await Expect("first Redo restores text","x");break;
                case "shortcut": await Key("b","KeyB",66,null,2);await Key("Alt","AltLeft",18,null,1);await Unchanged("shortcuts in an empty report",blank);break;
            }
        }
        foreach(string body in new[]{chart,kept+chart})
        {
            var prefix=(body==chart?"":"Start")+"[chart]";
            foreach(var test in new[]{"accent","altgr","ime","paste","soft","raw","dead","click","click-type","navigation"})
            {
                await RemoveLast(body);
                var before=await view.CallAsync("snapshot");
                string label=test+" follows deletion after "+prefix;
                switch(test)
                {
                    case "accent": await Dead();await Key("é","KeyE",69,"é");await Letter();await Expect(label,prefix+"éx");break;
                    case "altgr": await Euro();await Letter();await Expect(label,prefix+"€x");break;
                    case "ime": await Compose("ka");await Compose("かな");await Commit("仮名");await Letter();await Expect(label,prefix+"仮名x");break;
                    case "paste": await Paste("Nº");await Letter();await Expect(label,prefix+"Nºx");break;
                    case "soft": await Return(true);await Letter();await Expect(label,prefix+"x");break;
                    case "raw": await Commit("漢");await Letter();await Expect(label,prefix+"漢x");break;
                    case "dead": await Dead();await Key("Escape","Escape",27);await Unchanged(label,before);break;
                    case "click": await ClickBelow();await Unchanged(label,before);break;
                    case "click-type": await ClickBelow();await Letter();await Expect(label,prefix+"x");break;
                    case "navigation": await Key("ArrowDown","ArrowDown",40);await Key("End","End",35);await Unchanged(label,before);break;
                }
            }
        }
        // Reverse the direction too, so that the surviving chart begins its section.
        foreach(var kind in new[]{"text","composition","paste","break"})
        {
            await Load(gone,chart+kept);
            await ClickReport(".report-entry:first-child h1");
            await Key("Delete","Delete",46);
            if(kind=="composition"){await Compose("ko");await Commit("語");}
            else if(kind=="paste")await Paste("語");
            else if(kind=="break")await Return(true);
            else await Commit("語");
            await Letter();
            await Expect("before first chart "+kind,(kind=="break"?"":"語")+"x[chart]Start");
        }
        await RemoveLast(kept+chart);
        var afterDelete=await view.CallAsync("snapshot");
        await Compose("t");await Task.Delay(40);await Compose("");
        await Unchanged("cancel composition next to a picture",afterDelete);
        await Load(kept+chart);await ClickBelow();
        var portable=await view.CallAsync("export",new{format="html",title="Caret"});
        Check(!portable.GetProperty("content").GetString().Contains("data-report-caret"),"export omits the temporary insertion point");
        await Js("qa.place('p',2)");await Letter();await Expect("move away from a chart before typing","Stxart[chart]");
        await Load();await Key("β","KeyB",66,"β",3);await Letter();
        await Expect("AltGr does not apply Ctrl+B","βx","!qa.root.querySelector('b,strong')");
        await Load();await Commit("ñ");await Undo();await Expect("Undo first committed character","","!qa.all().length");
        await view.AppendAsync("<p>Start</p>","Section","Description",42);
        await Redo();await Expect("Redo restores the first note before a later result","ñ / Start");
        await Load();await Paste("ñ");await Undo();await Expect("Undo first paste","","!qa.all().length");await Redo();await Expect("Redo first paste","ñ");
        await Load();await Compose("do");await Commit("同");await Undo();await Expect("Undo first composition","","!qa.all().length");await Redo();await Expect("Redo first composition","同");
        await Load(kept);await Js("qa.place('p',2)");await Compose("n");await Compose("");await Expect("cancel composition in text","Start");
        await Load(kept+chart,gone);await ClickReport(".report-entry:last-child h1");await Key("Delete","Delete",46);
        await Undo();await Expect("Undo removal next to chart","Start[chart] / Delete meGone");
        await Redo();await Expect("Redo removal next to chart","Start[chart]");
        foreach(string tag in new[]{"p","h2","li","td"})
        foreach(bool soft in new[]{false,true})
        {
            string content="<"+tag+">abcd</"+tag+">";
            if(tag=="li")content="<ul>"+content+"</ul>";
            if(tag=="td")content="<table><tbody><tr>"+content+"</tr></tbody></table>";
            await Load(content,kept);
            await Js($"qa.place('{tag}',2)");
            await Return(soft);await Letter();
            await Expect((soft?"Shift+Return":"Return")+" in "+tag,"abxcd / Start",
                $"qa.all()[0].querySelector('{tag}')!=null");
            await Undo();await Redo();await Expect("Undo and Redo in "+tag+" soft="+soft,"abxcd / Start");
        }
        await Load("<p>abcdef</p>",kept);
        await Js("qa.place('p',1,4)");
        var cut=(await view.CallAsync("prepareClipboard",new {cut=true})).GetProperty("token").GetString();
        await view.CallAsync("cut",new {token=cut});
        await Expect("cut","aef / Start");await Js("qa.place('p',1)");await Paste("BCD");await Letter();
        await Expect("cut, paste then type","aBCDxef / Start");
        await Undo();await Undo();await Undo();await Expect("Undo typing, paste and cut","abcdef / Start");
        await Redo();await Redo();await Redo();await Expect("Redo cut, paste and typing","aBCDxef / Start");
        await Load("<p>abc</p>");await Js("qa.place('p',1)");await Euro();await Expect("AltGr positive control","a€bc");
        await Load("<p>abcd</p>",kept);
        await Js("qa.place('p',2)");await Compose("n");await Compose("猫");await Commit("猫");await Letter();
        await Expect("compose inside text","ab猫xcd / Start");
        foreach(var copy in new[]{false,true})
        {
            await Load("<p>abcdef</p>","<p>1234</p>");
            var dropped=await Js("""
                (()=>{qa.place('p',1,4);const [a,b]=qa.all().map(el=>el.querySelector('p'));
                const r=document.createRange();r.setStart(b.firstChild,2);r.collapse(true);const rect=r.getBoundingClientRect(),d=new DataTransfer();
                function fire(target,kind){return target.dispatchEvent(new DragEvent(kind,{bubbles:true,cancelable:true,dataTransfer:d,clientX:rect.left,clientY:rect.top+4,ctrlKey:COPY}));}
                fire(a,'dragstart');fire(b,'dragover');fire(b,'drop');fire(a,'dragend');return d.getData('text/plain');})()
                """.Replace("COPY",copy?"true":"false"));
            string expected=(copy?"abcdef":"aef")+" / 12bcd34";
            await Expect("drag copy="+copy,expected);
            await Undo();await Expect("undo drag copy="+copy,"abcdef / 1234");
            await Redo();await Expect("redo drag copy="+copy,expected);
        }
        // A composition takes the place of the selected text even if it is then cancelled, so Undo has to bring that text back.
        await Load("<p>Start here</p>",kept);await Js("qa.place('p',0,5)");await Compose("n");await Compose("");
        await Expect("cancel composition over selected text"," here / Start");
        await Undo();await Expect("Undo brings the selected text back","Start here / Start");
        // The host may draw a section again under an unfinished composition. What is typed next still has to be recorded.
        await Load("<p>abcd</p>");await Js("qa.place('p',2)");await Letter();await Compose("n");await Undo();
        await Js("qa.place('p',2)");await Letter();await Undo();await Expect("typing after an interrupted composition is recorded","abcd");
        // Only an empty line is temporary, and a copy that starts in it does not carry its mark into another section.
        await RemoveLast(kept+chart);
        await Js("(()=>{const s=getSelection(),n=s.anchorNode;s.setBaseAndExtent(n,0,qa.all()[0].querySelector('p').firstChild,2)})()");
        Check(!(await view.CallAsync("prepareClipboard",new{cut=false})).GetRawText().Contains("data-report-caret"),"a copy omits the temporary insertion point");
        await Js("qa.root.style.removeProperty('padding-bottom');delete window.qa");
        Check(errors.Count==0,$"report typing boundaries ({errors.Count} wrong)");
    }
}

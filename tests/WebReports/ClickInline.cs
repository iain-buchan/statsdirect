using System.Text.Json;

internal static partial class Program
{
    private static async Task CheckClickInline()
    {
        await view.Ready.WaitAsync(TimeSpan.FromSeconds(45));
        var zoom=view.Browser.ZoomFactor;
        view.Browser.ZoomFactor=1;
        int faults=0;
        const string chart="<svg xmlns='http://www.w3.org/2000/svg' width='80' height='44' viewBox='0 0 80 44'><rect width='80' height='44' fill='blue'/></svg>";
        await Js("""
            window.inlineProbe={
              root:document.getElementById('results'),
              entries(){return [...this.root.querySelectorAll('.report-entry')]},
              shape(items){
                return items.map(item=>{
                  const node=item.cloneNode(true);
                  node.querySelectorAll('.report-controls').forEach(e=>e.remove());
                  node.querySelectorAll('.report-media,svg').forEach(e=>e.replaceWith('#'));
                  return [...node.childNodes].filter(e=>e.nodeType===1||e.textContent.trim()).map(e=>{
                    if(e.nodeType===1){
                      if(e.lastChild?.nodeName==='BR')e.lastChild.remove();
                      e.querySelectorAll('br').forEach(b=>b.replaceWith('~'));
                    }
                    return e.textContent.trim();
                  }).join('/');
                }).join('|')
              },
              position(selector,start,end=start){
                const node=this.root.querySelector(selector).firstChild;
                this.root.focus();getSelection().setBaseAndExtent(node,start,node,end);
              },
              below(){
                const mark=this.root.querySelector('[data-report-caret]');
                const last=this.entries().at(-1);
                return !!mark&&last.lastElementChild===mark&&mark.contains(getSelection().anchorNode)
                  &&mark.getBoundingClientRect().top>=last.querySelector('svg').getBoundingClientRect().bottom-1;
              }
            }
            """);
        async Task Input(string name,object args)=>await view.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input."+name,JsonSerializer.Serialize(args));
        async Task Key(string key,string code,int number,string text=null,int modifiers=0)
        {
            await Input("dispatchKeyEvent",text==null?new {type="rawKeyDown",key,code,windowsVirtualKeyCode=number,modifiers}
                :new {type="keyDown",key,code,windowsVirtualKeyCode=number,modifiers,text,unmodifiedText=text});
            await Input("dispatchKeyEvent",new {type="keyUp",key,code,windowsVirtualKeyCode=number,modifiers});
        }
        Task TypeX()=>Key("x","KeyX",88,"x");
        Task Down(int modifiers=0)=>Key("ArrowDown","ArrowDown",40,null,modifiers);
        async Task Load(params string[] html)
        {
            await view.CallAsync("load",new {entries=html.Select((s,i)=>new {title="Section "+i,html=s,operation="Test"+i,helpContextId=201+i}).ToArray()});
            await Js("StatsDirectReportEditor.setEditing(true);window.scrollTo(0,0);inlineProbe.root.focus();getSelection().collapse(inlineProbe.root,0)");
        }
        async Task SelectChart()
        {
            var xy=await Js("(()=>{const b=inlineProbe.root.querySelector('svg').getBoundingClientRect();return [b.x+b.width/2,b.y+b.height/2]})()");
            foreach(string type in new[]{"mousePressed","mouseReleased"})
                await Input("dispatchMouseEvent",new{type,x=xy[0].GetDouble(),y=xy[1].GetDouble(),button="left",buttons=type=="mousePressed"?1:0,clickCount=1});
            await Task.Delay(25);
        }
        async Task Test(bool passed,string what,string details="")
        {
            if(passed){Check(true,what);return;}
            ++faults;
            Console.WriteLine($"OBSERVED {what} {details} {(await Js("inlineProbe.root.innerHTML.slice(0,820)")).GetString()}");
        }
        async Task<string> Saved()=> (await view.CallAsync("snapshot")).GetProperty("entries").GetRawText();
        async Task Expect(string expected,string name)
        {
            string live=(await Js("inlineProbe.shape(inlineProbe.entries())")).GetString();
            string stored=(await Js("inlineProbe.shape(("+await Saved()+").map(e=>{const d=document.createElement('div');d.innerHTML=e.html;return d}))")).GetString();
            await Test(live==expected&&stored==expected,name,$"live {live}, saved {stored}, expected {expected}");
        }
        async Task Replay(string before,string name,int limit=2)
        {
            var final=await Saved();
            int n=0;
            while(n<limit&&await True("!document.querySelector('[data-command=undo]').disabled")){
                await view.CallAsync("command",new{name="undo"});n++;
            }
            await Test(n>0&&await Saved()==before,name+" Undo keeps the original sections and formatting");
            for(int k=0;k<n;k++)await view.CallAsync("command",new{name="redo"});
            await Test(await Saved()==final,name+" Redo");
        }
        try
        {
            // 9. An actual styled paragraph imported into the editor. Set a live ID as import strips source IDs.
            foreach(bool soft in new[]{false,true})
            {
                string name=soft?"Shift+Return":"Return";
                await Load("<p style='text-align:right;color:#803070;font-size:18px'>A"+chart+"<strong>B</strong></p>");
                await Js("inlineProbe.root.querySelector('p').id='paragraph-9'");
                string before=await Saved();
                await SelectChart();await Key("Enter","Enter",13,"\r",soft?8:0);
                await Test(await True("""
                    (()=>{
                      const ps=inlineProbe.root.querySelectorAll('p'),a=getComputedStyle(ps[0]),b=getComputedStyle(ps[ps.length-1]);
                      return a.textAlign==='right'&&a.color==='rgb(128, 48, 112)'&&b.textAlign===a.textAlign&&b.color===a.color&&b.fontSize===a.fontSize
                        &&inlineProbe.root.querySelectorAll('[id="paragraph-9"]').length===1&&ps[ps.length-1].querySelector('strong,b')?.textContent==='B';
                    })()
                    """),name+" retains alignment, colour, size, bold tail and a unique paragraph ID");
                await Expect(soft?"A#~B":"A#/B",name+" retains the chart and formatted tail");
                await TypeX();
                await Expect(soft?"A#~xB":"A#/xB",name+" continues on the new line");
                await Replay(before,name);
            }
            // 10. A text service does not necessarily send a key event before committing its first string.
            foreach(var (name,picture,tail,pattern) in new[]{
                ("span","<span>"+chart+"</span>","B","A#WB"),
                ("two levels","<b><span>"+chart+"</span></b>","<i>B</i>","A#WB"),
                ("partly wrapped","<span>L"+chart+"</span>","B","AL#WB"),
                ("end of line","<span>"+chart+"</span>","","AW#")})
            foreach(bool direct in new[]{false,true})
            {
                await Load("<p>A"+picture+tail+"</p>");
                string before=await Saved(),label=name+(direct?" direct insertion":" letter");
                await SelectChart();
                if(direct){
                    await Input("insertText",new{text="🙂"});await Task.Delay(30);
                    await Expect(pattern.Replace("W","🙂"),label+" emoji");
                    await Input("insertText",new{text="word"});await Task.Delay(30);
                }
                await TypeX();
                await Expect(pattern.Replace("W",direct?"🙂wordx":"x"),label+" then typing");
                await Test(await True("inlineProbe.root.querySelectorAll('p').length===1"),label+" keeps one paragraph");
                await Replay(before,label,3);
            }
            // 11. The last chart may be wrapped in a paragraph and may start its own result.
            foreach(bool separate in new[]{false,true})
            foreach(string wrapper in new[]{chart,"<p>"+chart+"</p>","<p><span>"+chart+"</span></p>"})
            {
                string name="Down "+(separate?"across results ":"within result ")+wrapper[..6];
                await Load(separate?new[]{"<p>Top</p>","\n"+wrapper+"\n"}:new[]{"<p>Top</p>\n"+wrapper+"\n"});
                string before=await Saved();
                await Js("inlineProbe.position('p',3)");
                await Down();await Task.Delay(25);
                await Test(await True("inlineProbe.below()")&&await Saved()==before,name+" creates a temporary line only");
                await TypeX();await Expect(separate?"Top|#/x":"Top/#/x",name+" writes below the final chart");
                await Replay(before,name,1);
            }
            // Several charts may end the report, and the line above them may be empty.
            foreach(var (name,html,selector,offset,wanted) in new[]{
                ("two charts",new[]{"<p>Top</p>"+chart+"<p>"+chart+"</p>"},"p",3,"Top/#/#/x"),
                ("charts in two results",new[]{"<p>Top</p>",chart,"<p>"+chart+"</p>"},"p",3,"Top|#|#/x"),
                ("text and chart in one block",new[]{"<div><p>Top</p>"+chart+"</div>"},"p",3,"Top#x")})
            {
                await Load(html);string before=await Saved();
                await Js($"inlineProbe.position('{selector}',{offset})");
                await Down();await Task.Delay(25);
                await Test(await True("!!inlineProbe.root.querySelector('[data-report-caret]')")&&await Saved()==before,"Down past "+name+" creates a temporary line only");
                await TypeX();await Expect(wanted,"Down past "+name+" writes below the last chart");
                await Replay(before,"Down past "+name,1);
            }
            await Load("<p>Top</p><p><br></p>"+chart);
            await Js("(()=>{const p=inlineProbe.root.querySelectorAll('p')[1];inlineProbe.root.focus();getSelection().collapse(p,0)})()");
            await Down();await Task.Delay(25);await TypeX();
            await Expect("Top//#/x","Down from an empty line writes below the last chart");
            // A heading is taken along with its text; after its last word an ordinary paragraph follows.
            foreach(var (tail,tag) in new[]{("B","H2"),("","P")})
            {
                await Load("<h2>A"+chart+tail+"</h2>");string before=await Saved();
                await SelectChart();await Key("Enter","Enter",13,"\r");
                await Test(await True($"(()=>{{const e=inlineProbe.entries()[0].children;return e.length===2&&e[0].nodeName==='H2'&&e[1].nodeName==='{tag}'}})()"),$"Return at a chart in a heading {(tail==""?"without":"with")} text after it goes on in {tag}");
                await Replay(before,"Heading "+tag);
            }
            foreach(var (name,first,last,position,mods) in new[]{
                ("intervening text","<p>A</p><p>B</p>",chart,"0",0),
                ("text after chart","<p>A</p>",chart+"<p>B</p>","1",0),
                ("earlier visual line","<p>A<br>B</p>",chart,"0",0),
                ("text selection","<p>ABC</p>",chart,"0,2",0),
                ("Shift+Down","<p>A</p>",chart,"1",8)})
            {
                await Load(first,"<div>"+last+"</div>");string before=await Saved();
                await Js("inlineProbe.position('p',"+position+")");
                await Down(mods);
                await Test(await True("!inlineProbe.root.querySelector('[data-report-caret]')")&&await Saved()==before,
                    name+" retains native navigation and leaves the report intact");
            }
        }
        finally { await Js("delete window.inlineProbe");view.Browser.ZoomFactor=zoom; }
        Check(faults==0,$"inline charts and final chart navigation ({faults} wrong)");
    }
}

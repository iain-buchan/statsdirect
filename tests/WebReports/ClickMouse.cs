using System.Text.Json;

internal static partial class Program
{
    // WebView2 receives physical pointer gestures. No Windows clipboard and no external link activation.
    private static async Task CheckReportMouse()
    {
        await view.Ready.WaitAsync(TimeSpan.FromSeconds(45));
        int wrong=0;
        double factor=1;
        string label="", baseline="";
        const string first="<p>alpha bravo charlie</p>", second="<p>delta echo foxtrot</p>";
        const string table="<table><tbody><tr><th>Visit</th><th>Number</th></tr><tr><td>Before</td><td>123456</td></tr></tbody></table>";
        const string chart="<svg xmlns='http://www.w3.org/2000/svg' width='136' height='66' viewBox='0 0 136 66'><rect width='136' height='66' fill='#4753a4'/></svg>";
        await Js("""
          window.cm={
            root:document.getElementById('results'),
            entries(){return Array.from(this.root.querySelectorAll('.report-entry'))},
            xy(i,sel,n,side) {
              const entry=this.entries().at(i),el=sel?entry.querySelector(sel):entry;
              if(!el)throw Error('missing target '+sel);
              const box=el.getBoundingClientRect();
              let r=box;
              if(n>=0){
                const range=new Range();range.setStart(el.firstChild,n);range.collapse(true);r=range.getBoundingClientRect();
              }
              let x=n>=0?r.left+0.4:box.left+Math.min(35,box.width/2), y=r.top+r.height/2;
              switch(side){
                case 'left':x=2;break;
                case 'right':x=document.documentElement.clientWidth-3;break;
                case 'end':x+=40;break;
                case 'below':y=innerHeight-15;if(y<=entry.getBoundingClientRect().bottom)throw Error('report bottom offscreen');break;
                case 'between':y=entry.getBoundingClientRect().bottom+8;break;
                case 'top':y=entry.getBoundingClientRect().top+2;break;
                case 'before':x=box.left-60;break;
                case 'after':x=box.right+60;break;
                case 'bullet':x=box.left-12;break;
              }
              if(x<0||x>=innerWidth||y<0||y>=innerHeight)throw Error('offscreen '+x+' '+y);
              return [x,y];
            },
            text(){return getSelection().toString().replace(/\s+/g,' ').trim()},
            body(){return this.entries().map(el=>el.textContent.replaceAll('\u00a0',' ')).join('|')},
            lines(){return this.entries().map(el=>{const c=el.cloneNode(true);c.querySelectorAll('.report-media').forEach(m=>m.replaceWith('#'));c.querySelectorAll('.report-controls').forEach(m=>m.remove());
              return [...c.childNodes].map(n=>n.textContent.replaceAll('\u00a0',' ')).join('/')}).join('|')},
            // From the start of one word to the end of another, by keys or by a double click, or the caret in an empty line.
            pick(from,to,back){
              const find=word=>{const walk=document.createTreeWalker(this.root,4);for(let n;n=walk.nextNode();)if(n.data.includes(word)&&!n.parentElement.closest('.report-media'))return [n,n.data.indexOf(word)]};
              const a=find(from),b=find(to);b[1]+=to.length;const [x,y]=back?[b,a]:[a,b];getSelection().setBaseAndExtent(...x,...y);
            },
            put(sel,n=0){getSelection().collapse(this.root.querySelector(sel),n)},
            chosen(){return !!this.root.querySelector('.report-media-selected')&&!document.querySelector('.report-picture-tools').hidden},
            free(){return !this.root.querySelector('.report-media-selected')&&document.querySelector('.report-picture-tools').hidden&&getSelection().isCollapsed},
            caret(){const s=getSelection();return [s.rangeCount,s.anchorNode?.nodeName,s.anchorOffset,s.focusNode?.nodeName,s.focusOffset,document.activeElement?.id,this.text()]},
            observer(e){cm.last=[e.clientX,e.clientY,e.isTrusted]},
            link(e){if(e.target.closest('a')){cm.hit=[e.isTrusted,e.defaultPrevented,e.target.textContent]; e.preventDefault()}}
          };
          document.addEventListener('mousemove',cm.observer,true);
          document.addEventListener('click',cm.link);
          """);
        async Task Load(params string[] html)
        {
            await view.CallAsync("load",new {entries=html.Select((h,i)=>new{title="Result "+i,html=h,operation="Test",helpContextId=120+i}).ToArray()});
            await Js("StatsDirectReportEditor.setEditing(true);window.scrollTo(0,0);cm.root.focus({preventScroll:true});getSelection().collapse(cm.root,0);cm.hit=null");
            await Task.Delay(25);
            baseline=(await view.CallAsync("snapshot")).GetRawText();
        }
        async Task Input(string method,object args)=>await view.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input."+method,JsonSerializer.Serialize(args));
        async Task<(double x,double y)> At(int entry,string where="",int offset=-1,string side="")
        {
            var pt=await Js($"cm.xy({entry},'{where}',{offset},'{side}')");
            if(pt.ValueKind!=JsonValueKind.Array)throw new Exception("No point "+label+" "+entry+" "+where+" "+offset+" "+side);
            return(pt[0].GetDouble(),pt[1].GetDouble());
        }
        async Task Pointer(string type,(double x,double y) p,int clicks=0,int mods=0,bool down=false)
        {
            await Input("dispatchMouseEvent",new{type,x=p.x*factor,y=p.y*factor,button=clicks>0||down?"left":"none",buttons=down?1:0,clickCount=clicks,modifiers=mods});
        }
        async Task Click((double x,double y) p,int count=1,int mods=0)
        {
            await Pointer("mouseMoved",p);
            for(int times=1;times<=count;times++){
                await Pointer("mousePressed",p,times,mods,true);
                await Pointer("mouseReleased",p,times,mods);
            }
            await Task.Delay(28);
        }
        async Task Drag((double x,double y) a,(double x,double y) b,int mods=0)
        {
            await Pointer("mouseMoved",a);await Pointer("mousePressed",a,1,mods,true);
            for(int i=1;i<=8;i++)await Pointer("mouseMoved",(a.x+(b.x-a.x)*i/8,a.y+(b.y-a.y)*i/8),0,mods,true);
            await Pointer("mouseReleased",b,1,mods);await Task.Delay(35);
        }
        async Task Type()
        {
            await Input("dispatchKeyEvent",new{type="keyDown",key="x",code="KeyX",windowsVirtualKeyCode=88,text="x",unmodifiedText="x"});
            await Input("dispatchKeyEvent",new{type="keyUp",key="x",code="KeyX",windowsVirtualKeyCode=88});
        }
        async Task Key(string key,int number,int modifiers=0)
        {
            await Input("dispatchKeyEvent",key=="Enter"?new{type="keyDown",key,code=key,windowsVirtualKeyCode=number,text="\r"}:(object)new{type="rawKeyDown",key,code=key,windowsVirtualKeyCode=number,modifiers});
            await Task.Delay(40); // as long as a finger is on a key
            await Input("dispatchKeyEvent",new{type="keyUp",key,code=key,windowsVirtualKeyCode=number,modifiers});await Task.Delay(28);
        }
        async Task Keys(string keys)
        {
            foreach(var key in keys.Split(' ',StringSplitOptions.RemoveEmptyEntries))
                if(key=="x")await Type();
                else if(key=="text")await Input("insertText",new{text="x"});
                else if(key=="undo")await Js("StatsDirectReportEditor.command('undo')");
                else await Key(key.Replace("Ctrl+",""),key.EndsWith("Backspace")?8:key.EndsWith("Delete")?46:13,key.StartsWith("Ctrl+")?2:0);
            await Task.Delay(28);
        }
        async Task Expect(string name,bool ok,string detail="")
        {
            if(ok)Check(true,label+" "+name);
            else {wrong++;Console.WriteLine($"OBSERVED {label} {name}: {detail} caret={(await Js("cm.caret()")).GetRawText()}");}
        }
        async Task Unchanged(string name)
        {
            var actual=(await view.CallAsync("snapshot")).GetRawText();
            await Expect(name+" leaves the document unchanged",actual==baseline,actual.Length<900?actual:"snapshot changed");
        }
        async Task Selection(string name,string expected=null)
        {
            string text=(await Js("cm.text()")).GetString();
            Console.WriteLine($"SELECTION {label} {name} {JsonSerializer.Serialize(text)}");
            if(expected!=null)await Expect(name,text==expected,text+" wanted "+expected);
            await Unchanged(name);
        }
        async Task Typed(string name,string wanted)
        {
            await Type();
            var actual=(await Js("cm.body()")).GetString();
            await Expect(name,actual==wanted,actual+" wanted "+wanted);
            await view.CallAsync("command",new{name="undo"});
            var snapshot=await view.CallAsync("snapshot");
            using var before=JsonDocument.Parse(baseline);
            await Expect(name+" Undo",snapshot.GetProperty("entries").GetRawText()==before.RootElement.GetProperty("entries").GetRawText());
        }
        // Until 5.4.33 a chart stayed selected after a click beside it, because its frame goes across the page, and after a click at the end of the
        // text next to it, because Chromium takes a selected chart for a caret there.
        async Task BesideCharts()
        {
            async Task Free(string name,(double x,double y) p,string typed)
            {
                await Expect("before "+name+" the chart is selected",await True("cm.chosen()"));
                await Click(p);
                await Expect(name+" lets go of the chart",await True("cm.free()"));
                await Unchanged(name);
                await Type();
                var actual=(await Js("cm.lines()")).GetString();
                await Expect("typing after "+name,actual==typed,actual+" wanted "+typed);
            }
            // The frame of a chart at the left begins at the chart: only a centred one has room on both sides.
            string middle=chart.Replace(" viewBox="," style='margin-left:auto;margin-right:auto' viewBox=");
            string line="<p>"+middle+"</p>", bold="<p><b><i>delta</i> echo</b> foxtrot</p>";
            var cases=new (string name,string[] html,int entry,string where,int offset,string side,string typed)[]
            {
                ("a click right of a chart",new[]{first+chart+second},0,"svg",-1,"after","alpha bravo charlie/#/xdelta echo foxtrot"),
                ("a click left of a chart",new[]{first+middle+second},0,"svg",-1,"before","alpha bravo charliex/#/delta echo foxtrot"),
                ("a click in the right margin",new[]{first+chart+second},0,"svg",-1,"right","alpha bravo charlie/#/xdelta echo foxtrot"),
                ("a click in the left margin",new[]{first+chart+second},0,"svg",-1,"left","alpha bravo charliex/#/delta echo foxtrot"),
                ("a click right of a chart in a paragraph",new[]{first+line+bold},0,"svg",-1,"after","alpha bravo charlie/#/xdelta echo foxtrot"),
                ("a click left of a chart in a paragraph",new[]{first+line+bold},0,"svg",-1,"before","alpha bravo charliex/#/delta echo foxtrot"),
                ("a click right of the chart that ends a result",new[]{first+chart,second},0,"svg",-1,"after","alpha bravo charlie/#/x|delta echo foxtrot"),
                ("a click left of the chart that begins a result",new[]{middle+first},0,"svg",-1,"before","x/#/alpha bravo charlie"),
                ("a click right of the first of two charts",new[]{first+chart+chart},0,"svg",-1,"after","alpha bravo charlie/#/x/#"),
                ("a click right of a chart before a table",new[]{chart+table},0,"svg",-1,"after","#/x/VisitNumberBefore123456"),
                ("a click right of a chart in a line of text",new[]{"<p>alpha"+chart+"bravo</p>"},0,"svg",-1,"after","alpha#xbravo"),
                ("a click left of a chart in a line of text",new[]{"<p>alpha"+middle+"bravo</p>"},0,"svg",-1,"before","alphax#bravo"),
                ("a click right of the only chart",new[]{chart},0,"svg",-1,"after","#/x"),
                ("a click at the end of the text above",new[]{first+chart},0,"p",19,"","alpha bravo charliex/#"),
                ("a click in the margin beside the text above",new[]{first+chart},0,"p",19,"right","alpha bravo charliex/#"),
                ("a click at the start of the text below",new[]{first+chart+second},0,"p:last-child",0,"","alpha bravo charlie/#/xdelta echo foxtrot"),
                ("a click in the margin beside the text below",new[]{chart+second},0,"p",0,"left","#/xdelta echo foxtrot"),
                // Until 5.4.34 the letters went to the other end of the line, or nowhere, when the chart was at the edge of a line of text.
                ("a click right of the chart that ends a line of text",new[]{"<p>alpha"+chart+"</p>"+second},0,"svg",-1,"after","alpha#/xdelta echo foxtrot"),
                ("a click right of the chart that ends the only line",new[]{"<p>alpha"+chart+"</p>"},0,"svg",-1,"after","alpha#/x"),
                ("a click left of the chart that begins a line of text",new[]{first+"<p>"+middle+"bravo</p>"},0,"svg",-1,"before","alpha bravo charliex/#bravo"),
                ("a click left of the chart that begins the only line",new[]{"<p>"+middle+"bravo</p>"},0,"svg",-1,"before","x/#bravo"),
                ("a click right of the chart that ends the bold words of a line",new[]{"<p><b>alpha"+chart+"</b>bravo</p>"},0,"svg",-1,"after","alpha#xbravo"),
                ("a click right of the first of two charts in a line of text",new[]{"<p>alpha"+chart+chart+"</p>"},0,"svg",-1,"after","alpha##/x"),
                ("a click right of two charts alone in a line",new[]{"<p>"+chart+chart+"</p>"},0,"svg",-1,"after","##/x"),
                ("a click left of two charts alone in a line",new[]{"<p>"+middle+middle+"</p>"},0,"svg",-1,"before","x/##"),
                ("a click right of the chart that ends the heading",new[]{"<h2>alpha"+chart+"</h2>"+second},0,"svg",-1,"after","alpha#/xdelta echo foxtrot"),
                ("a click below the chart that ends the last line of text",new[]{"<p>alpha"+chart+"</p>"},0,"",-1,"below","alpha#/x"),
                ("a click above the chart that begins the first line of text",new[]{"<p>"+chart+"bravo</p>"},0,"",-1,"top","x/#bravo"),
                ("a click on the bullet of a chart",new[]{"<ul><li>"+chart+"alpha</li></ul>"},0,"li",-1,"bullet","x#alpha"),
                ("a click left of a chart alone in a quotation",new[]{"<blockquote>"+chart+"</blockquote>"},0,"blockquote",-1,"bullet","x/#"),
                ("a click above two charts alone in a list item",new[]{"<ul><li>"+chart+chart+"</li></ul>"},0,"",-1,"top","x##"),
                // Beside a table the click is for the cell at its edge, not for the chart in the cell behind it.
                ("a click right of a table with a chart in its first cell",new[]{"<table><tbody><tr><td>"+chart+"</td><td>echo</td></tr></tbody></table>"},0,"td:last-child",-1,"right","#echo/x"),
                ("a click right of a table with a chart in its last cell",new[]{"<table><tbody><tr><td>echo</td><td>"+chart+"</td></tr></tbody></table>"},0,"td:last-child",-1,"right","echo#x"),
                // Text beside a chart, as in the columns of an imported report: the caret stays where it was put.
                ("a click on text at the height of a chart",new[]{"<div>alpha bravo<div style='float:right;width:200px'>"+chart+"</div></div>"},0,"div",6,"","alpha xbravo#"),
                ("a click in the margin beside the bullet of a chart",new[]{"<ul><li>"+chart+"alpha</li></ul>"},0,"li",-1,"left","x#alpha"),
            };
            foreach(bool resized in new[]{false,true})
                foreach(var c in cases)
                {
                    if(resized&&c.html[0].StartsWith("<table"))continue; // A chart is no wider than its cell.
                    await Load(c.html);
                    if(resized){
                        var marker=await At(c.entry,".report-chart-resize");await Drag(marker,(marker.x+44,marker.y+22));
                        await Expect("the marker's drag makes the chart larger",await True("cm.root.querySelector('svg').getBoundingClientRect().width>150"));
                        baseline=(await view.CallAsync("snapshot")).GetRawText();
                    } else await Click(await At(c.entry,"svg"));
                    await Free((resized?"a drag of the marker and ":"")+c.name,await At(c.entry,c.where,c.offset,c.side),c.typed);
                }
            // A double click where there is no word, or three clicks. Until 5.4.34 the browser then selected up to a place inside the chart, and lost the letters.
            foreach(var (name,html,where,offset,side,count,typed) in new[]
            {
                ("two clicks in the margin beside a chart",first+chart+second,"svg",-1,"left",2,"alpha bravo charliex/#/delta echo foxtrot"),
                ("two clicks right of a chart",first+chart+second,"svg",-1,"after",2,"alpha bravo charlie/#/xdelta echo foxtrot"),
                ("three clicks below the chart that ends the report",first+chart,"",-1,"below",3,"alpha bravo charlie/#/x"),
                ("two clicks in the margin beside a line of text",first+chart,"p",0,"left",2,"xalpha bravo charlie/#"),
                ("two clicks in the right margin above a chart",first+chart+second,"p",19,"right",2,"alpha bravo charliex/#/delta echo foxtrot"),
                ("two clicks at the end of the text above a chart",first+chart+second,"p",19,"end",2,"alpha bravo charliex/#/delta echo foxtrot"),
                ("three clicks at the end of the text above a chart",first+chart+second,"p",19,"end",3,"x/#/delta echo foxtrot"),
                ("two clicks on a word above a chart",first+chart+second,"p",8,"",2,"alpha xcharlie/#/delta echo foxtrot"),
                ("three clicks on an item above its own list","<ul><li>one<ul><li>"+chart+"two</li></ul></li></ul>"+second,"li",3,"end",3,"x#two/delta echo foxtrot"),
            })
            {
                await Load(html);await Click(await At(0,where,offset,side),count);await Unchanged(name);
                await Type();var actual=(await Js("cm.lines()")).GetString();
                await Expect("typing after "+name,actual==typed,actual+" wanted "+typed);
            }
            // Two clicks after the last line of a result, or three in it. Until 5.4.34 the next letter took the first line of the next result with it.
            foreach(var (name,count,typed) in new[]{("two clicks at the end of a result",2,"alpha bravo charliex|delta echo foxtrot"),("three clicks at the end of a result",3,"x|delta echo foxtrot")})
            {
                await Load(first,second);await Click(await At(0,"p",19,"end"),count);await Unchanged(name);
                await Type();var actual=(await Js("cm.lines()")).GetString();
                await Expect("typing after "+name,actual==typed,actual+" wanted "+typed);
            }
            // Beside a chart that is not selected the click does the same. A second click there opens no second line.
            await Load(first+chart,second);await Click(await At(0,"svg",-1,"after"));await Click(await At(0,"svg",-1,"after"));await Click(await At(0,"svg",-1,"after"),2);
            await Expect("clicks beside a chart that is not selected",await True("cm.free()&&cm.lines()==='alpha bravo charlie/#/|delta echo foxtrot'"),(await Js("cm.lines()")).GetRawText());
            await Unchanged("clicks beside a chart that is not selected");
            await Click(await At(1,"p",5));await Expect("the opened line goes when the caret leaves it",await True("cm.lines()==='alpha bravo charlie/#|delta echo foxtrot'"));
            // A drag that starts there does not take the chart along, as it did.
            await Load(first+chart+second);await Drag(await At(0,"svg",-1,"after"),await At(0,"p",6));await Unchanged("a drag from beside a chart");
            // The width box of the toolbar has the keyboard when the click comes.
            await Load(first+chart+second);await Click(await At(0,"svg"));await Js("document.querySelector('[data-format=\"pictureWidth\"]').focus()");
            await Expect("the width box belongs to the selected chart",await True("!document.querySelector('.report-picture-tools').hidden&&document.activeElement.dataset.format==='pictureWidth'"));
            await Click(await At(0,"p",19));await Expect("a click at the text above from the width box",await True("cm.free()&&document.activeElement===cm.root"));await Type();
            await Expect("typing after the width box",await True("cm.lines()==='alpha bravo charliex/#/delta echo foxtrot'"),(await Js("cm.lines()")).GetRawText());
            // The Tab key gives the chart's frame the keyboard.
            await Load(first+chart+second);await Js("cm.root.querySelector('.report-media').focus()");await Click(await At(0,"svg",-1,"after"));
            await Expect("a click beside a chart with the keyboard",await True("cm.free()&&document.activeElement===cm.root"));
            // In a larger selection a click beside the chart puts the caret there too.
            await Load("<h1>Title</h1>"+first+chart+second);await Click(await At(0,"h1",2));
            await Expect("a click on the heading selects the result with its chart",await True("cm.root.querySelectorAll('.report-media-selected').length===1&&!getSelection().isCollapsed"));
            await Click(await At(0,"svg",-1,"after"));await Expect("a click beside the chart of a selected result",await True("cm.free()"));await Unchanged("a click beside the chart of a selected result");
            // All of a report without any text.
            await Load(chart,chart);await view.CallAsync("selectAll");await Task.Delay(28);
            await Expect("two charts are selected",await True("cm.root.querySelectorAll('.report-media-selected').length===2"));
            await Click(await At(1,"",-1,"below"));await Expect("a click below lets go of both charts",await True("cm.free()"));
            // A click on the chart itself, also one from assistive technology on its frame, selects it.
            await Load(first+chart+second);await Js("cm.root.querySelector('.report-media').click()");await Task.Delay(28);
            await Expect("an assistive click on the frame selects the chart",await True("cm.chosen()"));
            await Load("<h2>alpha"+chart+"</h2>"+second);await Js("cm.root.querySelector('.report-media').click()");await Task.Delay(28);
            await Expect("an assistive click on the frame of a chart in the heading selects the chart, not the result",await True("cm.chosen()"));
            await Load(first+chart+second);await Js("cm.root.querySelector('.report-media').click()");await Task.Delay(28);
            await Click(await At(0,"svg",-1,"after"));await Click(await At(0,"svg"));await Expect("a click on the chart selects it again",await True("cm.chosen()"));
            // The toolbar works on the selected chart, so a press there keeps it.
            async Task<(double x,double y)> Tool(string selector)
            {
                var p=await Js("(()=>{const b=document.querySelector('#report-toolbar "+selector+"')?.getBoundingClientRect();return b?.width?[b.x+b.width/2,b.y+b.height/2]:null})()");
                return p.ValueKind==JsonValueKind.Array?(p[0].GetDouble(),p[1].GetDouble()):throw new Exception("The toolbar shows no "+selector);
            }
            await Load(first+chart+second);await Click(await At(0,"svg"));await Click(await Tool("[data-format=\"pictureWidth\"]"));
            await Expect("a click into the width box",await True("!document.querySelector('.report-picture-tools').hidden&&document.activeElement.dataset.format==='pictureWidth'"));
            await Input("dispatchKeyEvent",new{type="keyDown",key="Enter",code="Enter",windowsVirtualKeyCode=13,text="\r",unmodifiedText="\r"});
            await Input("dispatchKeyEvent",new{type="keyUp",key="Enter",code="Enter",windowsVirtualKeyCode=13});await Task.Delay(28);
            await Expect("Return in the width box goes back to the selected chart",await True("cm.chosen()"));
            await Click(await Tool("[aria-controls=\"report-more-tools\"]"));await Click(await Tool("[data-command=\"justifyCenter\"]"));
            await Expect("the toolbar centres the selected chart",await True("cm.chosen()&&cm.root.querySelector('svg').getBoundingClientRect().left>cm.root.querySelector('.report-media').getBoundingClientRect().left+100"));
            await Click(await At(0,"svg",-1,"before"));await Expect("a click left of the centred chart lets go of it",await True("cm.free()"));
            await Type();await Expect("typing left of the centred chart",await True("cm.lines()==='alpha bravo charliex/#/delta echo foxtrot'"),(await Js("cm.lines()")).GetRawText());
            await Js("dispatchEvent(new Event('blur'))");
        }
        // What is typed over a selection made with the mouse. Until 5.4.34 the letters were lost if the selection ended on a chart, and could go
        // into another line, or below the table. A drag that began on the page around the report selected nothing in it.
        async Task SelectedWithTheMouse()
        {
            const string table="<table><tbody><tr><td>one</td><td>two</td></tr></tbody></table>", golf="<p>golf hotel</p>", last="p:last-of-type";
            var three=first+chart+second;
            var cases=new (string name,string[] html,(int i,string sel,int n,string side) from,(int i,string sel,int n,string side) to,string selected,string way,string typed)[]
            {
                ("from the text above a chart to the chart",new[]{three},(0,"p",6,""),(0,"svg",-1,""),"bravo charlie","","alpha x/#/delta echo foxtrot"),
                ("from the text below a chart to the chart",new[]{three},(0,last,5,""),(0,"svg",-1,""),"delta","","alpha bravo charlie/#/x echo foxtrot"),
                ("from the text above a chart to the chart, without a key",new[]{three},(0,"p",6,""),(0,"svg",-1,""),"bravo charlie","text","alpha x/#/delta echo foxtrot"),
                ("from the text above a chart to the chart, then Return",new[]{three},(0,"p",6,""),(0,"svg",-1,""),"bravo charlie","Enter","alpha /x/#/delta echo foxtrot"),
                ("from the text above a chart to the text below it",new[]{three},(0,"p",6,""),(0,last,6,""),"bravo charlie delta","","alpha xecho foxtrot"),
                ("from the text of a result to a chart in the next",new[]{first,chart+second},(0,"p",6,""),(1,"svg",-1,""),"bravo charlie","","alpha x|#/delta echo foxtrot"),
                ("from the left margin",new[]{three},(0,"p",0,"left"),(0,"p",5,""),"alpha","","x bravo charlie/#/delta echo foxtrot"),
                ("from the right margin",new[]{three},(0,"p",19,"right"),(0,"p",12,""),"charlie","","alpha bravo x/#/delta echo foxtrot"),
                ("from below the report",new[]{three},(-1,"",-1,"below"),(0,last,6,""),"echo foxtrot","","alpha bravo charlie/#/delta x"),
                ("from a table cell to the page beside it",new[]{table+second},(0,"td:last-child",0,""),(0,"td:last-child",3,"right"),"two","","onex/delta echo foxtrot"),
                ("of a whole line, then Delete",new[]{three},(0,"p",0,""),(0,"p",19,""),"alpha bravo charlie","Delete","x/#/delta echo foxtrot"),
                ("of the last line of a result, then Delete",new[]{first+golf,second},(0,last,0,""),(0,last,10,""),"golf hotel","Delete","alpha bravo charlie/x|delta echo foxtrot"),
                ("of a word in a line, then Delete",new[]{first+golf},(0,"p",6,""),(0,"p",11,""),"bravo","Delete","alpha x charlie/golf hotel"),
                ("of the last word of a line, then Backspace",new[]{first+golf},(0,"p",12,""),(0,"p",19,""),"charlie","Backspace","alpha bravo x/golf hotel"),
                ("of the first word of a line, then Delete",new[]{first+golf},(0,"p",0,""),(0,"p",5,""),"alpha","Delete","x bravo charlie/golf hotel"),
                ("of a line within a result, then Backspace",new[]{first+golf+second},(0,"p:nth-of-type(2)",0,""),(0,"p:nth-of-type(2)",10,""),"golf hotel","Backspace","alpha bravo charlie/x/delta echo foxtrot"),
            };
            foreach(var c in cases)
            {
                var name="a selection "+c.name;await Load(c.html);
                await Drag(await At(c.from.i,c.from.sel,c.from.n,c.from.side),await At(c.to.i,c.to.sel,c.to.n,c.to.side));await Selection(name,c.selected);
                if(c.way=="Enter")await Key("Enter",13);else if(c.way=="Backspace")await Key("Backspace",8);else if(c.way=="Delete")await Key("Delete",46);
                if(c.way=="text")await Input("insertText",new{text="x"});else await Type();
                await Task.Delay(28);var actual=(await Js("cm.lines()")).GetString();
                await Expect("typing over "+name,actual==c.typed,actual+" wanted "+c.typed);
            }
            // A line without text goes when the caret leaves it, and Undo brings its text back. An item of a list stays.
            await Load(first+golf,second);await Drag(await At(0,last,0),await At(0,last,10));await Key("Delete",46);await Click(await At(1,"p",5));
            var left=(await Js("cm.lines()")).GetString();await Expect("an emptied line goes when the caret leaves it",left=="alpha bravo charlie|delta echo foxtrot",left);
            await Js("StatsDirectReportEditor.command('undo')");await Task.Delay(28);
            left=(await Js("cm.lines()")).GetString();await Expect("Undo brings the text of an emptied line back",left=="alpha bravo charlie/golf hotel|delta echo foxtrot",left);
            await Load("<ul><li>one</li><li>"+chart+"</li><li>two</li></ul>",second);await Click(await At(0,"svg"));await Key("Backspace",8);await Type();await Task.Delay(28);
            left=(await Js("[...cm.root.querySelectorAll('li')].map(li=>li.textContent).join('/')")).GetString();await Expect("letters in an item that lost its only chart",left=="one/x/two",left);
        }
        // The last text beside a chart in its line is deleted: the next letters take its place. Until 5.4.34 the row was gone, and they went into
        // the line before, or into another result. And Delete with only a line break or an empty line before a chart: until 5.4.34 the chart went
        // too, and the line below it moved up.
        async Task RowsBesideCharts()
        {
            const string alpha="<p>alpha</p>", own="<p>"+chart+"</p>", gap="<p><br></p>", golf="<p>golf hotel</p>";
            foreach(var (name,html,from,to,back,keys,typed) in new (string,string[],string,string,bool,string,string)[]
            {
                ("the text before the chart that ends the first line",new[]{"<p>alpha bravo"+chart+"</p>"+second},"alpha","bravo",false,"Backspace x","x#/delta echo foxtrot"),
                ("the text before the chart that ends a line",new[]{golf,"<p>alpha"+chart+"</p>",second},"alpha","alpha",false,"Delete x","golf hotel|x#|delta echo foxtrot"),
                ("the text after the chart that begins a line",new[]{golf,own.Replace("</p>","bravo</p>"),second},"bravo","bravo",false,"Delete x","golf hotel|#x|delta echo foxtrot"),
                ("the text between two charts",new[]{golf,"<p>"+chart+"alpha"+chart+"</p>",second},"alpha","alpha",false,"Backspace x","golf hotel|#x#|delta echo foxtrot"),
                ("the text between two charts, without a key",new[]{golf,"<p>"+chart+"alpha"+chart+"</p>",second},"alpha","alpha",false,"Backspace text","golf hotel|#x#|delta echo foxtrot"),
                ("the text beside a chart in a heading",new[]{golf,"<h2>title</h2><h2>alpha"+chart+"</h2>",second},"alpha","alpha",false,"Delete x","golf hotel|title/x#|delta echo foxtrot"),
                ("the text beside a chart in a quotation",new[]{golf,"<blockquote>alpha"+chart+"</blockquote>",second},"alpha","alpha",false,"Delete x","golf hotel|x#|delta echo foxtrot"),
                ("the text beside a chart in an item",new[]{golf,"<ul><li>alpha"+chart+"</li><li>two</li></ul>",second},"alpha","alpha",false,"Delete x","golf hotel|x#two|delta echo foxtrot"),
                ("the text beside a chart in a cell",new[]{golf,"<table><tbody><tr><td>"+chart+"alpha</td><td>two</td></tr></tbody></table>",second},"alpha","alpha",false,"Delete x","golf hotel|#xtwo|delta echo foxtrot"),
                ("the text of an item above its own list",new[]{golf,"<ul><li>one<ul><li>"+chart+"two</li></ul></li></ul>",second},"one","one",false,"Delete x","golf hotel|x#two|delta echo foxtrot"),
                ("the text of an item above its own list, typed over",new[]{golf,"<ul><li>one<ul><li>"+chart+"two</li></ul></li></ul>",second},"one","one",false,"x","golf hotel|x#two|delta echo foxtrot"),
                ("the text before a chart, then Return",new[]{golf,"<p>alpha"+chart+"bravo</p>",second},"alpha","alpha",false,"Delete Enter x","golf hotel|/x#bravo|delta echo foxtrot"),
                ("the text before a chart, then Delete again",new[]{golf,"<p>alpha"+chart+"bravo</p>",second},"alpha","alpha",false,"Delete Delete x","golf hotel|xbravo|delta echo foxtrot"),
                ("the text after a chart, then Backspace again",new[]{golf,"<p>alpha"+chart+"bravo</p>",second},"bravo","bravo",false,"Delete Backspace x","golf hotel|alphax|delta echo foxtrot"),
                ("the text before a chart, then Undo",new[]{golf,"<p>alpha"+chart+"</p>",second},"alpha","alpha",false,"Delete undo","golf hotel|alpha#|delta echo foxtrot"),
                ("the text before a chart and typing, then Undo",new[]{golf,"<p>alpha"+chart+"</p>",second},"alpha","alpha",false,"Delete x undo undo","golf hotel|alpha#|delta echo foxtrot"),
                ("from the text after a chart into the next line",new[]{golf,"<p>"+chart+"bravo</p>"+second},"bravo","delta",false,"x","golf hotel|#x/ echo foxtrot"),
                ("from the text after a chart into the next line, made upwards",new[]{golf,"<p>"+chart+"bravo</p>"+second},"bravo","delta",true,"Delete x","golf hotel|#x/ echo foxtrot"),
                ("from the text after a chart into the next result",new[]{golf,"<p>"+chart+"bravo</p>",second},"bravo","delta",true,"Delete x","golf hotel|#x| echo foxtrot"),
                ("loose text beside a chart",new[]{golf,chart+"bravo",second},"bravo","bravo",false,"x","golf hotel|#/x|delta echo foxtrot"),
                // Two keys one after another, also where there is no other text in the report.
                ("the title of a report of charts, then Backspace again",new[]{"<h1>alpha</h1>"+own},"alpha","alpha",false,"Backspace Backspace x","x/#"),
                ("the only text of a report of charts, then a word key",new[]{"<p>alpha"+chart+"</p>",own},"alpha","alpha",false,"Backspace Ctrl+Backspace x","x#|#"),
                ("the only text of a report of charts, in an item, then Backspace again",new[]{"<ul><li>alpha"+chart+"</li></ul>"},"alpha","alpha",false,"Backspace Backspace x","x#"),
                ("the line between two charts, then Backspace again",new[]{own+alpha+own},"alpha","alpha",false,"Backspace Backspace x","x/#"),
                ("the text between two charts, then Backspace again",new[]{"<p>"+chart+"alpha"+chart+"</p>"},"alpha","alpha",false,"Backspace Backspace x","x#"),
                ("the text between two charts in an item, then Backspace again",new[]{golf,"<ul><li>"+chart+"alpha"+chart+"</li></ul>"},"alpha","alpha",false,"Backspace Backspace x","golf hotel|x#"),
                ("the text above a line break and a chart, then Delete",new[]{"<p>alpha<br>"+chart+"</p>"},"alpha","alpha",false,"Backspace Delete x","x/#"),
                ("the text of two lines, then a letter",new[]{alpha+golf+own},"alpha","hotel",false,"Backspace x","x/#"),
            })
            {
                await Load(html);await Js($"cm.pick('{from}','{to}',{(back?"true":"false")})");await Task.Delay(28);await Keys(keys);
                var actual=(await Js("cm.lines()")).GetString();await Expect("the selection of "+name+", "+keys,actual==typed,actual+" wanted "+typed);
            }
            // Nothing of the row that waited for letters is left in the document, and bold words stay bold.
            async Task<string> Saved(int i)=>(await view.CallAsync("snapshot")).GetProperty("entries")[i].GetProperty("html").GetString();
            await Load(golf,"<p>alpha"+chart+"</p>",second);await Js("cm.pick('alpha','alpha')");await Task.Delay(28);await Keys("Delete");
            await Expect("the empty row beside a chart holds the caret",await True("!!cm.root.querySelector('br[data-report-caret]')"));
            string html1=await Saved(1);await Expect("the empty row beside a chart is not saved",!html1.Contains("<br")&&!html1.Contains("report-caret"),"a line break was saved");
            await Click(await At(2,"p",5));await Expect("the empty row beside a chart goes with the caret",await True("!cm.root.querySelector('br,[data-report-caret]')"));
            await Load(golf,"<p><b>alpha"+chart+"</b> bravo</p>",second);await Js("cm.pick('alpha','alpha')");await Task.Delay(28);await Keys("Delete x");
            await Expect("bold words typed again beside a chart stay bold",await True("cm.root.querySelector('b')?.textContent.startsWith('x')&&!cm.root.querySelector('br')"),(await Js("cm.lines()")).GetString());

            // One line at a time waits for letters, and what is typed there is saved and exported.
            await Load(own+alpha+own);await Js("cm.pick('alpha','alpha')");await Task.Delay(28);await Keys("Backspace Backspace");
            await Expect("one line waits for letters",await True("cm.root.querySelectorAll('[data-report-caret]').length===1"),(await Js("cm.lines()")).GetString());
            await Keys("x");await Expect("a line with letters does not wait any more",await True("!cm.root.querySelector('[data-report-caret]')"));
            string exported=(await view.CallAsync("export",new{format="html",title="Rows"})).GetProperty("content").GetString();
            await Expect("letters typed in a line that waited are saved and exported",(await Saved(0)).Contains(">x<")&&exported.Contains(">x<"),await Saved(0));

            // A line that is selected up to the chart above it, behind the chart or in its frame: the letters take the place of the line. The chart is not
            // highlighted then and stays.
            foreach(var (name,html,keys,typed) in new (string,string[],string,string)[]
            {
                ("the last line",new[]{golf,own+alpha},"x","golf hotel|#/x"),
                ("the last line, without a key",new[]{golf,own+alpha},"text","golf hotel|#/x"),
                ("the last line, then Return",new[]{golf,own+alpha},"Enter x","golf hotel|#//x"),
                ("the last line, then Backspace",new[]{golf,own+alpha},"Backspace x","golf hotel|#/x"),
                ("the line between two charts",new[]{own+alpha+own},"x","#/x/#"),
                ("the line between two charts, then Delete",new[]{own+alpha+own},"Delete x","#/x/#"),
                ("an item",new[]{"<ul><li>"+chart+"</li><li>alpha</li></ul>"+second},"x","#x/delta echo foxtrot"),
            })
                foreach(bool frame in new[]{false,true})
                {
                    if(frame&&!keys.StartsWith("x")&&keys[0]!='t'&&keys[0]!='E')continue; // Delete takes the chart along there.
                    await Load(html);
                    await Js("(()=>{const m=cm.root.querySelector('.report-media'),w=document.createTreeWalker(cm.root,4);let t;while((t=w.nextNode())&&!t.data.includes('alpha'));getSelection().setBaseAndExtent(t,t.length,"+
                        (frame?"m,m.childNodes.length":"m.parentNode,[...m.parentNode.childNodes].indexOf(m)+1")+")})()");
                    await Task.Delay(28);await Keys(keys);
                    var actual=(await Js("cm.lines()")).GetString();
                    await Expect($"{name} selected up to the chart above it{(frame?", into its frame":"")}, {keys}",actual==typed&&await True("!cm.root.querySelector('p:empty')"),actual+" wanted "+typed);
                }
            // A selection from the start of one result into the next one: that result goes, and what is typed stays in the line where the selection ended.
            foreach(var (name,html,typed) in new (string,string[],string)[]
            {
                ("with a line below it",new[]{golf,"<h1>Next</h1>"+alpha+"<p>bravo</p>",second},"x/bravo|delta echo foxtrot"),
                ("with nothing else in the result",new[]{golf,alpha,second},"x|delta echo foxtrot"),
                ("with a chart below it",new[]{golf,alpha+own,second},"x/#|delta echo foxtrot"),
                ("with a chart in the line",new[]{golf,"<p>alpha"+chart+"</p>",second},"x#|delta echo foxtrot"),
            })
            {
                await Load(html);
                await Js("(()=>{const e=cm.root.querySelector('.report-entry'),w=document.createTreeWalker(cm.root,4);let t;while((t=w.nextNode())&&!t.data.includes('alpha'));getSelection().setBaseAndExtent(e,0,t,t.length)})()");
                await Task.Delay(28);await Keys("Backspace x");
                var actual=(await Js("cm.lines()")).GetString();
                await Expect("from the start of a result into the line of the next one, "+name,actual==typed&&await True("!cm.root.querySelector('p:empty')"),actual+" wanted "+typed);
            }
            // Left of the first chart of a report without text there is nothing to delete.
            foreach(string keys in new[]{"Backspace","Backspace Backspace","Ctrl+Backspace"})
            {
                await Load(own+own);
                var p=await Js("(()=>{const b=cm.root.querySelector('svg').getBoundingClientRect();return [cm.root.querySelector('.report-entry').getBoundingClientRect().left-6,b.top+30]})()");
                await Click((p[0].GetDouble(),p[1].GetDouble()));await Keys(keys);
                await Expect("left of the first chart of a report without text, "+keys,await True("cm.root.querySelectorAll('.report-media').length===2"),(await Js("cm.lines()")).GetString());
                await Keys("x");var actual=(await Js("cm.lines()")).GetString();await Expect("a letter left of the first chart after "+keys,actual=="x/#/#",actual);
            }

            foreach(var (name,html,place,keys,typed) in new (string,string[],string,string,string)[]
            {
                ("in the empty line above a chart",new[]{alpha+gap+own+second},"cm.put('p:nth-of-type(2)')","Delete","alpha/#/delta echo foxtrot"),
                ("in the empty line above a chart, twice",new[]{alpha+gap+own+second},"cm.put('p:nth-of-type(2)')","Delete Delete x","alpha/x/delta echo foxtrot"),
                ("in the empty line above a chart, then Undo",new[]{alpha+gap+own+second},"cm.put('p:nth-of-type(2)')","Delete undo","alpha//#/delta echo foxtrot"),
                ("in the empty line above the chart that ends a result",new[]{alpha+gap+own,second},"cm.put('p:nth-of-type(2)')","Delete","alpha/#|delta echo foxtrot"),
                ("in the empty first line above a chart, then a letter",new[]{gap+own+second},"cm.put('p')","Delete x","x/#/delta echo foxtrot"),
                ("in the empty last line of a result above a chart",new[]{alpha+gap,own+second},"cm.put('p:nth-of-type(2)')","Delete","alpha|#/delta echo foxtrot"),
                ("in the empty item above a chart",new[]{"<ul><li><br></li><li>"+chart+"</li></ul>"+second},"cm.put('li')","Delete","#/delta echo foxtrot"),
                ("at the line break before a chart",new[]{"<p>alpha<br>"+chart+"bravo</p>"+second},"cm.put('p',1)","Delete x","alphax#bravo/delta echo foxtrot"),
                ("at the line break before two charts",new[]{"<p><br>"+chart+chart+"</p>"+second},"cm.put('p')","Delete","##/delta echo foxtrot"),
                ("in the empty line above a chart, with Ctrl",new[]{alpha+gap+own+second},"cm.put('p:nth-of-type(2)')","Ctrl+Delete","alpha/#/delta echo foxtrot"),
                ("at the end of the line above a chart, with Ctrl",new[]{alpha+own+second},"cm.put('p',1)","Ctrl+Delete","alpha//delta echo foxtrot"),
                ("at the start of the line below a chart, with Ctrl",new[]{alpha+own+second},"cm.put('p:nth-of-type(3)')","Ctrl+Backspace","alpha//delta echo foxtrot"),
                ("in an empty line above text",new[]{alpha+gap+second},"cm.put('p:nth-of-type(2)')","Delete","alpha/delta echo foxtrot"),
                ("in the first of two empty lines above a chart, with Ctrl",new[]{alpha+gap+gap+own+second},"cm.put('p:nth-of-type(2)')","Ctrl+Delete","alpha//#/delta echo foxtrot"),
                ("in the second of two empty lines below a chart, with Ctrl",new[]{alpha+own+gap+gap+second},"cm.put('p:nth-of-type(4)')","Ctrl+Backspace","alpha/#//delta echo foxtrot"),
                ("below a ruled line under a chart, with Ctrl",new[]{alpha+own+"<hr>"+second},"cm.put('p:nth-of-type(3)')","Ctrl+Backspace","alpha/#/delta echo foxtrot"),
                ("in the empty line above a table that begins with a chart, with Ctrl",new[]{alpha+gap+"<table><tbody><tr><td>"+chart+"</td><td>bravo</td></tr></tbody></table>"+second},"cm.put('p:nth-of-type(2)')","Ctrl+Delete","alpha/#bravo/delta echo foxtrot"),
                ("with a space before the chart, with Ctrl",new[]{"<p>alpha "+chart+" bravo</p>"+second},"cm.pick('alpha','alpha');getSelection().collapseToEnd()","Ctrl+Delete x","alphax  bravo/delta echo foxtrot"),
                ("with a space after the chart, with Ctrl",new[]{"<p>alpha "+chart+" bravo</p>"+second},"cm.pick('bravo','bravo');getSelection().collapseToStart()","Ctrl+Backspace x","alpha xbravo/delta echo foxtrot"),
                ("the last word before a chart in a span",new[]{golf,"<p>alpha<span>"+chart+"</span>bravo</p>",second},"cm.pick('alpha','alpha');getSelection().collapseToEnd()","Ctrl+Backspace x","golf hotel|x#bravo|delta echo foxtrot"),
                ("the last letter before a chart in a span",new[]{golf,"<p>a<span>"+chart+"</span>bravo</p>",second},"cm.pick('a','a');getSelection().collapseToEnd()","Backspace x","golf hotel|x#bravo|delta echo foxtrot"),
                ("before the first chart of a report without text",new[]{own+own},"cm.put('p')","Backspace","#/#"),
                ("in an empty line above one without a row, then a chart",new[]{alpha+own+gap+"<p></p>"+own},"cm.put('p:nth-of-type(3)')","Delete x","alpha/#/x/#"),
                ("in an empty cell beside a chart",new[]{"<table><tbody><tr><td><br></td><td>"+chart+"</td></tr></tbody></table>"+second},"cm.put('td')","Delete","#/delta echo foxtrot"),
            })
            {
                await Load(html);await Js(place);await Task.Delay(28);await Keys(keys);
                var actual=(await Js("cm.lines()")).GetString();await Expect("Delete "+name+", "+keys,actual==typed,actual+" wanted "+typed);
            }
        }
        // A chart selected beside other charts, with no text directly beside it. Until 5.4.34 the letters typed then were lost in a line of text, and
        // once another window had been used the browser put its caret at the start of the report, where the next key acted.
        async Task ChosenBesideCharts()
        {
            async Task<bool> PageHasKeyboard(bool wanted)
            {
                for(int i=0;i<60;i++){if(await True("document.hasFocus()")==wanted)return true;await Task.Delay(25);}
                return false;
            }
            const string own="<p>"+chart+"</p>", alpha="<p>alpha</p>";
            var cases=new (string name,string[] html,int chart,string way,string typed)[]
            {
                ("the first of two charts that end a line",new[]{"<p>alpha"+chart+chart+"</p>"},0,"","alphax##"),
                ("the second of two charts that end a line",new[]{"<p>alpha"+chart+chart+"</p>"},1,"","alphax##"),
                ("the first of two charts that begin a line",new[]{alpha+"<p>"+chart+chart+"bravo</p>"},0,"","alpha/##xbravo"),
                ("the second of two charts within a line",new[]{"<p>alpha"+chart+chart+"bravo</p>"},1,"","alpha##xbravo"),
                ("the first of two charts alone in a line",new[]{alpha+"<p>"+chart+chart+"</p>"+second},0,"","alpha/##/x/delta echo foxtrot"),
                ("the second of two charts alone in a line",new[]{alpha+"<p>"+chart+chart+"</p>"},1,"","alpha/##/x"),
                ("the first of two charts alone in a heading",new[]{"<h1>"+chart+chart+"</h1>"+second},0,"","##/x/delta echo foxtrot"),
                ("a chart before a line break",new[]{alpha+"<p>"+chart+"<br>bravo</p>"},0,"","alpha/#xbravo"),
                ("the second chart of its own",new[]{first,alpha+own+own},1,"","alpha bravo charlie|alpha/#/#/x"),
                ("the first of two charts within a line, then Return",new[]{"<p>alpha"+chart+chart+"bravo</p>"},0,"Enter","alpha#/x/#bravo"),
                ("the first of two charts alone in a line, then Return",new[]{alpha+"<p>"+chart+chart+"</p>"},0,"Enter","alpha/#/x/#"),
                ("the middle one of three charts alone in a line, then Backspace",new[]{alpha+"<p>"+chart+chart+chart+"</p>"},1,"Backspace","alpha/##/x"),
                ("the second of two charts, in bold, then Delete",new[]{"<p>alpha"+chart+"<b>"+chart+"</b></p>"},1,"Delete","alpha#/x"),
                ("the first chart of its own, then Delete",new[]{own+own},0,"Delete","x/#"),
                ("the second chart of its own, then Delete",new[]{first,alpha+own+own},1,"Delete","alpha bravo charlie|alpha/#/x"),
                ("the first of two charts alone in a line, without a key",new[]{alpha+"<p>"+chart+chart+"</p>"},0,"text","alpha/##/x"),
                ("the second chart of its own, without a key",new[]{first,alpha+own+own},1,"text","alpha bravo charlie|alpha/#/#/x"),
                ("the second chart of its own after another window",new[]{first,alpha+own+own},1,"away","alpha bravo charlie|alpha/#/#/x"),
                ("the second chart of its own after another window, then Delete",new[]{first,alpha+own+own},1,"away Delete","alpha bravo charlie|alpha/#/x"),
                ("the second of two charts that end a line after another window, then Delete",new[]{"<p>alpha"+chart+chart+"</p>"},1,"away Delete","alpha#/x"),
            };
            using var other=new TextBox();view.FindForm().Controls.Add(other);
            view.Browser.Focus();bool keyboard=await PageHasKeyboard(true);
            if(!keyboard)Console.WriteLine("NOT TESTED: the page has no keyboard here, so another window cannot take it.");
            foreach(var c in cases)
            {
                if(c.way.StartsWith("away")&&!keyboard)continue;
                await Load(c.html);
                var p=await Js($"(()=>{{const b=cm.root.querySelectorAll('.report-media')[{c.chart}].querySelector('svg').getBoundingClientRect();return [b.x+b.width/2,b.y+b.height/2]}})()");
                await Click((p[0].GetDouble(),p[1].GetDouble()));await Unchanged("a click on "+c.name);
                if(c.way.StartsWith("away")){
                    other.Focus();if(!await PageHasKeyboard(false))throw new Exception("The page kept the keyboard.");
                    view.Browser.Focus();if(!await PageHasKeyboard(true))throw new Exception("The page did not take the keyboard again.");
                    await Task.Delay(60);await Expect(c.name+" is still selected",await True("cm.chosen()"));
                }
                if(c.way.Contains("Enter"))await Key("Enter",13);else if(c.way.Contains("Backspace"))await Key("Backspace",8);else if(c.way.Contains("Delete"))await Key("Delete",46);
                if(c.way=="text")await Input("insertText",new{text="x"});else await Type();
                await Task.Delay(28);var actual=(await Js("cm.lines()")).GetString();
                await Expect("typing on "+c.name,actual==c.typed,actual+" wanted "+c.typed);
            }
            view.FindForm().Controls.Remove(other);view.Browser.Focus();
        }
        foreach(double zoom in new[]{1d,0.80,1.50})
        {
            label=$"zoom {zoom:0.00}";
            factor=1;view.Browser.ZoomFactor=zoom;await Task.Delay(85);
            await Pointer("mouseMoved",(175,95));await Pointer("mouseMoved",(240,140));await Task.Delay(16);
            var origin=await Js("cm.last");
            if(origin.ValueKind!=JsonValueKind.Array || !origin[2].GetBoolean())throw new Exception("No trusted mouse movement.");
            double ratio=240.0/origin[0].GetDouble();
            factor=Math.Abs(ratio-zoom)<0.02?zoom:Math.Abs(ratio-1)<0.02?1:ratio;
            await Pointer("mouseMoved",(220,180));await Task.Delay(20);
            await Expect("trusted coordinates",await True("cm.last[2]&&Math.abs(cm.last[0]-220)<2&&Math.abs(cm.last[1]-180)<2"),(await Js("cm.last")).GetRawText());

            await Load(first,second);
            await Drag(await At(0,"p",6),await At(0,"p",11));
            await Selection("drag within text","bravo");await Typed("replace selection","alpha x charlie|delta echo foxtrot");
            await Load(first,second);await Drag(await At(1,"p",5),await At(0,"p",12));await Selection("drag backwards across results","charlie delta");
            await Load(first,second);await Drag(await At(0,"p",6),await At(1,"p",6,"below"));
            await Selection("drag below report");
            await Load(first,second);await Drag(await At(0,"p",6),await At(1,"p",18,"below"));
            await Selection("drag below end at right edge","bravo charlie delta echo foxtrot");
            foreach(var side in new[]{"left","right"}){
                await Load(first,second);await Drag(await At(0,"p",8,side),await At(0,"p",8));
                await Selection("drag from "+side+" margin");
                await Load(first,second);await Drag(await At(0,"p",8),await At(0,"p",8,side));
                await Selection("drag to "+side+" margin",side=="left"?"alpha br":"avo charlie");
            }
            await Load(first,second);await Click(await At(0,"p",8),2);await Selection("double-click word","bravo");
            await Load(first,second);await Click(await At(0,"p",8),3);await Selection("triple-click paragraph");
            await Load(first,second);await Click(await At(0,"p",6));await Click(await At(0,"p",11),1,8);
            await Selection("Shift-click word","bravo");
            await Load("<h1>Title</h1>"+first,"<h1>Next</h1>"+second,"<h1>Last</h1><p>Stop</p>");
            await Click(await At(0,"h1",2));await Selection("heading","Title alpha bravo charlie");
            await Click(await At(1,"h1",1),1,8);await Selection("Shift-click heading","Title alpha bravo charlie Next delta echo foxtrot");
            await Load(first,table);await Click(await At(1,"td:last-child",3));
            await Unchanged("click in a cell");await Typed("cell caret","alpha bravo charlie|VisitNumberBefore123x456");
            await Load(table);await Drag(await At(0,"td:first-child",1),await At(0,"td:first-child",4));await Selection("drag in a cell","efo");
            await Load("<p>See <a href='#example'>example</a> link</p>",second);
            await Click(await At(0,"a",3));
            await Expect("link gets one uncancelled click",await True("cm.hit?.[0]&&!cm.hit[1]&&cm.hit[2]==='example'"),(await Js("cm.hit")).GetRawText());
            await Unchanged("link");
            await Load(first,second);await Click(await At(0,"p",8));await Click(await At(1,"p",4,"below"));await Unchanged("click on empty page");
            await Typed("continue on empty page","alpha bravo charlie|delta echo foxtrotx");
            await Load(first,second);await Click(await At(0,"p",8));await Click(await At(1,"p",4,"left"));await Unchanged("click in margin");
            await Typed("place at second paragraph start","alpha bravo charlie|xdelta echo foxtrot");
            await Load(first+chart,chart);await Click(await At(0,"p",2));await Click(await At(0,"",-1,"between"));await Unchanged("gap after chart");
            await Typed("insert in gap","alpha bravo charliex|");
            await Load(first+chart,chart);await Click(await At(0,"svg"));await Click(await At(1,"",-1,"below"));await Unchanged("chart then empty page");
            await Typed("click below second chart leaves first alone","alpha bravo charlie|x");
            await Load(first,second);await Click(await At(0,"p",8),2);await Click(await At(1,"p",4,"below"));await Unchanged("selected word then empty page");
            await Typed("empty page clears old word selection","alpha bravo charlie|delta echo foxtrotx");
        }

        view.Browser.ZoomFactor=1;factor=1;label="normal";
        await Task.Delay(80);
        await BesideCharts();
        await ChosenBesideCharts();
        await SelectedWithTheMouse();
        await RowsBesideCharts();
        foreach(bool copy in new[]{false,true})
        {
            await Load(first,second);
            await Drag(await At(0,"p",6),await At(0,"p",11));
            await Drag(await At(0,"p",8),await At(1,"p",6),copy?2:0);
            var result=(await Js("cm.body()")).GetString();
            var expected=(copy?"alpha bravo charlie":"alpha  charlie")+"|delta bravoecho foxtrot";
            await Expect("drag selected word copy="+copy,result==expected,result);
            await view.CallAsync("command",new{name="undo"});
            await Expect("Undo selected drag copy="+copy,await True("cm.body()==='alpha bravo charlie|delta echo foxtrot'"));
            await view.CallAsync("command",new{name="redo"});
            await Expect("Redo selected drag copy="+copy,(await Js("cm.body()")).GetString()==expected);
        }
        await Load(Enumerable.Range(1,70).Select(i=>"<p>Row "+i+" more</p>").ToArray());
        await Click(await At(0,"p",3));await Task.Delay(40);
        var geometry=await Js("[innerWidth,document.documentElement.clientWidth,innerHeight,document.documentElement.scrollHeight]");
        var outer=geometry[0].GetDouble();var inner=geometry[1].GetDouble();var high=geometry[2].GetDouble();
        Console.WriteLine("SCROLL geometry "+geometry.GetRawText());
        if(outer-inner>2)
        {
            await Click(((outer+inner)/2,high*0.76));await Task.Delay(325);
            await Expect("click scrollbar trough",await True("scrollY>0"),(await Js("scrollY")).GetRawText());
            await Unchanged("scrollbar");
            await Js("window.scrollTo(0,0)");await Task.Delay(50);
            double thumb=Math.Max(20,high*high/geometry[3].GetDouble());
            await Drag(((outer+inner)/2,16+thumb/2),((outer+inner)/2,high*0.68));await Task.Delay(250);
            await Expect("drag scrollbar thumb",await True("scrollY>0"),(await Js("scrollY")).GetRawText());
            await Unchanged("scrollbar drag");
            // The scroll bar is not the page: a selected chart stays selected.
            await Load(Enumerable.Range(1,70).Select(i=>i==1?chart:"<p>Row "+i+" more</p>").ToArray());
            await Click(await At(0,"svg"));await Expect("before the scroll bar the chart is selected",await True("cm.chosen()"));
            await Click(((outer+inner)/2,high*0.76));await Task.Delay(325);
            await Expect("a click on the scroll bar keeps the chart selected",await True("scrollY>0&&cm.chosen()"));
            await Js("window.scrollTo(0,0)");await Task.Delay(50);
            await Drag(((outer+inner)/2,16+thumb/2),((outer+inner)/2,high*0.68));await Task.Delay(250);
            await Expect("a drag of the scroll bar keeps the chart selected",await True("scrollY>0&&cm.chosen()"));
            await Unchanged("scrollbar with a chart selected");
        }
        await Js("window.scrollTo(0,0)");await Task.Delay(70);
        await Input("dispatchMouseEvent",new{type="mouseWheel",x=150,y=170,deltaX=0,deltaY=460});
        await Task.Delay(360);await Expect("mouse wheel",await True("scrollY>0"),(await Js("scrollY")).GetRawText());
        await Unchanged("wheel");await Js("window.scrollTo(0,0);document.removeEventListener('mousemove',cm.observer,true);document.removeEventListener('click',cm.link);delete window.cm");
        Check(wrong==0,$"report mouse review ({wrong} wrong)");
    }
}

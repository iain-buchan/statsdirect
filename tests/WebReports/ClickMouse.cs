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
                case 'below':y=innerHeight-15;if(y<=entry.getBoundingClientRect().bottom)throw Error('report bottom offscreen');break;
                case 'between':y=entry.getBoundingClientRect().bottom+8;break;
                case 'top':y=entry.getBoundingClientRect().top+2;break;
              }
              if(x<0||x>=innerWidth||y<0||y>=innerHeight)throw Error('offscreen '+x+' '+y);
              return [x,y];
            },
            text(){return getSelection().toString().replace(/\s+/g,' ').trim()},
            body(){return this.entries().map(el=>el.textContent.replaceAll('\u00a0',' ')).join('|')},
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
        }
        await Js("window.scrollTo(0,0)");await Task.Delay(70);
        await Input("dispatchMouseEvent",new{type="mouseWheel",x=150,y=170,deltaX=0,deltaY=460});
        await Task.Delay(360);await Expect("mouse wheel",await True("scrollY>0"),(await Js("scrollY")).GetRawText());
        await Unchanged("wheel");await Js("window.scrollTo(0,0);document.removeEventListener('mousemove',cm.observer,true);document.removeEventListener('click',cm.link);delete window.cm");
        Check(wrong==0,$"report mouse review ({wrong} wrong)");
    }
}

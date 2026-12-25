using System.Text.Json;

internal static partial class Program
{
    private static async Task CheckClickFocus()
    {
        await view.Ready.WaitAsync(TimeSpan.FromSeconds(45));
        const string chart="<svg xmlns='http://www.w3.org/2000/svg' width='110' height='45' viewBox='0 0 110 45'><rect width='110' height='45' fill='navy'/></svg>";
        var zoom=view.Browser.ZoomFactor;
        int failures=0;
        async Task Input(string method,object fields)=>await view.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input."+method,JsonSerializer.Serialize(fields));
        async Task Key(string key,string code,int number,string text=null,int modifiers=0)
        {
            await Input("dispatchKeyEvent",text==null?new{type="rawKeyDown",key,code,windowsVirtualKeyCode=number,modifiers}
                :new{type="keyDown",key,code,windowsVirtualKeyCode=number,modifiers,text,unmodifiedText=text});
            await Input("dispatchKeyEvent",new{type="keyUp",key,code,windowsVirtualKeyCode=number,modifiers});
        }
        async Task TabToHandle()
        {
            for(int i=0;i<6&&!await True("document.activeElement===chartProbe.handle()");i++)await Key("Tab","Tab",9);
            if(!await True("document.activeElement===chartProbe.handle()"))throw new Exception("Tab did not reach the second resize button.");
        }
        async Task<double> SecondWidth()=>(await Js("chartProbe.media()[1].querySelector('svg').getBoundingClientRect().width")).GetDouble();
        async Task Test(bool ok,string name)
        {
            if(ok){Check(true,name);return;}
            failures++;
            Console.WriteLine("OBSERVED "+name+" "+(await Js("[chartProbe.mark(),chartProbe.selection(),document.activeElement.className]")).GetRawText());
        }
        async Task Load(int count)
        {
            await view.CallAsync("load",new{entries=Enumerable.Range(0,count).Select(i=>new{html=chart,title=i==0?"A":"B",operation="Test",helpContextId=701+i}).ToArray()});
            await Js("StatsDirectReportEditor.setEditing(true);window.scrollTo(0,0);chartProbe.root.focus();chartProbe.log=null");
            var xy=await Js("(()=>{const r=chartProbe.root.querySelector('svg').getBoundingClientRect();return [r.x+r.width/2,r.y+r.height/2]})()");
            foreach(string type in new[]{"mousePressed","mouseReleased"})
                await Input("dispatchMouseEvent",new{type,x=xy[0].GetDouble(),y=xy[1].GetDouble(),button="left",buttons=type=="mousePressed"?1:0,clickCount=1});
            // The keys that follow are immediate on purpose. This click only prepares them, and on a busy machine it can take longer.
            for(int i=0;i<75;i++){await Task.Delay(40);if(await True("chartProbe.selection()==='A/selected'"))return;}
            throw new Exception("Could not select the first chart");
        }
        async Task Expect(string name,string expected)
        {
            var entries=(await view.CallAsync("snapshot")).GetProperty("entries").GetRawText();
            var state=await Js("[chartProbe.mark(),chartProbe.mark("+entries+")]");
            await Test(state[0].GetString()==expected&&state[1].GetString()==expected,name+" expects "+expected+" got "+state);
        }
        try
        {
            view.Browser.ZoomFactor=1;
            await Js("""
                window.chartProbe={
                  root:document.getElementById('results'),
                  media(){return this.root.querySelectorAll('.report-media')},
                  handle(){return this.media()[1]?.querySelector('.report-chart-resize')},
                  selection(){
                    const s=getSelection();
                    if(!s.rangeCount)return 'none';
                    const el=s.anchorNode.nodeType===1?s.anchorNode:s.anchorNode.parentElement;
                    return el.closest('.report-entry')?.getAttribute('aria-label')+'/'+(s.isCollapsed?'caret':'selected');
                  },
                  mark(saved){
                    const entries=saved||[...this.root.querySelectorAll('.report-entry')];
                    return entries.map(e=>{
                      const copy=document.createElement('div');copy.innerHTML=saved?e.html:e.innerHTML;
                      for(const button of copy.querySelectorAll('.report-controls'))button.remove();
                      for(const svg of copy.querySelectorAll('svg'))svg.replaceWith('*');
                      return (saved?e.title:e.getAttribute('aria-label'))+':'+copy.textContent.trim();
                    }).join('|');
                  },
                  // Force the exact order under test once, before selectionchange can run.
                  // An inert modifier key exercises recovery. The next edit is a real browser key.
                  drop(){
                    this.watch=new MutationObserver(()=>{
                      if(this.root.querySelectorAll('.report-entry').length!==2)return;
                      this.watch.disconnect();
                      const before=this.selection();
                      getSelection().removeAllRanges();
                      this.root.dispatchEvent(new KeyboardEvent('keydown',{key:'Control',ctrlKey:true,bubbles:true,cancelable:true}));
                      this.log=[before,this.selection()];
                    });
                    this.watch.observe(this.root,{childList:true});
                  }
                }
                """);
            foreach(bool forced in new[]{true,false})
            foreach(bool focus in new[]{true,false})
            foreach(bool remove in new[]{false,true})
            {
                await Load(1);
                if(forced)await Js("chartProbe.drop()");
                string name=(forced?"dropped range":"immediate key")+(focus?", focused result":", background result")+(remove?", Delete":", letter");
                await view.AppendAsync(chart,"B","Test",702,focusResult:focus);
                if(remove)await Key("Delete","Delete",46);else await Key("x","KeyX",88,"x");
                if(forced)
                {
                    string target=focus?"B/caret":"A/selected";
                    await Test(await True($"chartProbe.log?.join(',')==='{target},{target}'"),name+" restores the current selection");
                }
                await Expect(name,remove?(focus?"A:*":"B:*"):(focus?"A:*|B:x*":"A:*x|B:*"));
                await view.CallAsync("command",new{name="undo"});
                await Expect(name+" Undo","A:*|B:*");
            }

            foreach(string action in new[]{"Space","letter","Process","compose","input"})
            {
                await Load(2);
                await TabToHandle();
                var before=(await view.CallAsync("snapshot")).GetRawText();
                double width=await SecondWidth();
                switch(action)
                {
                    case "Space":await Key(" ","Space",32," ");break;
                    case "letter":await Key("x","KeyX",88,"x");break;
                    case "Process":await Key("Process","KeyA",229);break;
                    case "compose":
                        await Js("for(const kind of ['compositionstart','compositionend'])chartProbe.handle().dispatchEvent(new CompositionEvent(kind,{bubbles:true,data:''}))");
                        break;
                    case "input":
                        await Js("chartProbe.root.dispatchEvent(new InputEvent('beforeinput',{bubbles:true,cancelable:true,inputType:'insertText',data:'語'}))");
                        break;
                }
                await Task.Delay(25);
                await Test(await True("document.activeElement===chartProbe.handle()&&!chartProbe.root.querySelector('[data-report-caret]')"),
                    action+" leaves keyboard focus on the resize button");
                await Test(before==(await view.CallAsync("snapshot")).GetRawText(),action+" changes neither text nor history");
                await Key("ArrowRight","ArrowRight",39);
                await Test(await True("document.activeElement===chartProbe.handle()")&&Math.Abs(await SecondWidth()-width-5)<1,
                    action+" leaves Right Arrow available to resize the second chart");
            }

            // Return in the toolbar's width box gives the keyboard back to the report, with the chart still selected.
            // The window is wide enough here for the box to be in the toolbar, not under More.
            var window=view.FindForm();var narrow=window.ClientSize;window.ClientSize=new Size(2040,1560);await Task.Delay(200);
            async Task<double> FirstWidth()=>(await Js("chartProbe.media()[0].querySelector('svg').getBoundingClientRect().width")).GetDouble();
            foreach(string typed in new[]{"240","99999",""})
            {
                await Load(2);
                double drawn=await FirstWidth();
                for(int i=0;i<40&&await True("document.querySelector('.report-picture-tools').hidden");i++)await Task.Delay(25);
                var box=await Js("(()=>{const r=document.querySelector('[data-format=pictureWidth]').getBoundingClientRect();return [r.x+r.width/3,r.y+r.height/2]})()");
                foreach(string type in new[]{"mousePressed","mouseReleased"})
                    await Input("dispatchMouseEvent",new{type,x=box[0].GetDouble(),y=box[1].GetDouble(),button="left",buttons=type=="mousePressed"?1:0,clickCount=1});
                await Key("a","KeyA",65,modifiers:2);
                if(typed=="")await Key("Delete","Delete",46);else foreach(char digit in typed)await Key(digit.ToString(),"Digit"+digit,digit,digit.ToString());
                if(!await True("document.activeElement.dataset.format==='pictureWidth'"))throw new Exception("The width box did not take the keyboard at "+box);
                await Key("Enter","Enter",13,"\r");
                await Task.Delay(60);
                string name="Return in the width box after '"+typed+"'";
                double now=await FirstWidth();
                await Test(await True("document.activeElement===chartProbe.root&&chartProbe.selection()==='A/selected'"),name+" gives the keyboard back to the report with the chart selected");
                await Test(typed=="240"?Math.Abs(now-240)<1:typed==""?now==drawn:now>drawn,name+$" has set the width ({drawn} to {now})");
                await Expect(name,"A:*|B:*");
                if(typed!="")
                {
                    await Key("z","KeyZ",90,modifiers:2);
                    await Task.Delay(60);
                    await Test(Math.Abs(await FirstWidth()-drawn)<1,name+", then Ctrl+Z, undoes the width");
                }
                else
                {
                    await Key("Delete","Delete",46);
                    await Expect(name+", then Delete","B:*");
                }
            }
            window.ClientSize=narrow;await Task.Delay(200);

            await Load(2);
            await TabToHandle();
            double original=await SecondWidth();
            await Key("ArrowRight","ArrowRight",39);
            await Test(await True("document.activeElement===chartProbe.handle()")&&Math.Abs(await SecondWidth()-original-5)<1,
                "Keyboard resize keeps the handle focused for Undo");
            var resized=await view.CallAsync("snapshot");
            int revision=resized.GetProperty("revision").GetInt32();
            string first=resized.GetProperty("entries")[0].GetRawText();
            const int ctrl=2,shift=8;
            foreach(var (name,key,code,number,modifiers,delta) in new[]{
                ("Ctrl+Z","z","KeyZ",90,ctrl,0),("Ctrl+Shift+Z","Z","KeyZ",90,ctrl|shift,5),
                ("Ctrl+Z","z","KeyZ",90,ctrl,0),("Ctrl+Y","y","KeyY",89,ctrl,5)})
            {
                // Each Undo or Redo replaces the resized chart, including its button.
                if(!await True("document.activeElement===chartProbe.handle()"))await Js("chartProbe.handle().focus()");
                if(!await True("document.activeElement===chartProbe.handle()"))throw new Exception("Resize button could not regain focus.");
                await Key(key,code,number,modifiers:modifiers);
                var state=await view.CallAsync("snapshot");
                revision++;
                await Test(state.GetProperty("revision").GetInt32()==revision&&state.GetProperty("entries")[0].GetRawText()==first&&
                    Math.Abs(await SecondWidth()-original-delta)<1,name+" on the resize button applies one history step to the second chart only");
            }
        }
        finally
        {
            await Js("window.chartProbe?.watch?.disconnect();delete window.chartProbe");
            view.Browser.ZoomFactor=zoom;
        }
        Check(failures==0,$"focused charts and resize keys ({failures} wrong)");
    }
}

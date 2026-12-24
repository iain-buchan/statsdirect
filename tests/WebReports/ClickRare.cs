using System.Text.Json;

internal static partial class Program
{
    private static async Task CheckClickRare()
    {
        await view.Ready.WaitAsync(TimeSpan.FromSeconds(45));
        view.Browser.ZoomFactor=1;
        var failures=new List<string>();
        var groups=Environment.GetCommandLineArgs().Where(a=>a.StartsWith("--click-rare-")).ToArray();
        bool RunGroup(int n)=>groups.Length==0||groups.Contains("--click-rare-"+n);
        const string chart="<svg xmlns='http://www.w3.org/2000/svg' width='90' height='55' viewBox='0 0 90 55'><rect width='90' height='55' fill='blue'/></svg>";
        await Js("""
            window.rare={
              root:document.getElementById('results'),
              entries(){return [...this.root.querySelectorAll('.report-entry')]},
              shape(entries){
                return entries.map(entry=>{
                  const copy=entry.cloneNode(true);
                  copy.querySelectorAll('.report-controls,[data-report-caret]:empty').forEach(el=>el.remove());
                  copy.querySelectorAll('.report-media,svg,img').forEach(el=>el.replaceWith('[chart]'));
                  return [...copy.childNodes].filter(n=>n.nodeType!==3||n.data.trim()).map(n=>{
                    if(n.nodeType===3)return n.data;
                    if(n.lastChild?.nodeName==='BR')n.lastChild.remove();
                    n.querySelectorAll('br').forEach(b=>b.replaceWith('~'));
                    return n.textContent;
                  }).join('/');
                }).join(' | ').replaceAll('\u00a0',' ');
              },
              selection(){
                const s=getSelection(),n=s.anchorNode;
                return (n?.nodeName||'-')+' in '+(n?.parentElement?.className||n?.parentElement?.nodeName||'-')+' '+s.anchorOffset+'..'+s.focusOffset;
              }
            }
            """);
        async Task Input(string command,object fields)=>await view.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input."+command,JsonSerializer.Serialize(fields));
        async Task Key(string key,string code,int number,string text=null,int modifiers=0)
        {
            await Input("dispatchKeyEvent",text==null?new {type="rawKeyDown",key,code,windowsVirtualKeyCode=number,modifiers}
                :new {type="keyDown",key,code,windowsVirtualKeyCode=number,text,unmodifiedText=text,modifiers});
            await Input("dispatchKeyEvent",new {type="keyUp",key,code,windowsVirtualKeyCode=number,modifiers});
        }
        Task Letter()=>Key("x","KeyX",88,"x");
        Task Commit(string text)=>Input("insertText",new {text});
        async Task Load(params string[] bodies)
        {
            await view.CallAsync("load",new {entries=bodies.Select((html,i)=>new {html,title="Chart "+i,operation="Test"+i,helpContextId=40+i}).ToArray()});
            await Js("StatsDirectReportEditor.setEditing(true);window.scrollTo(0,0);rare.root.focus();getSelection().collapse(rare.root,0)");
        }
        async Task SelectChart(int i=0)
        {
            var pos=await Js("(()=>{let r=rare.root.querySelectorAll('svg')["+i+"].getBoundingClientRect();return [r.left+r.width/2,r.top+r.height/2]})()");
            foreach(string type in new[]{"mousePressed","mouseReleased"})
                await Input("dispatchMouseEvent",new {type,x=pos[0].GetDouble(),y=pos[1].GetDouble(),button="left",buttons=type=="mousePressed"?1:0,clickCount=1});
            await Task.Delay(35);
        }
        async Task<string> Live()=>(await Js("rare.shape(rare.entries())")).GetString();
        async Task<string> Snapshot()=>(await view.CallAsync("snapshot")).GetRawText();
        async Task Test(bool ok,string name,string details="")
        {
            if(ok){Check(true,name);return;}
            failures.Add(name);
            Console.WriteLine("OBSERVED "+name+" "+details+" "+(await Js("rare.selection()+' '+rare.root.innerHTML.slice(0,740)")).GetString());
        }
        async Task Expect(string name,string expected)
        {
            var live=await Live();
            var saved=(await Js("rare.shape(("+await Snapshot()+").entries.map(e=>{let d=document.createElement('div');d.innerHTML=e.html;return d}))")).GetString();
            await Test(live==expected&&saved==expected,name,$"live [{live}], saved [{saved}], expected [{expected}]");
        }
        async Task History(string name,string start,string expected,int limit)
        {
            int steps=0;
            while(steps<limit&&await True("!document.querySelector('[data-command=undo]').disabled"))
            {
                await view.CallAsync("command",new {name="undo"});steps++;
            }
            await Test(steps>0&&await Live()==start&&await True("document.querySelector('[data-command=undo]').disabled"),name+" Undo");
            for(int i=0;i<steps;i++)await view.CallAsync("command",new {name="redo"});
            await Expect(name+" Redo",expected);
        }
        // Group 1
        if(RunGroup(1))
        {
            foreach(var suffix in new[]{"B",""})
            foreach(var soft in new[]{false,true})
            {
                string name=(soft?"Shift+Return":"Return")+" at "+(suffix.Length>0?"middle":"end")+" chart";
                await Load("<p>A"+chart+suffix+"</p>");
                string start=await Live();
                await SelectChart();
                await Key("Enter","Enter",13,"\r",soft?8:0);
                await Test(await True("rare.root.querySelectorAll('svg').length===1"),name+" retains chart");
                await Letter();
                string expected="A[chart]"+(soft?"~":"/")+"x"+suffix;
                await Expect(name+" then typing",expected);
                await History(name,start,expected,2);
            }
        }
        // Group 2
        if(RunGroup(2))
        {
            foreach(var suffix in new[]{"B",""})
            foreach(var first in new[]{"one","🧪"})
            {
                string name="second text service insertion "+first+" at "+(suffix.Length>0?"middle":"end");
                string With(string word)=>suffix.Length>0?"A[chart]"+word+suffix:"A"+word+"[chart]";
                await Load("<p>A"+chart+suffix+"</p>");
                var start=await Live();
                await SelectChart();
                await Commit(first);await Task.Delay(35);
                await Test(await Live()==With(first),name+" first insertion");
                await Commit("β");await Task.Delay(35);
                await Test(await Live()==With(first+"β"),name+" second insertion");
                await Letter();
                await Expect(name+" then typing",With(first+"βx"));
                await History(name,start,With(first+"βx"),3);
            }
        }
        // Group 3
        if(RunGroup(3))
        {
            foreach(string where in new[]{"selected alone","selected after text","end of preceding line"})
            {
                bool alone=where=="selected alone";
                string name="Down from "+where;
                await Load((alone?"":"<p>A</p>")+chart);
                var start=await Live();
                var before=await Snapshot();
                if(where.StartsWith("selected"))await SelectChart();
                else await Js("getSelection().collapse(rare.root.querySelector('p').firstChild,1)");
                await Key("ArrowDown","ArrowDown",40);
                // A letter by itself can create a line. Check the caret before typing it.
                var below=await True("""
                    (()=>{
                      const s=getSelection(),a=s.anchorNode,p=(a?.nodeType===1?a:a?.parentElement)?.closest('p');
                      return !!p&&s.isCollapsed&&rare.root.contains(p)&&p.getBoundingClientRect().top>=rare.root.querySelector('svg').getBoundingClientRect().bottom-1;
                    })()
                    """);
                await Test(below&&await Snapshot()==before,name+" puts caret below chart without changing report");
                await Letter();
                await Expect(name+" then typing",start+"/x");
                await History(name,start,start+"/x",1);
            }
            await Load("<p>A</p><p>B</p>"+chart);
            await Js("getSelection().collapse(rare.root.querySelector('p').firstChild,1)");
            await Key("ArrowDown","ArrowDown",40);await Letter();
            await Expect("Down between ordinary lines","A/Bx/[chart]");
        }
        // Group 4
        if(RunGroup(4))
        {
            foreach(var (body,count,index,first) in new[]{(chart,1,0,"🧪"),(chart,2,0,"one"),(chart,2,1,"🧪"),(chart.Replace("</svg>","<text x='4' y='22'>Label</text></svg>"),1,0,"one")})
            {
                string name=$"text service without a preceding key, chart {index+1}/{count} {first}";
                await Load(Enumerable.Repeat(body,count).ToArray());
                string start=await Live(),before=await Snapshot();
                await SelectChart(index);
                await Test(await Snapshot()==before,name+" click leaves snapshot unchanged");
                await Commit(first);await Task.Delay(35);
                string With(string word)=>string.Join(" | ",Enumerable.Range(0,count).Select(i=>"[chart]"+(i==index?"/"+word:"")));
                await Test(await Live()==With(first),name+" first insertion");
                await Commit("β");await Task.Delay(35);
                await Expect(name+" second insertion",With(first+"β"));
                await History(name,start,With(first+"β"),2);
            }
        }
        // End groups
        await Js("delete window.rare");
        Check(failures.Count==0,$"chart keyboard and text services ({failures.Count} wrong)");
    }
}

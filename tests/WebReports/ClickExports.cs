using StatsDirect.UI.WebReports;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

internal static partial class Program
{
    // Compare an untouched report with the same report after an unused insertion line was opened.
    // Include an intentional empty paragraph, two charts and a table so that losing a real line
    // or moving the rest of the page is detected, even when no editor attribute is left.
    private static async Task CheckClickExports()
    {
        await view.Ready.WaitAsync(TimeSpan.FromSeconds(45));
        var window=view.FindForm();var originalSize=window.ClientSize;
        var originalZoom=view.Browser.ZoomFactor;
        const string title="Chart report";
        const string chart="<svg xmlns='http://www.w3.org/2000/svg' width='120' height='48' viewBox='0 0 120 48'><rect width='120' height='48' fill='#3277ac'/></svg>";
        const string second="<p>Control score</p><p><br></p><table><tbody><tr><td>Mean</td><td>12.5</td></tr></tbody></table>";
        string[] cases={"control","above","between","below","switched"};
        string FileOf(string key,string extension)=>Path.Combine(output,"caret-"+key+"."+extension);
        var errors=new List<string>();
        void Verify(bool ok,string label,string detail="")
        {
            if(ok)Check(true,label);
            else { errors.Add(label);Console.WriteLine("OBSERVED "+label+" "+detail); }
        }
        async Task Load()
        {
            await view.CallAsync("load",new {entries=new[]{new {title="First",html=chart},new {title="Second",html=chart.Replace("#3277ac","#df6633")+second}}});
            await Js("(()=>{const root=document.getElementById('results');root.focus();getSelection().collapse(root.querySelector('p').firstChild,0);scrollTo(0,0)})()");
            await Task.Delay(35);
        }
        async Task Key(string key,string code,int windowsVirtualKeyCode,string text=null,int modifiers=0)
        {
            foreach(string type in new[]{"keyDown","keyUp"})
                await view.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",
                    type=="keyDown"&&text!=null?JsonSerializer.Serialize(new {type,key,code,windowsVirtualKeyCode,text,unmodifiedText=text,modifiers})
                    :JsonSerializer.Serialize(new {type=type=="keyDown"?"rawKeyDown":type,key,code,windowsVirtualKeyCode,modifiers}));
        }
        async Task OpenLine(string key)
        {
            if(key=="switched")
            {
                await Key("Home","Home",36,null,2);
                await Key("End","End",35,null,2);
                await Key("Home","Home",36,null,2);
            }
            else
            {
                string y=key=="above"?"root.getBoundingClientRect().top+2":
                    key=="between"?"root.querySelector('.report-entry').getBoundingClientRect().bottom+10":"innerHeight-12";
                if(key=="below"&&!await True("document.querySelector('#results .report-entry:last-child').getBoundingClientRect().bottom<innerHeight-12"))throw new Exception("Below-table target is not visible");
                var xy=await Js("(()=>{const root=document.getElementById('results');return [root.getBoundingClientRect().left+60,"+y+"]})()");
                foreach(string type in new[]{"mousePressed","mouseReleased"})
                    await view.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                        JsonSerializer.Serialize(new {type,x=xy[0].GetDouble(),y=xy[1].GetDouble(),button="left",buttons=type=="mousePressed"?1:0,clickCount=1}));
            }
            await Task.Delay(35);
            string where=key=="between"?"first.lastElementChild":key=="below"?"last.lastElementChild":"first.firstElementChild";
            Verify(await True("(()=>{const [first,last]=document.querySelectorAll('.report-entry'),n=document.querySelectorAll('[data-report-caret]');return n.length===1&&n[0]==="+where+"&&n[0].contains(getSelection().anchorNode)})()"),
                key+" opens one temporary line at the expected position",(await Js("document.getElementById('results').innerHTML")).GetString());
        }
        // Each entry's block order and text, keeping empty p and br elements.
        const string shape="""
            d=>[...d.querySelectorAll('.report-entry')].map(e=>[...e.querySelectorAll('p,br,table,td,svg,img')].map(el=>
              el.localName+(el.matches('p,td')?'='+el.textContent:'')))
            """;
        async Task<string> Visible()=> (await Js("("+shape+")(document)")).GetRawText();
        async Task<string> Saved(string html)=> (await Js("("+shape+")(new DOMParser().parseFromString("+JsonSerializer.Serialize(html)+",'text/html'))")).GetRawText();
        static string Word(string file)
        {
            using var zip=ZipFile.OpenRead(file);
            using var stream=zip.GetEntry("word/document.xml").Open();
            var doc=XDocument.Load(stream);
            XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            return string.Join("|",doc.Descendants().Where(el=>el.Name.Namespace==w&&
                el.Name.LocalName is "p" or "br" or "tbl" or "tc" or "drawing" or "t").Select(el=>el.Name.LocalName+(el.Name==w+"t"?"="+el.Value:"")));
        }
        Task SnapshotUndo()=>view.CallAsync("command",new {name="undo"});
        Task SnapshotRedo()=>view.CallAsync("command",new {name="redo"});
        async Task<string> Entries()=>(await view.CallAsync("snapshot")).GetProperty("entries").GetRawText();
        string htmlShape=null,notebookShape=null,cellText=null,wordShape=null;
        int changes=0;
        void Changed()=>changes++;
        view.Changed+=Changed;
        try
        {
            window.ClientSize=new Size(2040,1560);
            view.Browser.ZoomFactor=1;
            await Load();
            async Task Media(string media)=>await view.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync(
                "Emulation.setEmulatedMedia",JsonSerializer.Serialize(new {media}));
            try
            {
                await Media("print");
                Verify(await True("[...document.querySelectorAll('#results,#results p,#results td')].every(el=>getComputedStyle(el).caretColor==='rgba(0, 0, 0, 0)')"),
                    "the printed report suppresses the insertion bar in text and table cells");
            }
            finally { await Media(""); }
            Verify(await True("getComputedStyle(document.querySelector('#results td')).caretColor!=='rgba(0, 0, 0, 0)'"),
                "the on-screen caret is still visible");
            foreach(string key in cases)
            {
                await Load();
                var start=(await view.CallAsync("snapshot")).GetRawText();
                int firstChange=changes;
                if(key!="control")await OpenLine(key);
                Verify(start==(await view.CallAsync("snapshot")).GetRawText(),key+" no change before export");
                await view.SaveAsync(FileOf(key,"html"),title,"html");
                string html=await File.ReadAllTextAsync(FileOf(key,"html"));
                string visible=await Saved(html);
                htmlShape??=visible;
                Verify(!html.Contains("data-report-caret")&&visible==htmlShape&&visible.Contains("Control score")&&visible.Contains("12.5"),
                    key+" HTML keeps paragraphs, breaks, charts and table",visible);

                var snapshot=await view.NotebookSnapshotAsync(title);
                var notebook=ReportNotebook.Write(snapshot,title,_=>throw new InvalidOperationException("No workbook"),"5.4.20");
                await File.WriteAllTextAsync(FileOf(key,"ipynb"),notebook);
                string portable=await Saved(snapshot.GetProperty("reportHtml").GetString());
                using var saved=JsonDocument.Parse(notebook);
                string cells=string.Join("\n",saved.RootElement.GetProperty("cells").EnumerateArray().Select(c=>c.GetProperty("source").GetRawText()));
                notebookShape??=portable;cellText??=cells;
                Verify(!notebook.Contains("data-report-caret")&&portable==notebookShape&&cells==cellText&&portable.Contains("Control score"),
                    key+" notebook preserves portable report and all cell sources",portable);

                await view.SaveAsync(FileOf(key,"docx"),title,"docx");
                string word=Word(FileOf(key,"docx"));
                wordShape??=word;
                Verify(word==wordShape&&word.Contains("Control score")&&word.Contains("12.5")&&word.Split("drawing").Length==3,
                    key+" Word keeps paragraph and break order, both drawings and all text",word);

                await Js("""
                    window.printProbe=[];
                    addEventListener('beforeprint',()=>{printProbe.push([...document.querySelectorAll('[data-report-caret]')].map(e=>getComputedStyle(e).display))},{once:true});
                    addEventListener('afterprint',()=>{printProbe.push([...document.querySelectorAll('[data-report-caret]')].map(e=>getComputedStyle(e).display))},{once:true});
                    """);
                await view.SaveAsync(FileOf(key,"pdf"),title,"pdf");
                await Task.Delay(40);
                string printed=(await Js("window.printProbe")).GetRawText();
                Verify(printed==(key=="control"?"[[],[]]":"[[\"none\"],[\"block\"]]")&&new FileInfo(FileOf(key,"pdf")).Length>0,
                    key+" PDF hides only the temporary line and restores it on screen",printed);
                Verify(start==(await view.CallAsync("snapshot")).GetRawText()&&changes==firstChange&&
                    await True("['undo','redo'].every(c=>document.querySelector('[data-command='+c+']').disabled)"),
                    key+" export leaves content, revision, change count and history alone");

                if(key=="control")continue;
                string before=await Entries();
                await Key("q","KeyQ",81,"q");
                string after=await Entries();
                string placement=key=="between"?"first.lastElementChild":key=="below"?"last.lastElementChild":"first.firstElementChild";
                Verify(await True("(()=>{const [first,last]=document.querySelectorAll('.report-entry');return "+placement+".textContent==='q'&&!document.querySelector('[data-report-caret]')})()")
                    &&after!=before,key+" typing after PDF commits at the intended position",await Visible());
                await SnapshotUndo();
                Verify(before==await Entries()&&await True("document.querySelector('[data-command=undo]').disabled"),
                    key+" Undo removes the edit and its line in one step");
                await SnapshotRedo();
                Verify(after==await Entries(),key+" Redo restores the intended edit exactly");
            }

            foreach(string format in new[]{"html","ipynb"})
            {
                string expected=null;
                foreach(string key in cases)
                {
                    string source=await File.ReadAllTextAsync(FileOf(key,format));
                    if(format=="html")await view.OpenHtmlAsync(source,title);
                    else await view.OpenNotebookAsync(ReportNotebookImport.Read(source,title).Entries);
                    string actual=await Visible();expected??=actual;
                    Verify(actual==expected&&actual.Contains("Control score")&&actual.Contains("12.5")&&
                        await True("document.querySelectorAll('.report-entry svg,.report-entry img').length===2&&!document.querySelector('[data-report-caret]')"),
                        key+" "+format+" reopens without any extra line",actual);
                }
            }

            await Load();
            string original=await Entries();
            await Key("q","KeyQ",81,"q");string edited=await Entries();
            await OpenLine("above");
            await SnapshotUndo();
            Verify(original!=edited&&await Entries()==original,"Unused insertion line does not intercept a prior Undo");
            await OpenLine("below");
            await SnapshotRedo();
            Verify(await Entries()==edited,"Unused insertion line does not intercept a pending Redo");
        }
        finally { view.Changed-=Changed;window.ClientSize=originalSize;view.Browser.ZoomFactor=originalZoom;await Js("delete window.printProbe"); }
        Check(errors.Count==0,$"unused report insertion lines ({errors.Count} wrong)");
    }
}

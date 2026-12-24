using StatsDirect.R;
using StatsDirect.UI.WebReports;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

internal static partial class Program
{
    private static async Task CheckMetadataAfterTyping()
    {
        await view.Ready.WaitAsync(TimeSpan.FromSeconds(45));
        RRecipes.Folder = Path.Combine(AppContext.BaseDirectory, "R");
        view.Browser.ZoomFactor = 1;
        string chart = "<svg xmlns='http://www.w3.org/2000/svg' width='120' height='60' viewBox='0 0 120 60'><rect width='120' height='60' fill='#235f89'/></svg>";
        var failures = new List<string>();
        void Test(bool ok,string label) {
            if (!ok) {Console.WriteLine("BUG " + label); failures.Add(label);}
            else Check(true,label);
        }
        static string Title(int n) => n==0?"Text":"Source "+n+" β";
        static string Op(int n) => n==0?"":n==2?"TUnpaired":"TPaired";
        int extended = 0;
        JsonObject Record(int n)
        {
            var r = NotebookRecord(Op(n));
            r["data"]["data"]["PEFR Before"][0] = 65430+n;
            r["parameters"]["gamma"] = (90+n)/100.0;
            if(n==extended) r["values"]=new JsonObject { ["difference"]=43.5 };
            return r;
        }
        string Body(int n) => "<h1>Topic "+n+"</h1><p>Observation"+n+"</p>";
        async Task<string> Add(int n, string body, bool focus=false)
            => await view.AppendAsync(body,Title(n),Op(n),n==0?0:1200+n,n==0?null:Record(n).ToJsonString(),focusResult:focus);
        async Task Load(params string[] bodies) {
            await view.CallAsync("load",new {entries=Array.Empty<object>()});
            for(int i=0;i<bodies.Length;i++) await Add(i+1,bodies[i]);
            await Js("StatsDirectReportEditor.setEditing(true);window.scrollTo(0,0);document.getElementById('results').focus()");
        }
        async Task Send(string key,string code,int windowsVirtualKeyCode,string text=null,int modifiers=0) {
            foreach (string type in new[]{"keyDown","keyUp"})
                await view.Browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",
                  text==null||type=="keyUp"?JsonSerializer.Serialize(new{type=type=="keyDown"?"rawKeyDown":type,key,code,windowsVirtualKeyCode,modifiers})
                  :JsonSerializer.Serialize(new{type,key,code,windowsVirtualKeyCode,text,unmodifiedText=text,modifiers}));
        }
        async Task Type(string word) {
            foreach(char c in word) await Send(c.ToString(),"Key"+char.ToUpperInvariant(c),char.ToUpperInvariant(c),c.ToString());
        }
        async Task End(int n) {
            await Js($"(()=>{{const b=document.querySelectorAll('.report-entry')[{n-1}].querySelector('p').firstChild;document.getElementById('results').focus();getSelection().collapse(b,b.length)}})()");
        }
        async Task<string[]> Capture(string label, params int[] order) {
            var state=await view.CallAsync("snapshot");var es=state.GetProperty("entries");
            var html=es.EnumerateArray().Select(e=>e.GetProperty("html").GetString()).ToArray();
            var text=html.Select(h=>Regex.Replace(h,"<[^>]*>","").Trim()).ToArray();
            File.WriteAllText(Path.Combine(output,label+".json"),state.GetRawText());
            Console.WriteLine("SECTIONS "+label+" "+string.Join(" / ",text));
            bool ok=order.Length==es.GetArrayLength();bool replay=ok;
            for(int i=0;i<order.Length&&i<es.GetArrayLength();i++){
                var n=order[i];var e=es[i];var id=e.GetProperty("id").GetString();
                var run=await view.RecordAsync(id);
                ok &= e.GetProperty("title").GetString()==Title(n) && run.GetProperty("title").GetString()==Title(n)
                   && e.GetProperty("operation").GetString()==Op(n) && run.GetProperty("operation").GetString()==Op(n)
                   && e.GetProperty("helpContextId").GetInt32()==(n==0?0:1200+n);
                if(n==0){replay &= !e.TryGetProperty("record",out _)&&run.GetProperty("record").ValueKind==JsonValueKind.Null; continue;}
                if(!e.TryGetProperty("record",out var rr)) { replay=false; continue; }
                var saved=JsonNode.Parse(rr.GetRawText());saved.AsObject().Remove("notebookImport");
                replay &= JsonNode.DeepEquals(saved,Record(n)) && run.GetProperty("record").GetRawText()==rr.GetRawText();
                var script=RScriptWriter.Write(rr,Title(n),_=>throw new Exception("No workbook should be read"));
                replay &= !script.DataUnavailable && script.Text.Contains((65430+n).ToString()) && script.Text.Contains("t.test");
            }
            Test(ok,label+" order, title, operation, Help");
            Test(replay,label+" data and current records for R");
            return html;
        }
        async Task Round(string name,int[] order,Func<string[],bool> valid) {
            var original=await Capture(name+"-live",order); Test(valid(original),name+" live body");
            string path=Path.Combine(output,name+".html"), note=Path.Combine(output,name+".ipynb");
            await view.SaveAsync(path,name,"html");
            var snap=await view.NotebookSnapshotAsync(name);
            var notebook=ReportNotebook.Write(snap,name,_=>throw new Exception("Data held"),"5.4.20-test");
            await File.WriteAllTextAsync(note,notebook);
            await view.OpenHtmlAsync(await File.ReadAllTextAsync(path),name);
            Test(valid(await Capture(name+"-html",order)),name+" HTML body");
            var plan=ReportNotebookImport.Read(await File.ReadAllTextAsync(note),name);
            await view.OpenNotebookAsync(plan.Entries);
            Test(valid(await Capture(name+"-ipynb",order)),name+" notebook body");
        }
        async Task Undo() => await view.CallAsync("command", new{name="undo"});
        async Task Redo() => await view.CallAsync("command", new{name="redo"});
        static bool Has(string[] html,int i,string token) => html.Length>i && html[i].Contains(token);
        await Load(Body(1),Body(2),Body(3));
        await End(1);await Type("left");
        Test(await view.FindNextAsync("Observation2",true),"Find second");
        await view.CallAsync("snapshot");
        Test((await view.CurrentResultAsync()).GetProperty("title").GetString()==Title(2),"Find targets the second result for Continue in R");
        await Type("delta");
        await End(3);await Type("gamma");
        await Undo();await Redo();
        await Round("find",[1,2,3],h=>Has(h,0,"Observation1left")&&Has(h,1,"delta")&&!Has(h,1,"Observation2")&&Has(h,2,"Observation3gamma"));
        await Load(Body(1)+chart,Body(2),Body(3));
        await ClickReport(".report-entry:nth-child(2) h1");
        await Send("Enter","Enter",13,"\r");await Type("cafe");
        await Undo();await Undo();
        await Capture("undo",[1,2,3]);
        await Redo();await Redo();
        await Round("redo",[1,3],h=>Has(h,0,"Observation1")&&Has(h,0,"cafe")&&Has(h,1,"Observation3"));
        await Load(Body(1),Body(2),Body(3));await End(2);await Type("span");
        await Add(4,Body(4));await Type("tail");
        await Round("arrival",[1,2,3,4],h=>Has(h,1,"Observation2spantail")&&Has(h,3,"Observation4"));
        await Load(Body(1),Body(2));await End(1);await Type("apple");
        await Add(3,Body(3),true);await Type("pear");
        await Round("focus",[1,2,3],h=>Has(h,0,"Observation1apple")&&Has(h,2,"pear")&&Has(h,2,"Observation3"));
        await Load(Body(1),Body(2));await End(2);await Type("apple");
        string rid=(await Js("document.querySelectorAll('.report-entry')[1].dataset.resultId")).GetString();
        await view.ExtendAsync(rid,chart);
        Test(Has(await Capture("before-undo",[1,2]),1,"<svg"),"the chart arrived before Undo");await Undo();
        var hist=await Capture("after-undo",[1,2]);
        Test(Has(hist,1,"<svg")&&!Has(hist,1,"apple"),"Undo of typing keeps chart supplied later by the same run");
        await Redo();
        await Round("extension",[1,2],h=>Has(h,1,"Observation2apple")&&Has(h,1,"<svg"));
        await Load(Body(1));await End(1);await Type("before");
        rid=(await Js("document.querySelector('.report-entry').dataset.resultId")).GetString();
        await view.ExtendAsync(rid,chart);await Type("later");
        Test(await True("document.querySelector('.report-entry p').textContent==='Observation1beforelater'"),"a chart leaves the caret in the paragraph before it");
        await Undo();
        var prior=await Capture("later-undo",[1]);Test(Has(prior,0,"Observation1before")&&Has(prior,0,"<svg")&&!Has(prior,0,"later"),"typing after an extension has a separate Undo");
        await Undo();
        prior=await Capture("both-undo",[1]);Test(Has(prior,0,"<svg")&&!Has(prior,0,"before"),"undoing both changes preserves the chart");
        await Redo();await Redo();
        await Round("coalescing",[1],h=>Has(h,0,"Observation1beforelater")&&Regex.Matches(h[0],"<svg").Count==1);
        await Load(Body(1));await End(1);await Type("again");
        rid=(await Js("document.querySelector('.report-entry').dataset.resultId")).GetString();
        await Undo();await view.ExtendAsync(rid,chart);await Redo();
        await Round("pending-redo",[1],h=>Has(h,0,"Observation1again")&&Has(h,0,"<svg"));
        await Load(Body(1),Body(2));
        rid=(await Js("document.querySelectorAll('.report-entry')[1].dataset.resultId")).GetString();
        await ClickReport(".report-entry:nth-child(2) h1");
        await Send("Delete","Delete",46);await Undo();
        extended=2;
        await view.ExtendAsync(rid,chart,Record(2).ToJsonString());
        await Redo();await Undo();
        await Round("section-redo",[1,2],h=>Has(h,1,"Observation2")&&Has(h,1,"<svg"));
        extended=0;
        // The chart may also arrive while its section is deleted. It is not refused, and Undo brings the section back with it.
        await Load(Body(1),Body(2));
        rid=(await Js("document.querySelectorAll('.report-entry')[1].dataset.resultId")).GetString();
        await ClickReport(".report-entry:nth-child(2) h1");
        await Send("Delete","Delete",46);
        extended=2;
        try { await view.ExtendAsync(rid,chart,Record(2).ToJsonString()); Test(true,"a chart may arrive for a deleted section"); }
        catch (Exception ex) { Test(false,"a chart may arrive for a deleted section: "+ex.Message); }
        await Capture("deleted-extension",[1]);
        await Undo();
        await Round("deleted",[1,2],h=>Has(h,1,"Observation2")&&Has(h,1,"<svg"));
        extended=0;
        await Load(Body(1));await ClickReport(".report-entry h1");
        await Send("Delete","Delete",46);await Type("empty");
        await Round("empty",[0],h=>Has(h,0,"empty"));
        Check(failures.Count==0,"metadata after typing, "+failures.Count+" failures");
    }
}
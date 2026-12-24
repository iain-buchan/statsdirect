using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text;
using System.Security.Cryptography;
using StatsDirect.UI;

internal static partial class Program
{
    static string exchange => Path.Combine(scratch,"exchange");
    // A file written in this run, or else the fixture of that name.
    static string Exchanged(string name)=>File.Exists(Path.Combine(exchange,name))?Path.Combine(exchange,name):Path.Combine(fixtures,"exchange",name);
    static string exchanged;
    // Drive the real embedded editor. Work only in the isolated test form.
    // Supply test filenames in place of the modal Windows chooser.
    static void Capture(GraphicalModelsView form)
    {
        typeof(GraphicalModelsView).GetField("dialogOpen",Members)!.SetValue(form,true);
        browser.CoreWebView2.WebMessageReceived+=(_,e)=>{
            using var message=JsonDocument.Parse(e.WebMessageAsJson);
            var root=message.RootElement;
            if(root.GetProperty("type").GetString()=="save") exchanged=root.GetProperty("data").GetString();
        };
    }
    static void Validate(string text) =>
        typeof(GraphicalModelsView).GetMethod("CheckModel",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,new object[]{text});
    static void Receive(object msg) => browser.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(msg));
    static async Task<JsonNode> SaveTo(string name)
    {
        exchanged=null;
        await Click("#save");
        await Wait(()=>Task.FromResult(exchanged!=null),"Windows Save emitted a document");
        Validate(exchanged);
        var path=Path.Combine(Directory.CreateDirectory(exchange).FullName,name);
        GraphicalModelsView.WriteDiagramFile(path,exchanged,false);
        var bytes=File.ReadAllBytes(path);
        Check(Encoding.UTF8.GetString(bytes)==exchanged,"UTF-8 document preserved exactly");
        Console.WriteLine(name+" "+Convert.ToHexString(SHA256.HashData(bytes)));
        Receive(new{type="saved",kind="save",name});
        await WaitJs("t('#activity').startsWith('Saved ')","saved diagram acknowledged");
        return JsonNode.Parse(bytes);
    }
    // The designer compares the links of an opened diagram with the open workbooks by itself. There is nothing to confirm.
    static async Task OpenFrom(string name,int count,bool open=true)
    {
        var text=GraphicalModelsView.ReadModelFile(Exchanged(name));
        await Fresh();
        Receive(new{type="opened",name,data=text});
        await WaitJs("t('#activity')==='Opened '+ "+JsonSerializer.Serialize(name)+"+'.'","Windows opened "+name);
        await Known(string.Join(" ",Enumerable.Repeat(open?"same":"closed",count)),open?"its "+count+" columns are found in the open workbook":"and says that their workbook is not open");
        await Expect("t('#stats').endsWith('"+count+" linked') && !t('#map').includes('?') && !q('#review button') && "+
            (open?"q('#reviewArea').hidden":"t('#review').startsWith('The linked columns are in Coaching study.xlsx, which is not open.')"),"the links are shown plainly");
    }
    // What the host last answered about the linked columns that the page asked about, in the order of the variables. The page asks again
    // whenever a workbook or the diagram changes: Fresh first, where an earlier answer could be taken for the new one.
    static Task Known(string states,string label)=>WaitJs("eventsForTest.filter(m=>m.type==='checked').at(-1)?.links.map(l=>l.state).join(' ')==="+JsonSerializer.Serialize(states),label);
    static Task Fresh()=>Js("eventsForTest.length=0;");
    static async Task Change(string id,string value)
    {
        await Js($"const e=q('#{id}'); e.value={JsonSerializer.Serialize(value)}; e.dispatchEvent(new Event('change',{{bubbles:true}}));");
    }
    static async Task Interop(frmMain main)
    {
        Directory.CreateDirectory(exchange);
        var bom=Path.Combine(exchange,"utf8-test-"+Guid.NewGuid().ToString("N")+".json");
        File.WriteAllText(bom,"{\"title\":\"Étude\"}",new UTF8Encoding(true));
        Check(GraphicalModelsView.ReadModelFile(bom)=="{\"title\":\"Étude\"}","accepted UTF-8 with a byte-order mark");
        File.WriteAllBytes(bom,new byte[]{123,34,97,34,58,34,0xff,34,125});
        try{GraphicalModelsView.ReadModelFile(bom);throw new Exception("malformed UTF-8 accepted");}
        catch(InvalidDataException){Check(true,"rejected invalid UTF-8 without substituting a different heading");}
        finally{File.Delete(bom);}
        typeof(frmMain).GetMethod("AddTemplates",Members)!.Invoke(main,null);
        var file=Sample();
        var bytes=File.ReadAllBytes(file);
        using(var standalone=await Editor(main,null)){
            Capture(standalone);
            await OpenFrom("mac-origin.json",5,open:false);
            await Expect("q('#reader').hidden&&!q('#review button')","Mac diagram opens before any workbook, with no implied match");
            await Change("title","Offline edit – Windows");
            var expected=JsonNode.Parse(File.ReadAllBytes(Path.Combine(fixtures,"exchange","mac-origin.json")));
            expected["title"]="Offline edit – Windows";
            Check(JsonNode.DeepEquals(expected,await SaveTo("offline-control.json")),"offline edit left all diagram fields and five links intact");
            Check(main.OpenFile(file,false),"real Windows workbook opens");
            await WaitJs("!q('#reader').hidden&&q('#sheet').value==='Study'","editor sees newly opened workbook");
            await Known("same same same same same","its five columns are found when the workbook is open");
            await Expect("q('#reviewArea').hidden&&!eventsForTest.some(m=>m.type==='headers')","without a heading list being read");
            Check(JsonNode.DeepEquals(expected,await SaveTo("online-control.json")),"which left graph and offline edits intact");
        }
        var grid=(frmSpreadsheetGear)main.ActiveMdiChild;
        using(var f=await Editor(main,grid)){
            await WaitJs("t('#stats').includes('5 linked')","all five Windows headings linked");
            Capture(f);
            await Click("#showNode");
            await Change("nodePick","A");
            await Change("label","Prior score – baseline");
            await Click("#pin");
            await Click("#showEffect");
            var win=await SaveTo("windows-origin.json");
            Check(JsonNode.DeepEquals(win,JsonNode.Parse(File.ReadAllBytes(Path.Combine(fixtures,"exchange","windows-origin.json")))),"the diagram saved now equals the one that was sent to the Mac");
            Check(win["nodes"].AsArray().All(n=>n["link"]?["workbook"]?.GetValue<string>()=="Coaching study.xlsx"&&n["link"]["sheet"].GetValue<string>()=="Study"),"only portable name and sheet in five bindings");
            Check(win["nodes"][0]["pin"].GetValue<bool>()&&win["nodes"][0]["link"]["heading"].GetValue<string>()=="Prior score","display alias and pin retained alongside original heading");
            await OpenFrom("windows-origin.json",5);
            Check(JsonNode.DeepEquals(win,await SaveTo("windows-control.json")),"Windows control reopens without losing fields");
        }
        foreach(var name in new[]{"mac-origin.json","mac-return.json"}){
            var path=Path.Combine(fixtures,"exchange",name);
            Check(File.Exists(path),name+" present for required return test");
            using var f=await Editor(main,null);
            Capture(f);
            var incoming=File.ReadAllBytes(path);
            Console.WriteLine(name+" "+Convert.ToHexString(SHA256.HashData(incoming)));
            var hash=name=="mac-origin.json"?"80DEBF84E85D2ACE21D7C59C329FEBC9BE969D249B9A6D0CDE155A4CBA2082FD":"641A8B123BDA4D399CA12C7777CB7DA17D5D1AD28DB4020C7CE94285CEEA681B";
            Check(Convert.ToHexString(SHA256.HashData(incoming))==hash,"input matches SHA-256 recorded on Mac");
            var model=JsonNode.Parse(incoming);
            await OpenFrom(name,5);
            await Expect("(()=>{window.eventsForTest=[];click('#refresh');click('#read');return q('#refresh').disabled&&q('#read').disabled&&!q('#review button')})()","refresh immediately suspends early reads and link review");
            await WaitJs("eventsForTest.some(m=>m.type==='context')&&!q('#refresh').disabled&&!q('#read').disabled","heading reader ready on receipt of workbook context");
            await Read(1,"A","E");
            await Expect("eventsForTest.filter(m=>m.type==='headers').length===1","one explicit range read after refresh");
            await Expect("t('#stats').endsWith('5 linked')&&q('#reviewArea').hidden","the refresh leaves the five links as they were");
            Check(JsonNode.DeepEquals(model,await SaveTo(Path.GetFileNameWithoutExtension(name)+"-control.json")),"all Mac fields preserved when saving from Windows");
            await Expect("t('#assessment').includes('Sufficient under this DAG')","adjustment remains sufficient on Windows");
            await Click("#showNode");
            if(name=="mac-origin.json"){
                await Change("nodePick","practice");
                await Change("label","Practice – Windows");
                await Click("#showEffect");
                var expected=model.DeepClone();
                var practice=expected["nodes"].AsArray().Single(n=>n["id"].GetValue<string>()=="practice");
                practice["label"]="Practice – Windows";
                Check(JsonNode.DeepEquals(expected,await SaveTo("windows-return.json")),"Windows changed only the intended display label and retained the Practice heading");
            }else{
                var expected=JsonNode.Parse(File.ReadAllBytes(Path.Combine(fixtures,"exchange","windows-origin.json")));
                var changed=expected["nodes"].AsArray().Single(n=>n["id"].GetValue<string>()=="C");
                changed["label"]="Practice – Mac";
                changed["x"]=6;
                changed["y"]=-6;
                Check(JsonNode.DeepEquals(expected,model),"Mac changed only variable C label and coordinates, retaining pins, links, arrows and roles");
                await Change("nodePick","C");
                await Expect("q('#label').value==='Practice – Mac'&&t('#bound').includes('Study!C1')&&t('#bound').includes('Practice')&&!t('#bound').includes('not found')","Mac edit visible and linked to the original Study C1");
                await Change("label","Editable after round trip");
                await Expect("q('#label').value==='Editable after round trip'&&!q('#undo').disabled","Windows accepts a further edit on the returned variable");
                await Click("#undo");
                Check(JsonNode.DeepEquals(model,await SaveTo("reopened-control.json")),"returned model editable with undo retaining all five links");
            }
            await Expect("errorsForTest.length===0","no script errors during exchange");
            Check(incoming.SequenceEqual(File.ReadAllBytes(path)),"original Mac file unchanged");
        }
        Check(!grid.Dirty&&bytes.SequenceEqual(File.ReadAllBytes(file)),"workbook unchanged");
    }
}

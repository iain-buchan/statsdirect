using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using StatsDirect.UI;
using SpreadsheetGear;
using System.Windows.Forms;

internal static partial class Program
{
    static string books => Path.Combine(scratch,"books");   // a property: static fields of the other files may be set first
    static string CloneBook(string original, string folder)
    {
        var root=Directory.CreateDirectory(Path.Combine(books,folder)).FullName;
        var file=Path.Combine(root,"Coaching study.xlsx");
        File.Copy(original,file,true);
        return file;
    }

    static JsonObject FromBook(string file)
    {
        using var s=File.OpenRead(file);
        var result=JsonNode.Parse(GraphicalPackage.Read(s))!.AsObject();
        GraphicalValidation.Library(result);
        return result;
    }
    static JsonNode Active(JsonObject lib)=>lib["models"].AsArray().Single(it=>it["id"].ToString()==lib["active"].ToString())["diagram"];
    static JsonNode Practice(JsonNode d)=>d["nodes"].AsArray().Single(it=>it["link"]?["heading"]?.ToString()=="Practice");
    static void Stamp(string f)=>Console.WriteLine("XLSX "+new FileInfo(f).Length+" bytes "+Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));
    static async Task SaveInside(int count=5)
    {
        await Expect("!q('#embed').disabled","Save in workbook is available");
        await Js("eventsForTest.length=0;");
        await Click("#embed");
        await WaitJs("eventsForTest.some(m=>m.type==='embedded'||m.type==='error')","workbook save finished");
        var feedback=await Js("return t('#activity');");
        Console.WriteLine("Editor feedback "+feedback);
        await Expect("eventsForTest.some(m=>m.type==='embedded'&&!m.message) && !eventsForTest.some(m=>m.type==='error')","native workbook save succeeded");
        await WaitJs("t('#stats').includes('"+count+" linked')","links confirmed after save");
        await Expect("q('#modelPick').value.length===32&&!t('#subtitle').includes('Unsaved')","selected persisted diagram, editor clean");
    }
    static async Task<frmSpreadsheetGear> OpenEmbedded(frmMain main,string file)
    {
        await Js("eventsForTest.length=0;");
        Check(main.OpenFile(file,false),"open workbook through StatsDirect");
        var grid=(frmSpreadsheetGear)main.ActiveMdiChild;
        Check(grid.GraphicalModels.HasModels,"workbook contains embedded models");
        await WaitJs("q('#modelPick')?.value?.length===32 && t('#stats').includes('5 linked')","automatically restored five links with no manual confirmation");
        await Expect("!eventsForTest.some(m=>m.type==='headers')&&q('#tray').children.length===0","automatic reopen reads no worksheet values into editor");
        await Expect("document.querySelectorAll('#savedLinks button').length===5&&!q('#savedLinks .unresolved')","five saved column links visible for inspection");
        await Expect("t('#assessment').includes('Sufficient under this DAG')","prior score adjustment preserved");
        Check(!grid.Dirty,"auto-opening the model leaves workbook clean");
        return grid;
    }
    static async Task Workbooks(frmMain main,string mode)
    {
        Directory.CreateDirectory(books);
        typeof(frmMain).GetMethod("AddTemplates",Members)!.Invoke(main,null);
        var sample=Path.Combine(fixtures,"Coaching study.xlsx");
        var initial=File.ReadAllBytes(sample);
        string origin=Book("windows-origin");
        if(mode=="book-switch")await DiagramSwitch(main);
        else if(mode=="book-export")await ExportWithDiagrams(main);
        else if(mode=="book-unsaved")await UnsavedWorkbook(main);
        else if(mode=="book-file"){
            // A local check: the workbook named by STATSDIRECT_GM_BOOK, one that this build wrote and a desktop Excel then saved.
            var given=Environment.GetEnvironmentVariable("STATSDIRECT_GM_BOOK");
            Check(File.Exists(given),"the workbook named by STATSDIRECT_GM_BOOK is there");
            var file=CloneBook(given,"file-"+Guid.NewGuid().ToString("N"));
            using var editor=await Editor(main,null);
            var grid=await OpenEmbedded(main,file);
            var expected=Environment.GetEnvironmentVariable("STATSDIRECT_GM_EXPECT_A2");
            object a2=null;
            grid.workbookView.WithLock(()=>a2=grid.workbookView.ActiveWorkbook.Worksheets["Study"].Cells["A2"].Value);
            if(expected!=null)Check(Convert.ToString(a2,System.Globalization.CultureInfo.InvariantCulture)==expected,"the cell changed outside StatsDirect holds "+expected);
            await Change("title","Saved again in StatsDirect");
            await Wait(()=>Task.FromResult(grid.Dirty),"the diagram edit waits for a save");
            await SaveInside();
            grid.Close();await WaitJs("q('#reader').hidden","workbook closed");
            grid=await OpenEmbedded(main,file);
            await Expect("q('#title').value==='Saved again in StatsDirect'","the diagram saved after the outside save reopens with its links");
            grid.Close();await WaitJs("q('#reader').hidden","workbook closed again");
        }
        else if(mode=="book-excel"||mode=="book-excelmac"){
            using var empty=await Editor(main,null);
            foreach(var which in mode=="book-excel" ? new[]{"ordinary","structural","delete","heading"} : new[]{"mac"})
                await ExcelSaved(main,which);
        }
        else if(mode=="book-generate"){
            var file=CloneBook(sample,"generated-"+Guid.NewGuid().ToString("N"));
            Check(main.OpenFile(file,false),"opened independent coaching workbook with no custom parts");
            var grid=(frmSpreadsheetGear)main.ActiveMdiChild;
            using(var f=await Editor(main,grid)){
                await WaitJs("t('#stats').includes('5 linked')","five initial links");
                await OpenFrom("mac-return.json",5);
                await Confirm(5);
                await SaveInside();
                Check(!grid.Dirty,"file saved and workbook clean");
                var lib=FromBook(file);
                Check(lib["models"].AsArray()[0]["anchors"].AsObject().Count==5,"five workbook-defined names recorded in document");
                Check(JsonNode.DeepEquals(Active(lib),JsonNode.Parse(File.ReadAllText(Path.Combine(fixtures,"exchange","mac-return.json")))),"exact Mac-edited diagram embedded through Windows editor");
                Stamp(file);
                await Expect("errorsForTest.length===0","no editor errors while embedding");
            }
            grid.Close();
            using var empty=await Editor(main,null);
            await OpenEmbedded(main,file);
            await Expect("t('#map').includes('Practice – Mac')","auto-opened the correct diagram");
            // For the local Excel check (see README.md): keep a copy of the workbook that this build wrote.
            var keep=Environment.GetEnvironmentVariable("STATSDIRECT_GM_KEEP");
            if(!string.IsNullOrEmpty(keep))File.Copy(file,keep,true);
        }
        else if(mode=="book-mac"||mode=="book-replay"){
            string input=Book("mac-origin");
            var expected=Active(FromBook(input)).DeepClone();
            string file=CloneBook(input,mode=="book-mac"?"windows-return":"replay-"+Guid.NewGuid().ToString("N"));
            using var editor=await Editor(main,null);
            var receiver=await OpenEmbedded(main,file);
            await Expect("t('#map').includes('Résultat initial')&&t('#map').includes('Motivation')","Mac accented and unmeasured variables rendered");
            await Click("#showNode");
            await Change("nodePick","practice");
            await Expect("t('#bound').includes('Study!C1')&&q('#label').value==='Practice'","Mac model opens at original C1");
            await Change("label","Practice – Windows workbook");
            await Click("#showEffect");
            await SaveInside();
            Practice(expected)["label"]="Practice – Windows workbook";
            Check(JsonNode.DeepEquals(expected,Active(FromBook(file))),"only the intended display label changed in Mac workbook");
            Check(!receiver.Dirty,"edited workbook is clean after Save in workbook");
            Stamp(file);
            await Expect("errorsForTest.length===0","no editor errors in Mac workbook");
        }
        else if(mode=="book-return"){
            string input=Book("mac-return");
            var bytes=File.ReadAllBytes(input);
            Check(Convert.ToHexString(SHA256.HashData(bytes))=="0FCAED10148B614DF6EAF824F57DD83357B74F256719C10061B46059BEB183D5","returned workbook matches the Mac SHA-256");
            var expected=FromBook(origin);
            var d=Active(expected);
            var c=Practice(d);
            c["label"]="Practice – Mac workbook";c["x"]=12;c["y"]=0;
            foreach(var n in d["nodes"].AsArray())n["link"]["workbook"]="windows-origin.xlsx";
            Check(JsonNode.DeepEquals(expected,FromBook(input)),"only trial filename, intended C label and position changed on Mac, original anchor IDs intact");
            string file=CloneBook(input,"trial-seed");
            using var editor=await Editor(main,null);
            var grid=await OpenEmbedded(main,file);
            await Click("#savedLinks button:nth-child(3)");
            await Expect("t('#bound').includes('Coaching study.xlsx')&&t('#bound').includes('Study!C1')&&q('#label').value==='Practice – Mac workbook'","Mac change visible at original C1 even after file rename");
            await Change("label","Editable after Windows to Mac to Windows");
            await Wait(()=>Task.FromResult(grid.Dirty),"returned model editable on Windows");
            await Click("#undo");
            await Wait(()=>Task.FromResult(!grid.Dirty),"undo returns to clean model");
            await Click("#showEffect");
            await OpenFrom("mac-origin.json",5);
            await Read(1,"A","E");await Confirm(5);
            await SaveInside();
            await Change("modelPick",expected["active"].ToString());
            await SaveInside();
            var saved=FromBook(file);
            Check(saved["models"].AsArray().Count==2,"trial workbook contains both portable models");
            foreach(var n in d["nodes"].AsArray())n["link"]["workbook"]="Coaching study.xlsx";
            Check(JsonNode.DeepEquals(d,Active(saved)),"primary diagram unchanged after adding the second model");
            Check(JsonNode.DeepEquals(saved["models"].AsArray()[0]["anchors"],expected["models"].AsArray()[0]["anchors"]),"primary anchors stable through another save");
            grid.Close();
            await WaitJs("q('#reader').hidden","trial closed");
            var open=await OpenEmbedded(main,file);
            await Expect("q('#modelPick').options.length===3&&t('#map').includes('Practice – Mac workbook')","trial opens on Mac edit with both models in the picker");
            Stamp(file);
            await Expect("errorsForTest.length===0","no script errors during returned workbook trial");
            Check(bytes.SequenceEqual(File.ReadAllBytes(input)),"received Mac workbook unchanged");
        }
        else if(mode=="book-suite"||mode=="book-changed"){
            using var editor=await Editor(main,null);
            var file=CloneBook(origin,"suite-"+Guid.NewGuid().ToString("N"));
            var grid=await OpenEmbedded(main,file);
            var first=FromBook(file)["active"].ToString();
            await Click("#showNode"); await Change("nodePick","C");
            await Change("label","Saved with workbook");
            await Wait(()=>Task.FromResult(grid.Dirty),"editing attached diagram makes workbook dirty");
            await Click("#undo");
            await Wait(()=>Task.FromResult(!grid.Dirty),"undo clears diagram-only dirty flag");
            await Change("nodePick","C");
            await Change("label","Saved with workbook");
            await Wait(()=>Task.FromResult(grid.Dirty),"restaged edit ready for ordinary workbook save");
            Check(grid.SaveContents(),"normal workbook Save succeeded");
            Check(Practice(Active(FromBook(file)))["label"].ToString()=="Saved with workbook","workbook Save included latest attached diagram edit");
            await WaitJs("!t('#subtitle').includes('Unsaved')&&t('#stats').includes('5 linked')","ordinary workbook save acknowledges editor changes");
            await Click("#blank");
            await OpenFrom("mac-origin.json",5);
            await Read(1,"A","E");await Confirm(5);
            await SaveInside();
            var second=FromBook(file)["active"].ToString();
            Check(first!=second&&FromBook(file)["models"].AsArray().Count==2,"two independent diagrams in one workbook");
            await Change("modelPick",first);
            await Expect("t('#map').includes('Saved with workbook')&&t('#stats').includes('5 linked')","switch to first model with edits and links");
            await Change("modelPick",second);
            await Expect("t('#map').includes('Motivation')&&t('#stats').includes('5 linked')","switch to second model with unmeasured variable and links");
            var view=grid.workbookView;
            view.WithLock(()=>{
                var sheet=view.ActiveWorksheet;
                sheet.Name="Étude d'été";
                sheet.Cells["A1"].EntireColumn.Insert(InsertShiftDirection.Right);
                sheet.Cells["D1"].Value="Practice renamed";
            });
            await Click("#refresh");
            await WaitJs("q('#sheet').value===\"Étude d'été\" && t('#stats').includes('5 linked')","automatic reattachment after sheet rename, insert and heading rename");
            await Click("#showNode");await Change("nodePick","practice");
            await Expect("t('#bound').includes(\"Étude d'été!D1\") && q('#label').value==='Practice'","Practice followed its original column and display label");
            string copy=Path.Combine(Path.GetDirectoryName(file),"Renamed study.xlsx");
            var saveAs=typeof(frmSpreadsheetGear).GetMethod("SaveWorkbookAs",Members)!;
            Check((bool)saveAs.Invoke(grid,new object[]{copy}),"ordinary Save As after structural edits");
            var lib=FromBook(copy);
            foreach(var m in lib["models"].AsArray()){
                var link=Practice(m["diagram"])["link"];
                Check(link["workbook"].ToString()=="Renamed study.xlsx"&&link["sheet"].ToString()=="Étude d'été"&&link["column"].ToString()=="D","stored coordinates follow the sheet, column and filename");
            }
            Check(Practice(Active(FromBook(file)))["link"]["column"].ToString()=="C","previous file kept its own links");
            string legacy=Path.Combine(Path.GetDirectoryName(file),"Legacy.xls");
            try { saveAs.Invoke(grid,new object[]{legacy});throw new Exception("Lossy save was allowed"); }
            catch(TargetInvocationException e) when(e.InnerException is IOException) { Check(!File.Exists(legacy),"lossy format blocked before writing"); }
            grid.Close();
            await WaitJs("q('#reader').hidden","workbook closed");
            grid=await OpenEmbedded(main,copy);
            await Expect("t('#map').includes('Motivation')&&q('#modelPick').options.length===3","both diagrams and active one restored after Save As");
            grid.workbookView.WithLock(()=>grid.workbookView.ActiveWorksheet.Cells["D1"].EntireColumn.Delete(DeleteShiftDirection.Left));
            await Click("#refresh");
            await WaitJs("t('#stats').includes('4 linked') && t('#stats').includes('1 links to review')","deleting Practice leaves four attached links and one unresolved");
            await Click("#showNode"); await Change("nodePick","practice");
            await Expect("t('#bound').includes('Missing column')","deleted variable was not assigned to the next column");
            Check(grid.SaveContents(),"save workbook with a broken anchor");
            grid.Close();
            await WaitJs("q('#reader').hidden","workbook with unresolved link closed");
            Check(main.OpenFile(copy,false),"reopened workbook after deletion");
            await WaitJs("t('#stats').includes('4 linked')&&t('#stats').includes('1 links to review')","broken link still unresolved after reopen");
            await Change("modelPick",first);
            await Expect("t('#map').includes('Saved with workbook')&&t('#stats').includes('4 linked')","second affected diagram also safe from silent retargeting");
            grid=(frmSpreadsheetGear)main.ActiveMdiChild;
            grid.workbookView.WithLock(()=>{
                var s=grid.workbookView.ActiveWorksheet;
                s.Cells["D1"].EntireColumn.Insert(InsertShiftDirection.Right);
                s.Cells["D1"].Value="Practice";
            });
            await Click("#refresh");
            await WaitJs("!q('#read').disabled&&t('#stats').includes('4 linked')","identical replacement heading cannot revive a deleted reference");
            await Read(1,"A","E");
            await Click("#showNode");await Change("nodePick","C");
            await Expect("q('#column').value==='3'&&!q('#link').disabled&&t('#bound').includes('Missing column')","matching replacement is proposed for explicit repair only");
            await Click("#link"); await Click("#yes");
            await WaitJs("t('#stats').includes('5 linked')","explicit repair restored five links");
            await Wait(()=>Task.FromResult(grid.Dirty),"pending attachment repair marks workbook dirty");
            var unrelated=CloneBook(Book("two-models"),"switch-repair-"+Guid.NewGuid().ToString("N"));
            Check(main.OpenFile(unrelated,false),"open unrelated two-model workbook with pending link repair");
            var other=(frmSpreadsheetGear)main.ActiveMdiChild;
            await WaitJs("t('#book')==='Coaching study.xlsx'&&t('#stats').includes('0 linked')","pending draft is not linked to the other workbook");
            await Expect("t('#map').includes('Saved with workbook')&&t('#subtitle').includes('Unsaved changes')","pending draft still displayed");
            if(mode=="book-changed"){
                grid.workbookView.WithLock(()=>grid.workbookView.ActiveWorksheet.Cells["D1"].Value="Replacement");
            }
            other.Close();grid.Activate();
            await WaitJs("t('#book')==='Renamed study.xlsx'&&q('#modelPick').value==='"+first+"'","return to original workbook and model");
            if(mode=="book-changed"){
                await Expect("t('#stats').includes('4 linked')&&t('#subtitle').includes('Unsaved changes')&&q('#savedLinks .unresolved')","no stale confirmation if source heading changed while away");
                await Expect("errorsForTest.length===0","no script errors in changed source test");
                Check(initial.SequenceEqual(File.ReadAllBytes(sample)),"original synthetic workbook unchanged");
                return;
            }
            await Expect("t('#stats').includes('5 linked')&&t('#subtitle').includes('Unsaved changes')&&!q('#savedLinks .unresolved')","pending repair still confirmed on return to unchanged workbook");
            await Click("#undo");
            await Expect("t('#stats').includes('4 linked')","undo returns to unconfirmed replacement");
            await Click("#redo");
            await Expect("t('#stats').includes('5 linked')","redo reinstates explicit repair");
            foreach(var ext in new[]{".csv",".rds",".RData"}){
                string export=Path.ChangeExtension(copy,ext);
                try { saveAs.Invoke(grid,new object[]{export});throw new Exception("Unexpected non-workbook save"); }
                catch(TargetInvocationException e) when(e.InnerException is IOException){Check(grid.Dirty&&!File.Exists(export),"unsaved diagram protected on "+ext+" save");}
            }
            await Click("#showEffect");await SaveInside();
            grid.Close();await WaitJs("q('#reader').hidden","repaired workbook closed");
            await OpenEmbedded(main,copy);
            await Expect("t('#map').includes('Saved with workbook')","same-text repair persisted without changing display name");
            await Change("modelPick",second);
            await Expect("t('#stats').includes('4 linked')","relinking in one diagram leaves the other unresolved");
            await Expect("errorsForTest.length===0","no script errors during structural edits");
        }
        else throw new ArgumentException(mode);
        Check(initial.SequenceEqual(File.ReadAllBytes(sample)),"original synthetic workbook unchanged");
    }
}

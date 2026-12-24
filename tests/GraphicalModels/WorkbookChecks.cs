using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using StatsDirect.UI;
using SpreadsheetGear;
using System.Windows.Forms;

// Workbooks that hold diagrams: StatsDirect 5.4.14 to 5.4.16, and StatsDirect for Mac, could save them there. Such a workbook still
// opens its diagrams, with their column links, and keeps them through its own saves. The editor shows them and never writes them:
// a changed diagram is kept as a file of its own.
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
    // Two diagrams or libraries that should be the same: both are written when they are not, for the reader of a failed run.
    static void Same(JsonNode expected,JsonNode found,string label)
    {
        bool same=JsonNode.DeepEquals(expected,found);
        if(!same)Console.WriteLine("NOTE expected "+expected.ToJsonString()+"\nNOTE found    "+found.ToJsonString());
        Check(same,label);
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
        await Expect("t('#subtitle')==='From the workbook · '+t('#book') && !q('#modelList').hidden && !q('#modelNote').hidden && t('#modelNote').includes('Changes are not written to the workbook')",
            "the diagram is shown as the workbook's, with the note that changes are not written to the workbook");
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
        else if(mode=="book-excel"||mode=="book-excelmac"){
            using var empty=await Editor(main,null);
            foreach(var which in mode=="book-excel" ? new[]{"ordinary","structural","delete","heading"} : new[]{"mac"})
                await ExcelSaved(main,which);
        }
        else if(mode=="book-mac"){
            // A workbook saved by StatsDirect for Mac. Its diagram opens with its links; a change made here is the editor's own,
            // kept with Save diagram as a file, and the workbook stays as it was.
            string input=Book("mac-origin");
            var stored=Active(FromBook(input));
            string file=CloneBook(input,"mac-"+Guid.NewGuid().ToString("N"));
            var bytes=File.ReadAllBytes(file);
            using var editor=await Editor(main,null);
            var receiver=await OpenEmbedded(main,file);
            await Expect("t('#map').includes('Résultat initial')&&t('#map').includes('Motivation')","Mac accented and unmeasured variables rendered");
            await Click("#showNode");
            await Change("nodePick","practice");
            await Expect("t('#bound').includes('Study!C1')&&q('#label').value==='Practice'","Mac model opens at original C1");
            await Change("label","Practice – Windows");
            await Click("#showEffect");
            await Expect("t('#subtitle')==='Unsaved changes · Coaching study.xlsx'&&t('#stats').includes('5 linked')&&q('#modelPick').value.length===32","the change is the editor's own unsaved change, and the five links stay confirmed");
            Check(!receiver.Dirty,"a change to the diagram does not change the workbook");
            string kept=Path.Combine(Path.GetDirectoryName(file)!,"From the Mac.json");
            var choose=GraphicalModelsView.ChooseSaveName;
            var suggested=new List<string>();
            GraphicalModelsView.ChooseSaveName=(_,_,name)=>{suggested.Add(name);return kept;};
            try
            {
                await Js("eventsForTest.length=0;");
                await Click("#save");
                await WaitJs("eventsForTest.some(m=>m.type==='saved'||m.type==='error')","Save diagram answered");
            }
            finally{GraphicalModelsView.ChooseSaveName=choose;}
            await Expect("!eventsForTest.some(m=>m.type==='error')&&t('#subtitle')==='Saved · From the Mac.json'&&t('#stats').includes('5 linked')","the changed diagram is saved as a file of its own, with its links still confirmed");
            Check(suggested.Count==1&&suggested[0]==stored["title"]+".json","the file name suggested is the diagram's title");
            var expected=stored.DeepClone();
            Practice(expected)["label"]="Practice – Windows";
            foreach(var n in expected["nodes"].AsArray())if(n["link"] is JsonObject link)link["workbook"]="Coaching study.xlsx";
            Same(expected,JsonNode.Parse(File.ReadAllBytes(kept)),"the file holds the Mac's diagram with only the intended label changed");
            Check(!receiver.Dirty&&bytes.SequenceEqual(File.ReadAllBytes(file)),"the workbook is untouched: in StatsDirect and on disk");
            // The workbook's own save keeps its diagram as the Mac saved it, and the editor keeps its links.
            receiver.workbookView.WithLock(()=>receiver.workbookView.ActiveWorksheet.Cells["H9"].Value="A later worksheet edit");
            await Wait(()=>Task.FromResult(receiver.Dirty),"a worksheet edit follows");
            Check(receiver.SaveContents(),"the workbook saves");
            Same(FromBook(input),FromBook(file),"the workbook's own save keeps its diagram and the column links as they were");
            await Click("#refresh");
            await WaitJs("!q('#refresh').disabled&&t('#stats').includes('5 linked')&&t('#subtitle')==='Saved · From the Mac.json'","after the worksheet edit and the save the editor still has its five confirmed links and its file");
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
            string file=CloneBook(input,"return-"+Guid.NewGuid().ToString("N"));
            using var editor=await Editor(main,null);
            var grid=await OpenEmbedded(main,file);
            await Click("#savedLinks button:nth-child(3)");
            await Expect("t('#bound').includes('Coaching study.xlsx')&&t('#bound').includes('Study!C1')&&q('#label').value==='Practice – Mac workbook'","Mac change visible at original C1 even after file rename");
            await Change("label","Editable after Windows to Mac to Windows");
            await WaitJs("t('#subtitle').startsWith('Unsaved changes')&&!q('#undo').disabled","the returned diagram is editable on Windows");
            Check(!grid.Dirty,"the change does not touch the workbook");
            await Click("#undo");
            await WaitJs("t('#subtitle')==='From the workbook · Coaching study.xlsx'&&t('#stats').includes('5 linked')","undo returns to the diagram as the workbook holds it");
            await Expect("errorsForTest.length===0","no script errors during returned workbook trial");
            Check(bytes.SequenceEqual(File.ReadAllBytes(input))&&bytes.SequenceEqual(File.ReadAllBytes(file)),"received Mac workbook unchanged");
        }
        else if(mode=="book-suite"){
            // The links of a workbook's diagrams follow their columns, and the workbook's own Save and Save As keep the diagrams.
            using var editor=await Editor(main,null);
            var file=CloneBook(Book("two-models"),"suite-"+Guid.NewGuid().ToString("N"));
            var before=FromBook(file);
            var first=before["active"].ToString();
            var other=before["models"].AsArray().Single(m=>m["id"].ToString()!=first);
            var second=other["id"].ToString();
            var grid=await OpenEmbedded(main,file);
            var view=grid.workbookView;
            view.WithLock(()=>{
                var sheet=view.ActiveWorksheet;
                sheet.Name="Étude d'été";
                sheet.Cells["A1"].EntireColumn.Insert(InsertShiftDirection.Right);
                sheet.Cells["D1"].Value="Practice renamed";
            });
            await Click("#refresh");
            await WaitJs("q('#sheet').value===\"Étude d'été\" && t('#stats').includes('5 linked')","the links follow a renamed sheet, an inserted column and a renamed heading");
            await Expect("q('#savedLinks button:nth-child(3)').title.includes(\"Étude d'été!D1\")&&t('#subtitle').startsWith('From the workbook')","Practice followed its column, and the diagram counts as unchanged");
            string copy=Path.Combine(Path.GetDirectoryName(file),"Renamed study.xlsx");
            var saveAs=typeof(frmSpreadsheetGear).GetMethod("SaveWorkbookAs",Members)!;
            Check((bool)saveAs.Invoke(grid,new object[]{copy}),"ordinary Save As after structural edits");
            var lib=FromBook(copy);
            Check(lib["models"].AsArray().Count==2&&lib["active"].ToString()==first,"Save As keeps both diagrams and the active one");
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
            await Expect("q('#modelPick').options.length===3&&q('#modelPick').value==='"+first+"'","both diagrams and the active one restored after Save As");
            // A deleted column leaves its link unresolved, in both diagrams: a link never moves to the next column.
            grid.workbookView.WithLock(()=>grid.workbookView.ActiveWorksheet.Cells["D1"].EntireColumn.Delete(DeleteShiftDirection.Left));
            await Click("#refresh");
            await WaitJs("t('#stats').includes('4 linked') && t('#stats').endsWith('1 column not found')","deleting Practice leaves four attached links and one unresolved");
            await Click("#savedLinks button:nth-child(3)");
            await Expect("t('#bound').includes('This column was not found')","deleted variable was not assigned to the next column");
            await Click("#showEffect");
            Check(grid.SaveContents(),"save workbook with a broken anchor");
            grid.Close();
            await WaitJs("q('#reader').hidden","workbook with unresolved link closed");
            Check(main.OpenFile(copy,false),"reopened workbook after deletion");
            await WaitJs("q('#modelPick')?.value==='"+first+"'&&t('#stats').includes('4 linked')&&t('#stats').endsWith('1 column not found')","broken link still unresolved after reopen");
            await Change("modelPick",second);
            await WaitJs("q('#modelPick').value==='"+second+"'&&t('#map').includes('Motivation')&&t('#stats').includes('4 linked')","second affected diagram also safe from silent retargeting");
            grid=(frmSpreadsheetGear)main.ActiveMdiChild;
            grid.workbookView.WithLock(()=>{
                var s=grid.workbookView.ActiveWorksheet;
                s.Cells["D1"].EntireColumn.Insert(InsertShiftDirection.Right);
                s.Cells["D1"].Value="Practice";
            });
            await Click("#refresh");
            await WaitJs("!q('#read').disabled&&!q('#refresh').disabled&&t('#stats').includes('4 linked')","identical replacement heading cannot revive a deleted reference");
            await Read(1,"A","E");
            await Click("#showNode");await Change("nodePick",Practice(other["diagram"])["id"].ToString());
            await Expect("q('#column').value==='3'&&!q('#link').disabled&&t('#bound').includes('This column was not found')","matching replacement is proposed for explicit repair only");
            await Click("#link"); await Click("#yes");
            await WaitJs("t('#stats').includes('5 linked')","explicit repair restored five links");
            await Expect("t('#subtitle').startsWith('Unsaved changes')","the repair is the editor's own unsaved change, to be kept with Save diagram");
            await Expect("errorsForTest.length===0","no script errors during structural edits");
        }
        else throw new ArgumentException(mode);
        Check(initial.SequenceEqual(File.ReadAllBytes(sample)),"original synthetic workbook unchanged");
    }
}

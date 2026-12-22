using System.Text.Json;
using System.Text.Json.Nodes;
using StatsDirect.UI;
using System.Windows.Forms;

internal static partial class Program
{
    // A workbook with no file yet. Saving it shows the Save As dialog, a window with a message loop of its own.
    // This workbook stands in for that dialog alone: it runs a message loop as the dialog does, lets the test look
    // at the editor meanwhile, and then answers as Cancel or with a file name. The save itself is StatsDirect's own.
    private sealed class UnsavedBook : frmSpreadsheetGear
    {
        internal Func<Task> WhileOpen;
        internal string Answer;
        internal int Dialogs;
        internal override bool SaveAsContents()
        {
            Dialogs++;
            var look=WhileOpen();
            while(!look.IsCompleted){Application.DoEvents();Thread.Sleep(5);}
            look.GetAwaiter().GetResult();
            return Answer!=null && (bool)typeof(frmSpreadsheetGear).GetMethod("SaveWorkbookAs",Members)!.Invoke(this,new object[]{Answer})!;
        }
    }

    // What the editor shows behind the dialog: its message, its count of links, and what the workbook told it.
    private static async Task<JsonNode> BehindTheDialog()
    {
        // Long enough for anything that was waiting when the dialog opened to reach the page.
        await Task.Delay(300);
        var text=await Js("return JSON.stringify({activity:t('#activity'),stats:t('#stats'),subtitle:t('#subtitle'),events:eventsForTest.map(m=>m.type)});");
        return JsonNode.Parse(JsonSerializer.Deserialize<string>(text)!)!;
    }
    private static void SaveStaysQuiet(JsonNode seen,string answer)
    {
        Console.WriteLine("Behind the dialog "+seen.ToJsonString());
        Check(seen["activity"]!.ToString().StartsWith("Saving the diagram in ")&&seen["subtitle"]!.ToString().StartsWith("Saving workbook"),
            "while the Save As dialog is open the editor says that it is saving ("+answer+")");
        Check(seen["stats"]!.ToString().Contains("5 linked")&&!seen["stats"]!.ToString().Contains("review"),
            "while the Save As dialog is open the five links stay confirmed ("+answer+")");
        Check(!seen["events"]!.AsArray().Any(e=>e!.ToString() is "stale" or "context" or "error"),
            "the diagram's own save is not shown as a changed worksheet while the dialog is open ("+answer+")");
    }

    // Save in workbook for a workbook that has no file yet: the Save As dialog is cancelled, then answered.
    static async Task UnsavedWorkbook(frmMain main)
    {
        var book=new UnsavedBook();
        book.SetUnsavedName("New study");
        typeof(frmMain).GetMethod("SetUpForm",Members)!.Invoke(main,new object[]{book});
        Check(main.ActiveMdiChild==book&&string.IsNullOrEmpty(book.Path)&&book.CanEmbedModels,"a new workbook with no file is the active one");
        var view=book.workbookView;
        view.WithLock(()=>{
            var s=view.ActiveWorksheet;
            string[] headings={"Prior score","Coaching","Practice","Exam score","Survey reply"};
            for(int i=0;i<headings.Length;i++){s.Cells[0,i].Value=headings[i];s.Cells[1,i].Value=40+i;}
        });
        using var editor=await Editor(main,null);
        await Read(1,"A","E");
        await Click("#addall");
        await Expect("t('#stats').includes('5 variables')&&t('#stats').includes('5 linked')","five headings of the new workbook added as linked variables");
        await Click("#edge");
        await Expect("t('#stats').includes('1 arrows')","one arrow drawn");

        JsonNode seen=null;
        book.WhileOpen=async()=>seen=await BehindTheDialog();
        await Expect("!q('#embed').disabled","Save in workbook is available for a workbook with no file");
        await Js("eventsForTest.length=0;");
        await Click("#embed");
        await WaitJs("eventsForTest.some(m=>m.type==='embedded'||m.type==='error')","the Save As dialog was answered with Cancel");
        Check(book.Dialogs==1&&seen!=null,"a workbook with no file asks where to save");
        SaveStaysQuiet(seen,"Cancel");
        await Expect("t('#activity')==='The diagram is in the open workbook. Save the workbook as .xlsx to keep it on disk.'","after Cancel the editor says where the diagram is");
        await Expect("t('#stats').includes('5 linked')&&!t('#stats').includes('review')&&q('#modelPick').value.length===32","after Cancel the diagram is the workbook's own, with its five links");
        Check(book.Dirty&&book.GraphicalModels.HasModels&&string.IsNullOrEmpty(book.Path),"the diagram is in the open workbook, which still has no file");

        string file=Path.Combine(Directory.CreateDirectory(Path.Combine(books,"unsaved-"+Guid.NewGuid().ToString("N"))).FullName,"New study.xlsx");
        book.Answer=file;
        seen=null;
        await Js("eventsForTest.length=0;");
        await Click("#embed");
        await WaitJs("eventsForTest.some(m=>m.type==='embedded'||m.type==='error')","the Save As dialog was answered with a file name");
        Check(book.Dialogs==2&&seen!=null,"the workbook asks again where to save");
        SaveStaysQuiet(seen,"a file name");
        await Expect("t('#activity')==='Saved in New study.xlsx.'","after the save the editor names the file");
        await Expect("t('#stats').includes('5 linked')&&!t('#stats').includes('review')&&t('#subtitle').startsWith('Workbook diagram')","after the save the five links are confirmed and the editor is clean");
        Check(!book.Dirty&&string.Equals(book.Path,file,StringComparison.OrdinalIgnoreCase),"the workbook has its file and is clean");
        var lib=FromBook(file);
        Check(lib["models"]!.AsArray().Count==1&&lib["models"]!.AsArray()[0]!["anchors"]!.AsObject().Count==5,"the file holds the diagram and its five column links");
        Stamp(file);

        // The editor must go on hearing of real changes: a heading edited after the save is reported as before.
        await Js("eventsForTest.length=0;");
        view.WithLock(()=>view.ActiveWorksheet.Cells["A1"].Value="Earlier score");
        await WaitJs("eventsForTest.some(m=>m.type==='stale')&&eventsForTest.some(m=>m.type==='context')","a worksheet edit after the save is still reported to the editor");
        await Expect("errorsForTest.length===0","no page errors while saving a workbook with no file");
    }
}

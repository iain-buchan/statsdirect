using System.Reflection;
using StatsDirect.UI;
using SpreadsheetGear;

internal static partial class Program
{
    // A workbook keeps its diagrams only as an Excel workbook (.xlsx). A save that would move the document to another
    // format is refused before anything is written. One sheet of several exported to an RDS file for R leaves the
    // document as it is: its file, its diagrams and a diagram edit that is not yet saved.
    static async Task ExportWithDiagrams(frmMain main)
    {
        var file=CloneBook(Book("two-models"),"export-"+Guid.NewGuid().ToString("N"));
        var saved=File.ReadAllBytes(file);
        string folder=Path.GetDirectoryName(file)!;
        string title=Active(FromBook(file))["title"]!.ToString();
        using var editor=await Editor(main,null);
        var grid=await OpenEmbedded(main,file);
        var saveAs=typeof(frmSpreadsheetGear).GetMethod("SaveWorkbookAs",Members)!;
        bool Refused(string name)
        {
            string other=Path.Combine(folder,name);
            try { saveAs.Invoke(grid,new object[]{other}); return false; }
            catch(TargetInvocationException e) when(e.InnerException is IOException io&&io.Message.StartsWith("This workbook contains graphical models."))
            { return !File.Exists(other)&&string.Equals(grid.Path,file,StringComparison.OrdinalIgnoreCase); }
        }
        foreach(var name in new[]{"Other.xls","Other.xlsm","Other.rds","Other.RData"})
            Check(Refused(name),"a one-sheet workbook with diagrams does not move to "+Path.GetExtension(name));
        Check(!grid.Dirty&&saved.SequenceEqual(File.ReadAllBytes(file)),"refused saves leave the workbook clean and its file unchanged");

        // A second sheet, and a diagram edit, which is the editor's own.
        grid.workbookView.WithLock(()=>{
            var book=grid.workbookView.ActiveWorkbook;
            var study=book.ActiveWorksheet;
            var notes=book.Worksheets.Add();
            notes.Name="Notes";
            notes.Cells["A1"].Value="A second sheet";
            study.Select();
        });
        await Js("eventsForTest.length=0");
        await Click("#refresh");
        await WaitJs("eventsForTest.some(m=>m.type==='context')&&!q('#modelPick').disabled&&t('#stats').includes('5 linked')","the diagram stays linked with a second sheet in the workbook");
        await Change("title","Edited before export");
        await WaitJs("t('#subtitle').startsWith('Unsaved changes')","the diagram edit is the editor's own unsaved change");
        Check(grid.Dirty,"the workbook has its own unsaved change, the second sheet");

        string rds=Path.Combine(folder,"Study.rds");
        try
        {
            bool whole=(bool)saveAs.Invoke(grid,new object[]{rds})!;
            Check(!whole&&File.Exists(rds)&&new FileInfo(rds).Length>0,"one sheet of two is exported to an RDS file");
            Check(string.Equals(grid.Path,file,StringComparison.OrdinalIgnoreCase)&&grid.GraphicalModels.HasModels,"the workbook keeps its name and its diagrams after the export");
            Check(grid.Dirty&&saved.SequenceEqual(File.ReadAllBytes(file)),"the export leaves the workbook unsaved and its file unchanged");
            await Expect("t('#subtitle').includes('Unsaved changes')&&q('#title').value==='Edited before export'","the diagram edit is still waiting after the export");
        }
        catch(TargetInvocationException e) when(e.InnerException is OperationCanceledException)
        {
            Console.WriteLine("SKIP one sheet exported to an RDS file: R is not installed here");
        }
        Check(Refused("Other.RData"),"a workbook with diagrams does not move to an RData file, with two sheets either");

        Check(grid.SaveContents(),"the workbook's own save follows");
        var library=FromBook(file);
        Check(!grid.Dirty&&library["models"]!.AsArray().Count==2&&Active(library)["title"]!.ToString()==title&&title!="Edited before export","the save holds both diagrams as they were: the diagram edit is not the workbook's");
        await Expect("t('#subtitle').startsWith('Unsaved changes')&&q('#title').value==='Edited before export'&&errorsForTest.length===0","the edit is still the editor's own, to be kept with Save diagram, and there are no page errors");
        grid.Close();
        await WaitJs("q('#reader').hidden","workbook closed");
    }
}

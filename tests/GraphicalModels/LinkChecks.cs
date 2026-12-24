using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.WinForms;
using SpreadsheetGear;
using StatsDirect.UI;

// The columns that a diagram is linked to, in the real main window. The designer finds them again by itself whenever a diagram is opened
// or a workbook changes, and it says in words what it could not find.
internal static partial class Program
{
    private const string AllFive="same same same same same";

    private static async Task Links(frmMain main)
    {
        typeof(frmMain).GetMethod("AddTemplates",Members)!.Invoke(main,null);
        string file=Sample();
        byte[] bytes=File.ReadAllBytes(file);
        Check(main.OpenFile(file,false) && main.ActiveMdiChild is frmSpreadsheetGear,"the study workbook opens");
        var grid=(frmSpreadsheetGear)main.ActiveMdiChild;

        // Iain's report of 24 December 2026: the diagram was added to a report, the designer's tab was closed, and a double-click on the
        // diagram in the report opened the designer again with a question mark beside the letter of each linked column.
        var view=await Editor(main,grid);
        string before=await Captions();
        await Js("eventsForTest.length=0;");
        await Click("#report");
        await WaitJs("eventsForTest.some(m=>m.type==='reported')","the diagram goes into a report");
        var report=main.MdiChildren.OfType<frmReportWebView>().Single();
        await report.LearningReport.Ready;
        await WaitReport(report,"document.querySelectorAll('.report-entry .report-media svg').length===1","the report shows it");
        view.Window.Close();
        await Wait(()=>Task.FromResult(!main.MdiChildren.OfType<frmGraphicalModels>().Any()),"the designer's tab is closed, with nothing to save");
        view=await Again(main,report,0);
        await Task.Delay(1500);   // the designer has asked about the links and has its answer by now
        Check(await Captions()==before && !before.Contains('?') && before.Contains("A · Adjusted"),"every variable says what it said before the tab was closed");
        await Expect("q('#reviewArea').hidden && t('#stats').endsWith('5 linked') && !eventsForTest.some(m=>m.type==='headers')","nothing is left for the user to do, and no heading list was read");
        Check(!view.Window.Text.EndsWith("*"),"there is nothing to save");
        Capture(view);
        JsonNode original=await SaveTo("links-original.json");
        async Task Edit(frmSpreadsheetGear book,Action<IWorksheet> change)
        {
            await Fresh();
            book.workbookView.WithLock(()=>change(book.workbookView.ActiveWorkbook.Worksheets["Study"]??book.workbookView.ActiveWorksheet));
        }
        async Task Same(string label){await Known(AllFive,label);await Expect("q('#reviewArea').hidden && !t('#map').includes('?')","and nothing is said about them");}

        // Another workbook in front: the linked one is still open, and is the one that counts.
        await Fresh();
        var other=(frmSpreadsheetGear)main.CreateGrid("Other data");
        await WaitJs("t('#book')==='Other data'","another workbook comes to the front");
        await Same("the columns are still found in the workbook that the links name");
        other.Close();
        grid.Activate();
        await WaitJs("t('#book')==='Coaching study.xlsx'","the linked workbook is in front again");

        // Swapping the two columns must change both letters together, across an ordinary report round trip.
        static void Swap(IWorksheet sheet)
        {
            for (int row = 0; row < 13; row++)
            {
                var first = sheet.Cells[row,2].Value;
                sheet.Cells[row,2].Value = sheet.Cells[row,3].Value;
                sheet.Cells[row,3].Value = first;
            }
        }
        await Change("title","Change before column swap");
        await Edit(grid, Swap);
        await Same("the links survive a swap of two complete columns");
        await Expect("t('[data-node=C]').includes('D · ') && t('[data-node=D]').includes('C · ')", "the links exchanged letters");
        foreach (var action in new[]{"undo","redo","undo"})
        {
            await Click("#"+action);
            await WaitJs("q('#title').value"+(action=="redo"?"===":"!==")+"'Change before column swap'",action+" changes the title");
            await WaitJs("t('[data-node=C]').includes('D · ') && t('[data-node=D]').includes('C · ') && t('#stats').endsWith('5 linked')",
                action+" keeps the two moved links in their new places");
        }
        await Edit(grid, Swap);
        await Same("the swapped columns were restored");

        // A column with the same heading was put in the place of the linked one. The heading cannot tell which of the two is meant: the link
        // stays in its place, and the variable's details say that there is another.
        await Edit(grid, s => {
            s.Cells["C1"].EntireColumn.Insert(InsertShiftDirection.Right);
            s.Cells["C1"].Value="Practice";
            s.Cells["C2"].Value="OTHER-SERIES";
        });
        await WaitJs("t('[data-node=D]').includes('E · Outcome')", "inserting a repeated heading moves the other columns");
        await Expect("!JSON.stringify(eventsForTest).includes('OTHER-SERIES')", "no observation was sent to the designer");
        await Click("#showNode");await Change("nodePick","C");
        await WaitJs("t('#bound').includes('Another column in this row has the same heading. Check that column C is the one you want.')",
            "a second column with the heading of a linked one is pointed out in the variable's details");
        await Edit(grid,s=>s.Cells["C1"].EntireColumn.Delete(DeleteShiftDirection.Left));
        await Same("the column is taken out again");
        await WaitJs("t('#bound').includes('Practice') && !t('#bound').includes('Another column')","with one such column there is nothing to point out");

        // Columns that move, a worksheet with another name, and a hidden one.
        await Edit(grid,s=>s.Cells["B1"].EntireColumn.Insert(InsertShiftDirection.Right));
        await WaitJs("t('[data-node=D]').includes('E · Outcome')","a column is inserted: the links follow the columns after it");
        await Same("all five are found");
        Check(!view.Window.Text.EndsWith("*"),"which leaves nothing to save");
        await Edit(grid,s=>s.Name="Étude d'été");
        await Click("#refresh");   // as the designer does by itself when it comes to the front
        await Same("the worksheet is renamed: all five are found under its new name");
        Check((await SaveTo("links-sheet.json"))["nodes"]!.AsArray().All(n=>(string)n!["link"]!["sheet"]=="Étude d'été"),"which the links have now");
        await Edit(grid,s=>{s.Name="Study";s.Cells["B1"].EntireColumn.Delete(DeleteShiftDirection.Left);});
        await Click("#refresh");
        await Same("both are taken back");
        await Fresh();
        grid.workbookView.WithLock(()=>{
            var extra=grid.workbookView.ActiveWorkbook.Worksheets.Add();extra.Name="Notes";extra.Select();
            grid.workbookView.ActiveWorkbook.Worksheets["Study"].Visible=SheetVisibility.Hidden;
        });
        await Click("#refresh");
        await WaitJs("q('#sheet').value==='Notes'","the worksheet is hidden behind another one");
        await Same("its columns are found all the same");
        Check(JsonNode.DeepEquals(original,await SaveTo("links-back.json")),"the diagram is what it was at the start");
        grid.workbookView.WithLock(()=>{
            var s=grid.workbookView.ActiveWorkbook.Worksheets["Study"];s.Visible=SheetVisibility.Visible;s.Select();
        });

        // A deleted column: the next one moves into its place, and the deleted one is named.
        object[] practice=grid.workbookView.WithLock(()=>Enumerable.Range(0,20).Select(r=>grid.workbookView.ActiveWorkbook.Worksheets["Study"].Cells[r,2].Value).ToArray());
        await Edit(grid,s=>s.Cells["C1"].EntireColumn.Delete(DeleteShiftDirection.Left));
        await Known("same same changed same same","a linked column is deleted: the other four are found");
        await Expect("t('#review').startsWith('The linked column of Practice (Study!C1) was not found. To link again,') && t('[data-node=C]').includes('C not found') && t('[data-node=D]').includes('C · Outcome') && !t('#map').includes('?')",
            "the deleted column is named in words, and the next one has its place");
        var deleted=await SaveTo("links-deleted.json");
        Check(deleted["nodes"]!.AsArray().Select(n=>(string)n!["link"]!["workbook"]+"!"+n["link"]!["column"]).Distinct().Count()==5,"a diagram with a deleted column can be saved: no two links have one place");
        await Edit(grid,s=>{s.Cells["C1"].EntireColumn.Insert(InsertShiftDirection.Right);for(int r=0;r<practice.Length;r++)s.Cells[r,2].Value=practice[r];});
        await Same("the column is put back, and is found again");
        Check(JsonNode.DeepEquals(original,await SaveTo("links-restored.json")),"with the diagram as it was");

        // A heading that says something else, a formula, and the same heading in two places.
        await Edit(grid,s=>s.Cells["C1"].Value="SUPPRESSED heading");
        await Known("same same changed same same","a changed heading is not found");
        await Expect("!JSON.stringify(eventsForTest).includes('SUPPRESSED')","and the page is never told what the cell says now");
        await Edit(grid,s=>{s.Cells["G1"].Value="Practice";s.Cells["H1"].Value="Practice";});
        await Known("same same changed same same","the heading is typed over two other columns: which of the two is meant is for the user to say");
        await Edit(grid,s=>s.Cells["H1"].Value="");
        await Known(AllFive,"with one of them left, the link goes there");
        await Expect("t('[data-node=C]').includes('G · ')","to column G");
        await Edit(grid,s=>{s.Cells["G1"].Value="";s.Cells["C1"].Formula="=\"Practice\"";});
        await Known("same same changed same same","a formula is not a heading");
        await Edit(grid,s=>s.Cells["C1"].Value="Practice hours");
        await Known("same same changed same same","nor is another heading");
        await Read(1,"A","E");
        await Click("#showNode");await Change("nodePick","C");await Change("column","2");
        await Click("#link");await Click("#yes");
        await WaitJs("t('#stats').endsWith('5 linked') && t('#bound').includes('Practice hours')","the user links the variable to the renamed column");
        await Edit(grid,s=>s.Cells["C1"].Value="Practice");
        await Known("same same changed same same","the old heading is not the linked one any more");
        await Fresh();
        await Click("#undo");
        await Known("same","Undo returns to the link as it was, which is found");
        await Js("click('#showEffect');");
        await Expect("q('#reviewArea').hidden && t('#stats').endsWith('5 linked')","with nothing left to say");

        // The workbook is closed. A copy of it under another name is offered, not taken.
        string copy=Path.Combine(Path.GetDirectoryName(file)!,"Copy of the study.xlsx");
        File.Copy(file,copy);
        typeof(StatsDirectForm).GetProperty("Dirty",Members)!.SetValue(grid,false);
        await Fresh();
        grid.Close();
        await Known("closed closed closed closed closed","the workbook is closed");
        await Expect("t('#review').startsWith('The linked columns are in Coaching study.xlsx, which is not open.') && !q('#review button') && !t('#map').includes('?') && t('#stats').endsWith('5 linked')","the notice names it, and the diagram stays as it is");
        Check(main.OpenFile(copy,false),"a copy under another name is opened");
        var second=(frmSpreadsheetGear)main.ActiveMdiChild;
        await Known("here here here here here","it has the same columns");
        await Expect("t('#review').includes('Copy of the study.xlsx has the same columns.') && q('#review button').textContent==='Link to Copy of the study.xlsx'","which the notice says, with a button to link to it");
        Check(!view.Window.Text.EndsWith("*"),"nothing is linked unasked");
        await Click("#review button");
        await WaitJs("q('#reviewArea').hidden && t('#stats').endsWith('5 linked')","one click links all five to the copy");
        await Wait(()=>Task.FromResult(view.Window.Text.EndsWith("*")),"which is a change to save");
        await Click("#undo");
        await WaitJs("t('#review').includes('Copy of the study.xlsx has the same columns.')","and Undo takes it back");

        // The workbook is opened again behind the copy, and another workbook with its name stands in front of it.
        await Fresh();
        Check(main.OpenFile(file,false),"the linked workbook is opened again");
        await Same("its columns are found");
        await Fresh();
        second.Activate();
        await WaitJs("t('#book')==='Copy of the study.xlsx'","the copy comes to the front");
        await Same("the linked workbook counts, not the copy in front");
        string namesake=Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(file)!,"other")).FullName,"Coaching study.xlsx");
        second.workbookView.WithLock(()=>{var s=second.workbookView.ActiveWorksheet;foreach(string cell in new[]{"A1","B1","C1","D1","E1"})s.Cells[cell].Value="Other "+cell;});
        var saveAs=typeof(frmSpreadsheetGear).GetMethod("SaveWorkbookAs",Members)!;
        await Fresh();
        Check((bool)saveAs.Invoke(second,new object[]{namesake})!,"the copy is saved with other headings under the linked workbook's name, in another folder");
        await WaitJs("t('#book')==='Coaching study.xlsx'","two open workbooks have that name, and the other one is in front");
        await Same("the columns are found in the one that has them");
        second.Close();

        // The workbook gets another name while the designer is open: the links follow it.
        grid=main.MdiChildren.OfType<frmSpreadsheetGear>().Single();
        grid.Activate();
        string renamed=Path.Combine(Path.GetDirectoryName(file)!,"Coaching study, final.xlsx");
        await Fresh();
        Check((bool)saveAs.Invoke(grid,new object[]{renamed})!,"the workbook is saved under another name");
        await WaitJs("t('#book')==='Coaching study, final.xlsx'","the designer shows the new name");
        await Same("all five are found");
        Check(!view.Window.Text.EndsWith("*"),"with nothing to save");
        Check((await SaveTo("links-renamed.json"))["nodes"]!.AsArray().All(n=>(string)n!["link"]!["workbook"]=="Coaching study, final.xlsx"),"and the links follow the workbook to its new name");

        // A workbook that has no file yet, with a number and an accented heading.
        var fresh=(frmSpreadsheetGear)main.CreateGrid("New data");
        fresh.workbookView.WithLock(()=>{var s=fresh.workbookView.ActiveWorksheet;s.Cells["A1"].Value=12.375;s.Cells["B1"].Value="Re\u0301sultat";s.Cells["C1"].Value=1e21;});
        await WaitJs("t('#book')==='New data'","a new workbook comes to the front");
        await Click("#blank");
        await Read(1,"A","C");
        await Click("#addall");
        var numbers=await SaveTo("links-numbers.json");
        numbers["nodes"]![1]!["link"]!["heading"]="R\u00E9sultat";
        await Fresh();
        Receive(new{type="opened",name="numbers.json",data=numbers.ToJsonString()});
        await WaitJs("t('#activity')==='Opened numbers.json.'","a diagram that names them as another program writes them");
        await Same3();
        await Edit(fresh,s=>s.Cells["A1"].EntireColumn.Insert(InsertShiftDirection.Right));
        await Same3();
        Check(string.Concat((await SaveTo("links-moved.json"))["nodes"]!.AsArray().Select(n=>(string)n!["link"]!["column"]))=="BCD","each in its new place after a column is inserted");
        string saved=Path.Combine(Path.GetDirectoryName(file)!,"New data 2.xlsx");
        await Fresh();
        Check((bool)saveAs.Invoke(fresh,new object[]{saved})!,"the workbook gets its first file");
        await Same3();
        Check((await SaveTo("links-file.json"))["nodes"]!.AsArray().All(n=>(string)n!["link"]!["workbook"]=="New data 2.xlsx"),"the links have the file's name");
        Task Same3()=>Known("same same same","the number, the accented heading and the large number are found");

        await Expect("errorsForTest.length===0","no script errors");
        Check(bytes.SequenceEqual(File.ReadAllBytes(file)),"the study workbook's file is unchanged");
        view.Dispose();
    }

    private static Task<string> Captions()=>Js("return [...document.querySelectorAll('#map [data-node]')].map(g=>[...g.querySelectorAll('text')].map(x=>x.textContent).join(' / ')).join('; ');")
        .ContinueWith(t=>JsonSerializer.Deserialize<string>(t.Result)!);

    // A double-click on a diagram in the report, with the designer closed: the designer starts.
    private static async Task<GraphicalModelsView> Again(frmMain main,frmReportWebView report,int picture)
    {
        report.Activate();
        await DoubleClick(report,picture);
        await Wait(()=>Task.FromResult(main.MdiChildren.OfType<frmGraphicalModels>().Count()==1),"a double-click in the report starts the designer");
        var view=main.MdiChildren.OfType<frmGraphicalModels>().Single().View;
        browser=(WebView2)view.Controls["browser"];
        await Wait(()=>Task.FromResult(browser.CoreWebView2!=null),"its page starts");
        await WaitJs("document.querySelector('#activity') && t('#activity').startsWith("+JsonSerializer.Serialize("Opened the diagram in "+report.Text+".")+")","with the diagram of the report");
        await Js("window.eventsForTest=[];window.chrome.webview.addEventListener('message', e=>eventsForTest.push(e.data));window.errorsForTest=[];window.addEventListener('error',e=>errorsForTest.push(e.message));");
        return view;
    }
}

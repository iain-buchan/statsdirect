using System.Text.Json;
using System.Text.Json.Nodes;
using StatsDirect.UI;
using SpreadsheetGear;
using System.Windows.Forms;

internal static partial class Program
{
    // Deliver key events only to the isolated test WebView, regardless of which
    // application currently has the user's desktop focus.
    static async Task DiagramKey(string name,int code)
    {
        foreach(var type in new[]{"rawKeyDown","keyUp"})
            await browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",
                JsonSerializer.Serialize(new { type, key=name, code=name, windowsVirtualKeyCode=code, nativeVirtualKeyCode=code }));
    }

    // A workbook of StatsDirect 5.4.14 to 5.4.16 with two diagrams. Both are listed and either can be looked at. Looking changes
    // nothing in the workbook, and a diagram with unsaved changes is given up only on the user's word.
    static async Task DiagramSwitch(frmMain main)
    {
        var input=Book("two-models");
        var before=File.ReadAllBytes(input);
        var file=CloneBook(input,"switch-"+Guid.NewGuid().ToString("N"));
        var expected=FromBook(input);
        var first=expected["active"].ToString();
        var second=expected["models"].AsArray().Single(m=>m["id"].ToString()!=first)["id"].ToString();
        var a=Active(expected)["title"].ToString();
        var b=expected["models"].AsArray().Single(m=>m["id"].ToString()==second)["diagram"]["title"].ToString();
        using var editor=await Editor(main,null);
        var grid=await OpenEmbedded(main,file);
        async Task Display(string id,string title,bool dirty=false)
        {
            await WaitJs("q('#modelPick').value==='"+id+"'&&!q('#confirm').open&&!q('#modelPick').disabled&&q('#title').value==="+JsonSerializer.Serialize(title),
                "displayed diagram matches selection "+title);
            await Expect("t('#stats').includes('5 linked')&&document.querySelectorAll('#savedLinks button').length===5&&!q('#savedLinks .unresolved')","five linked variables, none unresolved");
            await Expect("q('#savedLinks button:nth-child(3)').title.includes('Study!C1')","Practice still points to C1");
            await Expect(id==first?"t('#map').includes('Practice – Mac workbook')":"t('#map').includes('Motivation')&&t('#map').includes('Résultat initial')","expected layout and labels");
            await Expect("t('#subtitle').startsWith('Unsaved changes')==="+(dirty?"true":"false"),"unsaved state as expected");
            Check(grid.GraphicalModels.ActiveId==first&&!grid.Dirty,"the workbook is as it was: its active diagram and its saved state");
        }
        async Task Prompt(string id)
        {
            await Change("modelPick",id);
            await WaitJs("q('#confirm').open","a diagram with unsaved changes asks before another takes its place");
            await Expect("q('#modelPick').value!=='"+id+"'&&t('#ask')==='Discard unsaved changes?'&&Array.from(document.querySelectorAll('#confirm button')).map(b=>b.innerText).join('|')==='Cancel|Discard'",
                "the picker stays on the diagram on screen, and the choices are Cancel and Discard");
        }
        await Expect("q('#modelPick').options.length===3&&q('#modelPick').options[0].textContent==='Choose a diagram'&&t('#modelList').startsWith('Diagrams in this workbook')","the workbook's two diagrams are listed under Diagrams in this workbook");
        await Display(first,a);
        await Js("q('#modelPick').focus()");
        await DiagramKey("ArrowDown",40);
        await Display(second,b);
        await Js("q('#modelPick').focus()");
        await DiagramKey("ArrowUp",38);
        await Display(first,a);
        await Change("title","Unsaved title");
        await Display(first,"Unsaved title",true);
        await Prompt(second);
        await DiagramKey("Escape",27);
        await Display(first,"Unsaved title",true);
        await Prompt(second);
        await Click("#confirm button[value=cancel]");
        await Display(first,"Unsaved title",true);
        await Click("#undo");await Display(first,a);
        await Click("#redo");await Display(first,"Unsaved title",true);
        await Prompt(second);await Click("#yes");
        await Display(second,b);
        // A new diagram is not one of the workbook's; a diagram of the workbook can be chosen again from it.
        await Click("#blank");
        await Expect("q('#modelPick').value===''&&q('#modelPick').options.length===3&&t('#subtitle')==='Causal diagram'","a new diagram is not one of the workbook's");
        await Change("title","A new diagram");
        await Prompt(first);await Click("#confirm button[value=cancel]");
        await Expect("q('#modelPick').value===''&&q('#title').value==='A new diagram'&&!q('#undo').disabled","Cancel keeps the new diagram and its undo");
        await Prompt(first);await Click("#yes");
        await Display(first,a);
        Check(before.SequenceEqual(File.ReadAllBytes(file)),"looking at the workbook's diagrams wrote nothing");
        // The workbook's own save keeps both diagrams, their links and the active one.
        grid.workbookView.WithLock(()=>grid.workbookView.ActiveWorksheet.Cells["A2"].Value=77d);
        await Wait(()=>Task.FromResult(grid.Dirty),"a worksheet edit follows");
        Check(grid.SaveContents(),"the workbook saves");
        Same(expected,FromBook(file),"the workbook's save keeps both diagrams, their links and the active one as they were");
        await Expect("errorsForTest.length===0","no script errors");
        Check(before.SequenceEqual(File.ReadAllBytes(input)),"untouched two-model fixture");
    }
}

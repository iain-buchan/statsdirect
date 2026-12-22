using System.Reflection;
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
            await Wait(()=>Task.FromResult(grid.GraphicalModels.ActiveId==id),"host active diagram matches selection");
            await Expect("t('#stats').includes('5 linked')&&document.querySelectorAll('#savedLinks button').length===5&&!q('#savedLinks .unresolved')","five linked variables, none unresolved");
            await Expect("q('#savedLinks button:nth-child(3)').title.includes('Study!C1')","Practice still points to C1");
            await Expect(id==first?"t('#map').includes('Practice – Mac workbook')":"t('#map').includes('Motivation')&&t('#map').includes('Résultat initial')","expected layout and labels");
            await Expect("t('#subtitle').includes('Unsaved changes')==="+(dirty?"true":"false"),"diagram unsaved state independent of grid");
        }
        async Task Prompt(string id)
        {
            await Change("modelPick",id);
            await WaitJs("q('#confirm').open&&!q('#updateSwitch').hidden","edited switch shows update option");
            await Expect("q('#modelPick').value!=='"+id+"'&&Array.from(document.querySelectorAll('#confirm button')).map(b=>b.innerText).join('|')==='Cancel|Discard|Update in workbook'","selector stays on source, three expected choices");
        }
        async Task Refresh(){
            await Js("eventsForTest.length=0");
            await Click("#refresh");
            await WaitJs("eventsForTest.some(m=>m.type==='context')&&!q('#modelPick').disabled","refresh complete");
        }
        async Task Reopen(){
            grid.Close();await WaitJs("q('#reader').hidden","closed saved test copy");
            grid=await OpenEmbedded(main,file);
        }
        await Display(first,a);
        await Js("q('#modelPick').focus()");
        await DiagramKey("ArrowDown",40);
        await Display(second,b);
        await Refresh();await Display(second,b);
        Check(!grid.Dirty&&before.SequenceEqual(File.ReadAllBytes(file)),"keyboard selection leaves workbook clean and file unchanged");
        await Js("q('#modelPick').focus()");
        await DiagramKey("ArrowUp",38);
        await Display(first,a);
        await Change("title","Unsaved title");
        await Wait(()=>Task.FromResult(grid.Dirty),"draft registered by host");
        await Change("modelPick",first);
        await Display(first,"Unsaved title",true);
        await Prompt(second);
        await DiagramKey("Escape",27);
        await Display(first,"Unsaved title",true);
        await Prompt(second);
        await Click("#confirm button[value=cancel]");
        await Display(first,"Unsaved title",true);
        await Click("#undo");await Display(first,a);
        await Wait(()=>Task.FromResult(!grid.Dirty),"undo retains the original clean state");
        await Click("#redo");await Display(first,"Unsaved title",true);
        await Prompt(second);await Click("#yes");
        await Display(second,b);
        await Wait(()=>Task.FromResult(!grid.Dirty),"discard removes only pending diagram draft");
        await Change("modelPick",first);await Display(first,a);
        grid.workbookView.WithLock(()=>grid.workbookView.ActiveWorksheet.Cells["A2"].Value=77d);
        await Wait(()=>Task.FromResult(grid.Dirty),"independent worksheet change");
        await Refresh();
        await Change("modelPick",second);await Display(second,b);
        Check(grid.Dirty&&before.SequenceEqual(File.ReadAllBytes(file)),"clean diagram switches with unsaved worksheet changes without writing them");
        Check(grid.SaveContents(),"ordinary workbook save after clean selection");
        expected["active"]=second;
        Check(JsonNode.DeepEquals(expected,FromBook(file)),"only active diagram changed in library");
        await Reopen();await Display(second,b);
        var atSave=File.ReadAllBytes(file);
        grid.workbookView.WithLock(()=>grid.workbookView.ActiveWorksheet.Cells["A2"].Value=82d);
        await Refresh();
        await Change("title","Updated second");
        await WaitJs("!q('#modelPick').disabled","picker ready after title edit");
        await Prompt(first);
        // Force an outdated revision in the isolated native host. This runs
        // the real rejection path without changing or locking a user's file.
        var revision=typeof(GraphicalModelsView).GetField("revision",Members)!;
        var savedRevision=revision.GetValue(editor);
        await Js("eventsForTest.length=0");
        try{
            revision.SetValue(editor,Guid.NewGuid().ToString("N"));
            await Click("#updateSwitch");
            await WaitJs("eventsForTest.some(m=>m.type==='error')&&t('#activity').includes('workbook changed')","native stale revision rejection reached editor");
        }finally{revision.SetValue(editor,savedRevision);}
        await Display(second,"Updated second",true);
        await Click("#undo");await Display(second,b);
        await Click("#redo");await Display(second,"Updated second",true);
        await Refresh();await Display(second,"Updated second",true);
        await Prompt(first);await Js("eventsForTest.length=0");
        await Click("#updateSwitch");
        await WaitJs("eventsForTest.some(m=>m.type==='updated')","host accepted switch update");
        await Display(first,a);
        Check(grid.Dirty&&atSave.SequenceEqual(File.ReadAllBytes(file)),"update retains unsaved workbook and never forces disk write");
        await Change("modelPick",second);await Display(second,"Updated second");
        await Change("title","Discard this later edit");
        await Prompt(first);await Click("#yes");await Display(first,a);
        Check(grid.Dirty,"discard retains earlier workbook edits");
        Check(grid.SaveContents(),"save updated model and selected destination");
        Active(expected)["title"]="Updated second";expected["active"]=first;
        Check(JsonNode.DeepEquals(expected,FromBook(file)),"only second title and active ID changed, all ten anchors intact");
        await Reopen();await Display(first,a);
        grid.workbookView.WithLock(()=>Check(Convert.ToDouble(grid.workbookView.ActiveWorksheet.Cells["A2"].Value)==82,"unrelated worksheet edit persisted on explicit save"));
        await Change("modelPick",second);await Display(second,"Updated second");
        await Expect("errorsForTest.length===0","no script errors");
        Check(before.SequenceEqual(File.ReadAllBytes(input)),"untouched two-model trial seed");
        grid.Close();await WaitJs("q('#reader').hidden","two-diagram test copy closed");
        var single=Book("windows-origin");
        var original=File.ReadAllBytes(single);
        file=CloneBook(single,"single-switch-"+Guid.NewGuid().ToString("N"));
        grid=await OpenEmbedded(main,file);
        var lone=FromBook(single)["active"].ToString();
        await Click("#blank");
        await Expect("q('#modelPick').value===''&&q('#modelPick').options.length===2","new diagram plus one stored option");
        await Change("modelPick",lone);
        await WaitJs("!q('#confirm').open&&t('#stats').includes('5 linked')&&q('#modelPick').value==='"+lone+"'","sole stored model opens on first selection from clean new diagram");
        await Click("#blank");await Change("title","Unattached draft");
        await Prompt(lone);await Click("#confirm button[value=cancel]");
        await Expect("q('#modelPick').value===''&&q('#title').value==='Unattached draft'&&!q('#undo').disabled","cancelling from new diagram keeps draft and undo");
        await Prompt(lone);await Click("#updateSwitch");
        await WaitJs("q('#modelPick').options.length===3&&q('#modelPick').value==='"+lone+"'&&t('#stats').includes('5 linked')","new draft added separately and original model opened");
        await Wait(()=>Task.FromResult(grid.GraphicalModels.ActiveId==lone),"original reselected after new draft update");
        Check(grid.Dirty&&original.SequenceEqual(File.ReadAllBytes(file)),"adding draft does not save to disk");
        Check(grid.SaveContents(),"explicit save with new draft");
        var final=FromBook(file);
        Check(final["models"].AsArray().Count==2&&final["active"].ToString()==lone&&
            final["models"][1]["diagram"]["title"].ToString()=="Unattached draft"&&
            JsonNode.DeepEquals(Active(FromBook(single)),Active(final)),"saved new diagram does not replace or edit the original");
        await Reopen();
        await Expect("q('#modelPick').options.length===3&&q('#modelPick').value==='"+lone+"'&&!q('#confirm').open","selected original active after reopening workbook with new diagram");
        await Expect("errorsForTest.length===0","no new diagram errors");
        Check(original.SequenceEqual(File.ReadAllBytes(single)),"original single-model file untouched");
    }
}

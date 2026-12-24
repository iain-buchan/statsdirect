using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;
using StatsDirect.UI;

internal static partial class Program
{
    // A key with Ctrl (2), or with Ctrl and Shift (10), given only to the isolated test page.
    static async Task Chord(string key,int code,int modifiers)
    {
        foreach(var type in new[]{"rawKeyDown","keyUp"})
            await browser.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",
                JsonSerializer.Serialize(new { type, key, code="Key"+key.ToUpperInvariant(), windowsVirtualKeyCode=code, nativeVirtualKeyCode=code, modifiers }));
    }

    // Diagrams are files of their own: Save diagram, Open diagram, and the main window's File menu. The dialogs that name a file
    // are answered here. The page, the host and the files are the program's own.
    static async Task Files(frmMain main)
    {
        typeof(frmMain).GetMethod("AddTemplates",Members)!.Invoke(main,null);
        string id=Guid.NewGuid().ToString("N");
        string folder=Directory.CreateDirectory(Path.Combine(scratch,"files-"+id)).FullName;
        string Diagram(string name)=>Path.Combine(folder,name);
        var saveAnswers=new Queue<string>();
        var openAnswers=new Queue<string>();
        var asked=new List<(string kind,string suggested)>();
        int opens=0;
        var messages=new List<string>();
        var questions=new List<string>();
        var (chooseOpen,chooseSave,refused,confirm)=(GraphicalModelsView.ChooseOpenName,GraphicalModelsView.ChooseSaveName,GraphicalModelsView.Refused,GraphicalModelsView.Confirm);
        GraphicalModelsView.ChooseOpenName=_=>{opens++;return openAnswers.Count>0?openAnswers.Dequeue():null;};
        GraphicalModelsView.ChooseSaveName=(_,kind,suggested)=>{asked.Add((kind,suggested));return saveAnswers.Count>0?saveAnswers.Dequeue():null;};
        GraphicalModelsView.Refused=messages.Add;
        GraphicalModelsView.Confirm=(_,text)=>{questions.Add(text);return false;};
        try
        {
            var field=typeof(frmMain).GetField("graphicalModels",Members)!;
            var menu=main.MainMenuStrip.Items.OfType<ToolStripMenuItem>().Single(i=>i.Text.Replace("&","")=="File");
            ToolStripItem Merged(string name)=>menu.DropDownItems.Find(name,false).Single();
            var view=await Editor(main,null);
            var tab=view.Window;
            await Js("window.everythingForTest=[];window.chrome.webview.addEventListener('message',e=>everythingForTest.push(JSON.stringify(e.data)));");
            // One step: what the page is asked to do, and the host's answer to it.
            async Task Answered(Func<Task> act,string type,string label)
            {
                await Js("eventsForTest.length=0;");
                await act();
                await WaitJs("eventsForTest.some(m=>m.type==='"+type+"'||m.type==='error')",label);
                await Expect("!eventsForTest.some(m=>m.type==='error')","no error: "+label);
            }
            Task Menu(string name){Merged(name).PerformClick();return Task.CompletedTask;}
            JsonNode Saved(string path)
            {
                var bytes=File.ReadAllBytes(path);
                Check(bytes.Length>2&&bytes[0]=='{',Path.GetFileName(path)+" is UTF-8 text with no byte-order mark");
                return JsonNode.Parse(bytes)!;
            }
            bool Same(string a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);

            await Expect("[...document.querySelectorAll('header .tools button')].map(b=>b.textContent).join(' | ')==='How to | Help | New | Example | Open diagram | Save diagram | Export SVG | Add to report' && q('#report').classList.contains('primary') && !q('#embed')",
                "the toolbar has Open diagram and Save diagram, Add to report is the main button, and Save in workbook is gone");
            await Expect("t('#subtitle')==='Causal diagram' && q('#modelList').hidden && q('#modelNote').hidden","a new diagram is no file yet, and no workbook diagrams are listed");
            await Click("#example");
            await Expect("t('#stats').includes('5 variables') && t('#subtitle')==='Not saved as a file'","the example is not saved as a file");
            Check(tab.Text=="Graphical Model Designer","the example is not an unsaved change");
            await Change("title","Coaching: effect on exam score?");
            await Wait(()=>Task.FromResult(tab.Text=="Graphical Model Designer *"),"a change is marked on the tab");
            await Expect("t('#subtitle')==='Unsaved changes'","and it is said under the title");

            // Save diagram: a name the first time, then the same file.
            await Answered(()=>Click("#save"),"cancelled","Save diagram asks for a name the first time, and the dialog is cancelled");
            Check(asked.Count==1 && asked[0]==("save","Coaching effect on exam score.json") && Directory.GetFiles(folder).Length==0 && tab.Text=="Graphical Model Designer *",
                "the name suggested is the diagram's title, as far as a file can have it; Cancel saves nothing and the change stays unsaved");
            string first=Diagram("First diagram.json");
            saveAnswers.Enqueue(first);
            await Answered(()=>Click("#save"),"saved","Save diagram with a name given");
            var one=Saved(first);
            Check(asked.Count==2 && one["format"]!.ToString()=="StatsDirect-DAG" && one["title"]!.ToString()=="Coaching: effect on exam score?" && one["nodes"]!.AsArray().Count==5,"the file holds the diagram");
            await Expect("t('#activity')==='Saved First diagram.json.' && t('#subtitle')==='Saved · First diagram.json' && /^[0-9a-f]{32}$/.test(eventsForTest.find(m=>m.type==='saved').file)",
                "the page names the file, and holds a token for it in place of its folder");
            await Wait(()=>Task.FromResult(tab.Text=="Graphical Model Designer"),"the tab is no longer marked");
            await Change("title","Second title");
            await Expect("t('#subtitle')==='Unsaved changes · First diagram.json'","a further change is unsaved in that file");
            await Answered(()=>Click("#save"),"saved","Save diagram again");
            Check(asked.Count==2 && Saved(first)["title"]!.ToString()=="Second title","a later Save goes to the same file without asking");
            await Change("title","Third title");
            await Answered(()=>Menu("graphicalModelsSave"),"saved","File, Save with the tab in front");
            Check(asked.Count==2 && Saved(first)["title"]!.ToString()=="Third title","File, Save does what Save diagram does");
            await Change("title","Fourth title");
            await Answered(()=>Chord("s",83,2),"saved","Ctrl+S in the page");
            Check(asked.Count==2 && Saved(first)["title"]!.ToString()=="Fourth title","Ctrl+S saves to the diagram's file");

            // Save As: another name, which becomes the diagram's file.
            string second=Diagram("Second diagram.json");
            saveAnswers.Enqueue(second);
            await Answered(()=>Menu("graphicalModelsSaveAs"),"saved","File, Save As with another name");
            Check(asked.Count==3 && asked[2].kind=="save" && Same(asked[2].suggested,first) && Saved(second)["title"]!.ToString()=="Fourth title","Save As asks for a name, starting from the diagram's own file");
            await Expect("t('#subtitle')==='Saved · Second diagram.json'","the diagram's file is now the new one");
            await Change("title","Fifth title");
            await Answered(()=>Click("#save"),"saved","Save diagram after Save As");
            Check(asked.Count==3 && Saved(second)["title"]!.ToString()=="Fifth title" && Saved(first)["title"]!.ToString()=="Fourth title","Save then goes to the new file, and the first file stays as it was");
            await Answered(()=>Chord("S",83,10),"cancelled","Ctrl+Shift+S asks for another name, and the dialog is cancelled");
            Check(asked.Count==4 && asked[3].kind=="save" && Same(asked[3].suggested,second),"Ctrl+Shift+S is Save As");

            // Export SVG is a picture, not the diagram's file.
            string picture=Diagram("Picture.svg");
            saveAnswers.Enqueue(picture);
            await Answered(()=>Click("#export"),"saved","Export SVG");
            Check(asked.Count==5 && asked[4]==("svg","Causal diagram.svg") && File.ReadAllText(picture).Contains("<svg"),"Export SVG writes a picture under the name given");
            await Expect("eventsForTest.find(m=>m.type==='saved').file==='' && t('#subtitle')==='Saved · Second diagram.json' && t('#activity')==='Exported Picture.svg.'","the picture does not become the diagram's file");

            // Open diagram.
            string third=Diagram("Opened.json");
            File.Copy(Exchanged("mac-origin.json"),third);
            openAnswers.Enqueue(third);
            await Answered(()=>Click("#open"),"opened","Open diagram");
            Check(opens==1,"Open diagram asks for the file");
            await Expect("t('#activity')==='Opened Opened.json. Confirm the column links before relying on them.' && t('#subtitle')==='Saved · Opened.json' && t('#stats').includes('5 links to review')",
                "the opened diagram is shown with its file's name, and its column links wait for review");
            await Change("title","Edited after opening");
            await Answered(()=>Click("#save"),"saved","Save diagram for an opened file");
            Check(asked.Count==5 && Saved(third)["title"]!.ToString()=="Edited after opening","Save writes an opened diagram back to its file without asking");
            // A save that fails says so and leaves the change unsaved. Nothing is lost, and the next Save works.
            File.SetAttributes(third,File.GetAttributes(third)|FileAttributes.ReadOnly);
            await Change("title","While the file is read-only");
            await Js("eventsForTest.length=0;");
            await Click("#save");
            await WaitJs("eventsForTest.some(m=>m.type==='error'||m.type==='saved')","Save diagram to a file that cannot be written is answered");
            await Expect("!eventsForTest.some(m=>m.type==='saved')","the host does not call it saved");
            await Expect("t('#activity')==='Could not open or save the diagram. Check the file and folder and try again.' && q('#activity').dataset.tone==='error' && t('#subtitle')==='Unsaved changes · Opened.json'",
                "a save that fails says so, and the change stays unsaved");
            Check(asked.Count==5 && Saved(third)["title"]!.ToString()=="Edited after opening" && tab.Text=="Graphical Model Designer *","the file is as it was, nothing was asked, and the tab is still marked");
            File.SetAttributes(third,File.GetAttributes(third)&~FileAttributes.ReadOnly);
            await Answered(()=>Click("#save"),"saved","Save diagram once the file can be written");
            Check(asked.Count==5 && Saved(third)["title"]!.ToString()=="While the file is read-only","the next Save writes the change");
            await Change("title","Not yet saved");
            await Click("#open");
            await Expect("q('#confirm').open && t('#ask')==='Discard unsaved changes?' && Array.from(document.querySelectorAll('#confirm button')).map(b=>b.innerText).join('|')==='Cancel|Discard'",
                "Open diagram with unsaved changes asks first, with Cancel and Discard");
            await Click("#confirm button[value=cancel]");
            Check(opens==1,"Cancel opens no dialog");
            await Click("#open");
            await Answered(()=>Click("#yes"),"cancelled","Discard, and then the Open dialog is cancelled");
            await Expect("q('#title').value==='Not yet saved' && t('#subtitle')==='Unsaved changes · Opened.json'","a cancelled Open leaves the diagram and its unsaved change");
            Check(opens==2,"the dialog was shown once more");

            // The main window's File, Open takes a diagram file to the tab, which asks first about unsaved changes.
            Check(main.OpenFile(first,false) && main.ActiveMdiChild==tab && main.MdiChildren.OfType<frmGraphicalModels>().Count()==1,"File, Open of a diagram file goes to the Graphical Model Designer tab");
            await WaitJs("q('#confirm').open && t('#ask')==='Discard unsaved changes?'","with unsaved changes in the tab it asks first");
            await Expect("q('#title').value==='Not yet saved'","and the diagram is still there");
            await Click("#yes");
            await WaitJs("t('#activity').startsWith('Opened First diagram.json.') && q('#title').value==='Fourth title' && t('#subtitle')==='Saved · First diagram.json'","Discard opens the file");
            await Change("title","Edited after File, Open");
            await Answered(()=>Click("#save"),"saved","Save diagram for a file opened from the File menu");
            Check(asked.Count==5 && Saved(first)["title"]!.ToString()=="Edited after File, Open","it is written back to that file without asking");
            Check(main.OpenFile(second,false),"File, Open of another diagram file");
            await WaitJs("t('#activity').startsWith('Opened Second diagram.json.') && q('#title').value==='Fifth title' && !q('#confirm').open","with nothing unsaved it opens at once");

            // A file with another ending is not opened as a diagram.
            string other=Diagram("Other ending.txt");
            File.Copy(Exchanged("mac-origin.json"),other);
            openAnswers.Enqueue(other);
            await Js("eventsForTest.length=0;");
            await Click("#open");
            await WaitJs("eventsForTest.some(m=>m.type==='error'||m.type==='opened')","Open diagram for a file with another ending is answered");
            await Expect("!eventsForTest.some(m=>m.type==='opened') && t('#activity')==='Choose a diagram file ending in .json.' && q('#title').value==='Fifth title' && t('#subtitle')==='Saved · Second diagram.json'",
                "a file with another ending is refused in plain words, and the diagram stays");

            // Files that are not diagrams are refused by name, and leave the diagram on screen.
            string notDiagram=Diagram("Settings.json"), notJson=Diagram("Broken.json"), missing=Diagram("Missing.json");
            File.WriteAllText(notDiagram,"{\"title\":\"Not a diagram\"}");
            File.WriteAllText(notJson,"{ this is not JSON");
            Check(!main.OpenFile(notDiagram,false) && messages.Count==1 && messages[0]=="Could not open '"+notDiagram+"' as a causal diagram. It is not a StatsDirect causal diagram.","a JSON file that is not a diagram is refused by name");
            Check(!main.OpenFile(notJson,false) && messages.Count==2 && messages[1]=="Could not open '"+notJson+"' as a causal diagram. Check the file and try again.","a file that is not JSON is refused");
            Check(!main.OpenFile(missing,false) && messages.Count==3 && messages[2].StartsWith("Could not open '"+missing+"' as a causal diagram."),"a missing file is refused");
            await Expect("q('#title').value==='Fifth title' && t('#subtitle')==='Saved · Second diagram.json' && errorsForTest.length===0","the refusals leave the diagram on screen as it was");
            await Expect("!everythingForTest.join('').includes('"+id+"') && everythingForTest.some(m=>m.includes('First diagram.json'))","the page is told file names only: no folder reaches it");

            // Closing: unsaved changes are asked about, a saved diagram is not.
            await Change("title","Changed before closing");
            await Wait(()=>Task.FromResult(tab.Text=="Graphical Model Designer *"),"an unsaved change in a diagram with a file is marked on the tab");
            Check(!view.MayClose(false) && questions.Count==1 && questions[0]=="Discard your unsaved diagram changes and close? Choose No to return to the diagram and save it.","closing the tab with unsaved changes asks, as before");
            await Answered(()=>Click("#save"),"saved","Save diagram before closing");
            await Wait(()=>Task.FromResult(tab.Text=="Graphical Model Designer"),"the saved diagram is not marked");
            Check(view.MayClose(false) && questions.Count==1,"a saved diagram closes without a question");
            tab.Close();
            Check(tab.IsDisposed && field.GetValue(main)==null,"the tab closes");

            // With no tab open, File, Open of a diagram file opens one; a refused file opens none.
            Check(!main.OpenFile(notDiagram,false) && field.GetValue(main)==null && messages.Count==4,"a refused file opens no tab");
            Check(main.OpenFile(first,false) && field.GetValue(main) is GraphicalModelsView,"File, Open of a diagram file with no Graphical Model Designer tab opens one");
            view=(GraphicalModelsView)field.GetValue(main)!;
            browser=(WebView2)view.Controls["browser"];
            await Wait(()=>Task.FromResult(browser.CoreWebView2!=null),"the new tab's WebView2 is ready");
            await WaitJs("document.querySelector('#stats') && t('#activity').startsWith('Opened First diagram.json.') && q('#title').value==='Edited after File, Open' && t('#subtitle')==='Saved · First diagram.json'",
                "the new tab shows the file once its page is ready");
            Check(main.ActiveMdiChild==view.Window,"and it is in front");
            view.Dispose();
        }
        finally
        {
            (GraphicalModelsView.ChooseOpenName,GraphicalModelsView.ChooseSaveName,GraphicalModelsView.Refused,GraphicalModelsView.Confirm)=(chooseOpen,chooseSave,refused,confirm);
        }
    }
}
